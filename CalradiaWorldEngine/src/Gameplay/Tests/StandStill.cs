using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "standstill:x,y[,seconds]" (the living test): the player's stand at a spot, frame by frame -- for the playtest's
    /// "my spear and character seem to be kinda shaking" (2026-10-24 16:25, Epicrotea market, mounted and standing). Once
    /// the town is in and the ring's first nodes are fine, the player is put at (x, y) and left alone 4 s; then for
    /// <c>seconds</c> (5) every frame logs the rider's z, the mount's z, the camera's z, the terrain height under the
    /// player and the frame's ms; the summary gives each z's range, its mean frame-to-frame step and how often the step
    /// changes sign (a shake flips every frame or two; settling does not).
    /// </summary>
    public class StandStill : MissionBehavior
    {
        public static bool Running { get; private set; }
        private readonly Vec2 _at;
        private readonly float _seconds = 5f;
        private float _t, _since = -1f;
        private bool _placed;
        private readonly List<float[]> _rows = new List<float[]>();
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        public StandStill()
        {
            Running = true;
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("standstill:"));
            string[] f = arg?.Substring(11).Split(',') ?? new string[0];
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (f.Length >= 2) _at = new Vec2(float.Parse(f[0], inv), float.Parse(f[1], inv));
            if (f.Length >= 3) _seconds = float.Parse(f[2], inv);
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            float wall = (float)_clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (!Running) return;
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            if (!_placed)
            {
                if (_t < 30f || NativeSettlementLoader.SettlementsIn == 0 || (BattleSettings.TerrainRing > 0 && TerrainRing.FineNodes < 9)) return;
                float g = Mission.Scene.GetTerrainHeight(_at, true);
                me.TeleportToPosition(new Vec3(_at.x, _at.y, g + 0.3f));
                _placed = true;
                _since = 0f;
                Log.Info($"autotest: stand still at ({_at.x:F1},{_at.y:F1}), terrain {g:F2}, {(me.MountAgent != null ? "mounted" : "on foot")}, " +
                         $"ring physics level {BattleSettings.TerrainRingPhysicsLevel}, {TerrainRing.FineNodes} fine nodes");
                return;
            }
            _since += dt;
            if (_since < 4f) return;
            if (_since < 4f + _seconds)
            {
                Vec3 cam = Mission.Scene.LastFinalRenderCameraPosition;
                _rows.Add(new[] { me.Position.z, me.MountAgent?.Position.z ?? float.NaN, cam.z, Mission.Scene.GetTerrainHeight(me.Position.AsVec2, true), wall,
                                  me.Position.x, me.Position.y });
                return;
            }
            Report(me);
            Running = false;
        }

        private void Report(Agent me)
        {
            string Z(int c, string name)
            {
                var v = _rows.Select(r => r[c]).Where(x => !float.IsNaN(x)).ToList();
                if (v.Count < 3) return $"{name}: -";
                var steps = v.Zip(v.Skip(1), (a, b) => b - a).ToList();
                int flips = steps.Zip(steps.Skip(1), (a, b) => Math.Sign(a) * Math.Sign(b) < 0 && Math.Abs(a) > 0.001f && Math.Abs(b) > 0.001f ? 1 : 0).Sum();
                return $"{name}: range {v.Max() - v.Min():F3} m, mean step {steps.Average(Math.Abs) * 1000f:F1} mm, max step {steps.Max(Math.Abs) * 1000f:F1} mm, sign flips {flips} of {steps.Count - 1}";
            }
            var ms = _rows.Select(r => r[4]).ToList();
            float drift = new Vec2(_rows.Last()[5] - _rows[0][5], _rows.Last()[6] - _rows[0][6]).Length;
            Log.Info($"autotest: stand still: {_rows.Count} frames over {_seconds:F0} s (mean {ms.Average():F1} ms, worst {ms.Max():F1}); drift {drift:F2} m; " +
                     $"{Z(0, "rider z")}; {Z(1, "mount z")}; {Z(2, "camera z")}; {Z(3, "terrain under")}; " +
                     $"rider above terrain {_rows.Average(r => r[0] - r[3]):F2} m (min {_rows.Min(r => r[0] - r[3]):F2}, max {_rows.Max(r => r[0] - r[3]):F2})");
            // The first 40 frames raw, for the eye.
            foreach (float[] r in _rows.Take(40))
                Log.Info($"autotest:   rider {r[0]:F3} mount {r[1]:F3} camera {r[2]:F3} terrain {r[3]:F3} frame {r[4]:F1} ms");
        }
    }
}
