using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:riverportage (Gameplay/Tests/AutoTestEmbark.cs): a light longship launched, sailed, hauled over a ridge and
    /// launched again, in whatever world the run loads; written for the Sargot valley window (cwe_naval_rm89vc*), and fine on
    /// MiniHy. Test only: no switch of its own; it proves the shipped river_ships / embark_anywhere / portage (all 1).
    /// <list type="number">
    /// <item>Where: the world's shores (river lane banks first, then the coast) measured, and PortageRouteRules picks two
    /// with a ridge between them (sea-level water, clear of the ports, 120-400 m of dry land rising 4 m or more); the
    /// navmesh must have a path between them. A world with no river lane says so ("NOT TESTED here: a river launch") and
    /// uses the coast: the valley window's 13 river lines have 0 lane nodes (ship_lanes_report_cwe_naval_rm89vc11.txt),
    /// its rivers lie above the sea.</item>
    /// <item>Ctrl+B ashore at A (the player's keys, SimInput): aboard a live ship, at sea, the hero at the helm.</item>
    /// <item>Sailing a reach: W and A/D (SailTest.Helm) out along the deepest clear heading, up to 200 m, and back until
    /// there is ground within reach.</item>
    /// <item>Ctrl+G at sea: ashore hauling, the hull shown, haulers at it.</item>
    /// <item>Over the ridge to B: the hero walks under AI (as PortageRun) along the navmesh, speed capped, the hull following.</item>
    /// <item>Ctrl+B at B: the hauled ship into the water, hauling over; then Ctrl+B ashore, the party left on land.</item>
    /// </list>
    /// Set-up, each said in its line: the party's ships cut to light ones and 70 men; embark_fleet_hours_max 0 (the fleet is
    /// here, as PortageRun); the hero put on shore A.
    /// </summary>
    public static class RiverPortageTest
    {
        private const float SailMin = 60f, SailMax = 200f, SailDepth = 3f, ScanStep = 60f, ScanHalf = 5000f, CellSize = 150f;
        private const int MaxShoreTries = 320, MaxPicks = 5;

        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record)
        {
            ShoreLaunch shore = ShoreLaunch.Instance;
            Portage portage = Portage.Instance;
            if (shore == null || portage == null) { check(false, "ShoreLaunch and Portage in the world"); yield break; }
            var helm = new SailTest.Helm();
            if (helm.Sim == null) { check(false, "simulated input"); yield break; }
            Scene scene = world.Scene;
            string sceneName = world.SceneName;
            check(BattleSettings.EmbarkAnywhere && BattleSettings.Portage, $"embark_anywhere {(BattleSettings.EmbarkAnywhere ? 1 : 0)}, portage {(BattleSettings.Portage ? 1 : 0)} (both 1 in the shipping profile)");
            string hoursWas = BattleSettings.Raw("embark_fleet_hours_max");
            BattleSettings.Override("embark_fleet_hours_max", "0");
            try
            {
                foreach (float w in Steps(world, scene, sceneName, shore, portage, helm, check, record)) yield return w;
            }
            finally
            {
                helm.Row(false);
                helm.Rudder(0);
                Agent me = world.MainAgent;
                if (me != null && me.Controller == AgentControllerType.AI) { me.DisableScriptedMovement(); me.Controller = AgentControllerType.Player; }
                BattleSettings.Override("embark_fleet_hours_max", hoursWas);
            }
        }

        private static IEnumerable<float> Steps(Mission world, Scene scene, string sceneName, ShoreLaunch shore, Portage portage, SailTest.Helm helm,
                                                Action<bool, string> check, Action<string> record)
        {
            MobileParty mp = MobileParty.MainParty;
            mp.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(30f));

            // Set-up: a party that can haul.
            if (mp.IsCurrentlyAtSea) shore.GoAshore(false, out _);
            foreach (Ship heavy in mp.Ships.Where(s => !Portage.Eligible(s, out _)).ToList())
            {
                record($"  set-up: {heavy.Name} ({heavy.ShipHull.StringId}) discarded: too heavy to haul");
                DestroyShipAction.ApplyByDiscard(heavy);
            }
            yield return 2f;
            mp.Anchor.ResetPosition();
            if (mp.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_light_ship")));
            if (mp.MemberRoster.TotalHealthyCount < 70)
                mp.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 70 - mp.MemberRoster.TotalHealthyCount);
            record($"  set-up: {string.Join(", ", mp.Ships.Select(s => s.ShipHull.StringId))}, {mp.MemberRoster.TotalHealthyCount} men, the fleet here (embark_fleet_hours_max 0)");
            check(Portage.CanHaul(out string noHaul), $"the party can haul its ships{(noHaul.Length > 0 ? ": " + noHaul : "")}");

            // 1. Where: the shores, and a portage between two of them.
            var lanes = RiverLanes.Nodes(sceneName);
            float sea = scene.GetWaterLevel();
            var shores = new List<PortageRouteRules.Shore>();
            var stands = new List<Vec3>();
            var waters = new List<NavalShore.Spot>();
            var cells = new HashSet<long>();
            int tries = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            void Try(Vec2 p, float landReach, bool river)
            {
                long cell = ((long)Math.Floor(p.x / CellSize) << 32) ^ (uint)(int)Math.Floor(p.y / CellSize);
                if (!cells.Add(cell)) return;
                tries++;
                if (!NavalShore.FindLand(scene, p, landReach, out Vec3 land, out _)) return;
                if (!NavalShore.FindWater(scene, land.AsVec2, ShoreLaunch.Reach, out NavalShore.Spot spot, out _)) return;
                shores.Add(new PortageRouteRules.Shore
                {
                    LandX = land.x, LandY = land.y, LandZ = land.z, WaterX = spot.Water.x, WaterY = spot.Water.y,
                    Level = WorldWater.LevelAt(scene, spot.Water), River = river,
                });
                stands.Add(land);
                waters.Add(spot);
            }
            for (int i = 0; i < lanes.Count && tries < MaxShoreTries / 2; i += 3)
            {
                Try(lanes[i].At, lanes[i].Width * 0.5f + 60f, true);
                if (tries % 10 == 0) yield return 0.05f;
            }
            int riverShores = shores.Count;
            // The coast: low ground near deep water, around the hero, one try per 150 m cell.
            Vec2 c = world.MainAgent?.Position.AsVec2 ?? Vec2.Zero;
            scene.GetSceneLimits(out Vec3 min, out Vec3 max);
            var coast = new List<Vec2>();
            for (float x = Math.Max(min.x, c.x - ScanHalf); x <= Math.Min(max.x, c.x + ScanHalf); x += ScanStep)
                for (float y = Math.Max(min.y, c.y - ScanHalf); y <= Math.Min(max.y, c.y + ScanHalf); y += ScanStep)
                {
                    var p = new Vec2(x, y);
                    float h = scene.GetTerrainHeight(p, true);
                    if (h < sea + 0.5f || h > sea + 5f) continue;
                    if (WorldWater.DepthAt(scene, p + new Vec2(40f, 0f)) < NavalShore.MinDepth && WorldWater.DepthAt(scene, p - new Vec2(40f, 0f)) < NavalShore.MinDepth &&
                        WorldWater.DepthAt(scene, p + new Vec2(0f, 40f)) < NavalShore.MinDepth && WorldWater.DepthAt(scene, p - new Vec2(0f, 40f)) < NavalShore.MinDepth) continue;
                    coast.Add(p);
                }
            foreach (Vec2 p in coast.OrderBy(q => (q - c).LengthSquared))
            {
                if (tries >= MaxShoreTries) break;
                Try(p, 30f, false);
                if (tries % 10 == 0) yield return 0.05f;
            }
            record($"  world {sceneName}: {lanes.Count} river lane nodes{(lanes.Count == 0 ? $" ({RiverLanes.LastError ?? "none in its lanes file"})" : "")}; {coast.Count} low coast points; " +
                   $"{shores.Count} shores from {tries} tries ({riverShores} on rivers) in {sw.ElapsedMilliseconds} ms (measuring, not play)");
            var ports = TaleWorlds.CampaignSystem.Settlements.Settlement.All.Where(s => s.HasPort).Select(s => { Vec2 q = PortQuays.Quay(s); return new[] { q.x, q.y }; }).ToList();
            var tally = new PortageRouteRules.Tally();
            List<PortageRouteRules.Pick> picks = PortageRouteRules.Choose(shores, (x, y) => scene.GetTerrainHeight(new Vec2(x, y), true), sea, ports, MaxPicks, tally);
            record($"  portages: {tally}");
            // The navmesh must lead from A to B, not much longer than the straight line.
            PortageRouteRules.Pick pick = default;
            float pathLen = 0f;
            bool found = false;
            foreach (PortageRouteRules.Pick q in picks)
            {
                var wa = new WorldPosition(scene, stands[q.A]);
                var wb = new WorldPosition(scene, stands[q.B]);
                bool path = scene.GetPathDistanceBetweenPositions(ref wa, ref wb, 0.3f, out float d) && d > 0f && d < 1e20f;
                record($"  try A ({stands[q.A].x:F0},{stands[q.A].y:F0}) to B ({stands[q.B].x:F0},{stands[q.B].y:F0}): {q.Land:F0} m straight, ridge {q.Rise:F1} m, grade {q.Grade:P0}; navmesh path {(path ? $"{d:F0} m" : "none")}");
                if (!path || d > q.Land * 2.5f) continue;
                pick = q; pathLen = d; found = true;
                break;
            }
            check(found, $"a portage in this world: two shores at the sea's level with a ridge between them and a path over it{(found ? "" : $" ({tally})")}");
            if (!found) yield break;
            PortageRouteRules.Shore a = shores[pick.A], b = shores[pick.B];
            bool onRiver = a.River;
            record(onRiver ? "  the launch water is a river lane's" :
                   $"  NOT TESTED here: a river launch ({(lanes.Count == 0 ? "this world has no river lane" : "no river shore made a portage")}); the coast is used");

            // 2. Ctrl+B at shore A.
            Vec3 standA = stands[pick.A], standB = stands[pick.B];
            world.MainAgent.TeleportToPosition(standA);
            record($"  set-up: the hero on shore A ({standA.x:F0},{standA.y:F0})");
            yield return 5f;
            int launches = shore.Launches;
            Keys(helm, InputKey.B);
            for (int i = 0; i < 12 && shore.Launches == launches; i++) yield return 0.5f;
            yield return 2f;
            MissionShip ship = shore.Boarded;
            check(shore.Launches == launches + 1 && ship != null && mp.IsCurrentlyAtSea, $"Ctrl+B at A: {shore.LastReport}");
            if (ship == null) yield break;
            var navalShips = world.GetMissionBehavior<NavalShipsLogic>();
            for (int i = 0; i < 12 && navalShips?.PlayerControlledShip != ship; i++) yield return 0.5f;
            check(navalShips?.PlayerControlledShip == ship, "the hero at the helm of the launched ship");

            // 3. Sailing a reach: out along the clearest deep heading, and back to the shore.
            Vec2 waterA = new Vec2(a.WaterX, a.WaterY);
            Vec2 start = ship.GlobalFrame.origin.AsVec2;
            Vec2 outTo = Reach(scene, start, out float reach);
            check(reach >= SailMin, $"a reach to sail: {reach:F0} m of water over {SailDepth:F0} m deep from the launch");
            if (reach < SailMin) yield break;
            float t0 = world.CurrentTime, far = 0f, top = 0f;
            while (world.CurrentTime - t0 < 90f && (ship.GlobalFrame.origin.AsVec2 - outTo).Length > 30f)
            {
                helm.Row(true);
                helm.Steer(ship, outTo);
                far = Math.Max(far, (ship.GlobalFrame.origin.AsVec2 - start).Length);
                top = Math.Max(top, ship.Physics.LinearVelocity.AsVec2.Length);
                yield return 0.25f;
            }
            float outSecs = world.CurrentTime - t0;
            string why = "";
            t0 = world.CurrentTime;
            while (world.CurrentTime - t0 < 90f && !((ship.GlobalFrame.origin.AsVec2 - waterA).Length < 40f && shore.CanLandHere(out _, out _, out _, out why)))
            {
                helm.Row(true);
                helm.Steer(ship, waterA);
                top = Math.Max(top, ship.Physics.LinearVelocity.AsVec2.Length);
                yield return 0.25f;
            }
            helm.Row(false);
            helm.Rudder(0);
            bool canLand = shore.CanLandHere(out _, out _, out _, out why);
            check(far >= SailMin && canLand, $"sailed {far:F0} m out in {outSecs:F0} s (top {top:F1} m/s) and back to the shore in {world.CurrentTime - t0:F0} s, ground in reach {(canLand ? "yes" : why)}");
            if (!canLand) yield break;

            // 4. Ctrl+G at sea: ashore hauling.
            Keys(helm, InputKey.G);
            for (int i = 0; i < 12 && !portage.Hauling; i++) yield return 0.5f;
            yield return 2f;
            check(portage.Hauling && portage.Visual != null && portage.Haulers > 0 && !mp.IsCurrentlyAtSea,
                  $"Ctrl+G: {shore.LastReport}; the hull {(portage.Visual != null ? $"shown ({portage.Length:F0} m)" : "MISSING")}, {portage.Haulers} haulers");
            if (!portage.Hauling) yield break;

            // 5. Over the ridge to B.
            Agent me = world.MainAgent;
            float shoreTop = Math.Max(a.LandZ, b.LandZ), highest = me.Position.z, worstFollow = 0f;
            float limit = -1f;
            me.Controller = AgentControllerType.AI;
            var wp = new WorldPosition(scene, standB);
            me.SetScriptedPosition(ref wp, false);
            Vec2 from = me.Position.AsVec2;
            t0 = world.CurrentTime;
            float budget = pathLen / 1.2f + 40f;
            int steps = 0;
            while (world.CurrentTime - t0 < budget && (me.Position.AsVec2 - standB.AsVec2).Length > 6f)
            {
                yield return 0.5f;
                if (++steps == 4) limit = me.GetMaximumSpeedLimit();
                me.SetScriptedPosition(ref wp, false);
                highest = Math.Max(highest, me.Position.z);
                if (portage.Visual != null) worstFollow = Math.Max(worstFollow, (portage.ShipAt - me.Position.AsVec2).Length);
            }
            float left = (me.Position.AsVec2 - standB.AsVec2).Length;
            check(left <= 6f, $"hauled to shore B: {left:F0} m short after {world.CurrentTime - t0:F0} s of {budget:F0} (path {pathLen:F0} m; hauled {portage.Hauled:F0} m; speed limit {limit:F2} m/s)");
            check(highest >= shoreTop + PortageRouteRules.MinRise - 1.5f, $"over the ridge: the hero at {highest - shoreTop:F1} m above the higher shore at the top (the ground's ridge {pick.Rise:F1} m)");
            Vec2 hull = portage.ShipAt;
            float z = portage.Visual?.GlobalPosition.z ?? 0f, ground = scene.GetTerrainHeight(hull, true);
            check(worstFollow < portage.Length + 20f && Math.Abs(z - ground) < 4f, $"the hull followed: at worst {worstFollow:F0} m behind, {z - ground:F1} m over the ground at the end");
            int near = portage.HaulersWithin(25f), haulers = portage.Haulers;
            check(haulers > 0 && near * 2 >= haulers, $"haulers at the hull: {near} of {haulers} within 25 m");
            me.DisableScriptedMovement();
            me.Controller = AgentControllerType.Player;
            yield return 2f;

            // 6. Ctrl+B at B: into the water, then ashore.
            launches = shore.Launches;
            Keys(helm, InputKey.B);
            for (int i = 0; i < 12 && shore.Launches == launches; i++) yield return 0.5f;
            yield return 2f;
            MissionShip again = shore.Boarded;
            Vec2 waterB = new Vec2(b.WaterX, b.WaterY);
            check(shore.Launches == launches + 1 && again != null && mp.IsCurrentlyAtSea && !portage.Hauling,
                  $"Ctrl+B at B: {shore.LastReport}; at sea {mp.IsCurrentlyAtSea}, hauling {portage.Hauling}");
            check(portage.Visual == null && portage.Haulers == 0, $"hauling over: hull {(portage.Visual == null ? "gone" : "STILL SHOWN")}, {portage.Haulers} haulers left");
            if (again != null)
                check((again.GlobalFrame.origin.AsVec2 - waterB).Length < ShoreLaunch.Reach + 30f, $"the ship in the water at B ({(again.GlobalFrame.origin.AsVec2 - waterB).Length:F0} m from B's water), {(again.GlobalFrame.origin.AsVec2 - waterA).Length:F0} m from A's");
            yield return 4f;
            int landings = shore.Landings;
            Keys(helm, InputKey.B);
            for (int i = 0; i < 12 && shore.Landings == landings; i++) yield return 0.5f;
            check(shore.Landings == landings + 1 && !mp.IsCurrentlyAtSea, $"Ctrl+B ashore at B: {shore.LastReport}");
            yield return 2f;
        }

        /// <summary>Ctrl and a key, as the player presses them (ShoreLaunch reads Ctrl held and the key pressed).</summary>
        private static void Keys(SailTest.Helm helm, InputKey key)
        {
            helm.Sim.Press(InputKey.LeftControl, 6);
            helm.Sim.Press(key, 2);
        }

        /// <summary>The far end of the longest run of deep water (every 20 m at least <see cref="SailDepth"/>) from
        /// <paramref name="from"/>, over 16 headings, up to <see cref="SailMax"/> m.</summary>
        private static Vec2 Reach(Scene scene, Vec2 from, out float best)
        {
            best = 0f;
            Vec2 to = from;
            for (int k = 0; k < 16; k++)
            {
                float ang = k * 2f * (float)Math.PI / 16f;
                var d = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang));
                float r = 0f;
                while (r + 20f <= SailMax && WorldWater.DepthAt(scene, from + d * (r + 20f)) >= SailDepth) r += 20f;
                if (r > best) { best = r; to = from + d * r; }
            }
            return to;
        }
    }
}
