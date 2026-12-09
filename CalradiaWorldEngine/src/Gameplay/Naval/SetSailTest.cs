using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.MissionLogics;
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
    /// play:setsail (War Sails world), at the nearest port town with a ship anchored there. Nothing in it is widened or
    /// forced: every step is one a player can take.
    /// <list type="number">
    /// <item>Docking at the port from the helm, with naval_player_ship_guard on: Ctrl+B at a shore by the port
    /// (ShoreLaunch.Launch: aboard within its reach of that shore), then Ctrl+B aboard (ShoreLaunch.GoAshore's port branch,
    /// which removes the ship in the frame the hero leaves its deck -- the sequence that crashed v1.5.7, runs
    /// 20261114_201811, 20261114_195159, 20261114_211038). Not made with the guard off: it would crash.</item>
    /// <item>The port menu's "Set sail" as native runs it (NavalTransitionCampaignBehavior.SetSail:
    /// MainParty.SetSailAtPosition(PortPosition)) from the quay: NavalAtSea boards the player onto the flagship in the
    /// water by the port (live ship, at the helm), the party at sea. The word ends there, aboard.</item>
    /// </list>
    /// Mode words, for the port lane's proofs. With either, step 2 is not run (its ship lies further from dry ground than a
    /// landing reaches, and the test does not sail it in):
    /// <list type="bullet">
    /// <item><c>dockoffline</c>: after step 1, aboard again and Ctrl+B by the port with naval_player_ship_guard=0 and
    /// naval_dock_at_port=0 set in-process: the off line for 0.1 and 0.1.1 on v1.5.7. Expected: the fleet anchored, no
    /// crash.</item>
    /// <item><c>dockguardoff</c>: LAST, aboard again and the dock with naval_player_ship_guard=0, as 0.1 and 0.1.1 shipped.
    /// On v1.5.7 that CRASHES THE GAME, so it is never part of the plain word. Record lines only, written before the dock:
    /// a result that ends there is a crash.</item>
    /// </list>
    /// </summary>
    public static class SetSailTest
    {
        private static bool _launched;

        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record)
        {
            Agent me = world.MainAgent;
            Vec2 here = LivingWorld.SceneToMap(me.Position.AsVec2);
            Settlement port = Settlement.All.Where(s => s.IsTown && s.HasPort).OrderBy(s => (s.PortPosition.ToVec2() - here).Length).FirstOrDefault();
            check(port != null, $"a port town: {port?.Name}");
            if (port == null) yield break;
            if (MobileParty.MainParty.Ships.Count == 0)
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(MBObjectManager.Instance.GetObject<ShipHull>("northern_medium_ship")));
            MobileParty.MainParty.Anchor.Settlement = port;
            Vec2 portAt = LivingWorld.MapToScene(port.PortPosition.ToVec2());
            Vec2 gateAt = LivingWorld.MapToScene(port.GatePosition.ToVec2());
            // The port's navmesh and terrain stream in around the player only: stand at its gate and refresh its ships first, as
            // play:navalplay does, then wait for the land nearest the port to be there (up to 20 s). Without this the quay is
            // searched for from wherever the player is, and a port far off has none loaded (play:setsail never passed, 11-14).
            (world.MainAgent ?? me).TeleportToPosition(new Vec3(gateAt.x, gateAt.y, world.Scene.GetTerrainHeight(gateAt, true) + 0.5f));
            NavalPortStreamer.Instance?.Refresh(port);
            Vec3 quay = Vec3.Invalid;
            for (int i = 0; i < 40 && !quay.IsValid; i++)
            {
                yield return 0.5f;
                quay = Ferry.Land(portAt, gateAt);
            }
            check(quay.IsValid, $"the quay by {port.Name}'s port");
            if (!quay.IsValid) yield break;

            bool offLine = AutoTest.Arguments.Contains("dockoffline"), guardOffAsked = AutoTest.Arguments.Contains("dockguardoff");
            bool asked = offLine || guardOffAsked;
            bool guardOn = BattleSettings.NavalPlayerShipGuard;

            // 1. Docking at the port, the guard on.
            if (!guardOn)
            {
                record("  docking: not made: naval_player_ship_guard is off, and the dock crashes v1.5.7 without it (run 20261114_211038). The mode word dockguardoff shows it.");
            }
            else
            {
                foreach (float w in LaunchByPort(world, port, record)) yield return w;
                if (_launched)
                {
                    foreach (float w in Dock(world, port, check, record, "guard on", false, false)) yield return w;
                }
                else if (asked) check(false, "docking (guard on): no launch from a shore by the port (the lines above say why), so no dock was made");
                else record("  docking (guard on): not made: no launch from a shore by the port (the lines above say why)");
            }

            if (!asked)
            {
                // 2. The port menu's Set sail, from the quay. The word ends aboard.
                me = world.MainAgent;
                me.TeleportToPosition(quay + new Vec3(0f, 0f, 0.5f));
                yield return 4f;
                int boarded = NavalAtSea.Boarded;
                MobileParty.MainParty.SetSailAtPosition(port.PortPosition);   // native's "Set sail"
                for (int i = 0; i < 20 && NavalAtSea.Boarded == boarded; i++) yield return 0.5f;
                yield return 2f;
                me = world.MainAgent;
                var ships = world.GetMissionBehavior<NavalShipsLogic>();
                var ship = ships?.AllShips.FirstOrDefault(s => !s.IsSinking && me != null && s.GetIsAgentOnShip(me));
                check(NavalAtSea.Boarded > boarded && ship != null && MobileParty.MainParty.IsCurrentlyAtSea,
                      $"set sail: {NavalAtSea.Last}; on a live ship {ship != null}, at sea {MobileParty.MainParty.IsCurrentlyAtSea}");
                if (ship != null)
                {
                    Scene scene = world.Scene;
                    float deep = WorldWater.SeaLevelAt(scene, ship.GlobalFrame.origin.AsVec2) - scene.GetTerrainHeight(ship.GlobalFrame.origin.AsVec2, true);
                    check(deep > 2.5f, $"the ship in deep water ({deep:F1} m), {(ship.GlobalFrame.origin.AsVec2 - portAt).Length:F0} m from the port");
                }
                yield return 3f;
                yield break;
            }
            record("  the port menu's Set sail is not run in a dockoffline / dockguardoff load (runs 20261114_204631 and 20261114_211038 have it)");

            // dockoffline: the off line for 0.1 and 0.1.1 on v1.5.7. Ctrl+B by the port then anchors the fleet (no ship is
            // removed), whatever the guard.
            if (offLine)
            {
                foreach (float w in LaunchByPort(world, port, record)) yield return w;
                if (_launched)
                {
                    string guardWas = BattleSettings.Raw("naval_player_ship_guard"), dockWas = BattleSettings.Raw("naval_dock_at_port");
                    record("  NEXT: Ctrl+B by the port with naval_player_ship_guard=0 and naval_dock_at_port=0, the off line for 0.1.1 on v1.5.7. If this result ends here, the game crashed on it.");
                    BattleSettings.Override("naval_player_ship_guard", "0");
                    BattleSettings.Override("naval_dock_at_port", "0");
                    foreach (float w in Dock(world, port, check, record, "off line: guard 0, naval_dock_at_port 0", false, true)) yield return w;
                    BattleSettings.Override("naval_player_ship_guard", guardWas);
                    BattleSettings.Override("naval_dock_at_port", dockWas);
                }
                else check(false, "docking (off line): no launch from a shore by the port (the lines above say why), so the off line was not tried");
            }

            // dockguardoff, LAST: as 0.1 and 0.1.1 shipped. A crash here loses nothing after it.
            if (guardOffAsked)
            {
                foreach (float w in LaunchByPort(world, port, record)) yield return w;
                if (_launched)
                {
                    string guardWas = BattleSettings.Raw("naval_player_ship_guard");
                    record("  NEXT: docking with naval_player_ship_guard=0 (naval_dock_at_port as the run has it), as 0.1 and 0.1.1 shipped. If this result ends here, the game crashed on it.");
                    BattleSettings.Override("naval_player_ship_guard", "0");
                    foreach (float w in Dock(world, port, check, record, "guard OFF in-process, as 0.1.1", true, false)) yield return w;
                    BattleSettings.Override("naval_player_ship_guard", guardWas);
                }
                else check(false, "docking (guard off): no launch from a shore by the port (the lines above say why), so the guard-off dock was not made");
            }
        }

        /// <summary>Ctrl+B at a shore by the port (ShoreLaunch.Launch), as a player standing there would: sets
        /// <see cref="_launched"/> when the party is aboard. Up to three shores are tried, further from the quay each time,
        /// when one cannot be launched from (why is recorded). The fleet's coming-round wait is capped at 0 for the call,
        /// and the line gives the time it replaced.</summary>
        private static IEnumerable<float> LaunchByPort(Mission world, Settlement port, Action<string> record)
        {
            _launched = false;
            ShoreLaunch shore = ShoreLaunch.Instance;
            Agent me = world.MainAgent;
            if (shore == null || me == null) { record("  a launch by the port: no ShoreLaunch or no player"); yield break; }
            float[] rings = { 0f, 100f, 200f };
            for (int c = 0; c < rings.Length; c++)
            {
                if (!ShoreByPort(world.Scene, port, rings[c], out Vec3 stand, record)) yield break;
                me.TeleportToPosition(stand);
                yield return 3f;
                if (!shore.CanLaunchHere(out NavalShore.Spot spot, out string why))
                {
                    record($"  Ctrl+B at that shore: cannot launch ({why})");
                    continue;
                }
                float hours = ShoreLaunch.FleetHours(spot.Map);
                string hoursWas = BattleSettings.Raw("embark_fleet_hours_max");
                BattleSettings.Override("embark_fleet_hours_max", "0");
                bool ok = shore.Launch(out string report);
                BattleSettings.Override("embark_fleet_hours_max", hoursWas);
                record($"  Ctrl+B at that shore: {ok}: {report} (the fleet's coming-round time there {hours:F2} h{(hours < 0.05f ? "" : ", capped at 0 for the call")})");
                if (!ok) continue;
                for (int i = 0; i < 20 && shore.Waiting; i++) yield return 0.5f;
                yield return 2f;
                _launched = MobileParty.MainParty.IsCurrentlyAtSea && shore.Boarded != null;
                if (!_launched) record($"  a launch by the port: not aboard (at sea {MobileParty.MainParty.IsCurrentlyAtSea}, the fleet still coming {shore.Waiting})");
                yield break;
            }
        }

        /// <summary>A shore by the port a player could launch from: dry ground on the navmesh, <paramref name="fromMetres"/>
        /// to 260 m from the port's quay, with deep water within ShoreLaunch.Reach of it; the nearest ring first (20 m
        /// apart).</summary>
        private static bool ShoreByPort(Scene scene, Settlement port, float fromMetres, out Vec3 stand, Action<string> record)
        {
            stand = Vec3.Invalid;
            Vec2 quay = PortQuays.Quay(port);
            float sea = scene.GetWaterLevel();
            int tried = 0;
            for (float r = fromMetres; r <= 260f; r += 20f)
            {
                int n = r < 1f ? 1 : Math.Max(8, (int)(2f * (float)Math.PI * r / 25f));
                for (int k = 0; k < n; k++)
                {
                    float a = k * (2f * (float)Math.PI / n);
                    Vec2 p = quay + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    float h = scene.GetTerrainHeight(p, true);
                    if (h < sea + 0.3f || h > sea + 6f) continue;
                    tried++;
                    if (!NavalShore.FindLand(scene, p, 15f, out Vec3 land, out _)) continue;
                    float off = (land.AsVec2 - quay).Length;
                    if (off < fromMetres || off > 280f) continue;
                    if (!NavalShore.FindWater(scene, land.AsVec2, ShoreLaunch.Reach, out NavalShore.Spot spot, out _)) continue;
                    stand = land;
                    record($"  a shore by the port: ({land.x:F0},{land.y:F0}), {off:F0} m from {port.Name}'s quay, water {spot.Distance:F0} m off, {spot.Depth:F1} m deep ({tried} tried)");
                    return true;
                }
            }
            record($"  no shore by the port to launch from, {fromMetres:F0} to 260 m from {port.Name}'s quay ({tried} tried)");
            return false;
        }

        /// <summary>Ctrl+B aboard by the port, from the helm, as the key does it (ShoreLaunch.GoAshore(false)); nothing is
        /// widened. <paramref name="observe"/>: the outcome is recorded, not checked (the guard-off dock: whatever happens is
        /// the answer). <paramref name="anchor"/>: the fleet is expected anchored, not docked (naval_dock_at_port off).</summary>
        private static IEnumerable<float> Dock(Mission world, Settlement port, Action<bool, string> check, Action<string> record, string arm, bool observe, bool anchor)
        {
            ShoreLaunch shore = ShoreLaunch.Instance;
            var ships = world.GetMissionBehavior<NavalShipsLogic>();
            Agent me = world.MainAgent;
            if (shore == null || ships == null || me == null) { check(false, $"docking ({arm}): ShoreLaunch and War Sails' ships in the world"); yield break; }
            MissionShip ship = ships.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
            // From the helm: the hero's ship becomes War Sails' player ship a moment after boarding (up to 10 s here). That is
            // the state a sailing player docks in, and the one the removal must not leave behind.
            for (int i = 0; i < 20 && (ship == null || ships.PlayerControlledShip != ship); i++) yield return 0.5f;
            bool helm = ship != null && ships.PlayerControlledShip == ship;
            if (observe) record($"  docking ({arm}): the ship is War Sails' player ship before docking: {helm}");
            else check(helm, $"docking ({arm}): the ship is War Sails' player ship before docking");
            float toQuay = (PortQuays.Quay(port) - me.Position.AsVec2).Length;
            bool docked = shore.GoAshore(false, out string report);
            bool right = docked && (anchor ? report.Contains("the fleet anchored there") : report.StartsWith("ashore at the port of"));
            string want = anchor ? "the fleet anchored, not docked" : "docked at the port";
            if (observe) record($"  docking ({arm}): {(right ? want : docked ? "ashore, but NOT " + want : "refused")}: {report} (the hero was {toQuay:F0} m from the quay; landing reach {ShoreLaunch.LandReach:F0} m, as shipped)");
            else check(right, $"docking ({arm}): {want}: {report} (the hero was {toQuay:F0} m from the quay; landing reach {ShoreLaunch.LandReach:F0} m, as shipped)");
            for (int i = 0; i < 10; i++) yield return 0.5f;
            MissionShip now = ships.PlayerControlledShip;
            string state = now == null ? "none" : now.IsRemoved ? "A REMOVED SHIP" : "a live ship";
            if (observe) record($"  docking ({arm}): no crash; 5 s later the game runs, War Sails' player ship: {state}");
            else check(now == null || !now.IsRemoved, $"docking ({arm}): no crash; 5 s later the game runs, War Sails' player ship: {state}");
        }
    }
}
