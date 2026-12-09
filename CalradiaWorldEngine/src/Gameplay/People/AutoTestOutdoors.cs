using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Settlements;
using System.Linq;
using System.Text.RegularExpressions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// "people:outdoors": the whole-map spot-check outdoors (GAMEPLAY_PLAN "Priority now": towns, villages and their
    /// people). One town of each culture (Empire, Sturgia, Aserai, Vlandia, Khuzait, Battania, Nord), the castle and the
    /// village nearest the start; at each, on foot inside it once it has streamed in:
    /// - its people outdoors: there, and everyone standing on the ground (013: no roofs, no stall canopies);
    /// - no crowd packed into one place (017: at most two capped clusters of generic spots in any 15 m circle);
    /// - its townsfolk of its own culture (010: no bandits, no "... of the Brotherhood") and none stuck after 20 s;
    /// - its ground props (barrels, carts, stalls, crates, sacks, trees, rocks...) neither floating over the ground nor
    ///   buried in it;
    /// - screenshots ("shots"): the ground, the people, the props, for the eye (town ground: GAMEPLAY_PLAN round 2, 012).
    /// The indoor half (interiors, doorways, casts, fires) is the interiors session's people:indoors.
    /// </summary>
    public partial class AutoTestPeople
    {
        private static readonly string[] Cultures = { "empire", "sturgia", "aserai", "vlandia", "khuzait", "battania", "nord" };
        private static readonly Regex GroundProp = new Regex(
            @"barrel|crate|cart|stall|sack|basket|bench|table|fence|well_|tree|bush|rock|log_|hay|amphora|bucket|chest|pottery|jar_|wheel|trough|cage|anvil",
            RegexOptions.IgnoreCase);
        private const float FloatGap = 0.4f, PropRadius = 70f;

        private static Dictionary<string, List<(string Prefab, Vec2 At)>> _offGround;

        private static HashSet<string> MeshNames(GameEntity e)
        {
            var names = new HashSet<string>();
            for (int i = 0; i < e.MultiMeshComponentCount; i++)
            {
                MetaMesh m = e.GetMetaMesh(i);
                if (m != null) names.Add(m.GetName());
            }
            return names;
        }

        /// <summary>Props that sit off their own ground in the native scene itself (world lane, at bake time):
        /// native_offground_&lt;world&gt;.tsv -- settlement, prefab, x, y (further columns ignored). Empty without it.</summary>
        private List<(string Prefab, Vec2 At)> OffGround(string settlementId)
        {
            if (_offGround == null)
            {
                _offGround = new Dictionary<string, List<(string, Vec2)>>();
                string path = System.IO.Path.Combine(WorldData.Root, $"native_offground_{_world.SceneName}.tsv");
                if (System.IO.File.Exists(path))
                {
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    foreach (string line in System.IO.File.ReadLines(path))
                    {
                        string[] f = line.Split('\t');
                        if (f.Length < 4 || !float.TryParse(f[2], System.Globalization.NumberStyles.Float, inv, out float x) ||
                            !float.TryParse(f[3], System.Globalization.NumberStyles.Float, inv, out float y)) continue;
                        if (!_offGround.TryGetValue(f[0], out var l)) _offGround[f[0]] = l = new List<(string, Vec2)>();
                        l.Add((f[1], new Vec2(x, y)));
                    }
                }
                Record($"  native off-ground props: {_offGround.Values.Sum(l => l.Count)} in {_offGround.Count} settlements ({System.IO.Path.GetFileName(path)}{(System.IO.File.Exists(path) ? "" : ": none yet")})");
            }
            return _offGround.TryGetValue(settlementId, out var r) ? r : new List<(string, Vec2)>();
        }

        private IEnumerable<float> Outdoors()
        {
            Settlement start = _town;
            Vec2 home = start.Position.ToVec2();
            var targets = new List<Settlement>();
            foreach (string c in Cultures)
            {
                Settlement t = Settlement.All.Where(s => s.IsTown && s.Culture?.StringId == c).OrderBy(s => s.StringId).FirstOrDefault();
                if (t != null) targets.Add(t);
                else Record($"  no town of culture {c} in this campaign");
            }
            Settlement castle = Settlement.All.Where(s => s.IsCastle).OrderBy(s => s.Position.ToVec2().DistanceSquared(home)).FirstOrDefault();
            Settlement village = Settlement.All.Where(s => s.IsVillage).OrderBy(s => s.Position.ToVec2().DistanceSquared(home)).FirstOrDefault();
            if (castle != null) targets.Add(castle);
            if (village != null) targets.Add(village);
            // outdoors_at=id,id,...: only these (one culture a run).
            string only = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("outdoors_at="));
            if (only != null)
            {
                targets = only.Substring(12).Split(',').Select(x => Settlement.Find(x.Trim())).Where(x => x != null).ToList();
            }
            Record($"  settlements: {string.Join(", ", targets.Select(s => $"{s.Name} ({s.StringId}, {s.Culture?.StringId}, {(s.IsTown ? "town" : s.IsCastle ? "castle" : "village")})"))}");
            var summary = new List<string>();
            foreach (Settlement s in targets)
            {
                _town = s;
                string line = null;
                foreach (float w in HoldDay()) yield return w;
                foreach (float w in OutdoorsAt(s, r => line = r)) yield return w;
                if (line != null) summary.Add(line);
            }
            _town = start;
            ReleaseDay();
            Record("  outdoors summary:");
            foreach (string l in summary) Record("    " + l);
        }

        private IEnumerable<float> OutdoorsAt(Settlement s, Action<string> summary)
        {
            string id = s.StringId, kind = s.IsTown ? "town" : s.IsCastle ? "castle" : "village";
            Record($"  -- {s.Name} ({id}, {s.Culture?.StringId} {kind})");
            if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader?.Centre(id) ?? Vec2.Invalid;
            if (!centre.IsValid) centre = LivingWorld.MapToScene(s.Position.ToVec2());
            // Over there first (the settlement streams in around the player), then in at a door of its own.
            Vec3 near = new Vec3(centre.x, centre.y, 0f);
            near.z = new WorldPosition(_world.Scene, new Vec3(centre.x, centre.y, 2000f)).GetGroundZ() + 0.1f;
            _world.MainAgent.TeleportToPosition(near);
            for (int i = 0; i < 300 && loader != null && loader.Streamed && !loader.StreamComplete(id); i++) yield return 1f;
            bool streamed = loader == null || !loader.Streamed || loader.StreamComplete(id);
            (Vec3 door, Vec2 outward)? f = Interiors.Interiors.DoorFrame(id, "tavern") ?? Interiors.Interiors.DoorFrame(id, "lordshall");
            if (f != null) Teleport(f.Value.door, f.Value.outward);
            foreach (float w in Dismount()) yield return w;
            SettlementPresence presence = SettlementPresence.Instance;
            for (int i = 0; i < 40 && presence?.Inside != s; i++) yield return 0.5f;
            if (presence?.Inside != s && s.IsCastle && Settlements.SettlementPresence.LastGate.StartsWith(s.Name.ToString()) && Settlements.SettlementPresence.LastGate.Contains("LocationEmpty"))
            {
                // Native: an outsider below clan tier 3 is not let into a castle whose hall and prison are both empty.
                Record($"  {s.Name}: closed to the player, natively ({Settlements.SettlementPresence.LastGate}) -- not checked");
                yield break;
            }
            Check(streamed && presence?.Inside == s, $"{s.Name}: streamed in ({streamed}) and the visit started (inside {presence?.Inside?.Name}{(Settlements.SettlementPresence.LastGate.Length > 0 ? "; gate: " + Settlements.SettlementPresence.LastGate : "")})");
            if (presence?.Inside != s) { summary($"{s.Name}: not visited"); yield break; }

            SettlementPeople people = SettlementPeople.Instance;
            Townsfolk folk = _world.GetMissionBehavior<Townsfolk>();
            string outdoor = s.IsVillage ? "village_center" : "center";
            for (int i = 0; i < 60 && people.People.Count(p => p.Location == outdoor && p.Agent != null) < 3; i++) yield return 1f;
            yield return 5f;
            Shot($"outdoors_{id}_arrival");
            Vec3 me = _world.MainAgent.Position;

            // 013: people outdoors, all on the ground.
            List<Agent> outside = people.People.Where(p => p.Location == outdoor && p.Agent != null && p.Agent.IsActive()).Select(p => p.Agent)
                .Concat((folk?.People(id) ?? Enumerable.Empty<Agent>()).Where(a => a != null && a.IsActive())).Distinct().ToList();
            var high = new List<string>();
            foreach (Agent a in outside)
            {
                if (a.IsUsingGameObject) continue;   // (on a native point: a bench, a stall -- the point puts him there)
                float nz = new WorldPosition(_world.Scene, a.Position + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                if (float.IsNaN(nz) || nz == float.MinValue || a.Position.z - nz > StandTolerance)
                    high.Add($"{a.Name} at ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F1}), navmesh {(float.IsNaN(nz) ? "none" : nz.ToString("F1"))}");
            }
            Record($"    people outdoors: {outside.Count} (cast {people.People.Count(p => p.Location == outdoor && p.Agent != null)}, townsfolk {folk?.Count(id) ?? 0}); " +
                   $"{high.Count} above the navmesh{(high.Count > 0 ? ": " + string.Join("; ", high.Take(5)) : "")}");
            Check(outside.Count >= 3, $"{s.Name}: people outdoors ({outside.Count})");
            Check(high.Count == 0, $"{s.Name}: everyone outdoors stands on the ground ({high.Count} above the navmesh)");

            // 017: no packed crowd.
            int worst = 0;
            Vec3 worstAt = Vec3.Zero;
            foreach (Agent a in outside)
            {
                int n = outside.Count(b => (b.Position.AsVec2 - a.Position.AsVec2).Length < CrowdRadius);
                if (n > worst) { worst = n; worstAt = a.Position; }
            }
            string SpotOf(Agent b) => people.Of(b)?.SpotTag ?? (folk != null && folk.Owns(b) ? "townsfolk walk" : "?");
            bool Generic(string t) => t == null || t.StartsWith("npc_") || t == "townsfolk walk" || t == "?";
            int generic = outside.Where(b => (b.Position.AsVec2 - worstAt.AsVec2).Length < CrowdRadius).Count(b => Generic(SpotOf(b)));
            Record($"    densest {CrowdRadius:F0} m circle: {worst} of {outside.Count}, {generic} at generic spots");
            Check(generic <= CrowdMax, $"{s.Name}: no crowd packed into one place ({generic} at generic spots in the densest {CrowdRadius:F0} m circle; at most {CrowdMax})");

            // 010: the culture's townsfolk, none stuck.
            var walkers = folk?.Walkers(id).Where(w => w.agent != null && w.agent.IsActive()).ToList() ?? new List<(Agent agent, Vec3 target, bool lingering, bool fleeing)>();
            var odd = walkers.Where(w => w.agent.Name.ToString().IndexOf("Brotherhood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         (w.agent.Character as CharacterObject)?.Occupation == Occupation.Bandit ||
                                         (w.agent.Character as CharacterObject)?.Culture?.IsBandit == true).Select(w => w.agent.Name.ToString()).ToList();
            var foreign = walkers.Where(w => (w.agent.Character as CharacterObject)?.Culture != null && (w.agent.Character as CharacterObject).Culture != s.Culture)
                .Select(w => $"{w.agent.Name} ({(w.agent.Character as CharacterObject).Culture.StringId})").ToList();
            Record($"    townsfolk: {walkers.Count}, of another culture {foreign.Count}{(foreign.Count > 0 ? ": " + string.Join(", ", foreign.Take(5)) : "")}");
            Check(odd.Count == 0, $"{s.Name}: no bandits or '... of the Brotherhood' among the townsfolk{(odd.Count > 0 ? ": " + string.Join(", ", odd) : "")}");
            var before = walkers.ToDictionary(w => w.agent, w => w.agent.Position);

            // Ground props: floating or buried.
            var checkedProps = new List<string>();
            var floating = new List<string>();
            var buried = new List<string>();
            int asAuthored = 0;
            List<(string Prefab, Vec2 At)> offGround = OffGround(id);
            foreach (GameEntity e in loader?.StreamedEntities(id) ?? new List<GameEntity>())
            {
                string name = e?.Name ?? "";
                if (e == null || !GroundProp.IsMatch(name) || name.StartsWith("sp_")) continue;   // (sp_: spawn markers, nothing seen)
                Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
                if (!lo.IsValid || !hi.IsValid || hi.z - lo.z > 6f || (hi.AsVec2 - lo.AsVec2).Length > 12f || hi.z <= lo.z) continue;
                Vec2 c = (lo.AsVec2 + hi.AsVec2) * 0.5f;
                if ((c - me.AsVec2).Length > PropRadius) continue;
                // Off its own ground in the native scene too (a cellar's cart heap, a platform's fence, a wall's bucket): the
                // world lane's bake-time list, native_offground_<world>.tsv.
                // (A streamed copy can lose its prefab's name: then a mesh of it may carry the name.)
                var nearRows = offGround.Where(o => (o.At - c).LengthSquared < 2.25f).ToList();
                if (nearRows.Count > 0 && (nearRows.Any(o => o.Prefab == name) || nearRows.Any(o => MeshNames(e).Contains(o.Prefab)))) { asAuthored++; continue; }
                checkedProps.Add(name);
                // The ground under its bottom (meshes and terrain), and the bare terrain.
                float under = _world.Scene.GetGroundHeightAtPosition(new Vec3(c.x, c.y, lo.z + 0.05f));
                float terrain = _world.Scene.GetTerrainHeight(c);
                if (under > -1e5f && lo.z - under > FloatGap) floating.Add($"{name} {lo.z - under:F1} m up at ({c.x:F0},{c.y:F0})");
                if (terrain > -1e5f && hi.z < terrain - 0.1f) buried.Add($"{name} {terrain - hi.z:F1} m under at ({c.x:F0},{c.y:F0})");
            }
            Record($"    ground props within {PropRadius:F0} m: {checkedProps.Count} checked ({asAuthored} off the ground as natively authored, left out), {floating.Count} floating{(floating.Count > 0 ? ": " + string.Join("; ", floating.Take(40)) : "")}; " +
                   $"{buried.Count} buried{(buried.Count > 0 ? ": " + string.Join("; ", buried.Take(40)) : "")}");
            Check(checkedProps.Count == 0 || floating.Count <= Math.Max(1, checkedProps.Count / 50), $"{s.Name}: ground props stand on the ground ({floating.Count} of {checkedProps.Count} floating more than {FloatGap} m)");
            Check(buried.Count == 0, $"{s.Name}: no ground prop buried under the terrain ({buried.Count})");

            // Views for the eye: the settlement's centre from where the player stands, then round about.
            Vec2 look = (centre - me.AsVec2).LengthSquared > 1f ? (centre - me.AsVec2).Normalized() : new Vec2(0f, 1f);
            for (int k = 0; k < 3; k++)
            {
                float ang = k * 2.0944f;
                Vec2 d = new Vec2(look.x * MathF.Cos(ang) - look.y * MathF.Sin(ang), look.x * MathF.Sin(ang) + look.y * MathF.Cos(ang));
                _world.MainAgent.LookDirection = new Vec3(d.x, d.y, -0.25f).NormalizedCopy();
                yield return 1.5f;
                Shot($"outdoors_{id}_view{k}");
            }

            yield return 15f;
            var stuck = new List<string>();
            foreach (var w in folk?.Walkers(id).Where(x => x.agent != null && x.agent.IsActive() && before.ContainsKey(x.agent)) ?? Enumerable.Empty<(Agent, Vec3, bool, bool)>())
            {
                float moved = (w.agent.Position - before[w.agent]).Length;
                float left = (w.agent.Position.AsVec2 - w.target.AsVec2).Length;
                if (moved < 0.3f && left > 2.5f && !w.lingering && !w.fleeing) stuck.Add($"{w.agent.Name} at ({w.agent.Position.x:F0},{w.agent.Position.y:F0}) {left:F0} m short");
            }
            Record($"    after 20 s: {stuck.Count} of {before.Count} walkers stood still short of their target{(stuck.Count > 0 ? ": " + string.Join("; ", stuck.Take(5)) : "")}");
            Check(stuck.Count == 0, $"{s.Name}: no walker stuck for 20 s");
            summary($"{s.Name} ({s.Culture?.StringId} {kind}): people {outside.Count}, off the ground {high.Count}, crowd {generic}, foreign townsfolk {foreign.Count}, " +
                    $"props {checkedProps.Count} (floating {floating.Count}, buried {buried.Count}), stuck {stuck.Count}");
        }

        private readonly HashSet<string> _outdoorShots = new HashSet<string>();

        private void Shot(string tag)
        {
            if (!AutoTest.Arguments.Contains("shots") || !_outdoorShots.Add(tag)) return;
            try
            {
                string dir = System.IO.Path.Combine(ModulePaths.Own, "screens");
                System.IO.Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, tag + ".png"));
            }
            catch (Exception)
            {
            }
        }
    }
}
