using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Naval;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// "play:portaudit": are the world's boats in the water? Every native boat prop of every settlement (ship_e,
        /// ship_a, fishing_boat, dromon_ship_visual, from native_props_&lt;scene&gt;.tsv: its world position as the loader
        /// places it) and every dock spot (sp_villager_sitting_on_dock) is checked against the world's terrain and water
        /// height there: in water, on dry land (the ground above the water), floating (its origin over 1.2 m above the
        /// surface) or sunk (over 3 m under it). First from the table without travelling; then the worst settlements and
        /// every port are visited (the player put at its gate, its pieces streamed in, so the settlement's own water is
        /// there too) and checked again, with the berth the moored ships use (NavalSpikeTest.FindSea from the port
        /// position, as NavalPortStreamer) and the moored ships it shows. Writes port_audit_&lt;scene&gt;.tsv (one row a
        /// boat or dock, after the visit where there was one) and port_audit_summary_&lt;scene&gt;.txt to the module.
        /// </summary>
        /// <summary>"play:riverports": the five town ports the world lane moved onto navigable rivers (EW1, EW6, ES3, A7,
        /// N4): at each quay, its berth (PortQuays.Berth: a river lane) and the moored ships NavalPortStreamer shows on it.</summary>
        private IEnumerable<float> RiverPortBerths()
        {
            Scene scene = _world.Scene;
            var loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            int ok = 0, n = 0;
            // berthports:<id,id> (D102): these ports instead, e.g. a window build's own (town_EW1 Lageta, town_V7 Charas)
            string only = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("berthports:"));
            string[] ids = only != null ? only.Substring(11).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                : new[] { "town_EW1", "town_EW6", "town_ES3", "town_A7", "town_N4" };
            Record($"  berths from {(BattleSettings.NavalBerthTable ? "port_berths_<scene>.tsv, then the search" : "the search (nearest 6 m water)")}");
            foreach (string id in ids)
            {
                Settlement s = Settlement.Find(id);
                if (s == null || !s.HasPort) { Record($"  {id}: no such port"); continue; }
                n++;
                Vec2 gate = LivingWorld.MapToScene(s.GatePosition.ToVec2());
                Vec3 quay = Ferry.Land(PortQuays.Quay(s), gate);
                if (_world.MainAgent == null || !_world.MainAgent.IsActive()) _world.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                _world.MainAgent?.TeleportToPosition(quay.IsValid ? quay + new Vec3(0f, 0f, 0.5f) : Ground(gate));
                float waited = 0f;
                while (waited < 40f && !(loader?.StreamComplete(PortQuays.SceneId(s)) ?? true)) { yield return 1f; waited += 1f; }
                yield return 3f;
                bool has = PortQuays.Berth(scene, s, out Vec2 b, out _, out bool lane);
                var moored = NavalPortStreamer.Instance?.All.Where(m => m.Port == s && m.Entity != null).ToList() ?? new List<NavalPortStreamer.Moored>();
                int wet = moored.Count(m => WorldWater.DepthAt(scene, m.Entity.GlobalPosition.AsVec2) > 1f);
                bool good = has && (moored.Count == 0 || wet == moored.Count);
                ok += good ? 1 : 0;
                Check(good, $"{s.Name} ({id}): {(has ? $"berth {(b - PortQuays.Quay(s)).Length:F0} m from the quay at ({b.x:F0},{b.y:F0}),{WorldWater.DepthAt(scene, b):F1} m deep{(lane ? " on its river's lane" : "")}" : "NO berth")}; " +
                            $"{moored.Count} moored ships shown, {wet} over water");
            }
            Record($"  river ports with a berth and their moored ships in water: {ok} of {n}");
        }

        private IEnumerable<float> PortAudit()
        {
            Scene scene = _world.Scene;
            var loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            var inv = CultureInfo.InvariantCulture;
            string file = Path.Combine(WorldData.Root, $"native_props_{_world.SceneName}.tsv");
            if (!File.Exists(file)) { Fail($"no {file}"); yield break; }
            string[] boats = { "ship_e", "ship_a", "fishing_boat", "dromon_ship_visual" };
            const string dock = "sp_villager_sitting_on_dock";
            var rows = new List<(string Prefab, Vec3 At, string Settlement)>();
            foreach (string line in File.ReadLines(file))
            {
                string[] f = line.Split('\t');
                if (f.Length < 16 || f[0] != "prefab") continue;
                if (!boats.Contains(f[1]) && f[1] != dock) continue;
                rows.Add((f[1], new Vec3(float.Parse(f[2], inv), float.Parse(f[3], inv), float.Parse(f[4], inv)), f[15]));
            }
            float sea = scene.GetWaterLevel();
            Record($"  {rows.Count} boats and dock spots in {rows.Select(r => r.Settlement).Distinct().Count()} settlements; sea level {sea:F2}");

            Record($"  {WorldWater.PlaneCount(scene)} world water planes");
            // The water height: the world's own water planes there (WorldWater), else the sea. The engine's reading
            // (GetWaterLevelAtPosition with water bodies, which needs the plane streamed in) goes in the report beside it.
            string Classify((string Prefab, Vec3 At, string Settlement) r, out float ground, out float water)
            {
                Vec2 p = r.At.AsVec2;
                ground = scene.GetTerrainHeight(p, true);
                water = WorldWater.LevelAt(scene, p);
                bool wet = water > ground + 0.3f;
                if (r.Prefab == dock) return wet ? "dock over water" : "dock on dry land";
                if (!wet) return "on dry land";
                // Native scenes put a hull's origin up to ~2.3 m over their water (ship_e/ship_a p90; fishing boats ~3 m).
                if (r.At.z > water + (r.Prefab == "fishing_boat" ? 3.5f : 2.5f)) return "floating";
                if (r.At.z < water - 3f) return "sunk";
                return "in water";
            }

            // 1. From the table, without travelling.
            var first = new Dictionary<string, List<string>>();
            foreach (var r in rows)
            {
                string c = Classify(r, out _, out _);
                if (!first.TryGetValue(r.Settlement, out var l)) first[r.Settlement] = l = new List<string>();
                l.Add(c);
            }
            bool Bad(string c) => c != "in water" && c != "dock over water";
            int bad0 = first.Values.Sum(l => l.Count(Bad));
            Record($"  from the table: {first.Values.Sum(l => l.Count(c => c == "in water"))} boats in water, {first.Values.Sum(l => l.Count(c => c == "on dry land"))} on dry land, " +
                   $"{first.Values.Sum(l => l.Count(c => c == "floating"))} floating, {first.Values.Sum(l => l.Count(c => c == "sunk"))} sunk; docks {first.Values.Sum(l => l.Count(c => c == "dock over water"))} over water, {first.Values.Sum(l => l.Count(c => c == "dock on dry land"))} on dry land");

            // 2. Visits: every port, and the settlements with the most boats out of the water.
            var ports = Settlement.All.Where(s => s.HasPort).ToList();
            var worst = first.Where(kv => kv.Value.Count(Bad) > 0).OrderByDescending(kv => kv.Value.Count(Bad)).Select(kv => Settlement.Find(kv.Key)).Where(s => s != null).Take(25).ToList();
            var visit = ports.Concat(worst).Distinct().ToList();
            Record($"  visiting {visit.Count} settlements ({ports.Count} ports, {worst.Count} with boats out of the water)");
            var report = new List<string> { "# settlement\tname\tport\tprefab\tx\ty\tz\tground\twater\tclass\tvisited\tengine_water" };
            string Engine(Vec3 at) { float w = scene.GetWaterLevelAtPosition(at.AsVec2, true, true); return (w < -1000f ? float.NaN : w).ToString("F2", inv); }
            var summary = new List<string>();
            var visited = new HashSet<string>();
            int riverPorts = 0, riverBerths = 0, riverBerthsOld = 0, seaPorts = 0, seaBerths = 0, seaBerthsOld = 0, walkPorts = 0, walkOk = 0;
            foreach (Settlement s in visit)
            {
                Vec2 gate = LivingWorld.MapToScene(s.GatePosition.ToVec2());
                // A port: on its quay (outside the walls, so the visit is not entered and left at every stop), else the gate.
                Vec3 quay = s.HasPort ? Ferry.Land(PortQuays.Quay(s), gate) : Vec3.Invalid;
                // Whatever the last stop left (a village's visit or encounter, the player down): cleared before the next.
                if (PlayerEncounter.Current != null) { try { PlayerEncounter.Finish(true); } catch (Exception e) { Record($"    encounter not finished: {e.Message}"); } }
                if (_world.MainAgent == null || !_world.MainAgent.IsActive()) _world.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                if (_world.MainAgent == null) { yield return 2f; if (_world.MainAgent == null) { Record($"    {s.StringId}: no player to move -- skipped"); continue; } }
                _world.MainAgent.TeleportToPosition(quay.IsValid ? quay + new Vec3(0f, 0f, 0.5f) : Ground(gate));
                float waited = 0f;
                bool hasYard = PortQuays.HasScene(s, out Vec2 yard, out _);
                while (waited < 45f && !((loader?.StreamComplete(s.StringId) ?? true) && (!hasYard || (loader?.StreamComplete(PortQuays.SceneId(s)) ?? true)))) { yield return 1f; waited += 1f; }
                yield return 2f;
                bool streamed = loader?.StreamComplete(s.StringId) ?? false;
                visited.Add(s.StringId);
                var mine = rows.Where(r => r.Settlement == s.StringId).ToList();
                // What the world actually spawned (packed worlds drop boats at bake time; the table keeps them): the
                // streamed pieces' boat and dock prefab instances at their real positions, when the settlement streamed.
                if (streamed && loader != null)
                {
                    var all = new List<GameEntity>();
                    foreach (GameEntity g in loader.StreamedEntities(s.StringId)) { all.Add(g); g.GetChildrenRecursive(ref all); }
                    var spawned = new List<(string Prefab, Vec3 At, string Settlement)>();
                    foreach (GameEntity e in all)
                    {
                        // A pack's pieces are scene entities, not prefab instances: the prefab name, else the entity's
                        // own name (the bake names an instance after its prefab, maybe with a suffix).
                        string pf = e.GetPrefabName();
                        if (string.IsNullOrEmpty(pf)) pf = e.Name ?? "";
                        string kind = boats.FirstOrDefault(b => pf == b || pf.StartsWith(b + "_") || pf.StartsWith(b + ".")) ?? (pf.StartsWith(dock) ? dock : null);
                        if (kind != null) spawned.Add((kind, e.GlobalPosition, s.StringId));
                    }
                    Record($"    {s.StringId}: {mine.Count(r => r.Prefab != dock)} boats in the table, {spawned.Count(r => r.Prefab != dock)} spawned in the world");
                    // None found by name while the table has some: the names didn't match (keep the table's rows, said so).
                    if (spawned.Count > 0) mine = spawned;
                    else if (mine.Count > 0) Record($"    {s.StringId}: no boat found by name among {all.Count} streamed entities ({string.Join(", ", all.Select(x => x.GetPrefabName() is string q && q.Length > 0 ? q : x.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().Take(8))} ...): the table's rows are classified");
                }
                var counts = new Dictionary<string, int>();
                foreach (var r in mine)
                {
                    string c = Classify(r, out float ground, out float water);
                    counts[c] = counts.TryGetValue(c, out int n) ? n + 1 : 1;
                    report.Add(string.Join("\t", s.StringId, s.Name, s.HasPort ? "port" : "", r.Prefab, r.At.x.ToString("F1", inv), r.At.y.ToString("F1", inv), r.At.z.ToString("F2", inv),
                        ground.ToString("F2", inv), water.ToString("F2", inv), c, streamed ? "visited" : "visited, not all streamed", Engine(r.At)));
                }
                string berth = "";
                if (s.HasPort)
                {
                    Vec2 portAt = PortQuays.Quay(s);
                    bool sea2 = PortQuays.Berth(scene, s, out Vec2 b, out _, out bool laneBerth);
                    bool old = NavalSpikeTest.FindSea(scene, portAt, out _, out _, 600f, seaLevelOnly: true);
                    // A river port: the water by its port position stands on a plane above the sea.
                    float riverAbove = WorldWater.LevelAt(scene, sea2 ? b : portAt) - sea;
                    bool river = laneBerth || riverAbove > 1f || !float.IsNaN(WorldWater.PlaneAt(scene, portAt)) && WorldWater.PlaneAt(scene, portAt) - sea > 1f;
                    if (river) { riverPorts++; if (sea2) riverBerths++; if (old) riverBerthsOld++; }
                    else { seaPorts++; if (sea2) seaBerths++; if (old) seaBerthsOld++; }
                    berth = (sea2 ? $"berth {(b - portAt).Length:F0} m from the quay, {WorldWater.DepthAt(scene, b):F1} m deep{(laneBerth ? " (on its river's ship lane)" : "")}" : "NO deep water or river lane within 600 m of the quay") +
                            $"{(river ? $" (river port: water {riverAbove:F1} m above the sea)" : "")}; at sea level only: {(old ? "a berth" : "none")}";
                    var moored = NavalPortStreamer.Instance?.All.Where(m => m.Port == s && m.Entity != null).ToList() ?? new List<NavalPortStreamer.Moored>();
                    int wet = moored.Count(m => WorldWater.DepthAt(scene, m.Entity.GlobalPosition.AsVec2) > 1f);
                    berth += $"; {moored.Count} moored ships shown, {wet} over water";
                    // On foot from the town's gate to the quay: a planned navmesh path (both navmeshes streamed).
                    if (hasYard && quay.IsValid)
                    {
                        Vec3 g3 = Ground(gate);
                        var wa = new WorldPosition(scene, g3); var wb = new WorldPosition(scene, quay);
                        bool walk = scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.3f, out float dist) && dist < 1e20f;
                        walkPorts++; if (walk) walkOk++;
                        berth += walk ? $"; walk gate -> quay {dist:F0} m ({(quay.AsVec2 - gate).Length:F0} m straight)" : "; NO path on foot from the gate to the quay";
                    }
                }
                string line = $"{s.Name} ({s.StringId}{(s.HasPort ? ", port" : "")}): {string.Join(", ", counts.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Value} {kv.Key}"))}" +
                              $"{(mine.Count == 0 ? "no boat props" : "")}{(berth.Length > 0 ? "; " + berth : "")}{(streamed ? "" : " (not all streamed)")}";
                summary.Add(line);
                Record("  " + line);
            }
            // The rest, from the table.
            foreach (var r in rows.Where(r => !visited.Contains(r.Settlement)))
            {
                string c = Classify(r, out float ground, out float water);
                Settlement s = Settlement.Find(r.Settlement);
                report.Add(string.Join("\t", r.Settlement, s?.Name?.ToString() ?? "", s?.HasPort == true ? "port" : "", r.Prefab, r.At.x.ToString("F1", inv), r.At.y.ToString("F1", inv), r.At.z.ToString("F2", inv),
                    ground.ToString("F2", inv), water.ToString("F2", inv), c, "table", Engine(r.At)));
            }
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, $"port_audit_{_world.SceneName}.tsv"), report);
                File.WriteAllLines(Path.Combine(ModulePaths.Own, $"port_audit_summary_{_world.SceneName}.txt"), summary);
            }
            catch (IOException e) { Record($"  report not written: {e.Message}"); }
            int bad = report.Skip(1).Count(l => { string c = l.Split('\t')[9]; return Bad(c); });
            int portsWithoutBerth = summary.Count(l => l.Contains("NO deep water"));
            Record($"  report: {report.Count - 1} rows, {bad} out of place ({bad0} before the visits); {portsWithoutBerth} of {ports.Count} ports without a berth");
            Record($"  berths, local water (now) vs sea level only (before): river ports {riverBerths} vs {riverBerthsOld} of {riverPorts}; sea ports {seaBerths} vs {seaBerthsOld} of {seaPorts}");
            Record($"  on foot, town gate -> its shipyard's quay: {walkOk} of {walkPorts} ports with a path");
            // Out of any visit or encounter the last stop left open, for the steps after this one.
            Settlements.SettlementPresence.Instance?.Leave();
            if (PlayerEncounter.Current != null) { try { PlayerEncounter.Finish(true); } catch (Exception) { } }
            Check(WorldRunning(), "world running");
        }
    }
}
