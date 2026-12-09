using System;
using System.Collections.Generic;
using System.Linq;
using NavalDLC.Missions.AI.TeamAI;
using NavalDLC.Missions.MissionLogics;
using NavalDLC.Missions.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;
using CalradiaWorldEngine.Gameplay.Conversation;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:navalbattle (Gameplay/Tests/AutoTestNavalBattle.cs drives the encounter after it): the VC1 sea battle.
    /// 1. The player's ship is boarded at the nearest port (NavalBoarding) with 40 men; a hostile party at sea (sea
    ///    raiders first; else one the player's clan declares war on) is cut to 20 men and brought 300 m ahead.
    /// 2. Encounter: OpenWorldBattles -> NavalFightGate -> the encounter's attack -> the opener caught -> NavalFight.
    ///    Checked: no new mission state, Mission.IsNavalBattle, ships and crews of both sides live, the enemy team the
    ///    player's enemy, naval team AI on both teams.
    /// 3. Contact: the enemy's first ship is put alongside, both ships ordered to board (ShipOrder.SetBoardingTargetShip);
    ///    after 25 s without a bridge one is forced (TryToMaintainConnectionToAnotherShip). Checked: OnBridgeConnected.
    /// 4. The end within 240 s of the start, with casualties reported to the MapEvent.
    /// <see cref="After"/>: the encounter menu ran, the ship loot screen opened and closed, team AI type and the
    /// player's enemy team back as they were. The hero is invulnerable for the test (the fight's flow, not its odds).
    /// </summary>
    public static class NavalBattleTest
    {
        private static Mission.MissionTeamAITypeEnum _aiTypeBefore;
        private static Team _enemyBefore;

        public static IEnumerable<float> Fight(Mission world, Action<bool, string> check, Action<string> record, Action<string> shotFn = null)
        {
            Agent me = world.MainAgent;
            var fight = world.GetMissionBehavior<NavalFight>();
            var battles = world.GetMissionBehavior<OpenWorldBattles>();
            if (me == null || fight == null || battles == null || NavalPortStreamer.Instance == null)
            {
                check(false, $"set-up: player {(me != null ? "up" : "none")}, NavalFight {(fight != null ? "in the world" : "MISSING")}, ports {(NavalPortStreamer.Instance != null ? "up" : "MISSING")}");
                yield break;
            }
            _aiTypeBefore = world.MissionTeamAIType;
            _enemyBefore = world.PlayerEnemyTeam;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);

            // 1. Aboard, with a crew.
            // The nearest port with a berth (deep water by its quay: where NavalPortStreamer moors ships).
            Vec2 meAt = me.Position.AsVec2;
            Settlement port = Settlement.All.Where(s => s.HasPort)
                .OrderBy(s => (PortQuays.Quay(s) - meAt).LengthSquared).Take(12)
                .FirstOrDefault(s => NavalSpikeTest.FindSea(world.Scene, PortQuays.Quay(s), out _, out _, 600f))
                ?? Settlement.All.Where(s => s.HasPort).OrderBy(s => (PortQuays.Quay(s) - meAt).LengthSquared).First();
            if (MobileParty.MainParty.Ships.Count == 0)
            {
                ShipHull hull = MBObjectManager.Instance.GetObject<ShipHull>("northern_medium_ship");
                ChangeShipOwnerAction.ApplyByProduction(PartyBase.MainParty, new Ship(hull));
            }
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 40)
                MobileParty.MainParty.MemberRoster.AddToCounts(CharacterObject.PlayerCharacter.Culture.BasicTroop, 40 - MobileParty.MainParty.MemberRoster.TotalHealthyCount);
            MobileParty.MainParty.Anchor.Settlement = port;
            Vec2 gate = LivingWorld.MapToScene(port.GatePosition.ToVec2());
            me.TeleportToPosition(new Vec3(gate.x, gate.y, world.Scene.GetTerrainHeight(gate, true) + 0.5f));
            NavalPortStreamer.Instance.Refresh(port);
            yield return 6f;
            var moored = NavalPortStreamer.Instance.All.FirstOrDefault(m => m.Port == port && m.PlayerFleet);
            if (moored == null) { check(false, $"a moored ship of the player's at {port.Name}"); yield break; }
            MissionShip ship = NavalBoarding.Board(moored, out string boarded);
            record($"  {boarded}");
            world.MainAgent?.SetMortalityState(Agent.MortalityState.Invulnerable);   // (boarding may have put a new hero agent at the helm)
            yield return 4f;

            // The enemy: sea raiders at sea if any, else the nearest party at sea with ships, made an enemy.
            Vec2 at = ship.GlobalFrame.origin.AsVec2, fwd = ship.GlobalFrame.rotation.f.AsVec2.Normalized();
            var atSea = MobileParty.All.Where(p => p.IsActive && p != MobileParty.MainParty && p.IsCurrentlyAtSea && p.MapEvent == null && p.Ships.Count > 0 && p.MemberRoster.TotalHealthyCount > 4)
                .OrderBy(p => (LivingWorld.MapToScene(p.Position.ToVec2()) - at).LengthSquared).ToList();
            MobileParty enemy = atSea.FirstOrDefault(p => p.IsBandit) ?? atSea.FirstOrDefault(p => p.MapFaction != null && p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)) ?? atSea.FirstOrDefault();
            if (enemy == null) { check(false, "a party at sea with ships to fight"); yield break; }
            if (!enemy.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
            {
                DeclareWarAction.ApplyByDefault(Clan.PlayerClan, enemy.MapFaction);
                record($"  the player's clan declared war on {enemy.MapFaction.Name} (no party at war at sea)");
            }
            int excess = enemy.MemberRoster.TotalHealthyCount - 20;
            foreach (TroopRosterElement e in enemy.MemberRoster.GetTroopRoster().Where(e => !e.Character.IsHero).ToList())
            {
                if (excess <= 0) break;
                int take = Math.Min(excess, e.Number - e.WoundedNumber);
                if (take <= 0) continue;
                enemy.MemberRoster.AddToCounts(e.Character, -take);
                excess -= take;
            }
            Vec2 ahead = at + fwd * 300f;
            if (!NavalSpikeTest.FindSea(world.Scene, ahead, out Vec2 sea, out _, 600f)) sea = ahead;
            enemy.Position = new CampaignVec2(LivingWorld.SceneToMap(sea), false);
            MobileParty.MainParty.Position = new CampaignVec2(LivingWorld.SceneToMap(at), false);
            record($"  enemy: {enemy.Name} ({enemy.MapFaction?.Name}), {enemy.MemberRoster.TotalHealthyCount} men, {enemy.Ships.Count} ships, brought to ({sea.x:F0},{sea.y:F0}), " +
                   $"{(sea - at).Length:F0} m from the player's ship");
            yield return 3f;

            // 2. The encounter.
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try
            {
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, enemy.Party);
                if (PlayerEncounter.Current != null && MobileParty.MainParty.MapEvent == null) PlayerEncounter.StartBattle();
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = false;
            }
            MapEvent ev = MobileParty.MainParty.MapEvent;
            check(ev != null && ev.IsNavalMapEvent, $"a naval MapEvent ({(ev == null ? "none" : $"{ev.EventType}, naval {ev.IsNavalMapEvent}")})");
            for (int i = 0; i < 30 && !fight.Active; i++) yield return 0.5f;
            check(fight.Active && fight.Event == ev, $"the sea battle began in the world (fights {fight.Fights}; {fight.LastOutcome})");
            if (!fight.Active) yield break;
            float t0 = world.CurrentTime;
            GameState top = Game.Current.GameStateManager.ActiveState;
            check(top is MissionState ms && ms.CurrentMission == world && Mission.Current == world, $"no new mission state (active {top?.GetType().Name})");
            check(world.IsNavalBattle, $"Mission.IsNavalBattle ({world.MissionTeamAIType})");
            int mineShips = fight.ShipsOf(fight.PlayerSide).Count(), theirShips = fight.ShipsOf(fight.PlayerSide.GetOppositeSide()).Count();
            int mineDeck = fight.OnDeck(fight.PlayerSide), theirDeck = fight.OnDeck(fight.PlayerSide.GetOppositeSide());
            check(mineShips >= 1 && theirShips >= 1 && mineDeck > 0 && theirDeck > 0, $"ships {mineShips} vs {theirShips}, on deck {mineDeck} vs {theirDeck}");
            check(world.PlayerEnemyTeam == battles.EnemyTeam, "the enemy team is the player's enemy");
            check(world.PlayerTeam.TeamAI is TeamAINavalComponent && battles.EnemyTeam.TeamAI is TeamAINavalComponent, "naval team AI on both teams");
            foreach (string r in fight.Report()) record("    " + r);

            // 3. Contact and boarding.
            MissionShip mine = fight.PlayerShip, theirs = fight.ShipsOf(fight.PlayerSide.GetOppositeSide()).FirstOrDefault(s => !s.IsSinking);
            if (mine != null && theirs != null)
            {
                MatrixFrame f = mine.GlobalFrame;
                Vec2 side = f.rotation.f.AsVec2.Normalized().LeftVec();
                f.origin = new Vec3(f.origin.x + side.x * 28f, f.origin.y + side.y * 28f, f.origin.z);
                NavalWorldLogic.Teleport(world.GetMissionBehavior<NavalShipsLogic>(), theirs, f, false);
                yield return 1f;
                mine.ShipOrder.SetBoardingTargetShip(theirs);
                theirs.ShipOrder.SetBoardingTargetShip(mine);
                record($"  boarding ordered both ways ({fight.BoardingOrders} boarding orders)");
                for (int i = 0; i < 25 && fight.BridgesConnected == 0 && fight.Active; i++) yield return 1f;
                bool natural = fight.BridgesConnected > 0;
                if (!natural && fight.Active)
                {
                    record("  no bridge in 25 s: one forced (TryToMaintainConnectionToAnotherShip)");
                    mine.TryToMaintainConnectionToAnotherShip(theirs, true, false);
                    for (int i = 0; i < 10 && fight.BridgesConnected == 0; i++) yield return 0.5f;
                }
                check(fight.BridgesConnected > 0, $"OnBridgeConnected ({fight.BridgesConnected} bridges, {(natural ? "from the boarding order" : "forced")}), connected {mine.GetIsConnected()}");
            }

            // 4. The end.
            float nextLog = world.CurrentTime + 15f;
            while (fight.Active && world.CurrentTime - t0 < 240f)
            {
                if (world.CurrentTime > nextLog)
                {
                    nextLog = world.CurrentTime + 15f;
                    record($"  t+{world.CurrentTime - t0:F0} s: on deck {fight.OnDeck(fight.PlayerSide)} vs {fight.OnDeck(fight.PlayerSide.GetOppositeSide())}, " +
                           $"below {fight.BelowDeck(fight.PlayerSide)} vs {fight.BelowDeck(fight.PlayerSide.GetOppositeSide())}, {fight.Killed} killed {fight.Wounded} wounded");
                    foreach (var wl in world.GetMissionBehavior<NavalShipsLogic>()?.AllShips ?? Enumerable.Empty<MissionShip>())
                        record($"    waterline: {NavalWorldLogic.Waterline(wl)}");
                    if (world.CurrentTime - t0 > 40f && world.CurrentTime - t0 < 56f)
                    {
                        shotFn?.Invoke("naval_battle_waterline");
                        record($"    at the screenshot: {NavalWorldLogic.CameraLine()}");
                    }
                }
                yield return 1f;
            }
            check(!fight.Active, $"the battle ended within 240 s ({world.CurrentTime - t0:F0} s): {fight.LastOutcome}");
            check(fight.Killed + fight.Wounded > 0, $"casualties reported to the MapEvent: {fight.Killed} killed, {fight.Wounded} wounded, {fight.Routed} routed; {fight.CapturedShips} ships taken");
        }

        /// <summary>After the encounter menu (and screens) are driven: the native aftermath ran, the world is as before.</summary>
        public static void After(Mission world, Action<bool, string> check, Action<string> record, List<string> seen)
        {
            check(seen.Any(s => s.StartsWith("menu encounter")), "the encounter menu took the result");
            check(seen.Contains("ship loot screen") || !world.GetMissionBehavior<NavalFight>().LastOutcome.StartsWith("victory"), "the ship loot screen opened and closed (after a victory)");
            check(world.MissionTeamAIType == _aiTypeBefore, $"MissionTeamAIType back to {_aiTypeBefore} ({world.MissionTeamAIType})");
            check(world.PlayerEnemyTeam == _enemyBefore, "the player's enemy team as before the fight");
            check(!(world.PlayerTeam.TeamAI is TeamAINavalComponent), "the naval team AI taken off");
            world.MainAgent?.SetMortalityState(Agent.MortalityState.Mortal);
        }
    }
}
