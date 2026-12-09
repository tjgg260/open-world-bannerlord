using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Helpers;
using NavalDLC.Missions.AI.TeamAI;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using CalradiaWorldEngine.Gameplay.Tests;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The proof that opens the naval gate: play:sail_embark, sail_cross, sail_fight, sail_saveload, sail_raft (AutoTestSail),
    /// on a module copy with sail_gate.txt for the run (NavalWorld), at the shipped pace (realpace). Every line is a hard
    /// ok or FAIL, and nothing the player does is done for them: the harbourmaster's prompt, the port screen's own view
    /// model (select, buy, confirm), the menu's Set sail, the DLC's keys through SimInput (W, A, D, its sail key, Ctrl+B, F,
    /// the fleet key). What IS arranged is set-up, and says so in its line: where the player stands before a step (a teleport
    /// to the quay), gold, men and food to buy with, an enemy brought near at sea. Two causes are scripted because nothing
    /// in a short run makes them, marked "(scripted cause)": a second enemy ship's and the last own ship's hit points; what
    /// follows from them is native. There is no forced bridge, no moved enemy alongside, no direct BoardAt or GoAshore: a step
    /// that needs one fails.
    /// </summary>
    public static class SailTest
    {
        public sealed class Hooks
        {
            public Func<Mission> World;
            public Action<Mission> SetWorld;
            public Action<bool, string> Check;
            public Action<string> Record;
            public Func<Vec2, Vec3> Ground;
            public Func<Func<bool>, List<string>, IEnumerable<float>> Drive;
            public Func<bool> Running;
            public Action<string> Shot;
        }

        private const float MaxRouteMetres = 3800f, MinDepth = 4f;
        private static Helm _helm;

        private static readonly string[] NavalSystems =
        {
            nameof(NavalWorldLogic), nameof(NavalPortStreamer), nameof(NavalPartyMirror), nameof(NavalFight), nameof(ShoreLaunch), nameof(Portage), nameof(RiverShips), nameof(Ferry),
            nameof(NavalBlockade), nameof(ShipBoardPrompt), nameof(FishingFleets), nameof(SeaWeather), nameof(CoastalRaids), nameof(PortLife), nameof(CoastWrecks), nameof(RoadFerry),
            nameof(NavalAtSea), nameof(SeaBattlesShown), nameof(SeaRaids), nameof(SeaRaiderCamps), nameof(Harbour),
        };

        // ---------------------------------------------------------------- the words

        public static IEnumerable<float> Embark(Hooks h)
        {
            if (!Start(h)) yield break;
            foreach (float w in ToSea(h)) yield return w;
            MissionShip ship = Aboard(h);
            if (!AtSeaAboard(h, ship, "after Set sail")) yield break;
            Scene scene = h.World().Scene;
            Agent me = h.World().MainAgent;
            h.Check(ship.ShipControllerMachine?.PilotAgent == me && ship.IsPlayerControlled, $"at the helm: pilot {(ship.ShipControllerMachine?.PilotAgent == me ? "the hero" : "not the hero")}, controller {ship.Controller?.ControllerType}");
            var view = h.World().MissionBehaviors.OfType<NavalDLC.View.MissionViews.MissionShipControlView>().FirstOrDefault();
            h.Check(view?.ControllerMachine != null, "the DLC's steering view has the helm");

            // No walk back in: 15 s on the berth in reach of the town (the old bug: the walk-in cancelled Set sail).
            yield return 15f;
            h.Check(MobileParty.MainParty.IsCurrentlyAtSea && MobileParty.MainParty.CurrentSettlement == null && Settlement.CurrentSettlement == null,
                    $"15 s later still at sea, in no settlement ({MobileParty.MainParty.CurrentSettlement?.Name})");

            // The fleet screen at sea.
            InputKey fleet = HotKeyManager.GetCategory("GenericCampaignPanelsGameKeyCategory")?.GetGameKey(45)?.KeyboardKey?.InputKey ?? InputKey.U;
            int opened = NavalAtSea.FleetOpened;
            _helm.Sim.Press(fleet, 2);
            GameStateManager gsm = Game.Current.GameStateManager;
            for (int i = 0; i < 12 && !(gsm.ActiveState is PortState); i++) yield return 0.5f;
            PortState port = gsm.ActiveState as PortState;
            h.Check(port != null && port.PortScreenMode == PortScreenModes.Manage && NavalAtSea.FleetOpened == opened + 1, $"the fleet key ({fleet}) at sea: {gsm.ActiveState?.GetType().Name} {port?.PortScreenMode}");
            if (port != null)
            {
                yield return 2f;
                object vm = PortDriver.Vm();
                h.Check(vm != null, "the fleet screen's view model");
                if (vm != null) PortDriver.Call(vm, "ExecuteCancelWithoutInquiry");
                else gsm.PopState();
            }
            for (int i = 0; i < 20 && !h.Running(); i++) yield return 0.5f;
            yield return 1f;
            ship = Aboard(h);
            h.Check(h.Running() && ship != null && ship.IsPlayerControlled, $"back from the fleet screen, still at the helm of a live ship ({ship?.ShipOrigin?.Name})");
            if (ship == null) yield break;

            // Out of port on the DLC's own keys: the sail key, W, A, D.
            foreach (float w in SetSails(h, ship)) yield return w;
            Vec2 from = ship.GlobalFrame.origin.AsVec2;
            if (!ClearHeading(scene, from, null, out Vec2 outward)) { h.Check(false, $"open water to leave the port by, from ({from.x:F0},{from.y:F0})"); yield break; }
            float t0 = h.World().CurrentTime, top = 0f;
            while (h.World().CurrentTime - t0 < 50f && (ship.GlobalFrame.origin.AsVec2 - from).Length < 150f)
            {
                _helm.Row(true);
                _helm.Steer(ship, ship.GlobalFrame.origin.AsVec2 + outward * 300f);
                top = Math.Max(top, ship.Physics.LinearVelocity.Length);
                yield return 0.25f;
            }
            h.Check((ship.GlobalFrame.origin.AsVec2 - from).Length >= 150f, $"left the port under oars and sail: {(ship.GlobalFrame.origin.AsVec2 - from).Length:F0} m in {h.World().CurrentTime - t0:F0} s, top {top:F1} m/s");
            h.Record($"  {NavalWorldLogic.Waterline(ship)}");

            // Sail alone at the world's real wind.
            Vec2 wind = scene.GetGlobalWindVelocity();
            h.Check(wind.Length >= 0.5f && World.WeatherWind.Force == null, $"a wind nobody forced: {wind.Length:F1} m/s ({World.WeatherWind.Report}; campaign wave strength {NavalWorld.CampaignWaveStrength:F2})");
            Vec2 at = ship.GlobalFrame.origin.AsVec2;
            if (!ClearHeading(scene, at, wind, out Vec2 reach)) { h.Check(false, $"open water to reach across the wind, from ({at.x:F0},{at.y:F0})"); yield break; }
            // Round onto the reach with the oars, then the oars stop.
            t0 = h.World().CurrentTime;
            while (h.World().CurrentTime - t0 < 25f && Vec2.DotProduct(ship.GlobalFrame.rotation.f.AsVec2.Normalized(), reach) < 0.95f)
            {
                _helm.Row(true);
                _helm.Steer(ship, ship.GlobalFrame.origin.AsVec2 + reach * 300f);
                yield return 0.25f;
            }
            _helm.Row(false);
            _helm.Rudder(0);
            yield return 15f;
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < 40; i++)
            {
                _helm.Steer(ship, ship.GlobalFrame.origin.AsVec2 + reach * 300f);
                sum += ship.Physics.LinearVelocity.Length;
                n++;
                yield return 0.5f;
            }
            float speed = sum / Math.Max(1, n), need = Math.Max(0.8f, 0.1f * wind.Length);
            h.Shot?.Invoke("sail_embark_under_sail");
            h.Check(speed >= need, $"under sail alone: {speed:F1} m/s for 20 s (need {need:F1}) in a {wind.Length:F1} m/s wind, {Math.Acos(MBMath.ClampFloat(Vec2.DotProduct(reach, wind.Normalized()), -1f, 1f)) * 180f / Math.PI:F0} deg off it; sail setting {ship.SailTargetSetting:F2}");
            h.Check(CampaignTicker.TestWorstWallMs < 2000f, $"worst frame since the screen closed {CampaignTicker.TestWorstWallMs:F0} ms");
            End(h);
        }

        public static IEnumerable<float> Cross(Hooks h)
        {
            if (!Start(h)) yield break;
            foreach (float w in ToSea(h)) yield return w;
            MissionShip ship = Aboard(h);
            if (!AtSeaAboard(h, ship, "before the crossing")) yield break;
            MobileParty mp = MobileParty.MainParty;
            Scene scene = h.World().Scene;
            Vec2 start = ship.GlobalFrame.origin.AsVec2;

            // The next port by water: the nearest port towns, by the length of a route over deep water.
            Settlement target = null;
            List<Vec2> route = null;
            float length = float.MaxValue;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (Settlement s in Settlement.All.Where(s => s.IsTown && s.HasPort && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(mp.MapFaction))
                         .OrderBy(s => (PortQuays.Quay(s) - start).Length).Where(s => (PortQuays.Quay(s) - start).Length > 500f).Take(5))
            {
                if ((PortQuays.Quay(s) - start).Length > MaxRouteMetres || !PortQuays.Berth(scene, s, out Vec2 berth, out _, out _)) continue;
                List<Vec2> r = Route(scene, start, berth);
                if (r == null) { h.Record($"  no water route to {s.Name} ({(PortQuays.Quay(s) - start).Length:F0} m off)"); continue; }
                float len = 0f;
                for (int i = 1; i < r.Count; i++) len += (r[i] - r[i - 1]).Length;
                h.Record($"  route to {s.Name}: {len:F0} m, {r.Count} waypoints");
                if (len < length) { length = len; route = r; target = s; }
            }
            h.Check(route != null && length <= MaxRouteMetres, $"a second port within {MaxRouteMetres:F0} m by water: {target?.Name}, {length:F0} m (routes planned in {sw.ElapsedMilliseconds} ms)");
            if (route == null) yield break;

            int men = mp.MemberRoster.TotalManCount, ships = mp.Ships.Count, gold = Hero.MainHero.Gold;
            Ship flag = ship.ShipOrigin as Ship;
            float foodAtSea = mp.FoodChange;
            foreach (float w in SetSails(h, ship)) yield return w;

            // Under way, as a player would be: oars and sail, the rudder on the next point.
            float t0 = h.World().CurrentTime, budget = Math.Max(240f, length / 2.5f), nextLog = t0 + 20f, stuck = 0f;
            int next = 1;
            bool landed = false, entered = false;
            while (h.World().CurrentTime - t0 < budget && next < route.Count)
            {
                ship = Aboard(h) ?? ship;
                Vec2 here = ship.GlobalFrame.origin.AsVec2;
                if ((route[next] - here).Length < 60f) { next++; continue; }
                _helm.Row(true);
                _helm.Steer(ship, route[next]);
                float v = ship.Physics.LinearVelocity.Length;
                stuck = v < 0.3f ? stuck + 0.25f : 0f;
                if (stuck > 40f) break;
                entered |= mp.CurrentSettlement != null || !mp.IsCurrentlyAtSea;
                if (h.World().CurrentTime > nextLog)
                {
                    nextLog = h.World().CurrentTime + 20f;
                    h.Record($"  t+{h.World().CurrentTime - t0:F0} s: point {next}/{route.Count - 1}, {(route[route.Count - 1] - here).Length:F0} m left, {v:F1} m/s, wind {scene.GetGlobalWindVelocity().Length:F1}, depth {WorldWater.DepthAt(scene, here):F0}, map position on land {mp.Position.IsOnLand}");
                }
                yield return 0.25f;
            }
            h.Check(next >= route.Count, $"crossed to {target.Name}'s berth: {next}/{route.Count - 1} points in {h.World().CurrentTime - t0:F0} s of {budget:F0} ({(stuck > 40f ? "stuck: under 0.3 m/s for 40 s" : "under way")})");
            h.Check(!entered, "never in a settlement, nor put ashore, on the way");
            if (next < route.Count) { _helm.Row(false); yield break; }

            // In to the quay until there is ground in reach, then ashore on the player's own key.
            ShoreLaunch shore = ShoreLaunch.Instance;
            Vec2 quay = PortQuays.Quay(target);
            string why = "";
            t0 = h.World().CurrentTime;
            while (h.World().CurrentTime - t0 < 90f && !shore.CanLandHere(out _, out _, out _, out why))
            {
                _helm.Steer(ship, quay);
                _helm.Row(WorldWater.DepthAt(scene, ship.GlobalFrame.origin.AsVec2 + ship.GlobalFrame.rotation.f.AsVec2.Normalized() * 30f) > 2f);
                yield return 0.25f;
            }
            _helm.Row(false);
            _helm.Rudder(0);
            h.Check(shore.CanLandHere(out _, out _, out _, out why), $"ground in reach by {target.Name}'s quay after {h.World().CurrentTime - t0:F0} s ({why}), {(ship.GlobalFrame.origin.AsVec2 - quay).Length:F0} m from it");
            foodAtSea = mp.FoodChange;
            int landings = shore.Landings;
            _helm.Sim.Press(InputKey.LeftControl, 6);
            _helm.Sim.Press(InputKey.B, 2);
            for (int i = 0; i < 12 && shore.Landings == landings; i++) yield return 0.5f;
            landed = shore.Landings == landings + 1;
            h.Check(landed && !mp.IsCurrentlyAtSea, $"Ctrl+B: {shore.LastReport}");
            if (!landed) yield break;
            yield return 3f;

            // The party on land, whole.
            Agent me = h.World().MainAgent;
            var face = PathFaceRecord.NullFaceRecord;
            if (me != null) scene.GetNavMeshFaceIndex(ref face, me.Position, true);
            h.Check(me != null && me.IsActive() && face.IsValid() && !me.IsInWater(), $"the hero on the navmesh, not in the water ({me?.Position.x:F0},{me?.Position.y:F0})");
            h.Check(mp.Anchor.IsAtSettlement(target), $"the fleet docked at {target.Name} (anchor {mp.Anchor.Settlement?.Name})");
            h.Check(mp.MemberRoster.TotalManCount == men && mp.Ships.Count == ships && Hero.MainHero.Gold >= gold && (flag == null || mp.Ships.Contains(flag)),
                    $"the party whole: {mp.MemberRoster.TotalManCount} men (of {men}), {mp.Ships.Count} ships (of {ships}), gold {Hero.MainHero.Gold} (was {gold})");
            h.Check(mp.Position.IsOnLand && (LivingWorld.MapToScene(mp.Position.ToVec2()) - me.Position.AsVec2).Length < 30f, $"its map position follows the hero on land ({(LivingWorld.MapToScene(mp.Position.ToVec2()) - me.Position.AsVec2).Length:F1} m off)");
            float foodAshore = mp.FoodChange;
            h.Check(foodAtSea < 0f && foodAshore < 0f && Math.Abs(foodAtSea) < Math.Abs(foodAshore) + 1e-4f, $"food: {foodAtSea:F2} a day at sea, {foodAshore:F2} ashore (War Sails eats 20% less at sea); {mp.Food:F0} in hand");
            for (int i = 0; i < 6 && NavalPortStreamer.Instance?.All.Any(m => m.Port == target && m.PlayerFleet) != true; i++) yield return 1f;
            var moored = NavalPortStreamer.Instance?.All.FirstOrDefault(m => m.Port == target && m.PlayerFleet);
            h.Check(moored != null, $"the ship moored at the port as a visual ship ({moored?.Ship?.Name})");
            if (moored?.Entity != null && (moored.Entity.GlobalPosition.AsVec2 - me.Position.AsVec2).Length < ShipBoardPrompt.MooredRange)
            {
                yield return 1f;
                string prompt = ShipBoardPrompt.Instance?.Current;
                h.Check(prompt != null && prompt.StartsWith("Board"), $"\"[F] {prompt}\" within {(moored.Entity.GlobalPosition.AsVec2 - me.Position.AsVec2).Length:F0} m of the moored ship");
            }
            // The port's menu knows the fleet is here.
            foreach (float w in PortMenu(h, target)) yield return w;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == "port_menu")
            {
                bool can = Menus.NativeMenuOption.Available(menu, "sail_option", out string no);
                h.Check(can, $"its port menu offers Set sail ({no})");
                Menus.NativeMenuOption.Run(menu, "leave_option", out _);
                yield return 2f;
            }
            End(h);
        }

        public static IEnumerable<float> Fight(Hooks h)
        {
            if (!Start(h)) yield break;
            foreach (float w in ToSea(h)) yield return w;
            MissionShip ship = Aboard(h);
            if (!AtSeaAboard(h, ship, "before the fight")) yield break;
            Mission world = h.World();
            var fight = world.GetMissionBehavior<NavalFight>();
            var battles = world.GetMissionBehavior<OpenWorldBattles>();
            Mission.MissionTeamAITypeEnum aiBefore = world.MissionTeamAIType;
            Team enemyBefore = world.PlayerEnemyTeam;
            MobileParty mp = MobileParty.MainParty;
            Agent me = world.MainAgent;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            h.Record("  set-up: the hero cannot die in this run (the fight's flow is the test, not its odds)");
            if (mp.MemberRoster.TotalHealthyCount < 60) mp.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 60 - mp.MemberRoster.TotalHealthyCount);

            // Set-up: a hostile party at sea, cut to a small fleet, brought near and held there.
            Vec2 at = ship.GlobalFrame.origin.AsVec2;
            Vec2 fwd = ship.GlobalFrame.rotation.f.AsVec2.Normalized();
            var atSea = MobileParty.All.Where(p => p.IsActive && p != mp && p.IsCurrentlyAtSea && p.MapEvent == null && p.Ships.Count > 0 && p.MemberRoster.TotalHealthyCount > 4 && p.Army == null)
                .OrderBy(p => (LivingWorld.MapToScene(p.Position.ToVec2()) - at).LengthSquared).ToList();
            MobileParty enemy = atSea.FirstOrDefault(p => p.IsBandit) ?? atSea.FirstOrDefault(p => p.MapFaction != null && p.MapFaction.IsAtWarWith(mp.MapFaction)) ?? atSea.FirstOrDefault();
            if (enemy == null) { h.Check(false, "a party at sea with ships to fight"); yield break; }
            if (!enemy.MapFaction.IsAtWarWith(mp.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(Clan.PlayerClan, enemy.MapFaction);
                h.Record($"  set-up: the player's clan declared war on {enemy.MapFaction.Name} (no party at war at sea)");
            }
            int excess = enemy.MemberRoster.TotalHealthyCount - 16;
            foreach (TroopRosterElement e in enemy.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
            {
                if (excess <= 0) break;
                int take = Math.Min(excess, e.Number - e.WoundedNumber);
                if (take <= 0) continue;
                enemy.MemberRoster.AddToCounts(e.Character, -take);
                excess -= take;
            }
            if (enemy.Ships.Count < 2) ChangeShipOwnerAction.ApplyByProduction(enemy.Party, new Ship(enemy.Ships[0].ShipHull));
            if (!NavalSpikeTest.FindSea(world.Scene, at + fwd * 180f, out Vec2 sea, out _, 500f)) sea = at + fwd * 180f;
            enemy.Position = new CampaignVec2(LivingWorld.SceneToMap(sea), false);
            enemy.SetMoveModeHold();
            h.Record($"  set-up: {enemy.Name} ({enemy.MapFaction?.Name}), {enemy.MemberRoster.TotalHealthyCount} men, {enemy.Ships.Count} ships, brought to ({sea.x:F0},{sea.y:F0}), {(sea - at).Length:F0} m ahead");

            // The player starts it: the prompt, on the use key.
            ShipBoardPrompt prompt = ShipBoardPrompt.Instance;
            for (int i = 0; i < 24 && prompt?.Current?.StartsWith("Engage") != true; i++) yield return 0.5f;
            h.Check(prompt?.Current?.StartsWith("Engage") == true, $"the prompt in range of the shown fleet: \"[F] {prompt?.Current}\" ({NavalPartyMirror.Instance?.Live} fleets shown)");
            if (prompt?.Current?.StartsWith("Engage") != true) yield break;
            InputKey use = HotKeyManager.GetCategory("CombatHotKeyCategory")?.GetGameKey(13)?.KeyboardKey?.InputKey ?? InputKey.F;
            _helm.Sim.Press(use, 2);
            for (int i = 0; i < 40 && !fight.Active; i++) yield return 0.5f;
            MapEvent ev = mp.MapEvent;
            h.Check(fight.Active && ev != null && ev.IsNavalMapEvent && fight.Event == ev, $"[F]: a naval MapEvent, fought in the world ({ev?.EventType}, fights {fight.Fights}; {ShipBoardPrompt.Last})");
            if (!fight.Active) yield break;
            float t0 = world.CurrentTime;
            yield return 1f;
            ship = fight.PlayerShip;
            me = world.MainAgent;
            h.Check(ship?.ShipControllerMachine?.PilotAgent == me, "still at the helm after [F] (native's use key also lets go of a machine)");
            GameState top = Game.Current.GameStateManager.ActiveState;
            h.Check(top is MissionState ms && ms.CurrentMission == world && Mission.Current == world, $"no new mission state ({top?.GetType().Name})");
            h.Check(world.IsNavalBattle && world.PlayerEnemyTeam == battles.EnemyTeam && world.PlayerTeam.TeamAI is TeamAINavalComponent && battles.EnemyTeam.TeamAI is TeamAINavalComponent,
                    $"the teams set as a naval battle ({world.MissionTeamAIType})");
            BattleSideEnum mine = fight.PlayerSide, theirs = mine.GetOppositeSide();
            int mineShips = fight.ShipsOf(mine).Count(), theirShips = fight.ShipsOf(theirs).Count();
            h.Check(mineShips >= 1 && theirShips >= 2 && fight.OnDeck(mine) > 0 && fight.OnDeck(theirs) > 0, $"ships {mineShips} vs {theirShips}, on deck {fight.OnDeck(mine)} vs {fight.OnDeck(theirs)}");
            foreach (string r in fight.Report()) h.Record("    " + r);

            // Closing and boarding by the player's own orders. No forced bridge.
            foreach (float w in SetSails(h, ship)) yield return w;
            bool ordered = false;
            while (world.CurrentTime - t0 < 150f && fight.Active && fight.BridgesConnected == 0)
            {
                MissionShip foe = fight.ShipsOf(theirs).Where(s => !s.IsSinking).OrderBy(s => (s.GlobalFrame.origin - ship.GlobalFrame.origin).Length).FirstOrDefault();
                if (foe == null) break;
                float d = (foe.GlobalFrame.origin - ship.GlobalFrame.origin).AsVec2.Length;
                _helm.Row(d > 35f);
                _helm.Steer(ship, foe.GlobalFrame.origin.AsVec2);
                if (!ordered && prompt?.Current?.StartsWith("Board") == true)
                {
                    _helm.Sim.Press(use, 2);
                    ordered = true;
                    h.Record($"  [F] {prompt.Current}, {d:F0} m off, t+{world.CurrentTime - t0:F0} s");
                }
                yield return 0.25f;
            }
            _helm.Row(false);
            _helm.Rudder(0);
            h.Check(ordered, $"the player's boarding order on the prompt ({ShipBoardPrompt.Last})");
            h.Check(fight.BridgesConnected > 0, $"a bridge down from the boarding, nothing forced: {fight.BridgesConnected} bridges, t+{world.CurrentTime - t0:F0} s, {fight.BoardingOrders} boarding orders");

            // A second enemy ship goes down: the hit points are scripted, the sinking and all after it native.
            MissionShip sunk = fight.ShipsOf(theirs).Where(s => !s.IsSinking && !s.GetIsConnected()).OrderByDescending(s => (s.GlobalFrame.origin - ship.GlobalFrame.origin).Length).FirstOrDefault();
            Ship sunkOrigin = sunk?.ShipOrigin as Ship;
            int enemyShips = enemy.Ships.Count;
            if (sunk != null)
            {
                sunk.DealDamage(sunk.MaxHealth * 5f, null, out _, out _, out _, out _);   // (well over: the campaign model reduces what it is given)
                yield return 1f;
                h.Check(sunk.IsSinking && (sunkOrigin == null || !enemy.Ships.Contains(sunkOrigin)), $"(scripted cause) {sunk.ShipOrigin?.Name} holed: sinking {sunk.IsSinking}, out of the party's ships {sunkOrigin == null || !enemy.Ships.Contains(sunkOrigin)} ({enemy.Ships.Count} of {enemyShips})");
            }
            else h.Check(false, "a second enemy ship, not connected, to sink");

            // To the end.
            float nextLog = world.CurrentTime + 15f;
            while (fight.Active && world.CurrentTime - t0 < 300f)
            {
                if (world.CurrentTime > nextLog)
                {
                    nextLog = world.CurrentTime + 15f;
                    h.Record($"  t+{world.CurrentTime - t0:F0} s: on deck {fight.OnDeck(mine)} vs {fight.OnDeck(theirs)}, below {fight.BelowDeck(mine)} vs {fight.BelowDeck(theirs)}, {fight.Killed} killed {fight.Wounded} wounded, {fight.ShipsSunk} sunk");
                }
                yield return 1f;
            }
            h.Check(!fight.Active && fight.LastOutcome.StartsWith("victory at sea"), $"fought to the end, t+{world.CurrentTime - t0:F0} s: {fight.LastOutcome}");
            h.Check(fight.Killed + fight.Wounded > 0, $"casualties reported to the MapEvent: {fight.Killed} killed, {fight.Wounded} wounded, {fight.Routed} routed; {fight.CapturedShips} ships taken");
            h.Check(sunk == null || sunk.IsSunk || fight.ShipsSunk > 0 || sunk.IsSinking, $"the holed ship went down ({fight.ShipsSunk} ShipSunk events; state {sunk?.Physics.NavalSinkingState})");

            // The aftermath as a player meets it: the encounter menu, loot, prisoners, the ship loot screen on its own buttons.
            int shipsBefore = mp.Ships.Count;
            var seen = new List<string>();
            for (int round = 0; round < 8; round++)
            {
                if (Game.Current.GameStateManager.ActiveState is PortState)
                {
                    seen.Add("ship loot screen");
                    yield return 2f;
                    object vm = PortDriver.Vm();
                    if (vm != null)
                    {
                        int took = PortDriver.TakeAllLeft(vm);
                        h.Record($"  the ship loot screen: {took} ships taken on its own buttons");
                        PortDriver.Call(vm, "ExecuteConfirm");
                    }
                    else h.Check(false, "the ship loot screen's view model");
                    yield return 2f;
                    continue;
                }
                foreach (float w in h.Drive(() => Game.Current.GameStateManager.ActiveState is PortState ||
                                                  PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen))
                    yield return w;
                if (!(Game.Current.GameStateManager.ActiveState is PortState)) break;
            }
            foreach (string s in seen) h.Record("  " + s);
            h.Check(seen.Any(s => s.StartsWith("menu encounter")), "the encounter menu took the result");
            h.Check(seen.Contains("ship loot screen") && mp.Ships.Count > shipsBefore, $"loot: the ship loot screen opened, the fleet {shipsBefore} -> {mp.Ships.Count} ships");
            h.Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && h.Running(), $"back in the world (encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            h.Check(world.MissionTeamAIType == aiBefore && world.PlayerEnemyTeam == enemyBefore && !(world.PlayerTeam.TeamAI is TeamAINavalComponent), "the teams as before the fight");
            for (int i = 0; i < 12 && Aboard(h) == null; i++) yield return 1f;
            ship = Aboard(h);
            h.Check(mp.IsCurrentlyAtSea && ship != null, $"still at sea, aboard ({ship?.ShipOrigin?.Name}, {mp.Ships.Count} ships)");
            // The fight's other ships go, out of sight or after a minute.
            var shipsLogic = world.GetMissionBehavior<NavalShipsLogic>();
            for (int i = 0; i < 70 && shipsLogic.AllShips.Count > 1 + (NavalPartyMirror.Instance?.Live ?? 0); i++) yield return 1f;
            h.Check(shipsLogic.AllShips.Count <= 1 + (NavalPartyMirror.Instance?.Live ?? 0), $"the fight's other ships taken away: {shipsLogic.AllShips.Count} ships left in the world");
            world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
            End(h);
        }

        public static IEnumerable<float> SaveLoad(Hooks h)
        {
            if (!Start(h)) yield break;
            foreach (float w in ToSea(h)) yield return w;
            MissionShip ship = Aboard(h);
            if (!AtSeaAboard(h, ship, "before the save")) yield break;
            Scene scene = h.World().Scene;
            // Out to open water first, under way, as a player saves on a voyage.
            foreach (float w in SetSails(h, ship)) yield return w;
            Vec2 from = ship.GlobalFrame.origin.AsVec2;
            if (ClearHeading(scene, from, null, out Vec2 outward))
            {
                float t = h.World().CurrentTime;
                while (h.World().CurrentTime - t < 40f && (ship.GlobalFrame.origin.AsVec2 - from).Length < 200f)
                {
                    _helm.Row(true);
                    _helm.Steer(ship, ship.GlobalFrame.origin.AsVec2 + outward * 300f);
                    yield return 0.25f;
                }
            }
            _helm.Row(false);
            _helm.Rudder(0);
            yield return 2f;
            MobileParty mp = MobileParty.MainParty;
            Vec2 savedAt = ship.GlobalFrame.origin.AsVec2, savedHeading = ship.GlobalFrame.rotation.f.AsVec2.Normalized();
            int men = mp.MemberRoster.TotalManCount, ships = mp.Ships.Count, gold = Hero.MainHero.Gold;
            string flagName = (ship.ShipOrigin as Ship)?.Name?.ToString();
            string name = "cwe_test_sea_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            h.Check(SaveService.Blocker() == null, $"a save allowed at the helm ({SaveService.Blocker() ?? "nothing in the way"})");
            h.Check(SaveService.SaveAs(name), $"save as {name} at ({savedAt.x:F0},{savedAt.y:F0}), {WorldWater.DepthAt(scene, savedAt):F0} m deep");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            h.Check(MBSaveLoad.IsSaveGameFileExists(name), "saved");

            GameplayPatches.AllowEndOpenWorld = true;
            h.Record("  ending the game (to the main menu)");
            Mission old = h.World();
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            h.Check(Game.Current == null, "back at the main menu");
            var loaded = MBSaveLoad.LoadSaveGameData(name);
            h.Check(loaded != null && loaded.Successful, $"loaded {name}");
            if (loaded == null || !loaded.Successful) yield break;
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));

            // Back in the world: on deck, not on the sea floor.
            Mission world = null;
            bool sawFloor = false;
            float lowest = float.MaxValue;
            for (int i = 0; i < 400; i++)
            {
                world = OpenWorldCampaignContext.Current?.Mission;
                if (world != null && world != old && world.Scene != null)
                {
                    Agent a = world.MainAgent;
                    if (a != null && a.IsActive())
                    {
                        float over = a.Position.z - world.Scene.GetWaterLevel();
                        lowest = Math.Min(lowest, over);
                        if (over < -3f) sawFloor = true;
                    }
                    if (a != null && world.CurrentTime > 10f) break;
                }
                yield return 0.5f;
            }
            if (world != null && world != old) h.SetWorld(world);
            for (int i = 0; i < 20; i++) yield return 0.5f;
            h.Check(world != null && world != old && SaveWorldReopened(), $"the world opened again after the load ({OpenWorldSaveBehavior.Reopened} reopens)");
            if (world == null || world == old) yield break;
            _helm = new Helm();   // (the input manager was put back by the game's end, or the same; a key held is let go)
            h.Check(!sawFloor, $"the hero never under the sea: lowest {lowest:F1} m over the sea level; {NavalAtSea.LastHeroSpawn}");
            mp = MobileParty.MainParty;
            ship = Aboard(h);
            h.Check(mp.IsCurrentlyAtSea && ship != null && ship.ShipControllerMachine?.PilotAgent == world.MainAgent, $"at sea, on a live ship, at the helm ({ship?.ShipOrigin?.Name}, the flagship was {flagName})");
            if (ship == null) yield break;
            h.Check((ship.GlobalFrame.origin.AsVec2 - savedAt).Length < 40f, $"in the same place: {(ship.GlobalFrame.origin.AsVec2 - savedAt).Length:F0} m from the saved ship");
            h.Check(Vec2.DotProduct(ship.GlobalFrame.rotation.f.AsVec2.Normalized(), savedHeading) > 0.85f, $"on the same heading: cosine {Vec2.DotProduct(ship.GlobalFrame.rotation.f.AsVec2.Normalized(), savedHeading):F2}");
            h.Check(mp.MemberRoster.TotalManCount == men && mp.Ships.Count == ships && Hero.MainHero.Gold == gold, $"the party whole: {mp.MemberRoster.TotalManCount} of {men} men, {mp.Ships.Count} of {ships} ships, gold {Hero.MainHero.Gold} (was {gold})");
            h.Check(mp.CurrentSettlement == null && Campaign.Current.CurrentMenuContext == null && PlayerEncounter.Current == null, "no settlement, menu or encounter after the load");
            // She answers the helm.
            float t1 = world.CurrentTime;
            Vec2 was = ship.GlobalFrame.origin.AsVec2;
            float top = 0f;
            while (world.CurrentTime - t1 < 20f)
            {
                _helm.Row(true);
                top = Math.Max(top, ship.Physics.LinearVelocity.Length);
                yield return 0.25f;
            }
            _helm.Row(false);
            h.Check(top >= 1f && (ship.GlobalFrame.origin.AsVec2 - was).Length > 5f, $"she answers the oars after the load: top {top:F1} m/s, {(ship.GlobalFrame.origin.AsVec2 - was).Length:F0} m in 20 s");
            h.Check(MBSaveLoad.DeleteSaveGame(name) && !MBSaveLoad.IsSaveGameFileExists(name), $"test save {name} deleted");
            mp.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            End(h);
        }

        /// <summary>The fleet screen discards the ship under the player, on its own buttons: the flagship comes alongside, the player
        /// and a crew aboard her, the old hull gone. A second ship is set-up.</summary>
        public static IEnumerable<float> Discard(Hooks h)
        {
            if (!Start(h)) yield break;
            foreach (float w in ToSea(h)) yield return w;
            MissionShip ship = Aboard(h);
            if (!AtSeaAboard(h, ship, "before the fleet screen")) yield break;
            MobileParty mp = MobileParty.MainParty;
            Ship current = ship.ShipOrigin as Ship;
            if (mp.Ships.Count < 2) ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(current.ShipHull));
            h.Record($"  set-up: {mp.Ships.Count} ships; under the player {current.Name}");
            int men = mp.MemberRoster.TotalManCount, ships = mp.Ships.Count, swapped = NavalAtSea.ShipsSwapped;
            InputKey fleet = HotKeyManager.GetCategory("GenericCampaignPanelsGameKeyCategory")?.GetGameKey(45)?.KeyboardKey?.InputKey ?? InputKey.U;
            _helm.Sim.Press(fleet, 2);
            GameStateManager gsm = Game.Current.GameStateManager;
            for (int i = 0; i < 12 && (!(gsm.ActiveState is PortState) || PortDriver.Vm() == null); i++) yield return 0.5f;
            object vm = PortDriver.Vm();
            h.Check(vm != null, $"the fleet screen ({gsm.ActiveState?.GetType().Name})");
            if (vm == null) yield break;
            yield return 2f;
            bool selected = PortDriver.Select(vm, current);
            h.Check(selected, $"{current.Name} selected on the screen");
            if (!selected) yield break;
            PortDriver.Call(vm, "ExecuteSell");
            yield return 0.5f;
            PortDriver.Call(vm, "ExecuteConfirm");
            for (int i = 0; i < 20 && !h.Running(); i++) yield return 0.5f;
            h.Check(!mp.Ships.Contains(current) && mp.Ships.Count == ships - 1, $"discarded on the screen: {mp.Ships.Count} ships left (of {ships})");
            for (int i = 0; i < 16 && NavalAtSea.ShipsSwapped == swapped; i++) yield return 0.5f;
            yield return 3f;
            MissionShip now = Aboard(h);
            Mission world = h.World();
            h.Check(NavalAtSea.ShipsSwapped == swapped + 1 && now != null && now != ship && now.ShipOrigin is Ship o && mp.Ships.Contains(o), $"aboard the flagship: {NavalAtSea.Last}");
            h.Check(now != null && now.ShipControllerMachine?.PilotAgent == world.MainAgent, "at her helm");
            h.Check(!world.GetMissionBehavior<NavalShipsLogic>().AllShips.Contains(ship), "the old hull gone from the world");
            h.Check(mp.IsCurrentlyAtSea && mp.MemberRoster.TotalManCount == men && !mp.IsInRaftState, $"at sea, no raft, the party whole: {mp.MemberRoster.TotalManCount} of {men}");
            End(h);
        }

        private static bool SaveWorldReopened() => OpenWorldSaveBehavior.Reopened >= 1;

        public static IEnumerable<float> Raft(Hooks h)
        {
            if (!Start(h)) yield break;
            foreach (float w in ToSea(h)) yield return w;
            MissionShip ship = Aboard(h);
            if (!AtSeaAboard(h, ship, "before the ship goes down")) yield break;
            MobileParty mp = MobileParty.MainParty;
            Mission world = h.World();
            int men = mp.MemberRoster.TotalManCount;
            // Ships but this one go first (set-up): the state is for the last ship.
            foreach (Ship other in mp.Ships.Where(s => s != ship.ShipOrigin as Ship).ToList()) DestroyShipAction.ApplyByDiscard(other);
            ship.DealDamage(ship.MaxHealth * 5f, null, out _, out _, out _, out _);   // (well over: the campaign model reduces what it is given)
            h.Record("  (scripted cause) the last ship's hit points gone");
            for (int i = 0; i < 10 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "player_raft_state"; i++) yield return 0.5f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            h.Check(mp.Ships.Count == 0 && mp.IsInRaftState, $"no ship left, the party in native's raft state ({mp.Ships.Count} ships, raft {mp.IsInRaftState}, sinking {ship.IsSinking})");
            h.Check(menu?.GameMenu?.StringId == "player_raft_state" && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null, $"native's raft menu over the world ({menu?.GameMenu?.StringId})");
            if (menu?.GameMenu?.StringId != "player_raft_state") yield break;
            yield return 3f;
            h.Check(NavalFlags.Adrift, "the party's position left to the drift (the player's no longer written)");
            h.Check(Menus.NativeMenuOption.Run(menu, "continue", out string why), $"Continue ({why})");
            for (int i = 0; i < 10 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "player_raft_state_wait"; i++) yield return 0.5f;
            h.Check(Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "player_raft_state_wait", $"\"stranded at sea\" ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
            float wait = NavalAtSea.RaftSeconds + 15f;
            for (float t = 0f; t < wait && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "player_raft_state_end"; t += 0.5f) yield return 0.5f;
            menu = Campaign.Current.CurrentMenuContext;
            h.Check(menu?.GameMenu?.StringId == "player_raft_state_end", $"\"washed ashore\" within {wait:F0} s ({menu?.GameMenu?.StringId}; {NavalAtSea.LastRaft})");
            if (menu?.GameMenu?.StringId != "player_raft_state_end") yield break;
            h.Check(Menus.NativeMenuOption.Run(menu, "continue", out why), $"Continue ({why})");
            for (int i = 0; i < 10 && Campaign.Current.CurrentMenuContext != null; i++) yield return 0.5f;
            yield return 2f;
            Agent me = world.MainAgent;
            var face = PathFaceRecord.NullFaceRecord;
            if (me != null) world.Scene.GetNavMeshFaceIndex(ref face, me.Position, true);
            h.Check(Campaign.Current.CurrentMenuContext == null && !mp.IsCurrentlyAtSea && !mp.IsInRaftState && !NavalFlags.Adrift, $"ashore: menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, at sea {mp.IsCurrentlyAtSea}, raft {mp.IsInRaftState}");
            h.Check(me != null && me.IsActive() && face.IsValid() && !me.IsInWater(), "the hero alive on the navmesh, out of the water");
            h.Check(mp.MemberRoster.TotalManCount == men, $"the party's men still with it: {mp.MemberRoster.TotalManCount} of {men}");
            h.Check(me != null && mp.Position.IsOnLand && (LivingWorld.MapToScene(mp.Position.ToVec2()) - me.Position.AsVec2).Length < 30f, "its map position follows the hero on land again");
            End(h);
        }

        // ---------------------------------------------------------------- the path to sea

        private static bool Start(Hooks h)
        {
            h.Check(NavalWorld.Enabled, $"the gate: {NavalWorld.GateHow}");
            h.Check(AutoTest.Arguments.Contains("realpace"), "at the shipped pace (realpace on the launch line)");
            h.Check(h.World().SceneName == "cwe_naval_full", $"the current world: {h.World().SceneName}");
            h.Check(!NavalFlags.SailingShut, "the gate-off guard reads false with the gate open (its one check: native's menus and the sea work as unpatched)");
            if (!NavalWorld.Enabled || NavalPortStreamer.Instance == null || ShoreLaunch.Instance == null || NavalFight.Instance == null) { h.Check(false, "the ship logics in the world"); return false; }
            _helm = new Helm();
            if (_helm.Sim == null) { h.Check(false, "simulated input"); return false; }
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            return true;
        }

        private static void End(Hooks h)
        {
            _helm?.Row(false);
            _helm?.Rudder(0);
            string[] off = SystemGuard.Stopped.Where(n => NavalSystems.Contains(n)).ToArray();
            h.Check(off.Length == 0, $"no naval system stopped by the guard ({string.Join(", ", off)}); all stopped: {string.Join(", ", SystemGuard.Stopped)}");
            h.Check(h.Running(), "world running");
        }

        private static MissionShip Aboard(Hooks h)
        {
            Mission world = h.World();
            Agent me = world?.MainAgent;
            if (me == null || !me.IsActive()) return null;
            return world.GetMissionBehavior<NavalShipsLogic>()?.AllShips.FirstOrDefault(s => !s.IsSinking && s.GetIsAgentOnShip(me));
        }

        private static bool AtSeaAboard(Hooks h, MissionShip ship, string when)
        {
            bool ok = ship != null && MobileParty.MainParty.IsCurrentlyAtSea;
            h.Check(ok, $"{when}: at sea {MobileParty.MainParty.IsCurrentlyAtSea}, on a live ship {ship != null} ({NavalAtSea.Last})");
            return ok;
        }

        /// <summary>The party to sea the way a player gets there, from wherever the last word left it: at sea already; docked at a
        /// port, its menu's Set sail; no ships, a ship bought at the nearest port with a shipyard first.</summary>
        private static IEnumerable<float> ToSea(Hooks h)
        {
            MobileParty mp = MobileParty.MainParty;
            if (mp.IsCurrentlyAtSea && mp.Ships.Count > 0 && Aboard(h) != null)
            {
                h.Record("  (at sea already, from the word before)");
                yield break;
            }
            Mission world = h.World();
            Agent me = world.MainAgent;
            // Set-up: the means of a captain.
            if (Hero.MainHero.Gold < 60000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 60000 - Hero.MainHero.Gold);
            if (mp.MemberRoster.TotalHealthyCount < 40) mp.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 40 - mp.MemberRoster.TotalHealthyCount);
            if (mp.ItemRoster.TotalFood < 30) mp.ItemRoster.AddToCounts(DefaultItems.Grain, 30);
            h.Record($"  set-up: gold {Hero.MainHero.Gold}, {mp.MemberRoster.TotalHealthyCount} men, {mp.ItemRoster.TotalFood} food");
            Settlement town;
            Ship toBuy = null;
            if (mp.Ships.Count > 0)
            {
                town = mp.Anchor.Settlement;
                if (town == null || !town.IsTown) { h.Check(false, $"the fleet docked at a port town to set sail from (anchor {town?.Name}, position valid {mp.Anchor.IsValid})"); yield break; }
            }
            else
            {
                Vec2 here = me.Position.AsVec2;
                town = Settlement.All.Where(s => s.IsTown && s.HasPort && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(mp.MapFaction) && Buyable(s).Any())
                    .OrderBy(s => (PortQuays.Quay(s) - here).LengthSquared).FirstOrDefault();
                if (town == null) { h.Check(false, "a friendly port town with a ship to sell"); yield break; }
                toBuy = Buyable(town).OrderBy(s => Campaign.Current.Models.ShipCostModel.GetShipTradeValue(s, town.Party, PartyBase.MainParty)).First();
                h.Record($"  {town.Name} sells {string.Join(", ", town.Town.AvailableShips.Select(s => $"{s.ShipHull.StringId} ({s.MainDeckCrewCapacity} crew)"))}");
            }

            foreach (float w in PortMenu(h, town)) yield return w;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId != "port_menu") yield break;
            GameStateManager gsm = Game.Current.GameStateManager;

            if (toBuy != null)
            {
                h.Check(!Menus.NativeMenuOption.Available(menu, "sail_option", out string noShip), $"no Set sail without a ship ({noShip})");
                bool opened = Menus.NativeMenuOption.Run(menu, "manage_fleet", out string why);
                for (int i = 0; i < 16 && !(gsm.ActiveState is PortState) || PortDriver.Vm() == null && i < 16; i++) yield return 0.5f;
                object vm = PortDriver.Vm();
                h.Check(opened && vm != null, $"the shipyard's screen over the world ({gsm.ActiveState?.GetType().Name}; {why})");
                if (vm == null) yield break;
                yield return 2f;
                int gold = Hero.MainHero.Gold;
                int price = (int)Campaign.Current.Models.ShipCostModel.GetShipTradeValue(toBuy, town.Party, PartyBase.MainParty);
                bool selected = PortDriver.Select(vm, toBuy);
                h.Check(selected, $"{toBuy.ShipHull.StringId} selected on the screen");
                if (!selected) yield break;
                PortDriver.Call(vm, "ExecuteBuy");
                yield return 0.5f;
                h.Check(!PortDriver.ConfirmDisabled(vm), "the screen will confirm the purchase");
                PortDriver.Call(vm, "ExecuteConfirm");
                for (int i = 0; i < 20 && !h.Running(); i++) yield return 0.5f;
                h.Check(mp.Ships.Contains(toBuy) && toBuy.Owner == PartyBase.MainParty && mp.Anchor.IsAtSettlement(town), $"bought {toBuy.Name} ({toBuy.ShipHull.StringId}): {mp.Ships.Count} ships, anchored at the port {mp.Anchor.IsAtSettlement(town)}");
                h.Check(Hero.MainHero.Gold <= gold - price + 1 && Hero.MainHero.Gold >= gold - price - 1, $"paid: {gold} -> {Hero.MainHero.Gold} (price {price})");
                h.Check(h.Running() && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "port_menu", $"back at the port menu ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");
                for (int i = 0; i < 8 && NavalPortStreamer.Instance?.All.Any(m => m.Port == town && m.PlayerFleet) != true; i++) yield return 0.5f;
                h.Check(NavalPortStreamer.Instance?.All.Any(m => m.Port == town && m.PlayerFleet && m.Ship == toBuy) == true, $"the bought ship moored at the berth ({NavalPortStreamer.Instance?.Shown} shown)");
                menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId != "port_menu") yield break;
            }

            CampaignTicker.TestWorstWallMs = 0;
            int boarded = NavalAtSea.Boarded;
            bool sailed = Menus.NativeMenuOption.Run(menu, "sail_option", out string no);
            h.Check(sailed, $"the menu's Set sail ({no})");
            if (!sailed) yield break;
            for (int i = 0; i < 24 && (NavalAtSea.Boarded == boarded || Aboard(h) == null); i++) yield return 0.5f;
            yield return 1f;
            MissionShip ship = Aboard(h);
            h.Check(NavalAtSea.Boarded > boarded && ship != null, $"aboard by NavalAtSea: {NavalAtSea.Last}");
            h.Check(mp.IsCurrentlyAtSea && !mp.Anchor.IsValid && mp.CurrentSettlement == null && PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null,
                    $"at sea, the anchor up, the visit over (at sea {mp.IsCurrentlyAtSea}, anchor {(mp.Anchor.IsValid ? "SET" : "up")}, in {mp.CurrentSettlement?.Name?.ToString() ?? "no settlement"}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            for (int i = 0; i < 40 && (Party.PartyPresence.Instance?.PlayerShown ?? 0) > 0; i++) yield return 0.5f;   // (they go out of the player's view)
            h.Check((Party.PartyPresence.Instance?.PlayerShown ?? 0) == 0, $"the walking column gone within 20 s ({Party.PartyPresence.Instance?.PlayerShown} still walking)");
            if (ship != null)
            {
                int crew = world.Agents.Count(a => a != world.MainAgent && a.IsActive() && a.IsHuman && a.Team == world.PlayerTeam && ship.GetIsAgentOnShip(a, true));
                h.Check(crew > 0, $"a deck crew from the roster: {crew} men");
                h.Check(WorldWater.DepthAt(world.Scene, ship.GlobalFrame.origin.AsVec2) >= NavalShore.MinDepth, $"in deep water: {WorldWater.DepthAt(world.Scene, ship.GlobalFrame.origin.AsVec2):F1} m");
            }
        }

        private static IEnumerable<Ship> Buyable(Settlement s) =>
            s.Town.AvailableShips.Where(x => !string.IsNullOrEmpty(x.ShipHull.MissionShipObjectId) && x.MainDeckCrewCapacity >= 6);

        /// <summary>To the harbourmaster on the quay (the teleport is set-up), his prompt, native's port menu.</summary>
        private static IEnumerable<float> PortMenu(Hooks h, Settlement town)
        {
            Harbour harbour = Harbour.Instance;
            Mission world = h.World();
            if (harbour == null) { h.Check(false, "the harbour in the world"); yield break; }
            Vec2 quay = PortQuays.Quay(town), gate = LivingWorld.MapToScene(town.GatePosition.ToVec2());
            Vec2 inland = (gate - quay).LengthSquared > 1f ? (gate - quay).Normalized() : new Vec2(1f, 0f);
            world.MainAgent.TeleportToPosition(h.Ground(quay + inland * 60f));
            Party.PartyPresence.TestIgnoreView = true;
            Agent master = null;
            try { for (int i = 0; i < 90 && master == null; i++) { yield return 0.5f; master = harbour.MasterOf(town); } }
            finally { Party.PartyPresence.TestIgnoreView = false; }
            h.Check(master != null, $"{town.Name}'s harbourmaster on the quay");
            if (master == null) yield break;
            Vec2 fwd = master.LookDirection.AsVec2.LengthSquared > 0.01f ? master.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 xy = master.Position.AsVec2 + fwd * 1.5f;
            world.MainAgent.TeleportToPosition(new Vec3(xy.x, xy.y, master.Position.z + 0.1f));
            world.MainAgent.LookDirection = new Vec3(-fwd.x, -fwd.y, 0f);
            yield return 1f;
            InteractionHub hub = InteractionHub.Instance;
            string prompt = hub?.Prompt(master);
            bool used = hub != null && hub.TryInteract(master);
            for (int i = 0; i < 20 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "port_menu"; i++) yield return 0.5f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            h.Check(used && menu?.GameMenu?.StringId == "port_menu", $"his prompt \"{prompt}\": native's port menu over the world ({menu?.GameMenu?.StringId}; {Harbour.LastOpen})");
        }

        // ---------------------------------------------------------------- the helmsman (the player's keys)

        internal sealed class Helm   // also RiverPortageTest's helm
        {
            public readonly SimInput Sim;

            public Helm()
            {
                Sim = SimInput.Install();
                if (Sim != null) Sim.KeyboardMouse = true;
            }

            public void Row(bool on)
            {
                if (on) Sim.Press(InputKey.W, 40);
                else Sim.Release(InputKey.W);
            }

            /// <summary>-1 port, +1 starboard, 0 amidships.</summary>
            public void Rudder(int side)
            {
                if (side >= 0) Sim.Release(InputKey.A);
                if (side <= 0) Sim.Release(InputKey.D);
                if (side < 0) Sim.Press(InputKey.A, 20);
                if (side > 0) Sim.Press(InputKey.D, 20);
            }

            public void Steer(MissionShip ship, Vec2 aim)
            {
                Vec2 fwd = ship.GlobalFrame.rotation.f.AsVec2.Normalized();
                Vec2 dir = (aim - ship.GlobalFrame.origin.AsVec2).Normalized();
                float cross = fwd.x * dir.y - fwd.y * dir.x, dot = Vec2.DotProduct(fwd, dir);
                float err = (float)Math.Atan2(cross, dot);
                Rudder(Math.Abs(err) < 0.08f ? 0 : err > 0f ? -1 : 1);
            }
        }

        /// <summary>The DLC's sail key until the sail is set (a hybrid rig: two presses).</summary>
        private static IEnumerable<float> SetSails(Hooks h, MissionShip ship)
        {
            InputKey key = HotKeyManager.GetCategory("NavalShipControlsHotKeyCategory")?.GetGameKey(110)?.KeyboardKey?.InputKey ?? InputKey.Z;
            for (int i = 0; i < 3 && ship.SailTargetSetting < 0.9f; i++)
            {
                _helm.Sim.Press(key, 3);
                yield return 1f;
            }
            h.Check(ship.SailTargetSetting >= 0.9f, $"the sail key ({key}) sets the sail: setting {ship.SailTargetSetting:F2}, state {ship.ShipSailState}");
        }

        // ---------------------------------------------------------------- water

        private static bool Water(Scene scene, Vec2 p) => WorldWater.DepthAt(scene, p) >= MinDepth;

        /// <summary>A heading with 500 m of deep water ahead. With a wind: the one nearest a broad reach (the wind 60-150 degrees
        /// off the bow's other side, what a square sail draws best on), else any.</summary>
        private static bool ClearHeading(Scene scene, Vec2 from, Vec2? wind, out Vec2 heading)
        {
            heading = Vec2.Invalid;
            float best = float.MinValue;
            Vec2 blow = wind.HasValue && wind.Value.LengthSquared > 0.01f ? wind.Value.Normalized() : Vec2.Zero;
            for (int k = 0; k < 24; k++)
            {
                float a = k * 2f * (float)Math.PI / 24f;
                Vec2 d = new Vec2((float)Math.Cos(a), (float)Math.Sin(a));
                bool clear = true;
                for (float r = 25f; r <= 500f && clear; r += 25f) clear = Water(scene, from + d * r);
                if (!clear) continue;
                float score = 0f;
                if (wind.HasValue)
                {
                    float c = Vec2.DotProduct(d, blow);   // 1 = running before it, -1 = into it
                    score = -Math.Abs(c - 0.5f);
                }
                else
                {
                    for (float r = 500f; r <= 1200f; r += 100f) score += Math.Min(30f, WorldWater.DepthAt(scene, from + d * r));
                }
                if (score > best)
                {
                    best = score;
                    heading = d;
                }
            }
            return heading.IsValid;
        }

        /// <summary>A route over deep water, A* on a 50 m grid, straightened; null if there is none.</summary>
        private static List<Vec2> Route(Scene scene, Vec2 from, Vec2 to)
        {
            const float Cell = 50f;
            const int MaxCells = 60000;
            float minX = Math.Min(from.x, to.x) - 1200f, minY = Math.Min(from.y, to.y) - 1200f;
            int w = (int)((Math.Abs(from.x - to.x) + 2400f) / Cell) + 1, hgt = (int)((Math.Abs(from.y - to.y) + 2400f) / Cell) + 1;
            if (w * hgt > MaxCells) return null;
            Vec2 P(int i) => new Vec2(minX + (i % w) * Cell, minY + (i / w) * Cell);
            int Id(Vec2 p) => (int)((p.x - minX) / Cell) + (int)((p.y - minY) / Cell) * w;
            var known = new Dictionary<int, bool>();
            bool Free(int i)
            {
                if (known.TryGetValue(i, out bool f)) return f;
                Vec2 p = P(i);
                f = Water(scene, p) && Water(scene, p + new Vec2(20f, 0f)) && Water(scene, p - new Vec2(20f, 0f)) && Water(scene, p + new Vec2(0f, 20f)) && Water(scene, p - new Vec2(0f, 20f));
                known[i] = f;
                return f;
            }
            int start = Id(from), goal = -1;
            float goalD = 250f;
            for (int dy = -5; dy <= 5; dy++)
                for (int dx = -5; dx <= 5; dx++)
                {
                    int i = Id(to) + dx + dy * w;
                    if (i < 0 || i >= w * hgt || !Free(i)) continue;
                    float d = (P(i) - to).Length;
                    if (d < goalD) { goalD = d; goal = i; }
                }
            if (goal < 0) return null;
            known[start] = true;
            var open = new SortedSet<(float F, int I)>();
            var cost = new Dictionary<int, float> { [start] = 0f };
            var cameFrom = new Dictionary<int, int>();
            open.Add(((P(start) - P(goal)).Length, start));
            int[] sx = { 1, -1, 0, 0, 1, 1, -1, -1 }, sy = { 0, 0, 1, -1, 1, -1, 1, -1 };
            while (open.Count > 0)
            {
                var top = open.Min;
                open.Remove(top);
                int c = top.I;
                if (c == goal) break;
                int cx = c % w, cy = c / w;
                for (int k = 0; k < 8; k++)
                {
                    int nx = cx + sx[k], ny = cy + sy[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= hgt) continue;
                    int n = nx + ny * w;
                    if (!Free(n)) continue;
                    float g = cost[c] + (k < 4 ? Cell : Cell * 1.414f);
                    if (cost.TryGetValue(n, out float old) && old <= g) continue;
                    cost[n] = g;
                    cameFrom[n] = c;
                    open.Add((g + (P(n) - P(goal)).Length, n));
                }
            }
            if (!cameFrom.ContainsKey(goal)) return null;
            var path = new List<Vec2>();
            for (int c = goal; ; c = cameFrom[c])
            {
                path.Add(P(c));
                if (c == start || !cameFrom.ContainsKey(c)) break;
            }
            path.Reverse();
            path[0] = from;
            path.Add(to);
            // Straightened: the furthest point in a clear line, then on from there.
            var straight = new List<Vec2> { path[0] };
            int at = 0;
            while (at < path.Count - 1)
            {
                int far = at + 1;
                for (int j = path.Count - 1; j > at + 1; j--)
                {
                    if (Clear(scene, path[at], path[j])) { far = j; break; }
                }
                straight.Add(path[far]);
                at = far;
            }
            return straight;
        }

        private static bool Clear(Scene scene, Vec2 a, Vec2 b)
        {
            float len = (b - a).Length;
            for (float r = 0f; r < len; r += 25f)
            {
                if (!Water(scene, a + (b - a) * (r / Math.Max(1f, len)))) return false;
            }
            return true;
        }

        // ---------------------------------------------------------------- the port screen, on its own view model (NavalDLC.ViewModelCollection, not referenced)

        internal static class PortDriver
        {
            private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            public static object Vm()
            {
                ScreenBase top = ScreenManager.TopScreen;
                if (top == null || top.GetType().Name != "GauntletPortScreen") return null;
                return top.GetType().GetField("_dataSource", All)?.GetValue(top);
            }

            public static void Call(object vm, string method)
            {
                MethodInfo m = vm.GetType().GetMethods(All).Where(x => x.Name == method).OrderBy(x => x.GetParameters().Length).FirstOrDefault();
                if (m == null) throw new MissingMethodException(vm.GetType().Name, method);
                object[] args = m.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : (p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)).ToArray();
                m.Invoke(vm, args);
            }

            /// <summary>What the screen's Buy button says for the selected ship: its state, and the handler's tooltip for this ship.</summary>
            public static bool BuyEnabled(object vm)
            {
                object action = vm.GetType().GetProperty("BuyAction", All)?.GetValue(vm);
                return action?.GetType().GetProperty("IsEnabled", All)?.GetValue(action) as bool? ?? true;
            }

            public static string BuyTooltip(object vm, Ship ship)
            {
                object handler = vm.GetType().GetField("_portScreenHandler", All)?.GetValue(vm);
                object info = handler?.GetType().GetMethod("GetCanBuyShip", All)?.Invoke(handler, new object[] { ship });
                return info?.GetType().GetField("Tooltip")?.GetValue(info)?.ToString() ?? "";
            }

            public static bool ConfirmDisabled(object vm) => vm.GetType().GetProperty("IsConfirmDisabled", All)?.GetValue(vm) as bool? ?? true;

            private static IEnumerable<object> Items(object vm, string property) => (vm.GetType().GetProperty(property, All)?.GetValue(vm) as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();

            private static Ship ShipOf(object item) => item.GetType().GetProperty("Ship", All)?.GetValue(item) as Ship;

            /// <summary>As clicking the ship: its item's ExecuteSelect.</summary>
            public static bool Select(object vm, Ship ship)
            {
                object item = Items(vm, "AllShips").FirstOrDefault(i => ShipOf(i) == ship);
                if (item == null) return false;
                Call(item, "ExecuteSelect");
                return true;
            }

            /// <summary>The loot screen: every ship on the left taken with its Buy button. How many.</summary>
            public static int TakeAllLeft(object vm)
            {
                object left = vm.GetType().GetProperty("LeftRoster", All)?.GetValue(vm);
                if (left == null) return 0;
                var ships = (left.GetType().GetProperty("Ships", All)?.GetValue(left) as IEnumerable)?.Cast<object>().ToList() ?? new List<object>();
                int n = 0;
                foreach (object item in ships)
                {
                    Call(item, "ExecuteSelect");
                    Call(vm, "ExecuteBuy");
                    n++;
                }
                return n;
            }
        }
    }
}
