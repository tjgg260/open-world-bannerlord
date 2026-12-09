using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The hybrid ponds' probe (2026-11-08, the coordinator's list): in game a pond's whole 25 m water plane showed as a
    /// sheet over grass the written heights put 0.3-3 m above it. Is the plane higher than the builder wrote, or the ground
    /// drawn lower? "pondprobe:x,y,half,w[;...]" (scene coordinates, the builder's water z): once the player has been within
    /// 120 m of a probe for 12 s (the pair harness' shots move it there), cwe_log gets, once per probe:
    ///   - every water-like entity within 2 x half (tag cwe_water, name or prefab with "water"): its global position, frame
    ///     axis lengths, global box, first meta mesh and the mesh's local box, visibility;
    ///   - GetTerrainHeight and GetGroundHeightAtPosition at the middle, the plane's 4 corners and 4 edge midpoints, and the
    ///     8 grid neighbours 12.719 m out; GetWaterLevelAtPosition at the middle, corners and edge midpoints.
    /// Runs beside the pair harness (its "pair:" shots: the top-down views).
    /// </summary>
    public class AutoTestPondProbe : MissionBehavior
    {
        private sealed class Probe { public Vec2 At; public float Half, W, Near; public bool Done; }

        private const float Grid = 1628f / 128f;
        /// <summary>"pondmarkers:x,y;...": a tall thin pole (MarkerPrefab) with its foot at GetTerrainHeight at each point,
        /// planted once the player is within 150 m (the coordinator's test, 2026-11-08: a foot floating over the drawn
        /// ground = the ground is drawn lower than its height data; a foot on the ground with water over it = the water
        /// pass).</summary>
        private const string MarkerPrefab = "flag_pole_big_cloth";
        private readonly List<Probe> _probes = new List<Probe>();
        private readonly List<Vec2> _markers = new List<Vec2>();
        private readonly List<GameEntity> _planted = new List<GameEntity>();
        private float _t, _tick;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public AutoTestPondProbe()
        {
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("pondprobe:")) ?? "";
            var inv = CultureInfo.InvariantCulture;
            foreach (string item in arg.Substring(Math.Min(arg.Length, 10)).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = item.Split(',');
                if (f.Length < 4) continue;
                _probes.Add(new Probe
                {
                    At = new Vec2(float.Parse(f[0], inv), float.Parse(f[1], inv)),
                    Half = float.Parse(f[2], inv), W = float.Parse(f[3], inv),
                });
            }
            string marks = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("pondmarkers:")) ?? "";
            foreach (string item in marks.Substring(Math.Min(marks.Length, 12)).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = item.Split(',');
                if (f.Length >= 2) _markers.Add(new Vec2(float.Parse(f[0], inv), float.Parse(f[1], inv)));
            }
            Log.Info($"pond probe: {_probes.Count} probe(s), {_markers.Count} marker(s)");
        }

        private void PlantNear(Vec2 me)
        {
            for (int k = _markers.Count - 1; k >= 0; k--)
            {
                Vec2 m = _markers[k];
                if ((me - m).Length > 150f) continue;
                _markers.RemoveAt(k);
                float z = Mission.Scene.GetTerrainHeight(m, true);
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = new Vec3(m.x, m.y, z);
                GameEntity e = GameEntity.Instantiate(Mission.Scene, MarkerPrefab, f);
                if (e != null) _planted.Add(e);
                Vec3 lo = e?.GlobalBoxMin ?? Vec3.Zero, hi = e?.GlobalBoxMax ?? Vec3.Zero;
                Log.Info($"pond marker {MarkerPrefab} at ({m.x:F2},{m.y:F2}) foot z {z:F3}: {(e == null ? "NOT created" : $"origin z {e.GlobalPosition.z:F3}, box z {lo.z:F3}..{hi.z:F3}")}");
            }
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if ((_tick += dt) < 1f || Mission.Scene == null) return;
            float step = _tick;
            _tick = 0f;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            if (_markers.Count > 0)
            {
                try { PlantNear(me.Position.AsVec2); }
                catch (Exception e) { Log.Info($"pond markers failed: {e.Message}"); _markers.Clear(); }
            }
            foreach (Probe p in _probes.Where(q => !q.Done))
            {
                if ((me.Position.AsVec2 - p.At).Length > 120f) { p.Near = 0f; continue; }
                p.Near += step;
                if (p.Near < 12f) continue;
                p.Done = true;
                try { Report(p); }
                catch (Exception e) { Log.Info($"pond probe at ({p.At.x:F1},{p.At.y:F1}) failed: {e.Message}"); }
            }
        }


        private void Report(Probe p)
        {
            Scene scene = Mission.Scene;
            Log.Info($"pond probe at ({p.At.x:F2},{p.At.y:F2}) half {p.Half:F2}, written water z {p.W:F3}");
            // (Scene.GetEntities is flat -- children included, AutoTestNative skips e.Parent != null after it. Walking
            // each one's children too listed every child plane twice: run 20261108_011943's "2 water entities" a pond.)
            var all = new List<GameEntity>();
            scene.GetEntities(ref all);
            int n = 0;
            foreach (GameEntity e in all)
            {
                Vec3 g = e.GlobalPosition;
                if ((g.AsVec2 - p.At).Length > 2f * p.Half) continue;
                string name = e.Name ?? "", pf = e.GetPrefabName() ?? "";
                if (!(e.HasTag("cwe_water") || name.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0 || pf.IndexOf("water", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                MatrixFrame f = e.GetGlobalFrame();
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                MetaMesh mm = e.GetMetaMesh(0);
                string mesh = mm == null ? "none" : $"{mm.GetName()} ({mm.MeshCount} meshes)";
                Vec3 bl = e.GetBoundingBoxMin(), bh = e.GetBoundingBoxMax();
                string local = $", local box ({bl.x:F2},{bl.y:F2},{bl.z:F3})..({bh.x:F2},{bh.y:F2},{bh.z:F3})";
                Log.Info($"  water entity '{name}' prefab '{pf}' at ({g.x:F2},{g.y:F2},{g.z:F3}) = written {g.z - p.W:+0.000;-0.000}; " +
                         $"axes s {f.rotation.s.Length:F2} f {f.rotation.f.Length:F2} u {f.rotation.u.Length:F2} (u.z {f.rotation.u.z:F3}); " +
                         $"box z {lo.z:F3}..{hi.z:F3} ({lo.z - p.W:+0.000;-0.000}..{hi.z - p.W:+0.000;-0.000}), xy {hi.x - lo.x:F2} x {hi.y - lo.y:F2}; " +
                         $"mesh {mesh}{local}; visible {e.IsVisibleIncludeParents()}; parent '{e.Parent?.Name ?? ""}'");
                n++;
            }
            Log.Info($"  {n} water entities within {2f * p.Half:F0} m");
            var pts = new List<(string, Vec2)> { ("middle", p.At) };
            foreach (int sx in new[] { -1, 1 })
                foreach (int sy in new[] { -1, 1 })
                    pts.Add(($"corner {sx:+0;-0},{sy:+0;-0}", p.At + new Vec2(sx * p.Half, sy * p.Half)));
            pts.Add(("edge +x", p.At + new Vec2(p.Half, 0f)));
            pts.Add(("edge -x", p.At + new Vec2(-p.Half, 0f)));
            pts.Add(("edge +y", p.At + new Vec2(0f, p.Half)));
            pts.Add(("edge -y", p.At + new Vec2(0f, -p.Half)));
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                float d = k % 2 == 0 ? Grid : Grid * 1.41421356f;
                pts.Add(($"grid {k * 45} deg", p.At + new Vec2((float)Math.Cos(a) * d, (float)Math.Sin(a) * d)));
            }
            foreach ((string label, Vec2 q) in pts)
            {
                float terrain = scene.GetTerrainHeight(q, true);
                float ground = scene.GetGroundHeightAtPosition(new Vec3(q.x, q.y, terrain + 30f));
                string water = label.StartsWith("grid") ? "" : $", water level {scene.GetWaterLevelAtPosition(q, true, true):F3}";
                Log.Info($"  {label,-14} ({q.x:F2},{q.y:F2}): terrain {terrain:F3} ({terrain - p.W:+0.000;-0.000}), ground {ground:F3} ({ground - p.W:+0.000;-0.000}){water}");
            }
        }
    }
}
