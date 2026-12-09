using System;
using System.Diagnostics;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.PopIn
{
    /// <summary>The one helper every spawner and despawner calls for the pop-in gate (look_qa POPIN.md section 3; R-129). It is off
    /// unless pop_gate_log=1: with the switch at 0 it returns before any work.
    ///
    /// The rule is PopInRules: a spawn or despawn is a POP when the thing is in the camera's view, at least 4 px tall at 1080
    /// lines, and its change does not fade (fade length under 0.5 s). The vertical field and aspect are the live camera's: read from
    /// MissionScreen.CombatCamera once a second, and logged once. A candidate pop is then checked for occlusion with one ray from
    /// the eye, and only a pop that is not hidden is logged.</summary>
    internal static class PopLog
    {
        /// <summary>Events checked and pops logged since the game started (the gate's run reads these from the log).</summary>
        public static int Checked, Pops;

        // The live camera, read at most once a second. Until a read succeeds the field is the rule's default.
        private static long _readAt;
        private static float _vFovDeg = PopInRules.VerticalFovDeg;
        private static float _aspect = 16f / 9f;
        private static bool _fovLogged;

        /// <summary>pop_gate_log=1. Every caller tests this first, so with the switch at 0 a spawn or despawn costs one settings read and builds nothing.</summary>
        public static bool On => BattleSettings.PopGateLog;

        /// <summary>The kinds the gate is wired to, in the order play:popin_ride's table shows them.</summary>
        public static readonly string[] Kinds =
        {
            "party", "townsfolk", "field gang", "hideout", "animal", "flock", "ship", "camp", "torch", "track", "flora cell", "piece", "stand-in", "far shell",
            "signpost", "inn yard", "worker put",
        };

        /// <summary>A man's height for the gate: a rider's eye line is 2.6 m (Logic/PopView.RiderMetres), a man on foot 1.8 m.</summary>
        public static float ManHeight(bool mounted) => mounted ? 2.6f : 1.8f;

        /// <summary>The count per kind since the last <see cref="ResetTally"/> (play:popin_ride reads it).</summary>
        public static readonly PopTally Tally = new PopTally();
        /// <summary>The gate's own cost: ticks spent in <see cref="Event"/> and the most one event took (ms).</summary>
        public static long SpentTicks;
        public static double WorstMs;

        public static void ResetTally()
        {
            Tally.Clear();
            SpentTicks = 0;
            WorstMs = 0;
        }

        /// <param name="source">Which kind of thing: party, townsfolk, field gang, animal, flock, ship, camp, torch, track, flora cell, piece, stand-in, far shell.</param>
        /// <param name="spawn">True for a spawn (the thing appears), false for a despawn.</param>
        /// <param name="at">The thing's ground position.</param>
        /// <param name="heightM">Its height in metres (a man 1.8, a rider 2.6, a house 10).</param>
        /// <param name="radiusM">Its radius in metres, for the view-cone test.</param>
        /// <param name="fadeSeconds">How long its change fades: 0 for a pop-in or an unverified fade, else the fade length.</param>
        public static void Event(string source, bool spawn, Vec3 at, float heightM, float radiusM, float fadeSeconds,
                                 Vec3 camPos, Vec3 camDir, bool camKnown)
        {
            if (!BattleSettings.PopGateLog || !camKnown) return;
            long t0 = Stopwatch.GetTimestamp();
            ReadCamera();
            Checked++;
            var cam = new PopVec3(camPos.x, camPos.y, camPos.z);
            var dir = new PopVec3(camDir.x, camDir.y, camDir.z);
            var p = new PopVec3(at.x, at.y, at.z);
            float dist = (p - cam).Length;
            bool inView = PopInRules.InView(cam, dir, p, radiusM, PopInRules.ViewConeDeg(_vFovDeg, _aspect));
            float px = PopInRules.PixelHeight(heightM, dist, _vFovDeg);
            bool seen = PopInRules.Visible(inView, false, px);
            bool faded = PopInRules.Faded(fadeSeconds);
            bool pop = PopInRules.IsPop(seen, faded) && !Occluded(camPos, at, heightM);
            Tally.Add(source, spawn, seen, faded, pop, dist);
            if (pop)
            {
                Pops++;
                Log.Info($"popgate POP {source} {(spawn ? "spawn" : "despawn")} at ({at.x:F0},{at.y:F0}) {dist:F0} m, {px:F1} px, fade {fadeSeconds:F1} s");
            }
            long spent = Stopwatch.GetTimestamp() - t0;
            SpentTicks += spent;
            double ms = spent * 1000.0 / Stopwatch.Frequency;
            if (ms > WorstMs) WorstMs = ms;
        }

        // The camera for callers that keep none of their own, read once a frame (by the mission's clock) at most.
        private static float _camAt = -1f;
        private static Mission _camMission;
        private static Vec3 _camPos, _camDir = new Vec3(0f, 1f, 0f);
        private static bool _camKnown;

        /// <summary>The same, with the live camera read here: for spawners that keep no camera of their own. Callers test <see cref="On"/> first.</summary>
        public static void Event(string source, bool spawn, Vec3 at, float heightM, float radiusM, float fadeSeconds)
        {
            if (!BattleSettings.PopGateLog) return;
            Mission m = Mission.Current;
            float now = m?.CurrentTime ?? -1f;
            if (m != _camMission || now != _camAt)
            {
                _camMission = m;
                _camAt = now;
                _camKnown = false;
                if (ScreenManager.TopScreen is MissionScreen ms && ms.CombatCamera != null)
                {
                    _camPos = ms.CombatCamera.Position;
                    Vec3 d = ms.CombatCamera.Direction;
                    if (d.LengthSquared > 0.01f) _camDir = d.NormalizedCopy();
                    _camKnown = true;
                }
            }
            Event(source, spawn, at, heightM, radiusM, fadeSeconds, _camPos, _camDir, _camKnown);
        }

        /// <summary>The agent goes (exactly <c>a.FadeOut(instantly, withMount)</c>, as the caller did), and the gate hears of it first: a man 1.8 m, a rider
        /// 2.6 m, or <paramref name="heightM"/> when given. Native's slow fade has no verified length, so it counts as no fade (as the party men do).</summary>
        public static void FadeOut(string kind, Agent a, bool instantly, bool withMount, float heightM = 0f)
        {
            if (BattleSettings.PopGateLog && a != null)
            {
                try { Event(kind, false, a.Position, heightM > 0f ? heightM : ManHeight(a.HasMount), 0.5f, 0f); }
                catch (Exception) { }
            }
            a.FadeOut(instantly, withMount);
        }

        /// <summary>An agent's arrival (null: nothing came).</summary>
        public static void Came(string kind, Agent a, float heightM = 0f)
        {
            if (!BattleSettings.PopGateLog || a == null) return;
            try { Event(kind, true, a.Position, heightM > 0f ? heightM : ManHeight(a.HasMount), 0.5f, 0f); }
            catch (Exception) { }
        }

        /// <summary>An entity's change: its global position, and its height from its bounding box when it has one (else <paramref name="heightM"/>).</summary>
        public static void Entity(string source, bool spawn, GameEntity e, float heightM, float fadeSeconds)
        {
            if (!BattleSettings.PopGateLog || e == null) return;
            Vec3 at = e.GlobalPosition;
            float h = heightM, r = Math.Max(1f, heightM * 0.5f);
            try
            {
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                if (hi.z > lo.z && hi.z - lo.z < 500f)
                {
                    h = Math.Max(0.1f, hi.z - lo.z);
                    r = Math.Max(1f, Math.Max(hi.x - lo.x, hi.y - lo.y) * 0.5f);
                    at = new Vec3((lo.x + hi.x) * 0.5f, (lo.y + hi.y) * 0.5f, lo.z);
                }
            }
            catch (Exception) { }
            Event(source, spawn, at, h, r, fadeSeconds);
        }

        /// <summary>Reads the live camera's vertical field (radians from the engine, logged in degrees) and the screen's aspect, at most
        /// once a second. The first successful read is logged once: "popgate fov V ... deg". No camera: the last value stands.</summary>
        private static void ReadCamera()
        {
            long now = Stopwatch.GetTimestamp();
            if (_readAt != 0 && now - _readAt < Stopwatch.Frequency) return;
            _readAt = now;
            if (!(ScreenManager.TopScreen is MissionScreen ms) || ms.CombatCamera == null) return;
            Camera cam = ms.CombatCamera;
            _vFovDeg = cam.GetFovVertical() * 180f / MathF.PI;
            _aspect = Screen.AspectRatio;
            if (_fovLogged) return;
            _fovLogged = true;
            Log.Info($"popgate fov V {_vFovDeg:F1} deg, aspect {_aspect:F2} (MissionScreen.CombatCamera, read once a second)");
        }

        /// <summary>True when something solid stands between the eye and the thing's middle (one ray; a candidate pop only). With no
        /// mission or no scene there is nothing to hide it, so it counts as seen: the gate then fails rather than passes.</summary>
        private static bool Occluded(Vec3 eye, Vec3 at, float heightM)
        {
            Scene scene = Mission.Current?.Scene;
            if (scene == null) return false;
            Vec3 mid = at + new Vec3(0f, 0f, heightM * 0.5f);
            float length = (mid - eye).Length;
            return scene.RayCastForClosestEntityOrTerrain(eye, mid, out float hit, 0.01f, BodyFlags.None) && hit < length - 1f;
        }
    }
}
