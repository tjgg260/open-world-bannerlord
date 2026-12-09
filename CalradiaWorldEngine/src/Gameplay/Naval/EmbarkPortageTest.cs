using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:embark and play:portage (Gameplay/Tests/AutoTestEmbark.cs), in a War Sails world on a new campaign.
    /// <b>embark</b>: the party gets a ship anchored at the nearest port, the hero is put on a shore away from any port
    /// (a coast or a navigable river reach), and:
    /// 1. off (embark_anywhere 0): no launch; on: the shore test finds deep water;
    /// 2. Ctrl+B (ShoreLaunch.Launch): the fleet comes round (embark_fleet_hours_max 2 for the test), then the party is
    ///    aboard a live ship at the shore, at sea on the map, the anchor cleared;
    /// 3. ashore (GoAshore): on land on the map, the hero on the navmesh, the ship anchored there as the parked fleet;
    /// 4. Ctrl+B by it: aboard at once (no wait); ashore again.
    /// <b>portage</b>: a light longship (northern_light_ship) and 70 men:
    /// 1. launched at the shore (no anchor, the fleet hours capped at 0), then ashore hauling (Ctrl+G at sea);
    /// 2. the hero walks 100 m inland under AI: speed capped, the hull following on the ground with haulers at its sides;
    /// 3. back at the water: Ctrl+B launches the hauled ship at once; hauling over, the speed limit off.
    /// </summary>
    public static class EmbarkPortageTest
    {
        public static IEnumerable<float> Embark(Mission world, Action<bool, string> check, Action<string> record)
        {
            var shore = ShoreLaunch.Instance;
            if (shore == null || NavalPortStreamer.Instance == null) { check(false, "ShoreLaunch in the world"); yield break; }
            Keep();
            Agent me = world.MainAgent;
            Settlement port = NearestPort(me.Position.AsVec2);
            if (MobileParty.MainParty.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_medium_ship")));
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 20)
                MobileParty.MainParty.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 20);
            MobileParty.MainParty.Anchor.Settlement = port;
            if (!FindShore(world.Scene, LivingWorld.MapToScene(port.PortPosition.ToVec2()), out Vec3 stand, out NavalShore.Spot spot, record))
            {
                check(false, $"a shore away from the ports near {port.Name}");
                yield break;
            }
            me.TeleportToPosition(stand);
            yield return 5f;

            BattleSettings.Override("embark_anywhere", "0");
            check(!shore.CanLaunchHere(out _, out string offWhy), $"switch off: no launch here ({offWhy})");
            BattleSettings.Override("embark_anywhere", "1");
            BattleSettings.Override("embark_fleet_hours_max", "2");
            bool can = shore.CanLaunchHere(out NavalShore.Spot here, out string why);
            check(can, $"the shore test: {(can ? $"water {here.Distance:F0} m off, {here.Depth:F1} m deep, map ({here.Map.ToVec2().x:F1},{here.Map.ToVec2().y:F1})" : why)}");
            if (!can) yield break;
            float hoursNative = ShoreLaunch.FleetHours(here.Map);
            check(shore.Launch(out string launched), $"Ctrl+B: {launched} (War Sails' embarking time here {hoursNative:F1} h)");
            for (int i = 0; i < 240 && shore.Waiting; i++) yield return 0.5f;
            yield return 2f;
            MissionShip ship = shore.Boarded;
            check(ship != null && MobileParty.MainParty.IsCurrentlyAtSea && !MobileParty.MainParty.Anchor.IsValid,
                  $"aboard at the shore: {shore.LastReport}; at sea {MobileParty.MainParty.IsCurrentlyAtSea}, anchor {(MobileParty.MainParty.Anchor.IsValid ? "STILL SET" : "cleared")}");
            if (ship == null) yield break;
            check((ship.GlobalFrame.origin.AsVec2 - stand.AsVec2).Length < ShoreLaunch.Reach + 30f, $"the ship at the shore ({(ship.GlobalFrame.origin.AsVec2 - stand.AsVec2).Length:F0} m from where the party stood)");
            yield return 4f;

            check(shore.GoAshore(false, out string ashore), $"ashore: {ashore}");
            yield return 3f;
            me = world.MainAgent;
            var face = PathFaceRecord.NullFaceRecord;
            if (me != null) world.Scene.GetNavMeshFaceIndex(ref face, me.Position, true);
            check(!MobileParty.MainParty.IsCurrentlyAtSea && me != null && face.IsValid() && shore.Parked != null && MobileParty.MainParty.Anchor.IsValid,
                  $"on land: at sea {MobileParty.MainParty.IsCurrentlyAtSea}, on the navmesh {face.IsValid()}, the ship anchored {(shore.Parked != null ? "in the world" : "MISSING")}, anchor {(MobileParty.MainParty.Anchor.IsValid ? "set" : "NOT set")}");

            int launches = shore.Launches;
            check(shore.Launch(out string again) && !shore.Waiting, $"Ctrl+B by the ship: {again}");
            yield return 2f;
            check(shore.Launches == launches + 1 && MobileParty.MainParty.IsCurrentlyAtSea, $"aboard again at once (at sea {MobileParty.MainParty.IsCurrentlyAtSea})");
            yield return 2f;
            check(shore.GoAshore(false, out string ashore2), $"ashore again: {ashore2}");
            yield return 2f;
        }

        public static IEnumerable<float> PortageRun(Mission world, Action<bool, string> check, Action<string> record)
        {
            var shore = ShoreLaunch.Instance;
            var portage = Portage.Instance;
            if (shore == null || portage == null) { check(false, "ShoreLaunch and Portage in the world"); yield break; }
            Keep();
            Agent me = world.MainAgent;
            BattleSettings.Override("embark_anywhere", "1");
            BattleSettings.Override("portage", "1");
            BattleSettings.Override("embark_fleet_hours_max", "0");
            // A test campaign: ships too heavy to haul are discarded (a party hauls all its ships or none).
            if (MobileParty.MainParty.IsCurrentlyAtSea) shore.GoAshore(false, out _);
            foreach (Ship heavy in MobileParty.MainParty.Ships.Where(s => !Portage.Eligible(s, out _)).ToList())
            {
                record($"  {heavy.Name} ({heavy.ShipHull.StringId}) discarded for the test: too heavy to haul");
                DestroyShipAction.ApplyByDiscard(heavy);
            }
            yield return 2f;   // (the parked ship of a discarded hull is taken away with the anchor)
            MobileParty.MainParty.Anchor.ResetPosition();
            if (MobileParty.MainParty.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_light_ship")));
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 70)
                MobileParty.MainParty.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 70 - MobileParty.MainParty.MemberRoster.TotalHealthyCount);
            bool can = Portage.CanHaul(out string why);
            check(can, $"the party can haul {string.Join(", ", MobileParty.MainParty.Ships.Select(s => $"{s.ShipHull.StringId} ({(Portage.Eligible(s, out float t) ? $"{t:F0} t, {Portage.CrewFor(s, t)} men" : "too heavy")})"))}: {(can ? "yes" : why)}");
            if (!can) yield break;
            Settlement port = NearestPort(me.Position.AsVec2);
            if (!FindShore(world.Scene, LivingWorld.MapToScene(port.PortPosition.ToVec2()), out Vec3 stand, out NavalShore.Spot spot, record))
            {
                check(false, $"a shore away from the ports near {port.Name}");
                yield break;
            }
            world.MainAgent.TeleportToPosition(stand);
            yield return 5f;
            check(shore.Launch(out string launched) && MobileParty.MainParty.IsCurrentlyAtSea, $"launched at the shore: {launched}");
            yield return 4f;
            // The hero at the helm makes the ship War Sails' player ship a moment after boarding. Going ashore from the helm
            // is the case that crashed 1.5.7 (the removed ship stayed the player's ship: naval_player_ship_guard), so the
            // test waits for it (up to 6 s more) and says whether it went ashore from that state.
            var navalShips = world.GetMissionBehavior<NavalDLC.Missions.MissionLogics.NavalShipsLogic>();
            MissionShip launchedShip = shore.Boarded;
            for (int i = 0; i < 12 && (launchedShip == null || navalShips?.PlayerControlledShip != launchedShip); i++) yield return 0.5f;
            bool fromTheHelm = launchedShip != null && navalShips?.PlayerControlledShip == launchedShip;
            check(fromTheHelm, $"the launched ship is War Sails' player ship before going ashore: {ShipName(navalShips?.PlayerControlledShip, launchedShip)}");

            // Ashore hauling.
            float freeLimit = world.MainAgent?.GetMaximumSpeedLimit() ?? -1f;   // the hero's speed limit before hauling (none = -1)
            check(shore.GoAshore(true, out string hauled) && portage.Hauling, $"Ctrl+G at sea: {hauled}");
            if (!portage.Hauling) yield break;
            yield return 2f;
            if (Portage.NoHullTest)
            {
                // HOTFIX row 22's case (set:portage_no_hull=1): hauling with no hull shown. 0.1 spawned MaxHaulers men every frame;
                // with portage_spawn_once=1 they stay at most MaxHaulers.
                int early = portage.Haulers;
                yield return 6f;
                int later = portage.Haulers;
                check(portage.Visual == null && later <= Portage.MaxHaulers,
                      $"no hull shown (portage_no_hull): {early} haulers after 2 s, {later} after 8 s (at most {Portage.MaxHaulers}; portage_spawn_once={(BattleSettings.PortageSpawnOnce ? 1 : 0)}; agents {world.Agents.Count})");
                portage.SetDown();
                yield return 2f;
                check(portage.Haulers == 0, $"set down: {portage.Haulers} haulers left");
                yield break;
            }
            me = world.MainAgent;
            MissionShip stale = navalShips?.PlayerControlledShip;
            check(stale == null || !stale.IsRemoved, $"War Sails' player ship once the hauled ship is removed: {ShipName(stale, null)} (guard {(BattleSettings.NavalPlayerShipGuard ? "on" : "off")})");
            check(portage.Visual != null && portage.Haulers > 0 && !MobileParty.MainParty.Anchor.IsValid && !MobileParty.MainParty.IsCurrentlyAtSea,
                  $"hauling: the hull {(portage.Visual != null ? $"shown ({portage.Length:F0} m)" : "MISSING")}, {portage.Haulers} haulers, anchor {(MobileParty.MainParty.Anchor.IsValid ? "STILL SET" : "cleared")}, ashore {!MobileParty.MainParty.IsCurrentlyAtSea}");

            // Inland, walking (the hero under AI, as a walking player would go).
            Vec2 start = me.Position.AsVec2;
            Vec2 inland = (start - spot.Water).Normalized();
            if (!inland.IsNonZero()) inland = new Vec2(1f, 0f);
            if (!NavalShore.FindLand(world.Scene, start + inland * 100f, 40f, out Vec3 target, out _)) target = new Vec3(start.x, start.y, me.Position.z);
            me.Controller = AgentControllerType.AI;
            var wp = new WorldPosition(world.Scene, target);
            me.SetScriptedPosition(ref wp, false);
            float limit = -1f;
            int steps = 0;
            for (int i = 0; i < 40 && (me.Position.AsVec2 - target.AsVec2).Length > 4f; i++)
            {
                yield return 0.5f;
                steps++;
                if (i == 4) limit = me.GetMaximumSpeedLimit();
                me.SetScriptedPosition(ref wp, false);
            }
            float walked = (me.Position.AsVec2 - start).Length, hauledM = portage.Hauled, seconds = steps * 0.5f;
            Vec2 hull = portage.ShipAt;
            float behind = (hull - me.Position.AsVec2).Length;
            float ground = world.Scene.GetTerrainHeight(hull, true);
            float z = portage.Visual?.GlobalPosition.z ?? 0f;
            // The engine keeps the limit in m/s (run 20261114_204631: 2.91 for portage_speed 0.35, the hero covering 42 m in
            // 20 s), not as the multiplier it was given. So: a limit is in force, it is lower than before hauling (none = -1,
            // or under 60 % of an earlier limit), and the hero did not outrun it (15 % and 3 m of slack for the 0.5 s steps).
            check(walked > 20f && limit > 0f && (freeLimit <= 0f || limit < freeLimit * 0.6f) && walked <= limit * seconds * 1.15f + 3f,
                  $"walked {walked:F0} m inland in {seconds:F0} s (hauled {hauledM:F0} m) under the hero's speed limit {limit:F2} m/s (before hauling {(freeLimit <= 0f ? "none" : $"{freeLimit:F2} m/s")}; portage_speed {BattleSettings.PortageSpeed:P0})");
            check(behind < portage.Length + 15f && Math.Abs(z - ground) < 4f, $"the hull follows: {behind:F0} m behind the hero, {z - ground:F1} m over the ground under it");
            // The men at the ropes: the haulers themselves (not any agent near by), at least half of them within 25 m of the
            // hull's middle after the walk (its places are within 10 m of it; the rest may still be catching up).
            int haulers = portage.Haulers, near = portage.HaulersWithin(25f);
            check(haulers > 0 && near * 2 >= haulers, $"haulers at the hull: {near} of {haulers} within 25 m of its middle ({portage.HaulersWithin(12f)} within 12 m)");
            me.DisableScriptedMovement();
            me.Controller = AgentControllerType.Player;

            // Back to the water and in.
            me.TeleportToPosition(stand);
            yield return 4f;
            check(shore.Launch(out string relaunch) && MobileParty.MainParty.IsCurrentlyAtSea && !portage.Hauling && !shore.Waiting, $"Ctrl+B with the hauled ship: {relaunch}");
            yield return 2f;
            check(portage.Visual == null && portage.Haulers == 0, $"hauling over: hull {(portage.Visual == null ? "gone" : "STILL SHOWN")}, {portage.Haulers} haulers left");

            // The ship control HUD on the relaunched ship: War Sails' player ship and the HUD's own copy of it are the ship
            // just boarded, not the hauled one that was removed (1.5.7 crashed on that stale copy: runs 20261114_201811,
            // 20261114_195159; naval_player_ship_guard). The hero takes the helm a moment after boarding, so wait up to 10 s.
            MissionShip relaunched = shore.Boarded, logicShip = null, hudShip = null;
            string hudWhy = "";
            for (int i = 0; i < 20; i++)
            {
                logicShip = navalShips?.PlayerControlledShip;
                hudShip = HudShip(world, out hudWhy);
                if (relaunched != null && logicShip == relaunched && hudShip == relaunched) break;
                yield return 0.5f;
            }
            check(relaunched != null && logicShip == relaunched && hudShip == relaunched,
                  $"the ship control HUD is back on the relaunched ship: War Sails' player ship {ShipName(logicShip, relaunched)}, the HUD's {ShipName(hudShip, relaunched)}{(hudWhy.Length > 0 ? $" ({hudWhy})" : "")}");

            check(shore.GoAshore(false, out string ashore), $"ashore: {ashore}");
            yield return 2f;
        }

        /// <summary>The ship the ship control HUD holds (MissionGauntletShipControlView._playerControlledShip, copied from
        /// NavalShipsLogic.PlayerControlledShip every tick), or null; <paramref name="why"/> says what was missing.</summary>
        private static MissionShip HudShip(Mission world, out string why)
        {
            why = "";
            var view = world.MissionBehaviors.OfType<NavalDLC.View.MissionViews.MissionShipControlView>().FirstOrDefault();
            if (view == null) { why = "no ship control view"; return null; }
            var field = HarmonyLib.AccessTools.Field(view.GetType(), "_playerControlledShip");
            if (field == null) { why = $"{view.GetType().Name} has no _playerControlledShip"; return null; }
            return field.GetValue(view) as MissionShip;
        }

        private static string ShipName(MissionShip s, MissionShip boarded) =>
            s == null ? "none" : s == boarded ? "the boarded ship" : s.IsRemoved ? "A REMOVED SHIP" : $"another live ship (team {(s.Team != null ? "set" : "none")})";

        private static bool _kept;
        private static string _anywhereWas, _portageWas, _hoursWas;

        /// <summary>The three settings the tests change, as they were in force (null = unset).</summary>
        private static void Keep()
        {
            if (_kept) return;
            _kept = true;
            _anywhereWas = BattleSettings.Raw("embark_anywhere");
            _portageWas = BattleSettings.Raw("portage");
            _hoursWas = BattleSettings.Raw("embark_fleet_hours_max");
        }

        /// <summary>The settings back as they were before the test. (It used to leave embark_anywhere and portage at 0 and the
        /// fleet hours at 48 whatever was in force: a word after it in the same load found embarking off -- play:setsail's
        /// "ashore again: False (embarking anywhere is off)", run 20261114_204631.)</summary>
        public static void Done()
        {
            if (!_kept) return;
            _kept = false;
            BattleSettings.Override("embark_anywhere", _anywhereWas);
            BattleSettings.Override("portage", _portageWas);
            BattleSettings.Override("embark_fleet_hours_max", _hoursWas);
        }

        private static Settlement NearestPort(Vec2 at) => Settlement.All.Where(s => s.HasPort)
            .OrderBy(s => (LivingWorld.MapToScene(s.PortPosition.ToVec2()) - at).LengthSquared).First();

        /// <summary>A shore 600-3000 m from <paramref name="near"/>, at least 500 m from any port: dry ground on the
        /// navmesh with deep water within 30 m.</summary>
        private static bool FindShore(Scene scene, Vec2 near, out Vec3 stand, out NavalShore.Spot spot, Action<string> record)
        {
            stand = Vec3.Invalid;
            spot = default;
            float sea = scene.GetWaterLevel();
            var ports = Settlement.All.Where(s => s.HasPort).Select(s => LivingWorld.MapToScene(s.PortPosition.ToVec2())).ToList();
            var cands = new List<Vec2>();
            for (float x = -6000f; x <= 6000f; x += 40f)
            {
                for (float y = -6000f; y <= 6000f; y += 40f)
                {
                    float d = (float)Math.Sqrt(x * x + y * y);
                    if (d < 600f || d > 6000f) continue;
                    Vec2 p = near + new Vec2(x, y);
                    float h = scene.GetTerrainHeight(p, true);
                    if (h < sea + 0.5f || h > sea + 5f) continue;
                    cands.Add(p);
                }
            }
            int tried = 0;
            foreach (Vec2 p in cands.OrderBy(c => (c - near).LengthSquared))
            {
                if (ports.Any(q => (q - p).Length < 500f)) continue;
                if (++tried > 900) break;
                // As a player would find it: water within ShoreLaunch's reach of land the campaign map also calls land.
                if (!NavalShore.FindLand(scene, p, 30f, out Vec3 land, out _)) continue;
                if (!NavalShore.FindWater(scene, land.AsVec2, ShoreLaunch.Reach, out spot, out _)) continue;
                stand = land;
                record($"  shore: ({land.x:F0},{land.y:F0}), {(land.AsVec2 - near).Length:F0} m from the port, water {spot.Distance:F0} m off, {spot.Depth:F1} m deep ({tried} tried of {cands.Count})");
                return true;
            }
            record($"  no shore found ({tried} tried of {cands.Count} candidates)");
            return false;
        }
    }
}
