using System;
using System.Collections.Generic;
using System.Linq;
using SandBox.Missions.MissionLogics;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Quests
{
    /// <summary>
    /// "play:questscenes" (AutoTestPlay; needs battle_settings.txt quest_scenes=1): the VC4 machinery, unattended, on a new
    /// campaign at town_EN1. A quest can't be forced on a notable from code reliably, so each step drives the native
    /// entry point a quest calls, the way the quest calls it:
    /// <list type="number">
    /// <item>the patches, the street-fight team (Mission.PlayerEnemyTeam), the duel logic, the event listener lists;</item>
    /// <item>a battle opener (OpenBattleMissionWhileEnteringSettlement, Gang Leader Needs Weapons' call) with a bandit
    /// encounter on: fought in place with the native caps, no second mission, the encounter takes the result;</item>
    /// <item>the talk-first opener (OpenCombatMissionWithDialogue, Rival Gang's): everyone holds until the quest's
    /// StartFight on the stand-in controller, then the fight;</item>
    /// <item>a street fight (MissionFightHandler.StartCustomFight, the house and village quests' call): on the street-fight
    /// team, ended by the win, teams back;</item>
    /// <item>the settlement visit: the quests' mission hooks replayed (listener runs), a location opener for the town the
    /// player is in taken in place, the menu pump after a blocked EndMission, the leave hook;</item>
    /// <item>a duel (OpenArenaDuelMission, The Spy Party's): in the arena pocket or on the spot, the quest's callback gets the
    /// winner once, the player back.</item>
    /// <item>alleys: the areas, the gangs on their alleys' spots, MissionAlleyHandler for the visit, a takeover brawl
    /// (StartCommonAreaBattle) won and the alley left empty, a defence (OpenAlleyFightMission) fought on the spot with the
    /// falls off the rosters and manage_alley reading the result;</item>
    /// <item>the prison break (OpenPrisonBreakMission) in the dungeon pocket: native's prisoner and 8 guards placed, the
    /// door held, the talk with the prisoner (phase 2, following), the way out, native's success menu;</item>
    /// <item>a character following the player into the visit (Family Feud's culprit's way): spawned at the player's side,
    /// following.</item>
    /// </list>
    /// </summary>
    public sealed class AutoTestQuestScenes
    {
        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly Func<int, MobileParty> _bringBandits;
        private readonly Func<Func<bool>, List<string>, IEnumerable<float>> _driveEncounter;
        private readonly Action _goHome;

        public AutoTestQuestScenes(Mission world, Action<bool, string> check, Action<string> record, Func<int, MobileParty> bringBandits,
                                   Func<Func<bool>, List<string>, IEnumerable<float>> driveEncounter, Action goHome)
        {
            _world = world;
            _check = check;
            _record = record;
            _bringBandits = bringBandits;
            _driveEncounter = driveEncounter;
            _goHome = goHome;
        }

        /// <summary>The behaviours of tools/re/QUEST_CENSUS.md (tools/re/quest_census.py over the v1.5.5 decompile).</summary>
        private static readonly HashSet<string> Census = new HashSet<string>
        {
            "AlleyCampaignBehavior", "ArmyNeedsSuppliesIssueBehavior", "ArtisanCantSellProductsAtAFairPriceIssueBehavior", "ArtisanOverpricedGoodsIssueBehavior",
            "BettingFraudIssueBehavior", "CapturedByBountyHuntersIssueBehavior", "CaravanAmbushIssueBehavior", "EscortMerchantCaravanIssueBehavior",
            "ExtortionByDesertersIssueBehavior", "FamilyFeudIssueBehavior", "GangLeaderNeedsRecruitsIssueBehavior", "GangLeaderNeedsSpecialWeaponsIssueBehavior",
            "GangLeaderNeedsToOffloadStolenGoodsIssueBehavior", "GangLeaderNeedsWeaponsIssueQuestBehavior", "HeadmanNeedsGrainIssueBehavior",
            "HeadmanNeedsToDeliverAHerdIssueBehavior", "HeadmanVillageNeedsDraughtAnimalsIssueBehavior", "LadysKnightOutIssueBehavior",
            "LandLordCompanyOfTroubleIssueBehavior", "LandLordNeedsManualLaborersIssueBehavior", "LandLordTheArtOfTheTradeIssueBehavior",
            "LandlordNeedsAccessToVillageCommonsIssueBehavior", "LandlordTrainingForRetainersIssueBehavior", "LesserNobleRevoltIssueBehavior",
            "LordNeedsGarrisonTroopsIssueQuestBehavior", "LordNeedsHorsesIssueBehavior", "LordWantsRivalCapturedIssueBehavior", "LordsNeedsTutorIssueBehavior",
            "MerchantArmyOfPoachersIssueBehavior", "MerchantNeedsHelpWithOutlawsIssueQuestBehavior", "NearbyBanditBaseIssueBehavior",
            "NotableWantsDaughterFoundIssueBehavior", "PrisonBreakCampaignBehavior", "ProdigalSonIssueBehavior", "RaidAnEnemyTerritoryIssueBehavior",
            "RevenueFarmingIssueBehavior", "RivalGangMovingInIssueBehavior", "RuralNotableInnAndOutIssueBehavior", "ScoutEnemyGarrisonsIssueBehavior",
            "SmugglersIssueBehavior", "SnareTheWealthyIssueBehavior", "TheConquestOfSettlementIssueBehavior", "TheSpyPartyIssueQuestBehavior",
            "VillageNeedsCraftingMaterialsIssueBehavior", "VillageNeedsToolsIssueBehavior",
        };

        public IEnumerable<float> Run()
        {
            // 1. The machinery.
            _check(QuestScenes.Enabled, "quest scenes on (battle_settings.txt quest_scenes=1)");
            if (!QuestScenes.Enabled) yield break;
            int patched = GameplayHost.Patched.Count(p => p.EndsWith("(quests)"));
            var failed = GameplayHost.PatchFailures.Where(f => f.Contains("Open") || f.Contains("map gate") || f.Contains("StartFight") || f.Contains("StartCustomFight")).ToList();
            _check(patched >= 25 && failed.Count == 0, $"{patched} quest-scene patches applied{(failed.Count > 0 ? "; FAILED: " + string.Join("; ", failed) : "")}");
            WorldFightHandler wf = WorldFightHandler.Instance;
            _check(wf != null && wf.QuestEnemy != null && _world.PlayerEnemyTeam == wf.QuestEnemy && wf.QuestEnemy.IsEnemyOf(_world.PlayerTeam),
                   $"street-fight handler in the world, Mission.PlayerEnemyTeam is its team ({_world.PlayerEnemyTeam?.TeamIndex} vs {wf?.QuestEnemy?.TeamIndex})");
            _check(PocketDuel.Instance != null && QuestScenes.Instance != null, "the duel and quest-scene logics are in the world");
            int listeners = VisitMissionEvents.ListenerCount(CampaignEvents.OnMissionStartedEvent);
            _check(listeners > 0, $"the mission-started event's listener list reads ({listeners} listeners)");
            // The census (tools/re/QUEST_CENSUS.md) covers every issue on the map: an issue type it doesn't know (new in
            // this game version, or a War Sails one) may open a scene of its own that nothing here holds.
            var issueTypes = Campaign.Current.IssueManager.Issues.Values.Where(i => i != null)
                .Select(i => i.GetType().DeclaringType?.Name ?? i.GetType().Name).Distinct().OrderBy(n => n).ToList();
            var unknown = issueTypes.Where(n => !Census.Contains(n)).ToList();
            _check(issueTypes.Count > 0 && unknown.Count == 0, $"census: {issueTypes.Count} issue types on the map, all in the census" +
                   (unknown.Count > 0 ? $" -- NOT in it: {string.Join(", ", unknown)}" : $" ({string.Join(", ", issueTypes.Take(12))}{(issueTypes.Count > 12 ? ", ..." : "")})"));

            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            // Real scene names: an opener let through (a refused hold) opens native's own mission on it -- a made-up name
            // crashes the game loading it (run 1).
            Settlement en1 = Settlement.Find("town_EN1");
            string realScene = en1.LocationComplex.GetScene("center", en1.Town.GetWallLevel());
            // 2. A battle opener with a bandit encounter on.
            _goHome();
            yield return 1f;
            MobileParty bandits = _bringBandits(20);
            if (bandits == null) { _check(false, "bandits to fight"); yield break; }
            PlayerEncounter.RestartPlayerEncounter(bandits.Party, PartyBase.MainParty, false);
            PlayerEncounter.StartBattle();
            int taken0 = QuestScenes.FightsTaken;
            IMission m = CampaignMission.OpenBattleMissionWhileEnteringSettlement(realScene, 0, 4, 4);
            OpenWorldBattles.QuestFight q = battles?.CurrentQuestFight;
            _check(QuestScenes.FightsTaken == taken0 + 1 && ReferenceEquals(m, _world) && Game.Current.GameStateManager.ActiveState is MissionState && battles.InPlayerFight && q != null && q.CapTheirs == 5,
                   $"OpenBattleMissionWhileEnteringSettlement fought in place (no second mission; caps {q?.CapMine}/{q?.CapTheirs}, placement {q?.Placement})");
            yield return 3f;
            int enemies = _world.Agents.Count(a => a.IsActive() && a.Team == battles.EnemyTeam);
            _check(enemies > 0 && enemies <= 5, $"the native cap held: {enemies} of {bandits.MemberRoster.TotalHealthyCount} bandits on the field");
            foreach (float w in KillEnemies(battles, 60f)) yield return w;
            _check(!battles.InPlayerFight, $"the fight ended ({battles.LastOutcome})");
            var seen = new List<string>();
            foreach (float w in _driveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null, seen)) yield return w;
            _record("  after: " + string.Join(", ", seen));
            _check(PlayerEncounter.Current == null, "the encounter took the result and closed");

            // 3. The talk first (Rival Gang's opener).
            _goHome();
            yield return 1f;
            bandits = _bringBandits(10);
            if (bandits == null) { _check(false, "bandits for the talk-first fight"); yield break; }
            PlayerEncounter.RestartPlayerEncounter(bandits.Party, PartyBase.MainParty, false);
            PlayerEncounter.StartBattle();
            CharacterObject talker = bandits.MemberRoster.GetTroopRoster().First().Character;
            bool released = false;
            m = CampaignMission.OpenCombatMissionWithDialogue(realScene, talker, 0);
            q = battles?.CurrentQuestFight;
            if (q != null) q.OnTalkReleased = _ => released = true;
            var stub = _world.GetMissionBehavior<CombatMissionWithDialogueController>();
            _check(ReferenceEquals(m, _world) && q?.TalkFirst == talker && stub is WorldCombatDialogue,
                   $"OpenCombatMissionWithDialogue in place: a talk with {talker.Name} first, the stand-in controller {stub?.GetType().Name ?? "missing"}");
            yield return 2f;
            int moving = _world.Agents.Count(a => a.IsActive() && a.Team == battles.EnemyTeam && a.GetTargetAgent() != null);
            _check(battles.InPlayerFight && !released, $"everyone holds for the talk ({moving} enemies with a target)");
            if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
            stub?.StartFight(false);   // what the quest's answer does on ConversationEndOneShot
            yield return 1f;
            _check(released, "the quest's StartFight released the fight");
            foreach (float w in KillEnemies(battles, 60f)) yield return w;
            seen.Clear();
            foreach (float w in _driveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null, seen)) yield return w;
            _check(!battles.InPlayerFight && _world.GetMissionBehavior<CombatMissionWithDialogueController>() == null,
                   "the talk-first fight ended, the stand-in controller gone");

            // 4. A street fight.
            Agent me = _world.MainAgent;
            if (me == null) { _check(false, "a player for the street fight"); yield break; }
            CharacterObject thugChar = Hero.MainHero.Culture.GangleaderBodyguard ?? Hero.MainHero.Culture.BasicTroop;
            Vec3 at = me.Position + me.LookDirection * 4f;
            Vec2 face = -me.LookDirection.AsVec2;
            Agent thug = _world.SpawnAgent(new AgentBuildData(thugChar).Team(_world.PlayerEnemyTeam).InitialPosition(in at).InitialDirection(in face).NoHorses(true));
            bool? won = null;
            wf.StartCustomFight(new List<Agent> { me }, new List<Agent> { thug }, false, false, w => won = w);
            _check(wf.IsThereActiveFight() && thug.Team == _world.PlayerEnemyTeam && _world.Mode == MissionMode.Battle,
                   $"StartCustomFight in the world: the thug on the street-fight team, mode {_world.Mode}");
            yield return 1f;
            _world.KillAgentCheat(thug);
            for (int i = 0; i < 20 && won == null; i++) yield return 0.5f;
            _check(won == true && !wf.IsThereActiveFight() && me.Team == _world.PlayerTeam && _world.Mode != MissionMode.Battle,
                   $"the street fight ended: won {won}, the player's team back {me.Team == _world.PlayerTeam}, mode {_world.Mode}");

            // 5. The settlement visit: hooks replayed, a location opener in place, the menu pump, the leave hook.
            Settlement town = Settlement.Find("town_EN1");
            var presence = Settlements.SettlementPresence.Instance;
            int runs0 = VisitMissionEvents.Runs;
            if (presence?.Inside != town)
            {
                // Walk in (as the people test does): stand by the tavern door, the visit starts on its own.
                NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
                for (int i = 0; i < 240 && loader != null && loader.Streamed && !loader.StreamComplete(town.StringId); i++) yield return 1f;
                (Vec3 door, Vec2 outward)? f = Interiors.Interiors.DoorFrame(town.StringId, "tavern");
                Agent p = _world.MainAgent;
                if (f != null && p != null)
                {
                    foreach (float w in CalradiaWorldEngine.Gameplay.Tests.MountTrace.Dismount(p, _record)) yield return w;   // (the real dismount: never a faded horse)
                    Vec2 xy = f.Value.door.AsVec2 + f.Value.outward * 2f;
                    var wp = new WorldPosition(_world.Scene, new Vec3(xy.x, xy.y, f.Value.door.z + 0.5f));
                    p.TeleportToPosition(new Vec3(xy.x, xy.y, wp.GetGroundZ() + 0.05f));
                }
                for (int i = 0; i < 40 && presence?.Inside != town; i++) yield return 0.5f;
            }
            for (int i = 0; i < 120 && VisitMissionEvents.Runs == runs0; i++) yield return 1f;
            _check(presence?.Inside == town && VisitMissionEvents.Runs > runs0, $"in {town.Name}: the quests' mission hooks replayed ({VisitMissionEvents.LastRun})");
            if (presence?.Inside != town) yield break;   // (the rest needs the visit: a town menu with no settlement throws)
            int loc0 = QuestScenes.LocationsTaken;
            Location centre = town.LocationComplex?.GetLocationWithId("center");
            m = CampaignMission.OpenTownCenterMission(realScene, centre, null, 0, "");
            _check(QuestScenes.LocationsTaken == loc0 + 1 && ReferenceEquals(m, _world), "OpenTownCenterMission for the town the player is in: nothing opened");
            _record("  step: the menu pump (a blocked EndMission)");
            int pumped0 = QuestScenes.Pumped;
            Campaign.Current.GameMenuManager.SetNextMenu("town");
            _world.EndMission();   // blocked: a quest's "end the town mission" (Rival Gang, the Spy Party)
            yield return 1f;
            _check(QuestScenes.Pumped > pumped0 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "town" && Campaign.Current.GameMenuManager.NextGameMenuId == null,
                   $"the menu pump after a blocked EndMission (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId})");

            // 6. A duel (the Spy Party's opener).
            _record("  step: the duel");
            PocketDuel duel = PocketDuel.Instance;
            CharacterObject spy = Hero.MainHero.Culture.Townsman ?? Hero.MainHero.Culture.BasicTroop;
            CharacterObject winner = null;
            int calls = 0;
            m = CampaignMission.OpenArenaDuelMission(town.LocationComplex.GetLocationWithId("arena").GetSceneName(town.Town.GetWallLevel()), town.LocationComplex?.GetLocationWithId("arena"), spy, false, false, w => { winner = w; calls++; }, 120f);
            _check(ReferenceEquals(m, _world) && duel.Busy, $"OpenArenaDuelMission in place (towards {town.Name}'s arena)");
            for (int i = 0; i < 90 && duel.Opponent == null; i++) yield return 1f;
            _check(duel.Opponent != null && duel.Opponent.Health >= 119f, $"the duel started {duel.Where} ({duel.Opponent?.Health:F0} health)");
            yield return 2f;
            duel.Concede(true);
            for (int i = 0; i < 20 && duel.Busy; i++) yield return 0.5f;
            _check(calls == 1 && winner == CharacterObject.PlayerCharacter && !duel.Busy && _world.MainAgent != null && _world.MainAgent.IsActive(),
                   $"the quest's callback once with the winner ({winner?.Name}, {calls} calls); the player back in control");
            if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
            yield return 2f;

            _record("  step: alleys");
            foreach (float w in Alleys(town, wf)) yield return w;
            _record("  step: the prison break");
            foreach (float w in PrisonBreak(town)) yield return w;
            _record("  step: followers");
            foreach (float w in Followers()) yield return w;

            int runs1 = VisitMissionEvents.Runs;
            presence?.Leave();
            _check(VisitMissionEvents.Runs > runs1 && presence?.Inside == null, "leaving: the quests' mission-ended hooks ran before the visit ended");
            _record($"  guard calls {QuestScenes.GuardCalls}, navigators {QuestScenes.Navigators} ({QuestScenes.NavigatorFailures} failed), street fights {wf.Fights}/{wf.Ended}");
        }

        // ---------------------------------------------------------------- 7. alleys

        private IEnumerable<float> Alleys(Settlement town, WorldFightHandler wf)
        {
            EndTalk();
            List<WorldAlleys.Area> areas = WorldAlleys.Areas(town.StringId);
            _check(areas.Count > 0, $"alleys: {town.Name} has {areas.Count} alley areas (native_alleys), {town.Alleys?.Count ?? 0} alleys in the campaign; {WorldAlleys.Retagged} spots taken for alleys");
            var handler = _world.GetMissionBehavior<MissionAlleyHandler>() as WorldAlleyHandler;
            _check(handler != null, "alleys: MissionAlleyHandler is in the world for the visit");
            if (handler == null) yield break;
            for (int i = 0; i < 30 && handler.ThugCount == 0; i++) yield return 1f;
            List<Agent> thugs = _world.Agents.Where(a => a.IsActive() && a.IsHuman && AlleyOf(a) != null).ToList();
            int inArea = thugs.Count(a =>
            {
                WorldAlleys.Area ar = areas.FirstOrDefault(x => "alley_" + x.Index == AlleyOf(a).Tag);
                return ar != null && ar.Centre.Distance(a.Position) <= ar.Radius + 3f;
            });
            _check(handler.ThugCount > 0 && inArea > 0, $"alleys: {handler.ThugCount} gang members known to the handler, {inArea} of {thugs.Count} standing in their alley's area");
            Alley gang = town.Alleys?.FirstOrDefault(x => x.State == Alley.AreaState.OccupiedByGangLeader && thugs.Any(a => AlleyOf(a) == x));
            if (gang != null && _world.MainAgent != null)
            {
                // The takeover brawl ("start the fight" with a thug): the player walks up to the alley first.
                Agent one = thugs.First(a => AlleyOf(a) == gang);
                _world.MainAgent.TeleportToPosition(one.Position + new Vec3(2f, 0f, 0f));
                yield return 1f;
                EndTalk();   // (a thug walks up to talk when the player comes near: "start the fight" ends that talk natively)
                yield return 0.5f;
                CampaignMission.Current.LastVisitedAlley = gang;
                int fights0 = wf.Fights;
                Exception err = null;
                try { handler.StartCommonAreaBattle(gang); } catch (Exception e) { err = e; }
                _check(err == null && wf.Fights == fights0 + 1 && wf.IsThereActiveFight(),
                       $"alleys: the takeover brawl for {gang.Name} is a street fight{(err != null ? " -- threw " + err.GetType().Name + ": " + err.Message : "")}");
                for (float t = 0f; t < 40f && wf.IsThereActiveFight(); t += 1f)
                {
                    foreach (Agent a in _world.Agents.Where(a => a.IsActive() && AlleyOf(a) == gang).ToList()) _world.KillAgentCheat(a);
                    yield return 1f;
                }
                _check(!wf.IsThereActiveFight() && wf.LastWon == true, $"alleys: the brawl won ({wf.LastWon}) -- native offers the alley");
                InformationManager.HideInquiry();
                CampaignEventDispatcher.Instance.OnAlleyClearedByPlayer(gang);   // "Leave it empty"
                yield return 1f;
                _check(gang.Owner == null && gang.State == Alley.AreaState.Empty, $"alleys: {gang.Name} left empty (owner {(gang.Owner != null ? gang.Owner.Name.ToString() : "none")}, {gang.State})");
            }
            else _record($"  alleys: no gang-held alley with people in {town.Name} -- the takeover brawl is not driven");

            EndTalk();
            _record("  step: the alley defence");
            // Defending an alley: the opener with the rosters native passes.
            var mine = TaleWorlds.CampaignSystem.Roster.TroopRoster.CreateDummyTroopRoster();
            mine.AddToCounts(CharacterObject.PlayerCharacter, 1, true);
            mine.AddToCounts(Hero.MainHero.Culture.BasicTroop, 3);
            var theirs = TaleWorlds.CampaignSystem.Roster.TroopRoster.CreateDummyTroopRoster();
            theirs.AddToCounts(TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<CharacterObject>("gangster_1") ?? Hero.MainHero.Culture.BasicTroop, 4);
            int def0 = WorldAlleys.Defences;
            IMission m = CampaignMission.OpenAlleyFightMission(town.LocationComplex.GetScene("center", town.Town.GetWallLevel()), 0, town.LocationComplex.GetLocationWithId("center"), mine, theirs);
            _check(ReferenceEquals(m, _world) && WorldAlleys.Defences == def0 + 1 && wf.IsThereActiveFight(), $"alleys: the defence fought on the spot ({WorldAlleys.LastDefence})");
            for (float t = 0f; t < 40f && wf.IsThereActiveFight(); t += 1f)
            {
                foreach (Agent a in _world.Agents.Where(a => a.IsActive() && a.Team == wf.QuestEnemy).Take(4).ToList()) _world.KillAgentCheat(a);
                yield return 1f;
            }
            yield return 2f;
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            _check(!wf.IsThereActiveFight() && theirs.TotalManCount == 0 && mine.TotalManCount == 4 && (menu == "manage_alley" || menu == "alley_fight_won" || menu == "alley_fight_lost"),
                   $"alleys: the defence over -- attackers' roster {theirs.TotalManCount}, the alley's {mine.TotalManCount}; menu {menu} (the player owns no alley here: native reads it as lost)");
            TaleWorlds.CampaignSystem.GameMenus.GameMenu.SwitchToMenu("town");
            yield return 1f;
        }

        /// <summary>A talk someone started (a thug walks up to the player in an alley) would hold the deferred steps.</summary>
        private static void EndTalk()
        {
            if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.EndConversation();
        }

        private static Alley AlleyOf(Agent a) => a.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator?.MemberOfAlley;

        // ---------------------------------------------------------------- 8. the prison break

        private IEnumerable<float> PrisonBreak(Settlement town)
        {
            WorldPrisonBreak w = WorldPrisonBreak.Instance;
            _check(w != null, "prison break: the controller is in the world");
            if (w == null) yield break;
            Location prison = town.LocationComplex?.GetLocationWithId("prison");
            string scene = prison?.GetSceneName(town.Town.GetWallLevel());
            // What the start_prison_break menu's "Start" leaves behind: the prisoner chosen, the launch flag.
            Hero prisoner = town.Party.PrisonRoster.GetTroopRoster().Select(e => e.Character.HeroObject).FirstOrDefault(h => h != null)
                            ?? Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h != Hero.MainHero && h.Clan != Clan.PlayerClan);
            var b = Campaign.Current.GetCampaignBehavior<SandBox.CampaignBehaviors.PrisonBreakCampaignBehavior>();
            HarmonyLib.AccessTools.Field(b.GetType(), "_prisonerHero").SetValue(b, prisoner);
            HarmonyLib.AccessTools.Field(b.GetType(), "_launchingPrisonBreakMission").SetValue(b, true);
            int breaks0 = WorldPrisonBreak.Breaks;
            IMission m = CampaignMission.OpenPrisonBreakMission(scene, prison, prisoner.CharacterObject);
            _check(ReferenceEquals(m, _world) && WorldPrisonBreak.Breaks == breaks0 + 1 && w.Running, $"prison break: OpenPrisonBreakMission({scene}) held in place for {prisoner.Name} ({w.Where})");
            if (!w.Running) yield break;
            for (int i = 0; i < 90 && (w.Prisoner == null || w.Guards.Count() < 8); i++) yield return 1f;
            bool inDungeon = Interiors.Interiors.Current?.LocationId == "prison";
            _check(inDungeon && w.Prisoner != null && w.Guards.Count() == 8,
                   $"prison break: in the dungeon ({inDungeon}), the prisoner {(w.Prisoner != null ? "in the cell" : "missing")}, {w.Guards.Count()} guards on patrol");
            _check(Interiors.Interiors.ExitHold?.Invoke() != null, "prison break: the way out is held before the prisoner is found");
            yield return 3f;
            _record($"  prison break: guards alarmed {w.Guards.Count(a => a.IsAlarmed())}");
            // Walk to the prisoner (by teleport) and talk.
            Agent me = _world.MainAgent;
            if (me != null && w.Prisoner != null) me.TeleportToPosition(w.Prisoner.Position + new Vec3(1f, 0f, 0f));
            yield return 1f;
            foreach (Agent g in w.Guards.ToList()) g.SetAlarmState(Agent.AIStateFlag.None);   // (the test came in by teleport)
            bool talked = Interaction.InteractionHub.Instance?.TryInteract(w.Prisoner) == true;
            _check(talked && w.InEscape && w.Following && w.Prisoner?.Team == _world.PlayerTeam,
                   $"prison break: the talk with the prisoner -- phase 2 ({w.InEscape}), following ({w.Following}), on the player's side ({w.Prisoner?.Team == _world.PlayerTeam}); last interaction {Interaction.InteractionHub.Instance?.LastInteraction}");
            yield return 2f;
            w.TestEscape();
            for (int i = 0; i < 20 && w.Running; i++) yield return 0.5f;
            string menu = Campaign.Current.CurrentMenuContext?.GameMenu?.StringId;
            _check(!w.Running && menu == "settlement_prison_break_success" && !Interiors.Interiors.IsInside && Interiors.Interiors.ExitHold == null && People.SettlementPeople.Claimed.Count == 0,
                   $"prison break: out with the prisoner -- {WorldPrisonBreak.LastResult}; menu {menu}; back in the street {!Interiors.Interiors.IsInside}");
            HarmonyLib.AccessTools.Field(b.GetType(), "_prisonerHero").SetValue(b, null);
            TaleWorlds.CampaignSystem.GameMenus.GameMenu.SwitchToMenu("town");
            yield return 1f;
        }

        // ---------------------------------------------------------------- 9. a character following the player

        private IEnumerable<float> Followers()
        {
            LocationEncounter enc = PlayerEncounter.LocationEncounter;
            Agent me = _world.MainAgent;
            if (enc == null || me == null) { _check(false, "followers: a visit to follow into"); yield break; }
            CharacterObject c = Hero.MainHero.Culture.Townsman ?? Hero.MainHero.Culture.BasicTroop;
            var data = new AgentData(new TaleWorlds.CampaignSystem.AgentOrigins.SimpleAgentOrigin(c)).Monster(TaleWorlds.Core.FaceGen.GetMonsterWithSuffix(c.Race, "_settlement"));
            var lc = new LocationCharacter(data, TaleWorlds.CampaignSystem.SandBoxManager.Instance.AgentBehaviorManager.AddFirstCompanionBehavior, "alley_2", true,
                                           LocationCharacter.CharacterRelations.Friendly, null, true);
            enc.AddAccompanyingCharacter(lc, true);
            int n0 = VisitMissionEvents.FollowersSpawned;
            VisitMissionEvents.SpawnFollowers();
            Agent f = VisitMissionEvents.FollowerAgents.LastOrDefault();
            _check(VisitMissionEvents.FollowersSpawned == n0 + 1 && f != null && f.Position.Distance(me.Position) < 4f && f.Team == _world.PlayerTeam,
                   $"followers: {c.Name} at the player's side ({(f != null ? f.Position.Distance(me.Position) : -1f):F1} m), on the player's team");
            yield return 2f;
            // (FollowAgentBehavior moves after a moving target; a teleported player stands still: its state is checked.)
            var active = f?.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator?.GetActiveBehavior() as SandBox.Missions.AgentBehaviors.FollowAgentBehavior;
            _check(active != null, $"followers: it follows the player (active behaviour {f?.GetComponent<SandBox.CampaignAgentComponent>()?.AgentNavigator?.GetActiveBehavior()?.GetType().Name ?? "none"})");
            enc.RemoveAccompanyingCharacter(lc);
        }

        /// <summary>Cheat blows on the enemy until the player's fight ends.</summary>
        private IEnumerable<float> KillEnemies(OpenWorldBattles battles, float seconds)
        {
            for (float t = 0f; t < seconds && battles.InPlayerFight; t += 1f)
            {
                foreach (Agent a in _world.Agents.Where(a => a.IsActive() && a.Team == battles.EnemyTeam).Take(5).ToList()) _world.KillAgentCheat(a);
                yield return 1f;
            }
        }
    }
}
