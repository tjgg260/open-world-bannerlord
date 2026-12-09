using System;
using System.Collections.Generic;
using System.Globalization;
using CalradiaWorldEngine.Gameplay.Naval;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Spikes R4a-c (tools/world/RIVERS_DESIGN.md 2.4). R4a: does a global water material draw on a plain mesh above
    /// the sea? water_spike_planes = "x,y,z,size,material[,+flag|-flag...];...": plain editor_plane_high entities, off when
    /// empty; R4c's flag fields put a copy of the material on the plane with those shader flags added or removed.
    /// R4b, with ship_level_patch=1 (ShipLevelPatch): the planes also go into the engine's water level table, and
    /// water_spike_ship = "hull,x,y,heading" puts a ship on them: its height and tilt against the level are logged each
    /// second for 30 s ("water spike ship:" lines). A test only: nothing else reads them.
    /// </summary>
    public class WaterSpike : MissionBehavior
    {
        private const float TableCell = 4f;
        private readonly List<(Vec3 Lo, Vec3 Hi, float Z)> _planes = new List<(Vec3, Vec3, float)>();
        private bool _done;
        private float _t, _spawnAt = -1f, _nextLog, _level;
        private MissionShip _ship;
        private float _dzMin = float.MaxValue, _dzMax = float.MinValue, _dzSum, _tiltMax;
        private int _samples;
        private bool _native;
        private float _nextNative = 5f;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnRemoveBehavior()
        {
            base.OnRemoveBehavior();
            if (_native) NativeRiverWater.Clear();
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!_done)
            {
                _done = true;
                Planes();
                if (ShipLevelPatch.Active && _planes.Count > 0) Table();
                if (!string.IsNullOrEmpty(BattleSettings.WaterSpikeShip)) _spawnAt = 4f;
            }
            if (_native && _t > _nextNative)
            {
                _nextNative = _t + 10f;
                Log.Info($"water spike: native water pass: {NativeRiverWater.Status}");
                string dump = NativeRiverWater.TakeDump();
                if (dump != null) Log.Info($"water spike: native water pass, our item beside the sea's: {dump}");
                string stats = NativeRiverWater.TakeStats();
                if (stats != null) Log.Info($"water spike: native water pass, {stats}");
                string states = NativeRiverWater.TakeStates();
                if (states != null) Log.Info($"water spike: native water pass, {states}");
                string quad = NativeRiverWater.TakeQuad();
                if (quad != null) Log.Info($"water spike: native water pass, {quad}");
                string slots = NativeRiverWater.TakeSlots();
                if (slots != null) Log.Info($"water spike: native water pass, {slots}");
            }
            try
            {
                if (_spawnAt > 0f && _t > _spawnAt && _ship == null && Mission.MainAgent != null) Spawn();
                if (_ship != null && _t > _nextLog && _samples < 30) Sample();
            }
            catch (Exception ex)
            {
                Log.Info($"water spike ship: {ex.GetType().Name}: {ex.Message}");
                _spawnAt = -1f;
                _samples = 30;
            }
        }

        private void Planes()
        {
            string spec = BattleSettings.WaterSpikePlanes;
            if (string.IsNullOrEmpty(spec)) return;
            foreach (string row in spec.Split(';'))
            {
                try
                {
                    string[] f = row.Split(',');
                    float x = Num(f[0]), y = Num(f[1]), z = Num(f[2]), size = Num(f[3]);
                    if (f[4].Trim() == "native")
                    {
                        if (!BattleSettings.RiverWaterNative)
                        {
                            Log.Info($"water spike: {row}: native water pass off (river_water_native=0), skipped");
                            continue;
                        }
                        // R5a: drawn in the engine's own water pass with the sea's look (NativeRiverWater); "-flag" fields replace
                        // the flags taken off the scene's material copies (projected_grid and displacement by default).
                        var removed = new List<string>();
                        for (int k = 5; k < f.Length; k++) removed.Add(f[k].Trim().TrimStart('-'));
                        if (removed.Count == 0) removed.AddRange(new[] { "projected_grid", "displacement" });
                        removed.RemoveAll(s => s == "none");   // ("-none": the copies keep every flag, projected_grid too: does our item draw at all?)
                        string got = NativeRiverWater.Add(Mission.Scene, x, y, z, size, removed);
                        _planes.Add((new Vec3(x - size / 2f, y - size / 2f, z), new Vec3(x + size / 2f, y + size / 2f, z), z));
                        _native = true;
                        Log.Info($"water spike: native water pass, a plane {size:F0} m at ({x:F0},{y:F0},{z:F1}) without {(removed.Count > 0 ? string.Join(", ", removed) : "none (every flag kept)")}: {got}");
                        continue;
                    }
                    Material material = Material.GetFromResource(f[4].Trim());
                    Mesh plane = Mesh.GetFromResource("editor_plane_high");
                    if (material == null || plane == null)
                    {
                        Log.Info($"water spike: {f[4]}: material {(material == null ? "missing" : "found")}, mesh {(plane == null ? "missing" : "found")}");
                        continue;
                    }
                    string flags = "";
                    if (f.Length > 5)
                    {
                        // R4c: "+flag" / "-flag" fields edit a copy's shader flags (R4b's river material drew as the
                        // sea's projected grid, out to the horizon at the plane's height: "-projected_grid")
                        ulong before = material.GetShaderFlags();
                        material = material.CreateCopy();
                        for (int k = 5; k < f.Length; k++)
                        {
                            string flag = f[k].Trim();
                            if (flag.StartsWith("-")) material.RemoveMaterialShaderFlag(flag.Substring(1));
                            else material.AddMaterialShaderFlag(flag.TrimStart('+'), true);
                        }
                        flags = $", a copy with {string.Join(" ", f, 5, f.Length - 5)}: shader flags {before:x} -> {material.GetShaderFlags():x}";
                    }
                    Mesh copy = plane.CreateCopy();
                    copy.SetMaterial(material);
                    GameEntity e = GameEntity.CreateEmpty(Mission.Scene);
                    e.Name = "cwe_water_spike";
                    e.AddMesh(copy);
                    MatrixFrame frame = MatrixFrame.Identity;
                    frame.origin = new Vec3(x, y, z);
                    frame.rotation.ApplyScaleLocal(new Vec3(size, size, 1f));
                    e.SetGlobalFrame(frame);
                    Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                    _planes.Add((lo, hi, z));
                    Log.Info($"water spike: {f[4]} on a plain plane {size:F0} m at ({x:F0},{y:F0},{z:F1}), its box ({lo.x:F0},{lo.y:F0})-({hi.x:F0},{hi.y:F0}){flags}; " +
                             $"the query there says {Mission.Scene.GetWaterLevelAtPosition(new Vec2(x, y), true, false):F1}");
                }
                catch (Exception ex)
                {
                    Log.Info($"water spike: {row}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>R4b: every spike plane's box into the level table (the highest where they overlap), then the query
        /// asked again at each plane's centre: with the patch working it says the plane's level, not the sea's.</summary>
        private void Table()
        {
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            foreach (var p in _planes)
            {
                x0 = Math.Min(x0, p.Lo.x); y0 = Math.Min(y0, p.Lo.y);
                x1 = Math.Max(x1, p.Hi.x); y1 = Math.Max(y1, p.Hi.y);
            }
            int nx = (int)Math.Ceiling((x1 - x0) / TableCell), ny = (int)Math.Ceiling((y1 - y0) / TableCell);
            var levels = new float[nx * ny];
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    float cx = x0 + (i + 0.5f) * TableCell, cy = y0 + (j + 0.5f) * TableCell, z = float.NaN;
                    foreach (var p in _planes)
                        if (cx >= p.Lo.x && cx <= p.Hi.x && cy >= p.Lo.y && cy <= p.Hi.y && !(p.Z <= z)) z = p.Z;
                    levels[j * nx + i] = z;
                }
            ShipLevelPatch.SetTable(x0, y0, TableCell, nx, ny, levels);
            foreach (var p in _planes)
            {
                var c = new Vec2(0.5f * (p.Lo.x + p.Hi.x), 0.5f * (p.Lo.y + p.Hi.y));
                Log.Info($"water spike: with the table the query at ({c.x:F0},{c.y:F0}) says {Mission.Scene.GetWaterLevelAtPosition(c, true, false):F1} " +
                         $"(the plane {p.Z:F1}, the sea {Mission.Scene.GetWaterLevel():F1}); table hits so far {ShipLevelPatch.QueryHits}");
            }
        }

        private void Spawn()
        {
            _spawnAt = -1f;
            string[] f = BattleSettings.WaterSpikeShip.Split(',');
            var ships = Mission.GetMissionBehavior<NavalShipsLogic>();
            ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>(f[0].Trim());
            if (ships == null || hull == null)
            {
                Log.Info($"water spike ship: {(ships == null ? "no NavalShipsLogic in this mission" : $"no hull {f[0]}")}");
                return;
            }
            var at = new Vec2(Num(f[1]), Num(f[2]));
            float heading = Num(f[3]) * (float)Math.PI / 180f;
            _level = Mission.Scene.GetWaterLevelAtPosition(at, false, false);
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = new Vec3(at.x, at.y, _level);
            frame.rotation.f = new Vec3((float)Math.Sin(heading), (float)Math.Cos(heading), 0f);
            frame.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            _ship = NavalWorldLogic.Spawn(ships, new Ship(hull), frame, Mission.PlayerTeam, true, out long ms);
            _nextLog = _t + 1f;
            Log.Info($"water spike ship: {hull.StringId} at ({at.x:F0},{at.y:F0}) on the level {_level:F1} (the sea {Mission.Scene.GetWaterLevel():F1}, " +
                     $"the ground {Mission.Scene.GetTerrainHeight(at, true):F1}) in {ms} ms; buoyancy table hits {ShipLevelPatch.ShipHits}");
        }

        private void Sample()
        {
            _nextLog = _t + 1f;
            _samples++;
            MatrixFrame f = _ship.GlobalFrame;
            float dz = f.origin.z - _level, tilt = (float)(Math.Acos(Math.Min(1f, Math.Abs(f.rotation.u.z))) * 180.0 / Math.PI);
            _dzMin = Math.Min(_dzMin, dz); _dzMax = Math.Max(_dzMax, dz); _dzSum += dz; _tiltMax = Math.Max(_tiltMax, tilt);
            Log.Info($"water spike ship: {_samples} s: origin {f.origin.z:F2} ({dz:+0.00;-0.00} from the level), tilt {tilt:F1} deg, " +
                     $"sinking {_ship.Physics.NavalSinkingState}, query hits {ShipLevelPatch.QueryHits}, buoyancy hits {ShipLevelPatch.ShipHits}");
            if (_samples == 30)
                Log.Info($"water spike ship: SUMMARY over 30 s: origin from the level {_dzMin:+0.00;-0.00} to {_dzMax:+0.00;-0.00} (mean {_dzSum / _samples:+0.00;-0.00}), " +
                         $"tilt at most {_tiltMax:F1} deg, sinking {_ship.Physics.NavalSinkingState}; buoyancy hits {ShipLevelPatch.ShipHits}");
        }

        private static float Num(string s) => float.Parse(s.Trim(), CultureInfo.InvariantCulture);
    }
}
