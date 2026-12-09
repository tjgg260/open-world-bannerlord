using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Interiors;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.People
{
    /// <summary>
    /// "people:playtest2": the round 2 people and interiors findings (GAMEPLAY_PLAN, 2026-10-16, Epicrotea), one check
    /// each, against the fixes on main (5762fb4, the doorway looks):
    /// - 013 NPCs on roofs and stall canopies: every outdoor person (the native cast and the old Townsfolk walkers) stands
    ///   within StandTolerance of the navmesh under them;
    /// - 017 an overcrowded market (the whole town's crowd had fallen back to "any spot" there): in the densest 15 m
///   circle, no more than CrowdMax stand at generic spots (npc_common...; the thinned crowd), the rest at the native
///   cast's own spots (merchants at their stalls, guards);
    /// - 010 the walker stuck in a cart, "... of the Brotherhood": no bandit or Brotherhood townsfolk; after 30 s none
    ///   has stood still short of its target (the stuck rule picks a new one after 25 s);
    /// - 016 an empty tavern: its cast stands in it (on its floor) while it is shown, and none of it is left in the
    ///   world after the player leaves;
    /// - 019 a fire on the lord's hall floor: no battle fire or smoke among the shown hall's pieces;
    /// - 015 the black doorway: every portal doorway shows a still or a warm or daylight look, not the dark quad.
    /// </summary>
    public partial class AutoTestPeople
    {
        private const float StandTolerance = 0.7f, CrowdRadius = 15f;
        private const int CrowdMax = 4 * SettlementPeople.SpreadCap;   // (the spread is a tie-breaker now, not a cap: the crowd matches native's headcount)
        private static readonly Regex BattleEffect = new Regex(@"^(battleground_|siege_fire)|battleground_fire", RegexOptions.IgnoreCase);
        private static readonly Regex AnyEffect = new Regex("(fire|smoke|burn|flame|ember)", RegexOptions.IgnoreCase);
        private static readonly Regex KeptEffect = new Regex("(torch|candle|lamp|lantern|brazier|fireplace|hearth|oven|forge|stove)", RegexOptions.IgnoreCase);

        private IEnumerable<float> Playtest2()
        {
            foreach (float w in IntoTown()) yield return w;
            if (_failed) yield break;
            SettlementPeople people = SettlementPeople.Instance;
            Townsfolk folk = _world.GetMissionBehavior<Townsfolk>();
            for (int i = 0; i < 90 && people.People.Count(p => p.Location == "center" && p.Agent != null) < 3; i++) yield return 1f;
            yield return 5f;
            string town = _town.StringId;

            // 013: on the ground, not on roofs or canopies
            List<Agent> Outdoors() => people.People.Where(p => p.Location == "center" && p.Agent != null && p.Agent.IsActive()).Select(p => p.Agent)
                .Concat((folk?.People(town) ?? Enumerable.Empty<Agent>()).Where(a => a != null && a.IsActive())).Distinct().ToList();
            var outside = Outdoors();
            var high = new List<string>();
            foreach (Agent a in outside)
            {
                if (a.IsUsingGameObject) continue;   // (on a native point: a bench, a stall -- the point puts him there)
                if (a.MovementVelocity.LengthSquared > 0.04f) continue;   // (walking: on a stair the body is off the navmesh's height)
                float nz = new WorldPosition(_world.Scene, a.Position + new Vec3(0f, 0f, 0.5f)).GetNavMeshZ();
                if (float.IsNaN(nz) || nz == float.MinValue || a.Position.z - nz > StandTolerance)
                    high.Add($"{a.Name} at ({a.Position.x:F0},{a.Position.y:F0},{a.Position.z:F1}), navmesh {(float.IsNaN(nz) ? "none" : nz.ToString("F1"))}");
            }
            Record($"  013 outdoors: {outside.Count} people (cast {people.People.Count(p => p.Location == "center" && p.Agent != null)}, townsfolk {folk?.Count(town) ?? 0}); " +
                   $"{high.Count} above the navmesh{(high.Count > 0 ? ": " + string.Join("; ", high.Take(6)) : "")}");
            Check(high.Count == 0, "013: everyone outdoors stands on the ground (no roofs, no stall canopies)");

            // 017: the crowd spread out, not packed into the market
            int worst = 0;
            Vec3 worstAt = Vec3.Zero;
            foreach (Agent a in outside)
            {
                int n = outside.Count(b => (b.Position.AsVec2 - a.Position.AsVec2).Length < CrowdRadius);
                if (n > worst) { worst = n; worstAt = a.Position; }
            }
            var circle = outside.Where(b => (b.Position.AsVec2 - worstAt.AsVec2).Length < CrowdRadius).ToList();
            string SpotOf(Agent b) => people.Of(b)?.SpotTag ?? (folk != null && folk.Owns(b) ? "townsfolk walk" : "?");
            bool Generic(string t) => t == null || t.StartsWith("npc_") || t == "townsfolk walk" || t == "?";
            int generic = circle.Count(b => Generic(SpotOf(b)));
            Record($"  017 the densest {CrowdRadius:F0} m circle holds {worst} of {outside.Count} (at ({worstAt.x:F0},{worstAt.y:F0})), {generic} at generic spots -- " +
                   $"{string.Join(", ", circle.GroupBy(SpotOf).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))}; town_crowd {BattleSettings.TownCrowd:F2}");
            Check(generic <= CrowdMax, $"017: no crowd packed into one place (at most {CrowdMax} at generic spots in the densest {CrowdRadius:F0} m circle)");

            // 010: the culture's townsfolk, and no one walking into a cart
            var walkers = folk?.Walkers(town).Where(w => w.agent != null && w.agent.IsActive()).ToList() ?? new List<(Agent agent, Vec3 target, bool lingering, bool fleeing)>();
            var odd = walkers.Where(w => w.agent.Name.ToString().IndexOf("Brotherhood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         (w.agent.Character as CharacterObject)?.Occupation == Occupation.Bandit ||
                                         (w.agent.Character as CharacterObject)?.Culture?.IsBandit == true).Select(w => w.agent.Name.ToString()).ToList();
            Record($"  010 townsfolk: {walkers.Count} -- {string.Join(", ", walkers.GroupBy(w => w.agent.Name.ToString()).Select(g => $"{g.Key} {g.Count()}").Take(10))}");
            Check(odd.Count == 0, $"010: townsfolk of the town's culture (no bandits, no '... of the Brotherhood'){(odd.Count > 0 ? ": " + string.Join(", ", odd) : "")}");
            var before = walkers.ToDictionary(w => w.agent, w => w.agent.Position);
            yield return 30f;
            var stuck = new List<string>();
            foreach (var w in folk?.Walkers(town).Where(x => x.agent != null && x.agent.IsActive() && before.ContainsKey(x.agent)) ?? Enumerable.Empty<(Agent, Vec3, bool, bool)>())
            {
                float moved = (w.agent.Position - before[w.agent]).Length;
                float left = (w.agent.Position.AsVec2 - w.target.AsVec2).Length;
                if (moved < 0.3f && left > 2.5f && !w.lingering && !w.fleeing) stuck.Add($"{w.agent.Name} at ({w.agent.Position.x:F0},{w.agent.Position.y:F0}) {left:F0} m short");
            }
            Record($"  010 after 30 s: {stuck.Count} of {before.Count} walkers stood still short of their target{(stuck.Count > 0 ? ": " + string.Join("; ", stuck.Take(6)) : "")}");
            Check(stuck.Count == 0, "010: no walker stuck against a cart or wall for 30 s");

            // 016: the tavern's cast in the tavern, on its floor; gone from the world after
            foreach (float w in Room("tavern")) yield return w;
            if (Interiors.Interiors.IsInside)
            {
                var cast = people.People.Where(p => p.Location == "tavern" && p.Agent != null && p.Agent.IsActive()).ToList();
                Vec3 me = _world.MainAgent.Position;
                int onFloor = cast.Count(p => Math.Abs(p.Agent.Position.z - me.z) < 3f && (p.Agent.Position.AsVec2 - me.AsVec2).Length < 40f);
                Record($"  016 tavern: {cast.Count} of its cast in it, {onFloor} on its floor near the player -- {Census(people.People.Where(p => p.Location == "tavern").ToList())}");
                Check(onFloor >= 2, "016: the tavern is not empty (two or more of its cast on its floor)");
                int chars = people.People.Count(p => p.Location == "tavern");
                Check(cast.Count >= 0.8f * chars, $"016: the tavern's whole cast is shown ({cast.Count} of {chars} characters)");
                foreach (float w in Leave()) yield return w;
                yield return 3f;
                int leftOver = people.People.Count(p => p.Location == "tavern" && p.Agent != null && p.Agent.IsActive());
                Check(leftOver == 0, $"016: none of the tavern's cast left in the world once it hides ({leftOver})");
            }

            // 019: no battle fire on the lord's hall floor
            foreach (float w in Room("lordshall")) yield return w;
            if (Interiors.Interiors.IsInside)
            {
                InteriorLoader loader = _world.GetMissionBehavior<InteriorLoader>();
                var hall = loader?.Pockets.FirstOrDefault(p => p.Shown && p.Location.Settlement == town && p.Location.Location == "lordshall");
                var names = new List<string>();
                if (hall != null)
                {
                    foreach (GameEntity e in hall.Pieces.Where(e => e != null))
                    {
                        var tree = new List<GameEntity>();
                        e.GetChildrenRecursive(ref tree);
                        names.Add(e.Name ?? "");
                        names.AddRange(tree.Select(c => c.Name ?? ""));
                    }
                }
                var battle = names.Where(n => BattleEffect.IsMatch(n)).ToList();
                var other = names.Where(n => AnyEffect.IsMatch(n) && !KeptEffect.IsMatch(n) && !BattleEffect.IsMatch(n)).Distinct().ToList();
                Record($"  019 lord's hall {hall?.Scene?.Name}: {names.Count} entities; battle fire/smoke {battle.Count}; other fire-like {string.Join(", ", other.Take(8))}");
                Check(hall != null, "019: the lord's hall is shown");
                Check(battle.Count == 0, "019: no battle fire or smoke on the lord's hall floor");
                // (Epicrotea's hall, snap 019: its gallery campfire among the siege rubble went in interiors4)
                if (hall?.Scene?.Name == "empire_castle_keep_a_l2_interior")
                    Check(!names.Any(n => n.StartsWith("burning_campfire")), "019: no campfire among the hall's siege rubble (interiors4)");
                foreach (float w in Leave()) yield return w;
            }

            // 015: the doorways' looks (the pairs exist once the player has been at a door: after the two rooms)
            var pairs = PortalDoors.Current?.Pairs.Where(p => p.Pocket?.Location?.Settlement == town).ToList() ?? new List<PortalDoors.Pair>();
            Record($"  015 doorways: {string.Join("; ", pairs.Select(p => $"{p.Pocket.Location.Location} street '{p.LookE}' room '{p.LookI}'"))}");
            Check(pairs.Count > 0 && pairs.All(p => p.LookE.Length > 0 && !p.LookE.StartsWith("dark")), "015: every doorway shows a still or a warm look from the street, not the dark quad");

        }

        private IEnumerable<float> Room(string location)
        {
            for (int i = 0; i < 180 && !Interiors.Interiors.IsReady(_town.StringId, location); i++) yield return 1f;
            if (!Interiors.Interiors.IsReady(_town.StringId, location)) { Fail($"  {location} not loaded"); yield break; }
            foreach (float w in ToDoor(location)) yield return w;
            if (!UseDoor(location)) { Fail($"  the {location} door did not take the player in"); yield break; }
            for (int i = 0; i < 20 && !Interiors.Interiors.IsInside; i++) yield return 0.5f;
            SettlementPeople people = SettlementPeople.Instance;
            for (int i = 0; i < 20 && people.People.Count(p => p.Location == location && p.Agent != null) == 0; i++) yield return 1f;
            yield return 3f;    // (the cast settles on the floor)
        }
    }
}
