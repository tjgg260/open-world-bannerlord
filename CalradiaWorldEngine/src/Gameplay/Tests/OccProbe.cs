using System;
using System.IO;
using System.Linq;
using System.Text;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "occprobe:x,y,yaw[,seconds[,span[,period]]]" (the living test): the occlusion flicker probe (perf lane 2026-11-04).
    /// From the world's first frame the player stands at (x, y) and a camera 1.7 m up pans yaw +/- span/2 degrees (90)
    /// in a triangle wave of <c>period</c> seconds (20), for <c>seconds</c> (420), so it pans both while the ring
    /// around streams in and after it has settled. Every frame one row goes to occprobe.csv (WorldData.Root): time,
    /// wall ms, the render objects of the two 160/304-byte pools (RenderAllocPatch.FrameObjects), the occluder
    /// rebuilds so far (OcclusionLeakPatch.Rebuilds), the settlements in, the yaw. A one-frame drop in render objects
    /// that lines up with a rebuild names the rebuild frame as the flicker (tools: scratchpad occprobe.py).
    /// Run with set:occlusion_culling=1 (the pieces culled as native).
    /// </summary>
    public class OccProbe : MissionBehavior
    {
        public static bool Running { get; private set; }
        private readonly Vec2 _at;
        private readonly float _yaw, _seconds = 420f, _span = 90f, _period = 20f;
        private float _t;
        private int _frame;
        private Camera _cam;
        private StreamWriter _out;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        public OccProbe()
        {
            Running = true;
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("occprobe:"));
            string[] f = arg?.Substring(9).Split(',') ?? new string[0];
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (f.Length < 3) { Running = false; return; }
            _at = new Vec2(float.Parse(f[0], inv), float.Parse(f[1], inv));
            _yaw = float.Parse(f[2], inv);
            if (f.Length >= 4) _seconds = float.Parse(f[3], inv);
            if (f.Length >= 5) _span = float.Parse(f[4], inv);
            if (f.Length >= 6) _period = Math.Max(2f, float.Parse(f[5], inv));
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            float wall = (float)_clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (!Running) return;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            try
            {
                if (_out == null)
                {
                    _out = new StreamWriter(Path.Combine(WorldData.Root, "occprobe.csv"), false, new UTF8Encoding(false));
                    _out.WriteLine("frame,t,wall_ms,objects_a,objects_b,rebuilds,settlements_in,yaw");
                    Log.Info($"autotest: occprobe at ({_at.x:F0},{_at.y:F0}) yaw {_yaw:F0} +/- {_span / 2:F0} deg every {_period:F0} s for {_seconds:F0} s; occlusion_culling {(BattleSettings.OcclusionCulling ? 1 : 0)}");
                }
                _t += dt;
                float phase = (_t % _period) / _period;                       // 0..1
                float tri = phase < 0.5f ? phase * 2f : 2f - phase * 2f;      // 0..1..0
                float yaw = _yaw - _span / 2f + _span * tri;
                Place(me, yaw);
                (int a, int b) = RenderAllocPatch.FrameObjects();
                _out.WriteLine($"{_frame++},{_t:F3},{wall:F1},{a},{b},{OcclusionLeakPatch.Rebuilds},{NativeSettlementLoader.SettlementsIn},{yaw:F1}");
                if (_t >= _seconds)
                {
                    Log.Info($"autotest: occprobe done, {_frame} frames, {OcclusionLeakPatch.Rebuilds} rebuilds so far");
                    Finish();
                }
            }
            catch (Exception e)
            {
                Log.Info("autotest: occprobe failed: " + e.Message);
                Finish();
            }
        }

        protected override void OnEndMission() => Finish();

        private void Finish()
        {
            if (!Running) return;
            Running = false;
            try { _out?.Flush(); _out?.Dispose(); } catch (Exception) { }
            _out = null;
            MissionScreen screen = Screen();
            if (screen != null && _cam != null && screen.CustomCamera == _cam) screen.CustomCamera = null;
        }

        private MissionScreen Screen() =>
            TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
            ?? Mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;

        private void Place(Agent me, float yawDeg)
        {
            float g = Mission.Scene.GetTerrainHeight(_at, true);
            float r = yawDeg * (float)Math.PI / 180f;
            if ((me.Position.AsVec2 - _at).Length > 2f) me.TeleportToPosition(new Vec3(_at.x, _at.y, g + 0.2f));
            me.LookDirection = new Vec3((float)Math.Sin(r), (float)Math.Cos(r), 0f);
            MissionScreen screen = Screen();
            if (screen == null) return;
            if (_cam == null) _cam = Camera.CreateCamera();
            _cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(new Vec3(_at.x, _at.y, g + 1.7f), 2f * (float)Math.PI / 180f, -r);
            _cam.SetFovVertical(60f * (float)Math.PI / 180f, TaleWorlds.Engine.Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = _cam;
        }
    }
}
