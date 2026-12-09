using System;
using System.Diagnostics;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One owner for the open world's streaming time (PLAN_LOOKS_FIDELITY_KCD2 section 8 finding 4; World Architecture v2
    /// part 4's "a piece is read only when the frame has headroom"). Before, settlement pieces (4 ms), flora (6 ms),
    /// terrain swap stages (~10 ms), water, roads and interiors each carried their own budget against two different
    /// anchors, and stacked on the frames where the player rode fastest.
    ///
    /// Each frame (the behaviour is registered first, so it ticks before the systems): the last frame's wall time less the
    /// streaming spent in it is the frame's own cost; the headroom is <c>frame_target_ms</c> less that, clamped to
    /// [<c>frame_stream_min_ms</c>, <c>frame_stream_max_ms</c>]. It is handed out in a fixed order -- settlements,
    /// flora, terrain, water, roads, interiors -- each slice getting at most its cap and only what it asked for last
    /// frame (<see cref="Want"/>). A system reads its grant (<see cref="Grant"/>), stops when it is spent, and reports
    /// what it used (<see cref="Spent"/>). Work that cannot be split (a piece read, a terrain stage) asks
    /// <see cref="MayStart"/> with its estimate: yes when the grant covers it, or when the slice has waited
    /// <see cref="StarveFrames"/> frames (so a town still comes in on a machine whose frames are all long).
    ///
    /// One anchor: <see cref="Anchor"/> is the camera's position (the player's when the camera has none yet) and
    /// <see cref="Velocity"/> its smoothed movement; every streaming system measures distance from it.
    /// <c>frame_governor=0</c>: every slice gets its old fixed cap (the A/B).
    /// </summary>
    public class FrameGovernor : MissionBehavior
    {
        public enum Slice { Settlements, Flora, Terrain, Water, Roads, Interiors }

        private static readonly int Count = Enum.GetValues(typeof(Slice)).Length;
        /// <summary>Each slice's cap: its old fixed budget (ms).</summary>
        private static readonly double[] Caps = { 4.0, 6.0, 12.0, 1.5, 1.0, 4.0 };
        private static readonly double[] Wants = new double[6], Grants = new double[6], Used = new double[6], UsedLast = new double[6];
        private static readonly int[] Starved = new int[6];
        private static readonly double[] SumUsed = new double[6], IntUsed = new double[6];
        private static long _intFrames, _intForced;
        private static double _intHeadroom;
        private static readonly Stopwatch Frame = new Stopwatch();
        public const int StarveFrames = 4;
        /// <summary>The camera is the anchor only within this distance of the player (m); the player's position otherwise.</summary>
        private const float MaxCameraLead = 50f;
        /// <summary>The free camera carrying the streaming (free_camera_streaming) raises the limit to its own reach, metres; 0 otherwise.</summary>
        public static float ExtraLead;

        public static bool On => BattleSettings.FrameGovernor;
        public static Vec2 Anchor { get; private set; } = Vec2.Invalid;
        public static Vec2 Velocity { get; private set; }
        /// <summary>This frame's headroom for streaming (ms), and the last frame's wall time and own cost.</summary>
        public static double Headroom { get; private set; }
        public static double LastFrameMs { get; private set; }
        public static double LastBaseMs { get; private set; }

        private static long _frames, _starts;
        /// <summary>Frames ticked since the mission began (play:popin_ride: the pop-in gate's cost a frame).</summary>
        public static long Frames => _frames;
        private static double _sumHeadroom;
        private static int _forced;
        /// <summary>A forced start already made this frame: at most one a frame over every slice, so the starved jobs of
        /// several slices never land on the same frame.</summary>
        private static bool _forcedThisFrame;
        private float _logIn = 60f;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>(Reset here: OnBehaviorInitialize is not called for a behaviour added at mission set-up.)</summary>
        public FrameGovernor() => Reset();

        protected override void OnEndMission() => Reset();

        private static void Reset()
        {
            Array.Clear(Wants, 0, Count);
            Array.Clear(Grants, 0, Count);
            Array.Clear(Used, 0, Count);
            Array.Clear(UsedLast, 0, Count);
            Array.Clear(Starved, 0, Count);
            Array.Clear(SumUsed, 0, Count);
            Array.Clear(IntUsed, 0, Count);
            _intFrames = _intForced = 0;
            _intHeadroom = 0;
            Anchor = Vec2.Invalid;
            Velocity = Vec2.Zero;
            _frames = _starts = 0;
            _sumHeadroom = 0;
            _forced = 0;
            Frame.Reset();
        }

        public override void OnMissionTick(float dt)
        {
            // The last frame: its wall time, what streaming took of it.
            double wall = Frame.IsRunning ? Frame.Elapsed.TotalMilliseconds : 0.0;
            Frame.Restart();
            double streamed = 0;
            for (int i = 0; i < Count; i++) { streamed += Used[i]; UsedLast[i] = Used[i]; SumUsed[i] += Used[i]; IntUsed[i] += Used[i]; Used[i] = 0; }
            LastFrameMs = wall;
            LastBaseMs = Math.Max(0, wall - streamed);
            double target = BattleSettings.FrameTargetMs;
            Headroom = wall <= 0 ? BattleSettings.FrameStreamMinMs
                : Math.Max(BattleSettings.FrameStreamMinMs, Math.Min(BattleSettings.FrameStreamMaxMs, target - LastBaseMs));
            // load_hold: while the world's load gate holds the loading screen, the streamers get its budget (frames nobody sees; under the screen the
            // sky's compiles make them long, which left the 1 ms floor and spread Sargot's 0.5 s of pieces over 14 s, past the screen's going).
            double boost = WorldLoadGate.BoostMs;
            Headroom = Logic.LoadHoldRules.Headroom(boost, Headroom);
            // Fixed order, each slice its cap and what it asked for.
            double left = Headroom;
            for (int i = 0; i < Count; i++)
            {
                double g = On ? Logic.LoadHoldRules.Grant(boost, Caps[i], Wants[i], left) : Caps[i];   // (no boost: min(cap, want, left), as before)
                Grants[i] = Math.Max(0, g);
                if (On) left -= Grants[i];
                Wants[i] = 0;
            }
            _frames++;
            _forcedThisFrame = false;
            _sumHeadroom += Headroom;
            _intFrames++;
            _intHeadroom += Headroom;
            // The anchor: the camera, else the player.
            // (The camera only once it is with the player: before the first frames it sits elsewhere on the map, and the
            // loader filled the settlements round it first -- town_EN1 began 23 s late, worldtown run 20261024_133717.)
            Vec2 at = Vec2.Invalid;
            try
            {
                Vec3 cam = Mission.Scene?.LastFinalRenderCameraPosition ?? Vec3.Invalid;
                Agent me = Mission.MainAgent;
                if (me != null) at = cam.IsValid && (cam.AsVec2 - me.Position.AsVec2).Length < Math.Max(MaxCameraLead, ExtraLead) ? cam.AsVec2 : me.Position.AsVec2;
                else if (cam.IsValid && cam.AsVec2.LengthSquared > 1f) at = cam.AsVec2;
            }
            catch (Exception) { }
            // Off (frame_governor=0): no anchor either -- every system falls back to the player's position and its own
            // estimates, as before the governor (the A/B is then the old code path throughout).
            if (!On) { Anchor = Vec2.Invalid; Velocity = Vec2.Zero; at = Vec2.Invalid; }
            if (at.IsValid)
            {
                if (Anchor.IsValid && dt > 0f)
                {
                    Vec2 step = at - Anchor;
                    Velocity = step.Length > 50f ? Vec2.Zero : Velocity * 0.9f + step * (0.1f / dt);   // (a teleport starts again)
                }
                Anchor = at;
            }
            if ((_logIn -= dt) <= 0f)
            {
                _logIn = 120f;
                Log.Info("frame governor: " + Report());
            }
        }

        /// <summary>A slice has work: up to <paramref name="ms"/> of next frame (its cap if more).</summary>
        public static void Want(Slice s, double ms)
        {
            int i = (int)s;
            if (ms > Wants[i]) Wants[i] = ms;
        }

        /// <summary>What a slice may still spend this frame (ms). With the governor off: its old fixed cap.</summary>
        public static double Grant(Slice s)
        {
            int i = (int)s;
            return Math.Max(0, Grants[i] - Used[i]);
        }

        /// <summary>A slice used this much of the frame.</summary>
        public static void Spent(Slice s, double ms)
        {
            if (ms > 0) Used[(int)s] += ms;
        }

        /// <summary>Unsplittable work of about <paramref name="estimateMs"/>: yes when this frame's grant covers it, or when
        /// the slice has been refused <see cref="StarveFrames"/> frames in a row (a forced start). Also records the want.</summary>
        public static bool MayStart(Slice s, double estimateMs)
        {
            int i = (int)s;
            Want(s, estimateMs);
            if (!On || Grant(s) >= estimateMs || estimateMs <= 0)
            {
                Starved[i] = 0;
                _starts++;
                return true;
            }
            if (++Starved[i] > StarveFrames && !_forcedThisFrame)
            {
                _forcedThisFrame = true;
                Starved[i] = 0;
                _starts++;
                _forced++;
                _intForced++;
                return true;
            }
            return false;
        }

        /// <summary>Since the last call (the campaign's 10 s "world systems" line): mean headroom, each slice's ms a frame,
        /// forced starts.</summary>
        public static string Interval()
        {
            if (_intFrames == 0) return On ? "governor: no frames" : "governor off";
            var parts = new string[Count];
            for (int i = 0; i < Count; i++) parts[i] = $"{(Slice)i} {IntUsed[i] / _intFrames:F2}";
            string line = $"governor {(On ? "" : "OFF ")}headroom {_intHeadroom / _intFrames:F1} ms: {string.Join(", ", parts)}; {_intForced} forced starts";
            Array.Clear(IntUsed, 0, Count);
            _intFrames = _intForced = 0;
            _intHeadroom = 0;
            return line;
        }

        /// <summary>For the log: the mean headroom, each slice's mean use a frame, forced starts.</summary>
        public static string Report()
        {
            if (_frames == 0) return "no frames yet";
            var parts = new string[Count];
            for (int i = 0; i < Count; i++) parts[i] = $"{(Slice)i} {SumUsed[i] / _frames:F2}";
            return $"{(On ? "on" : "OFF (fixed caps)")}, target {BattleSettings.FrameTargetMs:F1} ms, headroom {_sumHeadroom / _frames:F1} ms a frame on average " +
                   $"(last frame {LastFrameMs:F1} ms, own cost {LastBaseMs:F1}); used ms a frame: {string.Join(", ", parts)}; " +
                   $"{_starts} unsplittable starts, {_forced} forced after {StarveFrames} refusals";
        }
    }
}
