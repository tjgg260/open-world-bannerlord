using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Save;
using Helpers;
using SandBox.Conversation.MissionLogics;
using SandBox.View.Map;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "livingnew &lt;settlement&gt; &lt;time scale&gt; play:&lt;features&gt;": scripted gameplay tests in the living open
    /// world on a new campaign. Features (comma-separated, or "all"): harmony, context, screens, menu, interact, talk,
    /// settlement, simulation, escort, aftermath, save, captivity, defeat, saveload, pacing, fixes, parties, kingdom; "phase4" runs the
    /// kingdom and clan features of KingdomClan/AutoTestKingdom (notices, mercenary, vassal, council, armycall, followarmy,
    /// fief, clanparty, courtship), which also run one by one. Each step is driven from the application tick (screens pushed over the world pause
    /// the mission), records PASS/FAIL lines to autotest_result.txt, and the run ends with "AUTOTEST DONE".
    /// Nothing is saved except cwe_test_* saves, deleted again by the save test.
    /// </summary>
    public partial class AutoTestPlay
    {
        public static AutoTestPlay Current { get; set; }

        public static bool Requested => AutoTest.Enabled && (AutoTest.Mode == "livingnew" || AutoTest.Mode == "living") && AutoTest.Arguments.Any(a => a.StartsWith("play:"));

        /// <summary>This run's play test lists the feature by name ("play:sound,camera"): a feature behind a switch is on
        /// for it whatever battle_settings.txt says (an integration run sets no switches).</summary>
        public static bool Plays(string feature) => Requested &&
            AutoTest.Arguments.First(a => a.StartsWith("play:")).Substring(5).Split(',').Any(f => f.Trim() == feature);

        /// <summary>"realpace" on the launch line: the features at the pace the user plays (a feature that turned pacing off for itself
        /// gets it back at the next one).</summary>
        private static bool RealPace => AutoTest.Arguments.Contains("realpace");

        private static readonly string[] AllFeatures = { "harmony", "context", "screens", "menu", "interact", "talk", "settlement", "simulation", "escort", "aftermath", "save", "captivity", "defeat", "saveload", "pacing", "fixes", "parties", "ambush", "permanence", "kingdom" };

        /// <summary>"play:firsthours": the first hours of a campaign in one run -- the party walks along, a fight won and
        /// looted, a fight lost and the player taken, an escape, a save, and loading it back into the world.</summary>
        private static readonly string[] FirstHours = { "escort", "aftermath", "defeat", "saveload" };

        private Mission _world;   // a new one after a load (saveload)
        private readonly List<string> _features;
        private readonly List<string> _results = new List<string>();
        private readonly Dictionary<string, bool> _verdicts = new Dictionary<string, bool>();
        private IEnumerator<float> _script;
        private float _t, _waitUntil;
        private string _feature;
        private bool _featureFailed;
        private int _strayExceptions;

        public AutoTestPlay(Mission world)
        {
            _world = world;
            string arg = AutoTest.Arguments.First(a => a.StartsWith("play:")).Substring(5);
            _features = arg == "all" || arg.Length == 0 ? AllFeatures.ToList() : arg == "firsthours" ? FirstHours.ToList() : arg == "phase4" ? KingdomClan.AutoTestKingdom.Phase4.ToList() : arg.Split(',').Select(f => f.Trim()).Where(f => f.Length > 0).ToList();
            _script = Run().GetEnumerator();
            RealTimePacing.Override = RealPace;   // the other features at the launch's time scale; play:pacing turns it on
            Record($"play test: {string.Join(", ", _features)} on {world.SceneName}{(RealPace ? ", real pace" : "")}");
        }

        public void Tick(float dt)
        {
            if (_collectFrames) _frames.Add(dt * 1000f);
            if (_script == null) return;
            _t += dt;
            // The heartbeat every tick, waits included: beaten only after the wait, a word that waits 12 s or more (siegealarm's
            // bell strokes, things17 20261202_202214) read as a 12-18 s main-thread stall while frames ran at 20 ms.
            HangSampler.Arm();
            HangSampler.Beat("play test");
            if (_t < _waitUntil) return;
            bool more;
            try
            {
                more = _script.MoveNext();
            }
            catch (Exception e)
            {
                // Fail once, then move on: the feature is failed and dropped, and the script restarts with the next one.
                // An exception between features (clearing the world after one) is counted, and after a few the run
                // ends with what it has (integration run 2026-10-18: a conversation that could not end threw in
                // every Settle, and "FAIL parley" repeated until the runner closed the game).
                string failed = _feature;
                _feature = null;
                SimInput.Uninstall();
                Fail($"{failed ?? "(between features)"}: exception {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                if (failed != null)
                {
                    _verdicts[failed] = false;
                    Record($"FAIL {failed}");
                    int next = _features.IndexOf(failed) + 1;
                    _features.RemoveRange(0, Math.Min(next, _features.Count));
                }
                else if (++_strayExceptions >= 3)
                {
                    Record($"  (the world cannot be cleared between features: {_strayExceptions} exceptions -- the run ends here; not run: {string.Join(", ", _features)})");
                    foreach (string f in _features) _verdicts[f] = false;
                    _script = null;
                    try { Finish(); }
                    catch (Exception e2) { Fail($"finish: {e2.GetType().Name}: {e2.Message}"); TaleWorlds.Engine.Utilities.QuitGame(); }
                    return;
                }
                _script = Run().GetEnumerator();
                _waitUntil = _t + 2f;
                return;
            }
            if (!more)
            {
                _script = null;
                return;
            }
            _waitUntil = _t + _script.Current;
        }

        private IEnumerable<float> Run()
        {
            // The world first settles (streaming, the player's spawn).
            while (_world.MainAgent == null || OpenWorldCampaignContext.Current == null || _world.CurrentTime < 30f)
            {
                // (Restarted after a failed step that left the player down: back on their feet.)
                if (_world.CurrentTime > 40f && _world.MainAgent == null) _world.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                yield return 1f;
            }
            // The scripted steps must not be interrupted by the campaign: parties leave the player alone for the run
            // (a looter band met the player mid-test; its meeting talk ran in the world, but over the steps).
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
            // Test saves an earlier run could not delete (it crashed, or the PC went down): ours only, by prefix.
            foreach (string stale in MBSaveLoad.GetSaveFileNames().Where(n => n.StartsWith("cwe_test_")))
            {
                Record($"  stale test save {stale} deleted {MBSaveLoad.DeleteSaveGame(stale)}");
            }
            if (_home == null) _home = _world.MainAgent.Position;   // the start (a town gate): known to be reachable
            foreach (string f in _features.ToList())
            {
                foreach (float w in Settle()) yield return w;
                // Every word starts out of doors: one that ended inside a room left the next ones inside it. Batch 4 (20261127_164407):
                // things_tavern walked out, its door's use key took the player back in, and board, feast, skybirds and valley_ear ran
                // 14 minutes "inside" Sargot's tavern (indoor light, place sounds shut) while teleported about the valley.
                if (Interiors.Interiors.IsInside)
                {
                    string room = Interiors.Interiors.Current?.LocationId ?? "a room";
                    Interiors.Interiors.Exit();
                    for (int i = 0; i < 10 && Interiors.Interiors.IsInside; i++) yield return 0.5f;
                    Record($"  (the last word left the player inside the {room}: {(Interiors.Interiors.IsInside ? "STILL INSIDE" : "taken out")} before {f})");
                }
                _feature = f;
                _featureFailed = false;
                Unpin();   // (a word that died part-way left its pins)
                HeldOff.Clear();   // (an _off word holds its switch off for itself only)
                CalradiaWorldEngine.Gameplay.Ambush.Ambushes.TestNoLures = false;   // (an ambush step that failed part-way leaves it set)
                if (RealPace) RealTimePacing.Override = true;
                PopupCloser.Suspended = false;   // (a step that failed while answering a pop-up itself)
                _proofScreen = null;
                Record($"--- {f} (t={_t:F0}s, campaign {CampaignTime.Now})");
                if (Naval.NavalWorld.Enabled && !f.StartsWith("sail_")) NavalAshoreFirst();   // a step before left the party at sea with the player ashore (the sail_ words go on from where the last one left it)
                IEnumerable<float> steps;
                switch (f)
                {
                    case "harmony": steps = Harmony(); break;
                    case "context": steps = Context(); break;
                    case "screens": steps = Screens(false); break;
                    case "kingdom": steps = Screens(true); break;
                    case "escort": steps = Escort(); break;
                    case "aftermath": steps = Aftermath(); break;
                    case "defeat": steps = Defeat(); break;
                    case "saveload": steps = SaveLoad(); break;
                    case "saveas_pause": steps = SaveAsPause(); break;   // hotfix row 20 (save_screen_pause; not in "all")
                    case "menu": steps = Menu(); break;
                    case "interact": steps = Interact(); break;
                    case "talk": steps = Talk(); break;
                    case "save": steps = Save(); break;
                    case "settlement": steps = SettlementVisit(); break;
                    case "simulation": steps = Simulation(); break;
                    case "captivity": steps = Captivity(); break;
                    case "pacing": steps = PacingTest(); break;
                    case "fixes": steps = Fixes(); break;
                    case "map": steps = new WorldMap.AutoTestMap(_world, Check, Record).Run(); break;   // the world map on M (not in "all")
                    case "tollledger": steps = TollLedger(); break;   // HOTFIX_0_1_1 row 11: the toll table's growth by day, then an oversized table saved and loaded (last word: as shipped the load fails)
                    case "routend": steps = RoutEnd(); break;   // HOTFIX row 4's pair: a band broken and running, the won fight's end read before the aftermath (battle_rout_ends_encounter)
                    case "routend_off": HeldOff.Add("battle_rout_ends_encounter"); steps = RoutEnd(); break;   // 0.1's end: must fail (Wait, the encounter menu)
                    case "places_load": steps = ThingsWord(PlacesLoad()); break;   // HOTFIX row 23: the world's places read; a shrine ridden to, found, prayed at (run with set:alive_places_load_fix=1)
                    case "hunters_range": steps = ThingsWord(HuntersRange()); break;   // HOTFIX row 24: a hunt that came by itself does not freeze picking game (alive_hunters_range)
                    case "hunters_range_off": HeldOff.Add("alive_hunters_range"); steps = ThingsWord(HuntersRange()); break;   // 0.1's range held: shows the freeze when a herd stands 160-300 m off
                    case "hideout": steps = new Hideouts.AutoTestHideout(_world, Check, Record).Run(); break;
                    case "hideout_off": Pin("hideouts", "0"); steps = new Hideouts.AutoTestHideout(_world, Check, Record).Run(); break;   // the same with hideouts off for the word: must fail
                    case "hideoutorders": steps = new Hideouts.AutoTestHideout(_world, Check, Record).RunOrders(); break;   // a camp's wait and send troops (not in "all")
                    case "hideoutboss": steps = new Hideouts.AutoTestHideout(_world, Check, Record).RunBoss(); break;   // the boss's walk-out, talk and duel (not in "all")   // hideouts 5b (not in "all")
                    case "questscenes": steps = new Quests.AutoTestQuestScenes(_world, Check, Record, BringBandits, DriveEncounter, GoHome).Run(); break;   // VC4 (quest_scenes=1; not in "all")   // the world map on M (not in "all")
                    case "questscenes_off": Pin("quest_scenes", "0"); steps = new Quests.AutoTestQuestScenes(_world, Check, Record, BringBandits, DriveEncounter, GoHome).Run(); break;   // the same with quest_scenes off for the word: must fail
                    case "parties": steps = Parties(); break;
                    case "sight": steps = SightWord(false); break;   // R-92 line of sight, unforced (pins line_of_sight for its run; not in "all")
                    case "sight_off": steps = SightWord(true); break;   // the same with line_of_sight off for the word: must fail
                    case "ambush": steps = Ambush(); break;
                    case "ambushes": steps = Ambushes(); break;   // road ambushes both ways (turns the ambushes switch on for its run)
                    case "ambushes_off": HeldOff.Add("ambushes"); steps = Ambushes(); break;   // the same with ambushes held off: must fail
                    case "looting": steps = Looting(); break;   // physical looting and captured horses (turns physical_loot on for its run)
                    case "weather": steps = WeatherTest(); break;   // mud, fog, live weather (switches on for the run)
                    case "camp": steps = CampTest(); break;   // the camp pitched and struck
                    case "camp_evening": steps = CampEveningTest(); break;   // R-151 the evening at camp: the event, a companion comes over (camp_life_fire, companion_requests)
                    case "camp_off": HeldOff.Add("camp_pitch"); steps = CampTest(); break;   // the same with camp_pitch held off: must fail
                    case "survival": steps = SurvivalTest(); break;   // fatigue, water, fodder, foraging, the horse's wind
                    case "warmarks": steps = WarMarksTest(); break;   // battlefields, village scars, sacked towns (switch war_marks on for the run)
                    case "aftermath_pb": steps = AftermathTest(); break;   // R-143: war marks with sacks and carcasses, then a census of medic tents and prison wagons (switches on for the run; needs the PB companion staged)
                    case "realm": steps = Realm(); break;   // VC6 census: every kingdom and army action reached / missing / crash
                    case "chargen": steps = Chargen(); break;
                    case "chargen_window": steps = ChargenWindow(); break;
                    case "load_hold": steps = LoadHold(); break;
                    case "popin_ride": steps = PopinRide(); break;
                    case "autosave_calm": steps = AutosaveCalm(); break;
                    case "tournament": steps = TournamentAndPractice(); break;
                    case "tournamentcompat": steps = TournamentCompatTest(); break;   // compat_tournaments: the tournament and practice words with Tournaments XPanded / Arena Overhaul / More Arena Events loaded (AutoTestTournamentCompat; not in "all")
                    case "tournamentcompat_off": HeldOff.Add("compat_tournaments"); steps = TournamentCompatTest(); break;   // the same held off: must fail
                    case "tournament_off": Pin("world_tournaments", "0"); steps = TournamentAndPractice(); break;   // the same with world_tournaments off: must fail
                    case "permanence": steps = Permanence(); break;
                    case "pop_laps": steps = PopLaps(); break;   // R-129 D069: six laps across a real party's 350 m full-tier ring, the party ahead (AutoTestPopLaps; the pop_view pair's instrument, pop_gate_log judges; not in "all")
                    case "controls": steps = Controls(); break;
                    case "keyn": steps = KeyNTest(); break;   // the encyclopedia key alone (perf probe)
                    case "keys": steps = KeysTest(); break;   // Gameplay/Tests/AutoTestKeys (controls pass: simulated keyboard and pad)
                    case "keysprobe": steps = KeysProbeTest(); break;   // only crouch and J (the open controls)
                    case "keyreal": steps = KeyRealTest(); break;   // J and N through the operating system's keyboard (AutoTestScreenFrames)
                    case "screenframes": steps = ScreenFramesTest(); break;   // each map-bar screen opened twice: its frames, and the calls that take the time
                    case "raid": steps = Raid(); break;   // VC2: raid, defend, forage (switches vc2_raids on for the run)
                    case "singleorders": steps = SingleOrdersTest(); break;
                    case "gates": steps = Gates(); break;
                    case "hail": steps = Hail(); break;
                    case "waits": steps = Waits(); break;   // waiting in a castle and a village (vanilla completeness; not in "all")
                    case "surrender": steps = SurrenderTest(); break;   // yield to a lord who attacks (vanilla completeness; not in "all")
                    case "getaway": steps = GetAwayTest(); break;   // ride clear leaving men behind: native try-to-get-away (not in "all")
                    case "arenawatch": steps = ArenaWatchTest(); break;
                    case "arenawatch_off": Pin("world_tournaments", "0"); steps = ArenaWatchTest(); break;   // the same with world_tournaments off: must fail   // watch a tournament, the leaderboard (not in "all")
                    case "barter": steps = BarterTest(); break;   // barter with a lord over the world (not in "all")
                    case "partyscreen": steps = PartyScreenTest(); break;   // upgrade troops, recruit prisoners on the party screen (not in "all")
                    case "port": steps = Port(); break;   // a port town's harbourmaster: native's port menu, the shipyard, trade (vanilla completeness)   // meet or attack a party at will (vanilla completeness)
                    case "pacecheck": steps = PaceCheckTest(); break;   // pacing_swift_travel: the walk real with and without Swift Travel (AutoTestPace; not in "all")
                    case "pacecheck_off": HeldOff.Add("pacing_swift_travel"); steps = PaceCheckTest(); break;   // the same with the switch held off: must fail
                    case "pursuit": steps = PursuitTest(); break;   // Gameplay/Party/PartyPursuit: the rule, a chase's frames, its arrival (not in "all")
                    case "marchgait": steps = MarchGaitTest(); break;   // R-89 march_gait_world and march_paces: a big host's walk and halts, then a chase's paces (AutoTestMarchGait; not in "all")
                    case "marchgait_off": HeldOff.Add("march_gait_world"); HeldOff.Add("march_paces"); steps = MarchGaitTest(); break;   // the same with both held off: must fail
                    case "enlist": steps = EnlistTest(); break;   // R-112 step 0 and slice A: enlist by talk, the held party, a fight in the army, discharge, desertion (AutoTestEnlist; not in "all")
                    case "enlist_save": steps = EnlistSaveTest(); break;   // R-112: enlisted, save, end the game, load: the record, the attachment and the held party come back (AutoTestEnlistSave; not in "all")
                    case "enlist_off": HeldOff.Add("enlist"); steps = EnlistTest(); break;   // the same with enlist held off: the talk has no such line, every check must fail
                    case "siegealarm": steps = SiegeAlarmTest(); break;   // R-146 Phase 1 siege_alarm: a hostile host marches on the nearest town: bell, gates, walls, stand-down (AutoTestSiegeAlarm; pins its switches on; not in "all")
                    case "siegealarm_off": HeldOff.Add("siege_alarm"); steps = SiegeAlarmTest(); break;   // the same with siege_alarm held off: must fail
                    case "siegenews": steps = SiegeNewsTest(); break;   // R-146 siege_alarm_news: a host 9 km out; the town hears of it by word or sees it (AutoTestSiegeAlarm; not in "all")
                    case "siegealarm_gate": steps = SiegeAlarmGateTest(); break;   // R-146: a friendly host comes home to a gate the alarm shut: men at the doors, shot alarm_bunch (not in "all")
                    case "siegeword": steps = SiegeWordTest(); break;   // R-146 Phase 2 siege_by_dialogue: besiege, build and lift (or "assault") by talking to the captain, no menu seen (AutoTestSiegeAlarm; not in "all")
                    case "siegeword_off": HeldOff.Add("siege_by_dialogue"); steps = SiegeWordTest(); break;   // the same with siege_by_dialogue held off: must fail
                    case "battlesummary": steps = BattleSummaryTest(); break;   // R-146 battle_summary_in_world: after a bandit fight no menu or screen; the captain reports, prisoners freed by word (AutoTestBattleSummary; not in "all")
                    case "battlesummary_off": HeldOff.Add("battle_summary_in_world"); steps = BattleSummaryTest(); break;   // the same held off: must fail
                    case "marchcolumn": steps = MarchColumnTest(); break;   // party_column: the march order, scouts, the train on the road (AutoTestArmyMarch; not in "all")
                    case "marchcolumn_off": HeldOff.Add("party_column"); steps = MarchColumnTest(); break;   // the same with party_column held off: must fail
                    case "marchcamp": steps = MarchCampTest(); break;   // R-111 step 1, camp_march_day: the night camp follows the march day (AutoTestArmyMarch; not in "all")
                    case "marchcamp_off": HeldOff.Add("camp_march_day"); steps = MarchCampTest(); break;   // the same with camp_march_day held off: must fail
                    case "aicamp": steps = AiCampTest(); break;   // party_camp: a host's camp pitched, manned and struck (AutoTestArmyMarch; not in "all")
                    case "fielddeploy": steps = FieldDeployTest(); break;   // battle_deployment: the hosts form up from column, the stand-off the window, an ambush none (AutoTestFieldBattle; not in "all")
                    case "fieldhud": steps = FieldHudTest(); break;   // battle_hud: native's bar, table, feed and end panel in a fight (AutoTestFieldBattle; not in "all")
                    case "openerguard": steps = OpenerGuardTest(); break;   // battle_opener_running_fight: native's opener for an event fought in place is swallowed (HOTFIX row 47; not in "all")
                    case "staleorigin": steps = StaleOriginTest(false); break;   // battle_stale_origin_guard: a man struck down after his event finished (O5's crash; not in "all")
                    case "staleoriginoff": steps = StaleOriginTest(true); break;   // the same with the guard off: crashes as O5 did, so LAST in a run (not in "all")
                    case "fieldorders": steps = FieldOrdersTest(); break;   // battle_orders: the order bar proved, a target, fall back, retreat, rally, a general retreat (AutoTestFieldBattle; not in "all")
                    case "fieldmorale": steps = FieldMoraleTest(); break;   // battle_morale: falls shake men, men run, armies break, both sides (AutoTestFieldBattle; not in "all")
                    case "fieldmorale_off": HeldOff.Add("battle_morale"); steps = FieldMoraleTest(); break;   // the same with battle_morale held off for the fight: must fail
                    case "fieldcaptains": steps = FieldCaptainsTest(); break;   // battle_captains: lords and companions lead formations (AutoTestFieldBattle; not in "all")
                    case "livery": steps = LiveryTest(); break;   // troop_livery (R-102): banners on shields, the side's colours, in the world and a lord's fight (AutoTestLivery; not in "all")
                    case "fieldchoices": steps = FieldChoicesTest(); break;   // battle_choices: send troops, demand surrender, surrender (AutoTestFieldBattle; not in "all")
                    case "closein": steps = CloseInTest(); break;   // fight_close_in: men without formations come to blows, shown battles end in view (AutoTestAiWorld; not in "all")
                    case "arrivals": steps = ArrivalsTest(); break;   // party_arrivals: through the gate, in and out (AutoTestAiWorld; not in "all")
                    case "permanent": steps = PermanentTest(true); break;   // party_permanent: nobody of a fight vanishes in view as it ends (AutoTestPermanent; not in "all")
                    case "permanent_off": steps = PermanentTest(false); break;   // the same with the switch off: must fail
                    case "witnesses": steps = WitnessesTest(true); break;   // party_witnesses: a caravan joins the player's fight, villagers flee (AutoTestWitnesses; not in "all")
                    case "witnesses_off": steps = WitnessesTest(false); break;   // the same with the switch off: must fail
                    case "callhelp": steps = CallHelpTest(true); break;   // party_call_help: "Call ... to help" mid-fight, the caravan joins (AutoTestWitnesses; not in "all")
                    case "callhelp_off": steps = CallHelpTest(false); break;   // the same with the switch off: must fail
                    case "haillords": steps = HailLordsTest(true); break;   // party_hail_lords: a field lord met through the native encounter (AutoTestWitnesses; not in "all")
                    case "haillords_off": steps = HailLordsTest(false); break;   // the same with the switch off: must fail
                    case "roadsnap": steps = RoadSnapTest(); break;   // party_road_snap: columns on the road, not on the path's chords (AutoTestAiWorld; not in "all")
                    case "closein_off": HeldOff.Add("fight_close_in"); steps = CloseInTest(); break;   // the same with fight_close_in held off: must fail
                    case "arrivals_off": HeldOff.Add("party_arrivals"); steps = ArrivalsTest(); break;   // the same with party_arrivals held off: must fail
                    case "visitcamps": steps = VisitCampsTest(); break;   // party_visit_camps: a lord's heroes go in, his men camp outside (AutoTestVisits; not in "all")
                    case "visitcamps_off": HeldOff.Add("party_visit_camps"); steps = VisitCampsTest(); break;   // the same with party_visit_camps held off: must fail
                    case "roadsnap_off": HeldOff.Add("party_road_snap"); steps = RoadSnapTest(); break;   // the same with party_road_snap held off: must fail
                    case "pursuit_off": HeldOff.Add("party_pursuit"); steps = PursuitTest(); break;   // the same with party_pursuit held off: must fail
                    case "formations_off": HeldOff.Add("enemy_formations"); steps = FormationsTest(); break;   // the same with enemy_formations held off at runtime: must fail
                    case "formations": steps = FormationsTest(); break;   // enemy_formations as launched: run with =1, and with =0 (must fail) (AutoTestFormations; not in "all")
                    case "navwrite": steps = NavWrite(); break;   // runtime-written navmesh prefabs (AutoTestNavWrite)
                    case "curfewcost": steps = CurfewCost(); break;   // Gameplay/Routines/CurfewGates (performance run 2026-10-20)
                    case "lastingwounds": steps = new Combat.AutoTestLastingWounds(_world, Check, Record).Run(); break;   // combat_lasting_wounds (not in "all")
                    case "fighterai": steps = new Combat.AutoTestFighterAI(_world, Check, Record, GoHome).Run(); break;   // HumanAIComponent's cost on world fighters (not in "all")
                    case "directions": steps = new Combat.AutoTestDirections(_world, Check, Record, BringBandits, b => FightBandits(b, false), GoHome).Run(); break;   // directional strikes (not in "all")
                    case "combat3": steps = new Combat.AutoTestCombat3(_world, Check, Record, BringBandits, b => FightBandits(b, false), GoHome).Run(); break;   // combat tier 3 switches (not in "all")
                    case "combat2": steps = new Combat.AutoTestCombat2(_world, Check, Record, BringBandits, b => FightBandits(b, false), GoHome).Run(); break;   // combat tier 2 switches (not in "all")
                    case "movement": steps = new Movement.AutoTestMovement(_world, Check, Record, GoHome).Run(); break;   // move_* switches (not in "all")
                    case "anims": steps = new Combat.AutoTestAnims(_world, Check, Record, GoHome).Run(); break;   // our combat clips (CombatAnims; not in "all")
                    case "roadside": steps = RoadsideTest(); break;
                    case "roadside_escort": steps = RoadsideEscort(); break;   // refugees forced (the stage), escorted by talk and walked with: over the junctions, the escort ends
                    case "roadside_escort_off": HeldOff.Add("alive_roadside_escort_walk"); steps = RoadsideEscort(); break;   // 0.1's walk: must fail   // pilgrims, refugees, a broken wagon, the wounded (not in "all")
                    case "roadside_off": HeldOff.Add("alive_encounters"); steps = RoadsideTest(); break;   // the same with alive_encounters held off: must fail
                    case "tavern": steps = TavernTest(); break;   // tavern music and board games (not in "all")
                    case "hallstep": steps = HallStepTest(); break;   // the door's fade into the start town's hall and out (quiet_gc's fade; not in "all")
                    case "tavern_off": HeldOff.Add("alive_tavern"); steps = TavernTest(); break;   // the same with alive_tavern held off: must fail
                    case "fishing": steps = FishingTest(); break;   // fishing at the water's edge, men fishing in camp (not in "all")
                    case "fishing_off": HeldOff.Add("alive_fishing"); steps = FishingTest(); break;   // the same with alive_fishing held off: must fail
                    case "navalbattle": steps = NavalBattle(); break;   // VC1 sea battle (War Sails world; not in "all")
                    case "shipsdry": steps = ShipsDryPlay(); break;   // a ship over a DRY cell next to open sea (shipsdryat:x,y; HOTFIX_0_1_1 row 14; not in "all")
                    case "seasons": steps = SeasonsPlay(); break;   // R-97: season switches keep grass and trees (AutoTestSeasons; set:season_path=2; seasonswitches:N, seasonsat:x,y; not in "all")
                    case "riverships": steps = RiverShipsPlay(); break;   // ships on the rivers (War Sails world; not in "all")
                    case "rivership": steps = RiverShipShotPlay(); break;   // a ship on a river photographed from its bank (rivershipat:x,y; not in "all")
                    case "embark": steps = Embark(); break;         // embark anywhere (War Sails world; not in "all")
                    case "riverports": steps = RiverPortBerths(); break;   // the river ports' berths and moored ships only (not in "all")
                    case "portaudit": steps = PortAudit(); break;   // boats and docks in the water, every port's berth (not in "all")
                    case "ferry": steps = GateOpen(f) ? Naval.FerryTest.Run(_world, Check, Record, SaveLoadShot) : Enumerable.Empty<float>(); break;   // War Sails' ferry, ridden (not in "all")
                    case "navalplay": steps = GateOpen(f) ? Naval.NavalPlayStep.Run(_world, Check, Record) : Enumerable.Empty<float>(); break;   // the navalplay sequence as a step (not in "all")
                    case "setsail": steps = GateOpen(f) ? Naval.SetSailTest.Run(_world, Check, Record) : Enumerable.Empty<float>(); break;   // the port menu's "Set sail": aboard at the berth (not in "all")
                    case "helmfp": steps = GateOpen(f) ? Naval.HelmFpTest.Run(_world, Check, Record) : Enumerable.Empty<float>(); break;   // helm_first_person: first person at the helm, the camera key, the ballista (R-108 a; not in "all")
                    case "blockade": steps = GateOpen(f) ? Naval.BlockadeTest.Run(_world, Check, Record, SaveLoadShot) : Enumerable.Empty<float>(); break;   // a besieged port's blockade ships (not in "all")
                    case "portage": steps = PortageTest(); break;   // portage (War Sails world; not in "all")
                    case "riverportage": steps = RiverPortageWord(); break;   // launch, sail, Ctrl+G over a ridge, relaunch (War Sails world; the valley window; not in "all")
                    case "sail_shut": steps = SailShut(); break;   // the gate SHUT: no way to sea offered (AutoTestSail; no sail_gate.txt; not in "all")
                    case "sail_embark": case "sail_cross": case "sail_fight": case "sail_saveload": case "sail_raft": case "sail_discard": steps = SailWord(f); break;   // the gate-opening proof (AutoTestSail, Naval/SailTest; a module copy with sail_gate.txt; not in "all")
                    case "roads": steps = RoadsTest(); break;   // roads R6a/b/d (not in "all")
                    case "questscroll": steps = QuestScrollTest(); break;   // the quests screen as a scroll (not in "all")
                    case "heraldry": steps = HeraldryTest(); break;   // society (WISHLIST_SOCIETY_WAR 10; not in "all")
                    case "recognition": steps = RecognitionTest(); break;   // society 3
                    case "crime": steps = CrimeTest(); break;   // society 4
                    case "townfight": steps = TownFightTest(); break;   // Gameplay/Society/LawLogic (user, 2026-10-19)
                    case "bardsong": steps = BardSong(); break;   // the 0.1.1 bard hotfix's proof: "Sing of my deeds" with a deed that is not a fight's (after townfight)
                    case "parley": steps = ParleyTest(); break;   // society 6
                    case "fightresolves": steps = FightResolves(); break;   // fights always end (KeepFightGoing; not in "all")
                    case "wilderness": steps = WildernessTest(); break;   // inns, posts, tolls, camps, ruins (not in "all")
                    case "road_posts": steps = RoadPostsTest(true); break;    // R-156 4c: the chain by sight, horn, toll talk, relay horses (not in "all")
                    case "road_posts_off": steps = RoadPostsTest(false); break;   // its off arm
                    case "knowledge": steps = KnowledgeTest(); break;     // news travels physically (not in "all")
                    case "news_travels": Pin("news_ask", "1"); steps = ThingsWord(NewsTravels()); break;       // AutoTestNewsTravels: a raid ~20 km off reaches Sargot late; its keeper tells it on "What news?"
                    case "news_travels_off": Pin("news_ask", "0"); steps = ThingsWord(NewsTravels()); break;   // the off arm: the news travels, but "What news?" is not offered
                    case "far_sounds": Pin("far_sounds", "1"); steps = ThingsWord(FarSoundsWord()); break;     // AutoTestFarSounds (R-149): work or dogs by day, a bell at the hour, from far off
                    case "far_sounds_off": Pin("far_sounds", "0"); steps = ThingsWord(FarSoundsWord()); break; // the off arm: nothing heard
                    case "messengers": steps = MessengersTest(); break;   // couriers and letters (not in "all")
                    case "dialogue": steps = DialogueTest(); break;       // ask, share, act (not in "all")
                    case "routines": steps = Routines(); break;   // routines, curfew (AutoTestRoutines)
                    case "routines_off": HeldOff.Add("routines"); HeldOff.Add("curfew"); steps = Routines(); break;   // the same with routines and curfew held off: must fail
                    case "festival": steps = Festival(); break;   // market and feast days
                    case "night": steps = NightTorches(); break;   // torches, D12 spotting
                    case "night_off": HeldOff.Add("torches"); steps = NightTorches(); break;   // the same with torches held off: must fail
                    case "compass": steps = CompassTest(); break;   // the HUD compass strip (launch with set:compass_hud=1; R-95)
                    case "compass_off": steps = CompassTest(); break;   // the same on a launch without the switch: must fail
                    case "wildlife": steps = WildlifeTest(); break;   // herds, flight, hunting (not in "all")
                    case "hunting": steps = HuntingTest(); break;   // KCD hunting: biome streaming, senses, kill, butcher, poaching, wolves (not in "all")
                    case "hunting_off": HeldOff.Add("wildlife"); steps = HuntingTest(); break;   // the same with wildlife held off: must fail
                    case "skybirds": steps = SkyBirdsTest(); break;   // R-127: rooks, the buzzard and swallows in the valley sky, pictures and the tick's cost (not in "all")
                    case "strikekill": steps = StrikeKillTest(false); break;   // run 20261107_153352's crash: beasts killed mid-strike, wildlife_strike_guard held at 0 (a crash expected; not in "all")
                    case "strikekill_guard": steps = StrikeKillTest(true); break;   // the same with the guard on: every kill goes through, the game running
                    case "baggage": steps = BaggageTest(); break;     // the baggage train (not in "all")
                    case "banter": steps = BanterTest(); break;   // companions' remarks (AutoTestCompanions)
                    case "campfire": steps = CampfireTest(); break;
                    case "properties": steps = PropertiesTest(); break;   // house, chest, workshop foreman, servant
                    case "court": steps = CourtTest(); break;   // changes the test campaign: the nearest town becomes yours
                    case "sound": steps = SoundTest(); break;     // §11 (world_music=1; not in "all")
                    case "camera": steps = CameraTest(); break;   // §12 (world_camera=1, photo_mode=1; not in "all")
                    case "combat": steps = new Combat.AutoTestCombat(_world, Check, Record, BringBandits, b => FightBandits(b, false), GoHome).Run(); break;   // combat_* switches (not in "all")
                    case "worklife": steps = WorkLifeTest(); break;   // Gameplay/Alive (alive_work)
                    case "worksites": steps = WorkSitesTest(); break;   // the countryside work sites (WorkSites.cs; alive_work)
                    case "ridephotos": steps = RidePhotosTest(); break;   // field workers and a flock photographed from a path point, refuses a shot with too few in frame (R-119 week 5; field_work, pasture_flocks, workseason:autumn,5)
                    case "castleshots": steps = CastleShotsTest(); break;   // the castle's garrison photographed: the tour's photo camera at a computed spot, refuses a shot that shows fewer than two men (R-119 week 5; spots from tools/world/people_shots.py as pairs.tsv)
                    case "castlewatch": steps = CastleWatchTest(); break;   // a castle's garrison seen from outside, by the hour (R-119 week 5 P6a; castle_garrison_outside, castle_watch, castle_night from set: words; not in "all")
                    case "worksites_off": HeldOff.Add("alive_work"); steps = WorkSitesTest(); break;   // the same with alive_work held off: must fail
                    case "townevents": steps = TownEventsTest(); break;   // weddings and funerals held in the towns (alive_events)
                    case "lifeevents": steps = LifeEventsTest(); break;
                    case "incidents": steps = IncidentsTest(); break;   // Gameplay/Alive: native incidents made physical (alive_incidents)   // Gameplay/Alive: the crier (alive_events)
                    case "jobs": steps = JobsTest(); break;   // odd jobs as native issues, notice boards (not in "all")
                    case "jobs_off": HeldOff.Add("alive_jobs"); steps = JobsTest(); break;   // the same with alive_jobs held off: must fail
                    case "brawl": steps = BrawlTest(); break;   // a tavern brawl: fists only, nobody dies (not in "all")
                    case "brawl_off": HeldOff.Add("alive_tavern"); steps = BrawlTest(); break;   // the same with alive_tavern held off: must fail
                    case "discover": steps = DiscoverTest(); break;   // ruins, shrines, lookouts found (not in "all")
                    case "contests": steps = ContestsTest(); break;   // archery, the race, wrestling (not in "all")
                    case "things_road": steps = ThingsWord(ThingsRoad()); break;   // THINGS_TO_DO_STATUS: start to finish, nothing forced (not in "all")
                    case "things_road_off": foreach (string k in new[] { "alive_roadside_hold", "alive_wayside", "alive_foraging_saddle", "alive_foraging_sight", "alive_fishing_saddle", "alive_places_saddle" }) HeldOff.Add(k); steps = ThingsWord(ThingsRoad()); break;   // the road's things held off: must fail
                    case "things_hunt": steps = ThingsWord(ThingsHunt()); break;
                    case "things_aiinfluence": steps = ThingsWord(ThingsAiInfluence()); break;   // R-158 compat_aiinfluence_bridge: the AI Influence bridge (with -ExtraModules "...*AIInfluence"; its pair: without; talk arm only with set:compat_aii_test_talk=1)
                    case "things_livingeconomy": steps = ThingsWord(ThingsLivingEconomy()); break;   // compat_living_economy: the bridge, the stalls against Living Economy's stock, the dearth queue, the crowd (with -ExtraModules BetterEconomy; not in "all")
                    case "things_customspawns": steps = ThingsWord(ThingsCustomSpawns()); break;   // compat_customspawns: a week's wait in Sargot, the village loop, a hail (with -ExtraModules "CustomSpawns*CalradiaAtWar" set:compat_customspawns=1; its pair: the same word without them)
                    case "things_sas": steps = ThingsWord(ThingsSas()); break;   // R-163 compat_sas_world: enlist with a lord by SaS's own talk, the column, the quartermaster's talk, save and load, nothing over the world (-ExtraModules "Bannerlord.Harmony*ServeAsSoldier"; AutoTestThingsSas; not in "all")
                    case "things_sas_off": HeldOff.Add("compat_sas_world"); steps = ThingsWord(ThingsSas()); break;   // the same held off (launch with set:compat_sas_world=0 too): must fail at the bridge and the quartermaster
                    case "things_diplomacy": steps = ThingsWord(ThingsDiplomacy()); break;   // R-163 compat_diplomacy: four campaign hours in Sargot; envoys, wars, peaces and pacts cried, nothing over the world; what did not happen is a skip (Diplomacy and its libraries in -ExtraModules; AutoTestThingsDiplomacy; not in "all")
                    case "things_diplomacy_off": HeldOff.Add("compat_diplomacy"); HeldOff.Add("diplomacy_news"); steps = ThingsWord(ThingsDiplomacy()); break;   // the same held off (launch with set:compat_diplomacy=0 set:diplomacy_news=0 too): must fail at the bridge
                    case "moversail": steps = MoverSailTest(); break;   // physx_park_movers' proof: run with and without set:physx_park_movers=1 (not in "all")
                    case "treeproof": steps = TreeProofTest(); break;   // physx_park_far_statics' proof: run with and without set:physx_park_far_statics=1 (not in "all")
                    case "things_jobs": steps = ThingsWord(ThingsJobs()); break;
                    case "things_board": steps = ThingsWord(ThingsBoard()); break;   // the start town's notice board read by the use key; with set:board_places=1 the way to each giver, sheets about real places, a sheet pencilled on the map
                    case "things_gate": steps = ThingsWord(ThingsGate()); break;   // a gate shift from the board, travellers dealt with by talk (launch with set:alive_jobs_gate_share=1)
                    case "things_tavern": steps = ThingsWord(ThingsTavern()); break;   // a shut tavern's yard: a drink, a rumour, dice, arm-wrestling, the brawl, by talk and the attack key (launch with set:alive_tavern_yard=1)
                    case "things_house": steps = ThingsWord(ThingsHouse()); break;   // a house rented at its door, entered, the servant and the chest (launch with set:house_servant_at_once=1)
                    case "things_feast": steps = ThingsWord(ThingsFeast()); break;   // a feast day's contests: the boards' word of them, the archery with a wager (launch with set:alive_contests_feast=1 set:alive_contests_far_notice=1)
                    case "things_wrestle": steps = ThingsWord(ThingsWrestle()); break;   // the festival wrestling by talk with a wager, every bout fought with the attack key
                    case "things_campfire": steps = ThingsWord(ThingsCampfire()); break;   // T makes camp, the fire from its menu, a story and good night in the real talk
                    case "things_innseam": steps = ThingsWord(ThingsInnSeam()); break;   // AutoTestThingsInn: a roadside inn's yard through the tavern seam (R-88; set:alive_tavern_inn_extras=1)
                    case "things_tag": steps = ThingsWord(ThingsTag()); break;   // AutoTestThingsSmall: "(has a task)" on a notable with an open issue
                    case "things_well": steps = ThingsWord(ThingsWell()); break;   // AutoTestThingsSmall: a drink at a town well by the use key
                    case "town_idles": steps = ThingsWord(TownIdlesWord()); break;   // AutoTestTownIdles: idles by themselves in the market at 10:00 and 19:00 (set:town_idles=1; start in Sargot)
                    case "town_idles_off": Pin("town_idles", "0"); steps = ThingsWord(TownIdlesWord()); break;
                    case "things_passing": steps = ThingsWord(ThingsPassing()); break;   // D107 (AutoTestThingsPassing): walking Sargot's streets, someone passing speaks within two minutes (set:ambient_talk=1 set:ambient_talk_passing=1 set:voice_lines=1; start in Sargot)
                    case "things_passing_off": Pin("ambient_talk_passing", "0"); steps = ThingsWord(ThingsPassing()); break;   // the same with passing remarks held off: must fail at "in passing"
                    case "carry_loads": Pin("carry_loads", "1"); steps = ThingsWord(TownIdlesWord()); break;   // R-144: carriers with native's mix of loads (and every town_idles question; start in Sargot)
                    case "children": steps = ThingsWord(ChildrenWord()); break;   // D159: town children have children's bodies (age under 14, shorter than the grown), with a picture (start in Sargot)
                    case "carry_loads_off": Pin("carry_loads", "0"); steps = ThingsWord(TownIdlesWord()); break;   // the off arm: every carrier on the rolled bed (records only)
                    case "pass_reactions": Pin("pass_reactions", "1"); steps = ThingsWord(PassReactionsWord(false)); break;   // R-148: people react as you pass (start in Sargot)
                    case "evening": Pin("evening_life", "1"); steps = ThingsWord(EveningWord()); break;   // D161: the town goes home at dusk (start in Sargot at 18 h)
                    case "evening_off": Pin("evening_life", "0"); steps = ThingsWord(EveningWord()); break;   // D161: the off arm (the same counts)
                    case "pass_reactions_off": Pin("pass_reactions", "0"); steps = ThingsWord(PassReactionsWord(false)); break;   // the off arm: must fail at "reactions begin"
                    case "player_greet": Pin("pass_reactions", "1"); Pin("player_greet", "1"); steps = ThingsWord(PassReactionsWord(true)); break;   // R-148: the greeting key's greeting and the answers
                    case "town_idles_pb": Pin("town_idles", "1"); Pin("town_idles_pb", "1"); Pin("pb_assets", "1"); steps = ThingsWord(TownIdlesWord(true)); break;   // R-144: the same with Persistent Bannerlord's guard/beggar/floor clips (stage_pb.ps1 first); its off arm is play:town_idles   // the same with town_idles held off: must fail at "idles begin"
                    case "things_shippool": steps = ThingsWord(ThingsShipPool()); break;   // AutoTestShipPool: a sea raiders' camp ridden up to, left and come back to (naval_ship_pool 0 vs 2)
                    case "things_unseen": steps = ThingsWord(ThingsUnseen()); break;   // AutoTestThingsUnseen: closing-time drunks and market carts, where they come and go (NPC audit 44, 45)
                    case "things_offer_save": steps = ThingsOfferSave(); break;   // AutoTestThingsOffer: a carried offer over a save and load, as shipped then couriers_offers_saved (HOTFIX row 18)
                    case "things_arena": steps = ThingsWord(ThingsArena()); break;   // an arena practice round from the master's talk, then the leave step in both arms (arena_leave_forfeit 0 then 1); HOTFIX row 27
                    case "things_keys": steps = ThingsKeys(); break;   // AutoTestThingsKeys: every key the game's tables and our code bind (reads only; the key proposals)
                    case "things_camp": steps = ThingsWord(new Hideouts.AutoTestHideout(_world, Check, Record).RunThings()); break;
                    case "things_camp_ride_off": HeldOff.Add("camp_waits_for_column"); steps = ThingsWord(ThingsCampRide()); break;   // the plain ride-in at the shipping settings: the men join inside 60 s (fails in batches 3-5)
                    case "things_camp_hold": steps = ThingsWord(ThingsCampHold(false)); break;   // camp_waits_for_column, 40 men, mortal: the camp waits for the column, you win alive (CAMP_FIGHT_PLAN)
                    case "things_camp_hold_off": HeldOff.Add("camp_waits_for_column"); steps = ThingsWord(ThingsCampHold(false)); break;   // its off arm (own load, the same hideout:<id>)
                    case "things_camp_hold_start": steps = ThingsWord(ThingsCampHold(true)); break;   // camp_waits_for_column, the new game's party, mortal: warned, never alone at the first blow, rides out alive
                    case "things_camp_hold_start_off": HeldOff.Add("camp_waits_for_column"); steps = ThingsWord(ThingsCampHold(true)); break;   // its off arm (own load, the same hideout:<id>)
                    case "things_camp_posts": steps = ThingsWord(ThingsCampPosts()); break;   // hideout_posts_roll: the camp holds its passes and raised spots (more than 0 posted); off arm: things_camp
                    case "things_camp_stall": HeldOff.Add("camp_waits_for_column"); steps = ThingsWord(ThingsCampStall()); break;   // fight_stall_men_clock: the plain ride-in, the camp not waiting; the fight ends, the camp cleared (off arm: things_camp_ride_off)
                    case "things_loot": steps = ThingsWord(ThingsLoot()); break;   // things_camp with the loot on the men who wore it (loot_bodies)
                    case "things_loot_off": HeldOff.Add("loot_bodies"); steps = ThingsWord(ThingsLoot()); break;   // 0.1's round-robin: must fail at "lies on the men who wore it"
                    case "things_loot2": steps = ThingsWord(ThingsLoot(2)); break;   // the KCD2 way: the dead carry all they wore (loot_bodies=2)
                    case "things_gather": steps = ThingsWord(ThingsGather()); break;
                    case "things_woodchop": steps = ThingsWord(ThingsWoodchop()); break;   // R-137 alive_woodchop: the chopping block by a village, paid, carried, burnt in camp
                    case "things_woodchop_off": HeldOff.Add("alive_woodchop"); steps = ThingsWord(ThingsWoodchop()); break;   // held off: must fail at "the block laid"
                    case "fell_tree": steps = ThingsWord(FellTree()); break;   // R-137 tree_felling: a cell tree felled, kept felled over a stream-back and a reload
                    case "fell_tree_off": HeldOff.Add("tree_felling"); steps = ThingsWord(FellTree()); break;
                    case "land_marks": steps = ThingsWord(LandMarksWord()); break;   // R-142 land_marks: fields by the plan, kilns, mine faces and spoil, a (forced) raid's burned corn, the ledger over a reload   // held off: must fail at "the fell point is offered"
                    case "things_gather_off": HeldOff.Add("alive_foraging_saddle"); HeldOff.Add("alive_foraging_sight"); HeldOff.Add("alive_fishing_saddle"); HeldOff.Add("alive_wayside"); HeldOff.Add("alive_fishing_strike_key"); steps = ThingsWord(ThingsGather()); break;   // gathering held off: must fail
                    case "things_worksite": steps = ThingsWord(ThingsWorksite()); break;   // alive_work_tasks: told from the saddle, a hand lent, produce bought
                    case "things_contest": steps = ThingsWord(ThingsContest()); break;   // a festival archery contest entered by talk, real arrows
                    case "things_wolves": steps = ThingsWord(ThingsWolves()); break;   // a wild night: no pack switched off; a pack by itself, fought, skinned
                    case "things_joinhunt": steps = ThingsWord(ThingsJoinHunt()); break;   // village hunters by themselves, asked at the prompt, a beast taken, the share (alive_hunters_stalk)
                    case "things_joinhunt_off": HeldOff.Add("alive_hunters_stalk"); steps = ThingsWord(ThingsJoinHunt()); break;   // the hunters' stalk held off (0.1's hunters): must fail at the beast
                    case "things_huntjob": steps = ThingsWord(ThingsHuntJob()); break;   // a headman's hunting contract taken by talk, hunted with arrows, told and paid
                    case "things_worldquest": steps = ThingsWord(ThingsWorldQuest()); break;   // R-126: a hunt or warning the world made near the player, by itself; taken by talk, done, told and paid; a seen band reported
                    case "things_roadall": steps = ThingsWord(ThingsRoadAll()); break;   // the road ride, every scene met, the director's rest cut to 90 s (alive_encounters_cooldown)
                    case "things_overheard": steps = ThingsWord(ThingsOverheard()); break;   // R-94: an unforced walk through the market and a ride past a field gang; passes only if a voiced line is overheard in each (set: ambient_talk, _3d, _subtitles, voice_lines)
                    case "things_valley_ear": steps = ThingsWord(ThingsValleyEar()); break;   // R-94: ridden past a mill, an inn, a farm and into a working gang; place sounds and valley talk heard by themselves (set: place_sounds, place_sounds_flocks, ambient_talk, voice_lines)
                    case "things_letters": steps = ThingsWord(ThingsLetters()); break;   // R-160 living_letters: a companion leads a courier party, seen riding; handed back
                    case "things_places": steps = ThingsWord(ThingsPlaces()); break;   // a ruin and a shrine told of from the saddle, ridden over to, used through their prompt (alive_places_saddle)
                    case "things_places_off": HeldOff.Add("alive_places_saddle"); steps = ThingsWord(ThingsPlaces()); break;   // the telling held off: must fail
                    case "things_ambush_off": HeldOff.Add("battle_rout_ends_encounter"); steps = ThingsWord(ThingsAmbush()); break;   // 0.1's end of a won fight only (the lure ahead stays on): must fail at the menus when men ran -- the 0.1.1 pair
                    case "things_ambush_lureoff": HeldOff.Add("ambush_lure_ahead"); steps = ThingsWord(ThingsAmbush()); break;   // 0.1's lure only: must fail (no ambush in time at a canter)
                    case "things_ambush": steps = ThingsWord(ThingsAmbush()); break;   // a band lying in wait by itself, met on a ride; the fight, the menus as a player takes them, the looting
                    case "things_watchambush": steps = ThingsWord(Calm(ThingsWatchAmbush(), 72f)); break;   // a band lies in wait for a caravan or villagers by itself, springs, its battle to the end (ambush_parties)
                    case "things_watchambush_off": HeldOff.Add("ambush_parties"); steps = ThingsWord(Calm(ThingsWatchAmbush(), 72f)); break;   // held off: must fail at "lies in wait by itself"   // a band lying in wait by itself, met on a ride; the fight, the menus as a player takes them, the looting
                    case "things_inn_on": steps = ThingsWord(Calm(ThingsInn(true))); break;   // R-88: the same ride with alive_inn_told, _yard and _meal on: told ahead, the yard's cast, a hot meal
                    case "things_inn_on_off": foreach (string k in new[] { "alive_inn_told", "alive_inn_yard", "alive_inn_meal" }) HeldOff.Add(k); steps = ThingsWord(Calm(ThingsInn(true))); break;   // the three held off: must fail at the telling, the cast and the meal
                    case "deeds_spoken": steps = ThingsWord(Calm(DeedsSpokenWord())); break;   // R-150: a fight won outside the gate is heard of in the tavern: the keeper speaks of it, a cup, the price (deeds_spoken by a run file; the off arm must fail at the keeper)
                    case "things_inn": steps = ThingsWord(Calm(ThingsInn())); break;   // R-88 step 1: a rider on a road finds an inn, talks to the keeper, the news, a round, the bed (as launched, nothing pinned)
                    case "horse_call": steps = ThingsWord(Calm(HorseCallWord())); break;   // R-153: whistle, the horse comes on its own feet; then gone, it comes from out of sight
                    case "things_innroom": steps = ThingsWord(Calm(ThingsInnRoom())); break;   // R-88 inn_rooms: the room inside a valley inn (Wayhyll's): set out, the door's prompt, in, the keeper and drinkers inside on its own navmesh, the tavern's board and music inside, out, taken down (launch with set:inn_rooms=1)
                    case "things_land": steps = ThingsWord(ThingsLand()); break;   // R-125: the meetings at the land's places (a window with a table)
                    case "land_patrol": steps = ThingsWord(LandPatrolCount()); break;   // R-125: robberies over the map and at stretches, for ambush_lurks_patrol's pair   // R-125: the meetings at the land's places (a window with a table)
                    case "things_tales": steps = ThingsWord(ThingsTales(1)); break;   // wayside tales, one way through each
                    case "things_tales2": steps = ThingsWord(ThingsTales(2)); break;   // another way through each
                    case "things_tales3": steps = ThingsWord(ThingsTales(3)); break;   // tracks to a real camp, raided
                    case "things_tales4": steps = ThingsWord(ThingsTales(4)); break;   // a feud over days, a letter read, a bell brought home
                    case "things_tales5": steps = ThingsWord(ThingsTales(5)); break;   // met again in another town, fever, the seasons' tales
                    case "things_tales6": steps = ThingsWord(ThingsTales(6)); break;   // a deserter in wartime, a burned farm, a sled in winter
                    case "things_tales7": steps = ThingsWord(ThingsTales(7)); break;   // the lands' own tales
                    case "things_tales8": steps = ThingsWord(ThingsTales(8)); break;   // the shrines': a vow, a foundling
                    case "things_again": steps = ThingsWord(TaleAgain()); break;   // a told tale comes round in another form; a find isn't left plain
                    case "things_share": steps = ThingsWord(TaleShareRide()); break;   // the real share on a ride
                    case "things_overtaken": steps = ThingsWord(TaleOvertaken()); break;   // the world moves under a tale: a notable dead, a village raided, a town changing hands
                    case "heartbeat": steps = HeartbeatTest(); break;   // the proof sweep (AutoTestProof, AutoTestProofIssues; not in "all"): a throwing tick handler is logged
                    case "proofbattle": steps = ProofBattle(); break;   // 300 men to the finish: victory, loot, prisoners, XP, an order
                    case "proofeconomy": steps = ProofEconomy(); break;   // a buy, a sell, a craft, three waited days; gold, prices, stock moved
                    case "proofrealm": steps = ProofRealm(); break;   // an offer, a vote, an army joined, town management
                    case "proofstreets": steps = ProofStreets(); break;   // alleys and the prison break by their native menus
                    case "proofbridges": steps = ProofBridges(); break;   // Revenue Farming, Garrison Troops, the camp's boss, by the hidden-menu bridges
                    case "issuesgoods": case "issuestravel": case "issuesfight": case "issuesrealm": case "issuesscene": steps = IssuesTest(f); break;   // vanilla issue types, by what completes them
                    case "issuesalt": steps = IssuesAlternative(); break;   // companions sent, for every issue type that has that solution
                    case "questlines": steps = QuestLinesTest(); break;   // our own quest lines, every stage kind to the giver's pay
                    case "questlines_off": HeldOff.Add("alive_quest_lines"); steps = QuestLinesTest(); break;   // the same with alive_quest_lines held off: must fail
                    case "voicetest": steps = VoiceTest(); break;   // native voice code in our conversation, with native clips (VoiceProbe; not in "all")
                    case "tidings": steps = TidingsTest(); break;   // realm and people, parity phase 5 (AutoTestRealmPeople; not in "all"): offers and votes reach the player where they stand
                    case "deathheir": steps = DeathHeirTest(); break;   // old age, resting in a town: the heir's list, the hand-over, the campaign goes on
                    case "deathjudged": steps = DeathJudgedTest(); break;   // a judged execution in a town, the same
                    case "deathcaptor": steps = DeathCaptorTest(); break;   // a captor's execution in talk, the same
                    case "deathgameover": steps = DeathGameOverTest(); break;   // no heir: native's game over (last on its line: the world ends)
                    case "workers": steps = WorkersTest(); break;   // your workshop's people at its place
                    case "armyvisit": steps = ArmyVisitTest(); break;   // in and out of settlements in an army, as member and as leader
                    case "retire": steps = RetireTest(); break;   // the hermit, an heir named
                    case "retireend": steps = RetireEndTest(); break;   // the hermit, nobody named: native's game over (last on its line: the world ends)
                    case "tracks": steps = TracksTest(); break;   // what native's Scouting detects lies on the ground and can be read
                    case "campaignoptions": steps = CampaignOptionsTest(); break;   // native's difficulty panel from the Esc menu
                    default:
                        if (KingdomClan.AutoTestKingdom.Handles(f)) { steps = new KingdomClan.AutoTestKingdom(_world, Check, Record).Run(f); break; }   // Phase 4 (play:phase4)
                        Fail($"unknown feature {f}"); steps = Enumerable.Empty<float>(); break;
                }
                foreach (float w in steps) yield return w;
                _verdicts[f] = !_featureFailed;
                Unpin();   // (the live switches the word set for itself, back as launched)
                Record($"{(_featureFailed ? "FAIL" : "PASS")} {f}");
                _feature = null;   // (what follows -- the next Settle -- is no part of it)
                SimInput.Uninstall();   // (a feature that pressed keys -- play:keys -- never leaves them held)
                _features.Remove(f);   // (a restart after an exception goes on from the next)
                yield return 2f;
            }
            Finish();
        }

        private void Finish()
        {
            foreach (string auto in SaveService.TestAutoSaves.ToList())
            {
                bool gone = MBSaveLoad.DeleteSaveGame(auto) || !MBSaveLoad.IsSaveGameFileExists(auto);
                Record($"  test autosave {auto} deleted {gone}");
            }
            Record($"summary: {string.Join(", ", _verdicts.Select(kv => $"{kv.Key} {(kv.Value ? "PASS" : "FAIL")}"))}; " +
                   $"EndMission calls kept off the world {GameplayPatches.BlockedEndMissions}; world still running {WorldRunning()}");
            Record(_verdicts.Count > 0 && _verdicts.Values.All(v => v) ? "ALL PASS" : "SOME FAILED");
            Record("AUTOTEST DONE");
            // Leaving the game may end the world's mission from anywhere; let it. A watcher logs whether the game is
            // still ticking (a quit that never finished: the runner closed the game after 10 s every time).
            GameplayPatches.AllowEndOpenWorld = true;
            long ticks = GameplayHost.Ticks;
            var watch = new System.Threading.Thread(() =>
            {
                for (int i = 1; i <= 8; i++)
                {
                    System.Threading.Thread.Sleep(1000);
                    Log.Info($"quit watch +{i} s: {GameplayHost.Ticks - ticks} application ticks since QuitGame, active state {Game.Current?.GameStateManager?.ActiveState?.GetType().Name ?? "none"}, " +
                             $"mission {(Mission.Current == null ? "none" : Mission.Current.MissionEnded ? "ended" : "running")}");
                }
            }) { IsBackground = true, Name = "cwe quit watch" };
            watch.Start();
            Log.Info("quit: QuitGame called");
            TaleWorlds.Engine.Utilities.QuitGame();
        }

        // ---------------------------------------------------------------- features

        private IEnumerable<float> Harmony()
        {
            foreach (string p in GameplayHost.Patched) Record("  patched " + p);
            foreach (string p in GameplayHost.PatchFailures) Fail("  patch failed " + p);
            Check(GameplayHost.Patched.Count >= 14 && GameplayHost.PatchFailures.Count == 0, $"{GameplayHost.Patched.Count} of 14 gameplay patches applied");
            // EndMission from campaign code (CampaignMissionComponent, SandBox) must leave the world up.
            int blocked = GameplayPatches.BlockedEndMissions;
            CampaignMission.Current?.EndMission();
            yield return 1f;
            Check(GameplayPatches.BlockedEndMissions == blocked + 1 && !_world.MissionEnded && WorldRunning(),
                  $"EndMission from {GameplayPatches.LastBlockedEndMission} kept off the world (mission ended {_world.MissionEnded})");
            // The map state the casts now take.
            MapState map = GameplayPatches.MapStateBelow(Game.Current.GameStateManager.ActiveState);
            Check(map != null && Game.Current.GameStateManager.ActiveState is MissionState, $"(MapState)ActiveState under the world -> {map?.GetType().Name}");
        }

        private IEnumerable<float> Context()
        {
            Check(CampaignMission.Current != null && CampaignMission.Current.GetType().Name == "CampaignMissionComponent", $"CampaignMission.Current = {CampaignMission.Current?.GetType().Name ?? "null"}");
            Check(_world.GetMissionBehavior<MissionConversationLogic>() != null, "MissionConversationLogic present");
            string[] views = { "MissionGauntletConversationView", "MissionConversationCameraView", "MissionSingleplayerViewHandler", "MissionCampaignView", "OpenWorldMenuView" };
            var have = new HashSet<string>(_world.MissionBehaviors.Select(b => b.GetType().Name));
            foreach (string v in views) Check(have.Contains(v), $"view {v} present");
            Check(have.Contains("CellStreamer") && have.Contains("NativeSettlementLoader"), "world behaviours present in the cwe_ scene");
            // (Mission mode switching is checked in the conversations: Conversation mode with no conversation crashes
            // the engine, as it would in any native mission.)
            Check(((ICampaignMission)CampaignMission.Current).Mode == _world.Mode, $"campaign mission mode {_world.Mode}");
            yield return 0.5f;
            Check(_world.IsInventoryAccessAllowed && _world.IsPartyWindowAccessAllowed && _world.IsCharacterWindowAccessAllowed && _world.IsClanWindowAccessAllowed &&
                  _world.IsQuestScreenAccessAllowed && _world.IsEncyclopediaWindowAccessAllowed && _world.IsKingdomWindowAccessAllowed, "every screen allowed over the world");
        }

        private sealed class ScreenCase
        {
            public string Name; public int GameKey; public Func<bool> Allowed; public Action Open; public Func<bool> IsOpen; public Action Close;
        }

        private IEnumerable<float> Screens(bool kingdomOnly)
        {
            GameKeyContext keys = HotKeyManager.GetCategory("GenericCampaignPanelsGameKeyCategory");
            GameStateManager gsm = Game.Current.GameStateManager;
            var cases = new List<ScreenCase>
            {
                new ScreenCase { Name = "inventory", GameKey = 38, Allowed = () => _world.IsInventoryAccessAllowed, Open = () => InventoryScreenHelper.OpenScreenAsInventory(null),
                                 IsOpen = () => gsm.ActiveState is InventoryState, Close = () => InventoryScreenHelper.CloseScreen(true) },
                new ScreenCase { Name = "party", GameKey = 43, Allowed = () => _world.IsPartyWindowAccessAllowed, Open = PartyScreenHelper.OpenScreenAsNormal,
                                 IsOpen = () => gsm.ActiveState is PartyState, Close = () => PartyScreenHelper.CloseScreen(false, true) },
                new ScreenCase { Name = "character", GameKey = 37, Allowed = () => _world.IsCharacterWindowAccessAllowed, Open = () => gsm.PushState(gsm.CreateState<CharacterDeveloperState>()),
                                 IsOpen = () => gsm.ActiveState is CharacterDeveloperState, Close = () => gsm.PopState() },
                new ScreenCase { Name = "clan", GameKey = 41, Allowed = () => _world.IsClanWindowAccessAllowed, Open = () => gsm.PushState(gsm.CreateState<ClanState>()),
                                 IsOpen = () => gsm.ActiveState is ClanState, Close = () => gsm.PopState() },
                new ScreenCase { Name = "quests", GameKey = 42, Allowed = () => _world.IsQuestScreenAccessAllowed, Open = () => gsm.PushState(gsm.CreateState<QuestsState>()),
                                 IsOpen = () => gsm.ActiveState is QuestsState, Close = () => gsm.PopState() },
                new ScreenCase { Name = "encyclopedia", GameKey = 39, Allowed = () => _world.IsEncyclopediaWindowAccessAllowed, Open = () => Campaign.Current.EncyclopediaManager.GoToLink("LastPage", ""),
                                 IsOpen = () => MapScreen.Instance?.EncyclopediaScreenManager?.IsEncyclopediaOpen == true, Close = () => MapScreen.Instance.EncyclopediaScreenManager.CloseEncyclopedia() },
                new ScreenCase { Name = "kingdom", GameKey = 40, Allowed = () => _world.IsKingdomWindowAccessAllowed && Hero.MainHero.MapFaction.IsKingdomFaction, Open = () => gsm.PushState(gsm.CreateState<KingdomState>()),
                                 IsOpen = () => gsm.ActiveState is KingdomState, Close = () => gsm.PopState() },
            };
            if (kingdomOnly)
            {
                cases.RemoveAll(c => c.Name != "kingdom");
                if (!Hero.MainHero.MapFaction.IsKingdomFaction)
                {
                    // The kingdom screen needs a kingdom (the map bar greys it out otherwise): this test game joins the
                    // nearest town's kingdom as a mercenary. Last feature: the wars that come with it do not matter.
                    Settlement near = Settlement.All.Where(s => s.IsTown && s.MapFaction is Kingdom).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
                    ChangeKingdomAction.ApplyByJoinFactionAsMercenary(Clan.PlayerClan, (Kingdom)near.MapFaction);
                    Record($"  joined {near.MapFaction.Name} as a mercenary for the kingdom screen");
                    yield return 1f;
                }
            }
            else cases.RemoveAll(c => c.Name == "kingdom");
            Check(_world.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>() != null &&
                  _world.MissionBehaviors.Any(b => b.GetType().Name == "MissionSingleplayerViewHandler"), "map-bar key handler on the mission screen");
            foreach (ScreenCase c in cases)
            {
                InputKey key = keys?.GetGameKey(c.GameKey)?.KeyboardKey?.InputKey ?? InputKey.Invalid;
                if (!c.Allowed())
                {
                    Fail($"  {c.Name} ({key}): not allowed over the world");
                    continue;
                }
                float worldTime = _world.CurrentTime;
                c.Open();
                yield return 3f;
                bool open = c.IsOpen();
                string top = gsm.ActiveState?.GetType().Name;
                c.Close();
                yield return 2f;
                bool back = WorldRunning() && !c.IsOpen();
                float before = _world.CurrentTime;
                yield return 1.5f;
                bool ticking = _world.CurrentTime > before;
                Check(open && back && ticking, $"  {c.Name} (key {key}): opened {open} (active state {top}), closed back to the world {back}, world ticking again {ticking}");
            }
        }

        private IEnumerable<float> Menu()
        {
            Check(Campaign.Current.CurrentMenuContext == null, "no menu open at the start");
            int entered = OpenWorldMenus.Entered;
            GameMenu.ActivateGameMenu("army_dispersed");
            yield return 1f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            OpenWorldMenuView view = OpenWorldMenuView.Instance;
            Check(menu?.GameMenu?.StringId == "army_dispersed" && OpenWorldMenus.Entered == entered + 1, $"menu {menu?.GameMenu?.StringId} entered through MapState.EnterMenuMode");
            Check(view?.MenuViewContext != null && view.MenuViewContext.MenuViews.Count > 0,
                  $"shown over the world by {view?.MenuViewContext?.GetType().Name} ({string.Join(", ", view?.MenuViewContext?.MenuViews.Select(v => v.GetType().Name) ?? new string[0])})");
            CampaignTime t0 = CampaignTime.Now;
            yield return 3f;
            Check(CampaignTime.Now == t0, $"campaign time held while the menu is open ({t0} -> {CampaignTime.Now})");
            if (menu == null) yield break;
            int index = -1;
            int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
            for (int i = 0; i < n; i++)
            {
                GameMenuOption o = Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, i);
                Record($"  option {i}: {o.IdString} \"{Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, i)}\" enabled {Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, i)}");
                if (o.IdString == "army_dispersed_continue") index = i;
            }
            Check(index >= 0, "the Continue option is there");
            if (index < 0) yield break;
            menu.InvokeConsequence(index);   // what clicking it does
            yield return 1.5f;
            Check(Campaign.Current.CurrentMenuContext == null && view?.MenuViewContext == null && WorldRunning(), "Continue closed the menu, back to the world");
            CampaignTime t1 = CampaignTime.Now;
            yield return 2f;
            Check(CampaignTime.Now > t1, "campaign time runs again");
        }

        private IEnumerable<float> Interact()
        {
            InteractionHub hub = InteractionHub.Instance;
            Check(hub != null && InteractionHub.Registered.Any(h => h.Id == "talk"), $"interaction hub up, handlers {string.Join(", ", InteractionHub.Registered.Select(h => h.Id))}");
            Agent me = _world.MainAgent;
            // A lord of a nearby party, put in front of the player (Phase 1 brings the real cast to their spots), and
            // a notable, who has no Talk outside a settlement yet (their dialogue reads Settlement.CurrentSettlement).
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Hero lordHero = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.LeaderHero != Hero.MainHero && p.MapEvent == null)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).Select(p => p.LeaderHero).FirstOrDefault();
            Hero artisan = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).SelectMany(s => s.Notables).FirstOrDefault(h => h.IsAlive);
            if (lordHero == null || hub == null || me == null)
            {
                Fail("no lord to talk to");
                yield break;
            }
            Agent agent = SpawnInFront(lordHero.CharacterObject, me, 2f);
            yield return 1f;
            Agent townsman = SpawnInFront(lordHero.Culture.Townsman, me, 3.5f, 2f);
            yield return 1f;
            string prompt = hub.Prompt(agent);
            _world.FocusableObjectInformationProvider.GetInteractionTexts(me, agent, true, out FocusableObjectInformation info);
            Check(prompt != null && me.CanInteractWithAgent(agent, 0f), $"looking at {lordHero.Name}: prompt \"{prompt}\", focus system interactable {me.CanInteractWithAgent(agent, 0f)}");
            Check(info.IsActive && info.SecondaryInteractionText?.ToString() == prompt, $"HUD prompt \"{info.PrimaryInteractionText}\" / \"{info.SecondaryInteractionText}\"");
            Check(townsman == null || hub.HandlerFor(townsman, out _) == null, "an ordinary townsman offers no Talk (heroes only for now)");
            Agent notableAgent = artisan == null ? null : SpawnInFront(artisan.CharacterObject, me, 3.5f, -2f);
            yield return 1f;
            Check(notableAgent == null || hub.HandlerFor(notableAgent, out _) == null, $"{artisan?.Name} (a notable, outside a settlement) offers no Talk yet");
            notableAgent?.FadeOut(true, true);
            // The use key on the focused agent: Mission.OnAgentInteraction -> the handler.
            _world.OnAgentInteraction(me, agent, -1);
            yield return 1f;
            ConversationManager cm = Campaign.Current.ConversationManager;
            Check(((ICampaignMission)CampaignMission.Current).Mode == MissionMode.Conversation, $"mission mode switched: CampaignMission.Current.Mode {((ICampaignMission)CampaignMission.Current).Mode}");
            Check(cm.IsConversationInProgress && _world.Mode == MissionMode.Conversation && cm.Handler != null,
                  $"Talk: conversation with {cm.OneToOneConversationCharacter?.Name} in progress, mode {_world.Mode}, conversation view {cm.Handler?.GetType().Name}");
            foreach (float w in DriveConversation("interact")) yield return w;
            yield return 1f;
            Check(!cm.IsConversationInProgress && _world.Mode != MissionMode.Conversation && me.Controller == AgentControllerType.Player, $"conversation over, mode {_world.Mode}, player in control");
            agent.FadeOut(true, true);
            townsman?.FadeOut(true, true);
        }

        private IEnumerable<float> Talk()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty lord = MobileParty.AllLordParties
                .Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && p.Army == null && !p.IsCurrentlyAtSea
                            && p.MapFaction != null && !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && p.LeaderHero != Hero.MainHero)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (lord == null)
            {
                Fail("no lord party at peace with the player");
                yield break;
            }
            Record($"  {lord.Name} ({lord.LeaderHero.Name}, {lord.MapFaction.Name}) brought to the player from {(lord.Position.ToVec2() - here).Length * LivingWorld.Scale:F0} m");
            lord.Position = new CampaignVec2(here + new Vec2(0.05f, 0.05f), true);
            lord.Ai.SetDoNotMakeNewDecisions(true);
            lord.SetMoveModeHold();
            yield return 2f;
            // The player's party reaches theirs: the map's own start of a meeting.
            EncounterManager.StartPartyEncounter(PartyBase.MainParty, lord.Party);
            yield return 2f;
            ConversationManager cm = Campaign.Current.ConversationManager;
            OpenWorldConversations conv = OpenWorldConversations.Instance;
            Check(PlayerEncounter.Current != null, "encounter started");
            Check(cm.IsConversationInProgress && conv?.MapConversations > 0 && conv.PartnerAgent != null && conv.PartnerAgent.Character == lord.LeaderHero.CharacterObject,
                  $"map conversation with {conv?.LastPartner} ({(conv?.PartnerSpawned == true ? "spawned in front of the player" : "the world's own agent")}), " +
                  $"{(conv?.PartnerAgent != null && _world.MainAgent != null ? (conv.PartnerAgent.Position - _world.MainAgent.Position).Length : -1f):F1} m away; menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId}");
            Check(_world.Mode == MissionMode.Conversation, $"mission mode {_world.Mode}");
            foreach (float w in DriveConversation("talk")) yield return w;
            yield return 3f;
            Check(!cm.IsConversationInProgress && PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && !OpenWorldCampaignContext.InPlayerFight,
                  $"after leaving: encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, fight {OpenWorldCampaignContext.InPlayerFight}");
            Check(WorldRunning() && _world.MainAgent != null && _world.Mode != MissionMode.Conversation, $"back in the world, mode {_world.Mode}");
            lord.Ai.SetDoNotMakeNewDecisions(false);
        }

        // ---------------------------------------------------------------- Phase 1: consequences and persistence

        private IEnumerable<float> Escort()
        {
            Party.PartyPresence column = Party.PartyPresence.Instance;
            if (column == null || !Party.PartyPresence.Enabled) { Fail("party presence MISSING (party_presence=0?)"); yield break; }
            // A companion (a wanderer taken on) and men (this test game only).
            Hero wanderer = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.CompanionOf == null && h.PartyBelongedTo == null && !h.IsPrisoner);
            if (wanderer != null)
            {
                AddCompanionAction.Apply(Clan.PlayerClan, wanderer);
                AddHeroToPartyAction.Apply(wanderer, MobileParty.MainParty, false);
                Record($"  {wanderer.Name} joined as a companion");
            }
            int troops = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            if (troops < 20) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 20 - Math.Max(0, troops));
            int cap = BattleSettings.EscortSize < 0 ? int.MaxValue : BattleSettings.EscortSize;
            int expect = Math.Min(cap, MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1);
            Func<bool> companionShown = () => wanderer == null || column.PlayerMen.Any(a => a.Character == wanderer.CharacterObject);
            for (int i = 0; i < 60 && (column.PlayerShown < expect || !companionShown()); i++) yield return 0.5f;
            Check(column.PlayerShown >= expect && companionShown(), $"the party walks with the player: {column.PlayerShown} of {expect} shown (escort_size {BattleSettings.EscortSize}), companion {(wanderer == null ? "none to add" : companionShown() ? "with them" : "MISSING")}");
            // The player walks on 40 m; the column follows.
            Agent me = _world.MainAgent;
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            // As far as a walk along the navmesh gets (a spot the column has a path to), at most 40 m.
            var from = new TaleWorlds.Engine.WorldPosition(_world.Scene, me.Position);
            Vec3 end = _world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, me.Position.AsVec2 + fwd * 40f);
            Record($"  the player walks on {(end.AsVec2 - me.Position.AsVec2).Length:F0} m");
            me.TeleportToPosition(Ground(end.AsVec2));
            // In formation, 24 men two abreast average ~18 m from the player; the column walks the 40 m to catch up
            // (slower over rough ground and grass), so it is measured until it is there, at most 45 s.
            Func<float> mean = () => column.PlayerMen.Select(a => (a.Position.AsVec2 - me.Position.AsVec2).Length).DefaultIfEmpty(999f).Average();
            float waited = 0f;
            var trace = new List<string>();
            while (waited < 45f && mean() >= 25f)
            {
                yield return 5f;
                waited += 5f;
                trace.Add($"{mean():F0}");
            }
            Check(mean() < 25f, $"the column caught up: {mean():F0} m from the player on average after {waited:F0} s (every 5 s: {string.Join(" ", trace)} m)");
        }

        private MobileParty BringBandits(int men) => BringBandits(men, null);

        private MobileParty BringBandits(int men, MobileParty avoid)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty bandits = MobileParty.All.Where(p => p.IsActive && p.IsBandit && p != avoid && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.MemberRoster.TotalHealthyCount > 0)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (bandits == null) return null;
            if (men > bandits.MemberRoster.TotalManCount) bandits.MemberRoster.AddToCounts(bandits.MemberRoster.GetTroopRoster().First().Character, men - bandits.MemberRoster.TotalManCount);
            bandits.Position = new CampaignVec2(here + new Vec2(0.03f, 0.03f), true);
            bandits.Ai.SetDoNotMakeNewDecisions(true);
            // Passing lords leave them alone for the test (one attacked the looters holding the player and freed him:
            // native, but not this test's step).
            bandits.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            return bandits;
        }

        /// <summary>The bandits meet the player (their talk skipped) and the battle is fought in place. mortal: the
        /// player is meant to lose -- knocked down by a cheat blow if the bandits have not done it within 45 s.</summary>
        private IEnumerable<float> FightBandits(MobileParty bandits, bool mortal, bool orders = false)
        {
            Agent me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;   // the player fights on their own
            me.SetMortalityState(mortal ? Agent.MortalityState.Mortal : Agent.MortalityState.Invulnerable);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            // (Up to two minutes, ending the moment the fight starts: in the combined run O2, 20261115_230228, the battle began 10+ s
            // after the meeting in two words (warmarks, looting: the check had run out at 10 s while the deployment window was
            // up and the fight began a little later) and 46 s after it in a third that waited longer.)
            for (int i = 0; i < 240 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"in-place battle with {bandits.Name} started");
            if (orders && OpenWorldCampaignContext.InPlayerFight && Party.PartyPresence.Enabled)
            {
                // Native orders inside the fight: Hold (stand your ground) keeps the formations where they are, Advance
                // and Charge send them in.
                yield return 1f;
                Team team = _world.PlayerTeam;
                var formed = team.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).ToList();
                Record("  in the fight: " + string.Join("; ", formed.Select(f => $"{f.FormationIndex} {f.CountOfUnits} men, {f.GetReadonlyMovementOrderReference().OrderEnum}")));
                Check(formed.Count > 0 && formed.All(f => f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Charge),
                      "the player's formations charge as the fight starts");
                team.PlayerOrderController.SelectAllFormations();
                team.PlayerOrderController.SetOrder(OrderType.StandYourGround);
                var at = formed.ToDictionary(f => f, f => f.CachedAveragePosition);
                yield return 8f;
                float moved = formed.Count == 0 ? 0f : formed.Max(f => (f.CachedAveragePosition - at[f]).Length);
                Check(formed.All(f => f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Stop) && moved < 10f,
                      $"Hold: the formations stand their ground (moved at most {moved:F0} m in 8 s)");
                team.PlayerOrderController.SetOrder(OrderType.Advance);
                yield return 4f;
                Check(formed.All(f => f.CountOfUnits == 0 || f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Advance), "Advance given");
                team.PlayerOrderController.SetOrder(OrderType.Charge);
                Record("  Charge given");
            }
            for (int i = 0; i < 360 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (mortal && i == 90 && _world.MainAgent != null && _world.MainAgent.IsActive())
                {
                    Record("  the bandits have not knocked the player down in 45 s: a cheat blow does");
                    _world.KillAgentCheat(_world.MainAgent);
                }
                yield return 0.5f;
            }
            Record($"  battle over: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome}");
            if (_world.MainAgent != null && _world.MainAgent.IsActive())
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }
        }

        /// <summary>Plays the encounter's menus and screens through (results, loot, prisoners, captured lords, captivity)
        /// until none is left or <paramref name="until"/> holds.</summary>
        private IEnumerable<float> DriveEncounter(Func<bool> until, List<string> seen)
        {
            for (int i = 0; i < 16; i++)
            {
                if (until != null && until()) yield break;
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState) { seen.Add("loot screen"); InventoryScreenHelper.CloseScreen(false); yield return 2f; continue; }
                if (top is PartyState) { seen.Add("prisoner screen"); PartyScreenHelper.CloseScreen(false, false); yield return 2f; continue; }
                if (Campaign.Current.ConversationManager.IsConversationInProgress) { seen.Add("conversation"); foreach (float w in DriveConversation("aftermath")) yield return w; continue; }
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null) { if (top is MissionState) yield break; yield return 1f; continue; }
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                var ok = Enumerable.Range(0, n).Where(k => Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k)).ToList();
                int pick = ok.OrderBy(k => { string id = Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString; return id.Contains("continue") ? 0 : id.Contains("capture") ? 1 : id.Contains("leave") ? 2 : 3; }).DefaultIfEmpty(-1).First();
                if (pick < 0) { yield return 1f; continue; }
                seen.Add($"menu {menu.GameMenu.StringId}: {Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, pick)}");
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
        }

        /// <summary>play:sound (world_music=1): the music director in the world -- the ambient parameters by region, battle
        /// music for an in-place fight (its handler active, a battle theme, the end theme, back to the road), the silenced
        /// handler indoors, and (ambient_beds=1) the settlement bed.</summary>
        private IEnumerable<float> SoundTest()
        {
            var music = Audio.WorldMusicDirector.Instance;
            Check(music != null && MBMusicManager.Current != null, $"the music director is in the world (world_music={(BattleSettings.WorldMusic ? 1 : 0)}, on for play:sound) and the music manager is {(MBMusicManager.Current != null ? "up" : "MISSING")}");
            if (music == null || MBMusicManager.Current == null) yield break;
            GoHome();
            yield return 4f;
            Check(music.LastParameters.Contains("culture 3") && music.LastParameters.Contains("empire"), $"ambient parameters at town_EN1: {music.LastParameters}");
            Check(music.Current == Audio.WorldMusicDirector.Mode.Travel, $"on the road: the map's travel music (mode {MBMusicManager.Current.CurrentMode})");
            // A fight: battle music.
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 15) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 15);
            Audio.WorldMusicDirector.MinFightersOverride = 1;
            MobileParty bandits = BringBandits(12);
            if (bandits == null) { Fail("no bandits"); yield break; }
            int battles0 = music.Battles;
            Agent me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Invulnerable);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 40 && music.Battles == battles0; i++) yield return 0.5f;
            Check(music.Battles > battles0 && music.Current == Audio.WorldMusicDirector.Mode.Battle && MBMusicManager.Current.CurrentMode == MusicMode.Battle,
                  $"the fight has battle music: {music.LastTheme} (mode {MBMusicManager.Current.CurrentMode}, in fight {OpenWorldCampaignContext.InPlayerFight})");
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            for (int i = 0; i < 120 && OpenWorldCampaignContext.InPlayerFight; i++)
            {
                if (battles?.EnemyTeam != null)
                    foreach (Agent a in _world.Agents.Where(a => a.IsActive() && a.Team == battles.EnemyTeam).Take(4).ToList()) _world.KillAgentCheat(a);
                yield return 1f;
            }
            if (_world.MainAgent != null && _world.MainAgent.IsActive()) { _world.MainAgent.Controller = AgentControllerType.Player; _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal); }
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            string endTheme = music.LastTheme;
            for (int i = 0; i < 40 && music.Current == Audio.WorldMusicDirector.Mode.Battle; i++) yield return 0.5f;
            Check(music.Current == Audio.WorldMusicDirector.Mode.Travel && endTheme != "",
                  $"after the fight: the end theme {endTheme}, back to the road's music (mode {music.Current} / {MBMusicManager.Current.CurrentMode})");
            Audio.WorldMusicDirector.MinFightersOverride = -1;
            // Indoors: silenced.
            GoHome();
            yield return 2f;
            int silenced0 = music.Silenced;
            Agent rider = _world.MainAgent;
            if (rider != null && rider.HasMount)
            {
                // Doors refuse riders: the dismount order first (the AI takes it), then, if the player still sits the
                // horse, the horse falls (a fading mount keeps its rider in the saddle).
                rider.Controller = AgentControllerType.AI;
                for (int i = 0; i < 6 && rider.HasMount; i++) { rider.EventControlFlags |= Agent.EventControlFlag.Dismount; yield return 0.5f; }
                if (rider.HasMount) { Record("  the dismount order did not take: the horse falls"); _world.KillAgentCheat(rider.MountAgent); yield return 3f; }
                rider.Controller = AgentControllerType.Player;
                Record($"  dismounted for the tavern: {!rider.HasMount}");
                yield return 1f;
            }
            Interiors.EnterResult r = Interiors.Interiors.Enter("town_EN1", "tavern");
            for (int i = 0; i < 60 && !Interiors.Interiors.IsInside; i++) yield return 1f;
            yield return 2f;
            Check(Interiors.Interiors.IsInside && music.Current == Audio.WorldMusicDirector.Mode.Indoors && music.Silenced > silenced0,
                  $"in the tavern ({r}): the music is silenced for the room's own sound (mode {music.Current})" + (BattleSettings.AmbientBeds ? $", bed {music.LastBed}" : ""));
            Interiors.Interiors.Exit();
            yield return 3f;
            Check(music.Current == Audio.WorldMusicDirector.Mode.Travel, $"out again: the road's music (mode {music.Current})");
        }

        /// <summary>play:camera (world_camera=1, photo_mode=1): first person, the free camera (moves, stays within its
        /// range, the player stands, refused in the player's own fight, back to the player), slow motion, and photo mode
        /// (in the world's views, pauses campaign time while on).</summary>
        private IEnumerable<float> CameraTest()
        {
            var cam = Cameras.WorldCameraView.Instance;
            var ms = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
            Check(cam != null && ms != null, $"the world camera view is in the world (world_camera={(BattleSettings.WorldCamera ? 1 : 0)}, on for play:camera)");
            if (cam == null || ms == null) yield break;
            GoHome();
            yield return 2f;
            // First person.
            _world.CameraIsFirstPerson = true;
            yield return 1.5f;
            Agent me = _world.MainAgent;
            float eye = (ms.CombatCamera.Position - me.GetEyeGlobalPosition()).Length;
            Check(_world.CameraIsFirstPerson && eye < 0.6f, $"first person: the camera at the player's eyes ({eye:F2} m)");
            _world.CameraIsFirstPerson = false;
            yield return 1.5f;
            // The free camera.
            Vec3 standAt = me.Position;
            Check(cam.SetFree(true) && cam.IsFree && ms.CustomCamera != null && me.Controller == AgentControllerType.None, "the free camera on (the player stands, not controlled)");
            cam.TestVelocity = new Vec3(0f, 0f, 6f);
            yield return 2f;
            cam.TestVelocity = new Vec3(20f, 0f, 0f);
            yield return 2f;
            cam.TestVelocity = null;
            Check((ms.CombatCamera.Position - standAt).Length > 20f && (me.Position - standAt).Length < 1f,
                  $"it flies ({(ms.CombatCamera.Position - standAt).Length:F0} m from the player's spot) while the player stays ({(me.Position - standAt).Length:F2} m)");
            cam.MoveTo(me.Position + new Vec3(5000f, 0f, 50f));
            yield return 0.5f;
            Check(cam.DistanceFromPlayer <= cam.Range + 1f, $"held within {cam.Range:F0} m of the player ({cam.DistanceFromPlayer:F0} m)");
            cam.SetSlowMotion(true);
            yield return 1f;
            Check(Math.Abs(_world.Scene.TimeSpeed - 0.25f) < 0.01f, $"slow motion (time speed {_world.Scene.TimeSpeed:F2})");
            cam.SetFree(false);
            yield return 1f;
            Check(!cam.IsFree && ms.CustomCamera == null && Math.Abs(_world.Scene.TimeSpeed - 1f) < 0.01f && me.Controller == AgentControllerType.Player &&
                  (ms.CombatCamera.Position - me.Position).Length < 8f, $"off again: the camera back behind the player ({(ms.CombatCamera.Position - me.Position).Length:F1} m), time speed {_world.Scene.TimeSpeed:F2}");
            // Photo mode.
            bool photoView = _world.MissionBehaviors.Any(b => b.GetType().Name.Contains("PhotoMode"));
            Check(photoView, $"photo mode in the world's views (photo_mode=1): {string.Join(", ", _world.MissionBehaviors.Where(b => b.GetType().Name.Contains("Photo")).Select(b => b.GetType().Name))}");
            if (photoView)
            {
                CampaignTime before = CampaignTime.Now;
                ms.SetPhotoModeEnabled(true);
                yield return 3f;
                bool paused = ms.IsPhotoModeEnabled && CampaignTime.Now.ToHours - before.ToHours < 0.01;
                double advanced = CampaignTime.Now.ToHours - before.ToHours;
                ms.SetPhotoModeEnabled(false);
                yield return 3f;
                Check(paused && !ms.IsPhotoModeEnabled && CampaignTime.Now.ToHours > before.ToHours,
                      $"photo mode pauses the world (campaign time +{advanced * 60:F1} min while on) and lets it go on after (+{(CampaignTime.Now.ToHours - before.ToHours) * 60:F1} min)");
            }
        }

        private IEnumerable<float> Aftermath()
        {
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 15) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 15);
            GoHome();
            yield return 1f;
            MobileParty bandits = BringBandits(12);
            if (bandits == null) { Fail("no bandits"); yield break; }
            int renown0 = (int)Clan.PlayerClan.Renown, xp0 = Hero.MainHero.HeroDeveloper.TotalXp, prisoners0 = MobileParty.MainParty.PrisonRoster.TotalManCount;
            int troopXp0 = Enumerable.Range(0, MobileParty.MainParty.MemberRoster.Count).Sum(k => MobileParty.MainParty.MemberRoster.GetElementXp(k));
            int items0 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
            int escortBefore = Party.PartyPresence.Instance?.HandedToBattles ?? 0;
            Record($"  {bandits.Name}: {bandits.MemberRoster.TotalHealthyCount} men against the player's {MobileParty.MainParty.MemberRoster.TotalHealthyCount}");
            int returned0 = Party.PartyPresence.Instance?.Returned ?? 0, spawns0 = Party.PartyPresence.Instance?.Spawns ?? 0;
            foreach (float w in FightBandits(bandits, false, orders: true)) yield return w;
            Check((Party.PartyPresence.Instance?.HandedToBattles ?? 0) > escortBefore, $"the escort column fought in the battle ({(Party.PartyPresence.Instance?.HandedToBattles ?? 0) - escortBefore} men)");
            // The men who fought walk on with the player as they are (none fade and re-spawn).
            var survivors = Party.PartyPresence.Instance?.PlayerMen.ToList() ?? new List<Agent>();
            int returned = (Party.PartyPresence.Instance?.Returned ?? 0) - returned0;
            Check(returned > 0 && survivors.Count >= returned, $"the survivors walk on in the column: {returned} men handed back from the fight, {survivors.Count} in the column, " +
                  $"{(Party.PartyPresence.Instance?.Spawns ?? 0) - spawns0} spawned since the fight began");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            int troopXp1 = Enumerable.Range(0, MobileParty.MainParty.MemberRoster.Count).Sum(k => MobileParty.MainParty.MemberRoster.GetElementXp(k));
            int items1 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
            Check(!bandits.IsActive || bandits.MemberRoster.TotalHealthyCount == 0, $"{bandits.Name} beaten ({(bandits.IsActive ? $"{bandits.MemberRoster.TotalHealthyCount} standing" : "destroyed")})");
            Check(seen.Any(s => s.StartsWith("menu encounter")) || seen.Contains("loot screen"), "the native encounter took the result (encounter menu / loot screen)");
            Check(troopXp1 > troopXp0 || Hero.MainHero.HeroDeveloper.TotalXp > xp0, $"XP: troops {troopXp0} -> {troopXp1}, hero {xp0} -> {Hero.MainHero.HeroDeveloper.TotalXp}");
            Record($"  renown {renown0} -> {(int)Clan.PlayerClan.Renown}, prisoners {prisoners0} -> {MobileParty.MainParty.PrisonRoster.TotalManCount}, items {items0} -> {items1}");
            Check(seen.Contains("loot screen") || items1 > items0 || MobileParty.MainParty.PrisonRoster.TotalManCount > prisoners0, "loot or prisoners taken");
            Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), $"back in the world (encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            if (Party.PartyPresence.Instance != null && survivors.Count > 0)
            {
                yield return 5f;
                var column = Party.PartyPresence.Instance.PlayerMen.ToList();
                int still = survivors.Count(a => column.Contains(a));
                var marching = column.Where(a => a.Formation != null).Select(a => a.Formation).Distinct().ToList();
                Check(still >= survivors.Count * 0.8f && marching.Count > 0 && marching.All(f => Party.PartyOrders.Instance.OnMarch(f)),
                      $"after the encounter the same men march on: {still} of {survivors.Count} who fought are in the column of {column.Count}, " +
                      $"formations {string.Join(", ", marching.Select(f => $"{f.FormationIndex} {f.GetReadonlyMovementOrderReference().OrderEnum}"))}");
            }
        }

        private IEnumerable<float> Defeat()
        {
            // Alone against many: the player loses and is taken.
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter);
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            GoHome();
            yield return 1f;
            MobileParty bandits = BringBandits(40);
            if (bandits == null) { Fail("no bandits"); yield break; }
            Record($"  {bandits.Name}: {bandits.MemberRoster.TotalHealthyCount} men against the player alone");
            foreach (float w in FightBandits(bandits, true)) yield return w;
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerCaptivity.IsCaptive && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "prisoner_wait", seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(PlayerCaptivity.IsCaptive && PlayerCaptivity.CaptorParty?.MobileParty == bandits, $"defeated and taken prisoner by {PlayerCaptivity.CaptorParty?.Name}");
            CalradiaWorldEngine.Gameplay.Captivity.CaptivityPresence held = CalradiaWorldEngine.Gameplay.Captivity.CaptivityPresence.Instance;
            // At once: the captivity menu is over the world (it moves on natively within seconds at map speed -- a
            // bandit's prisoner may escape on his own).
            yield return 0.5f;
            Check(Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "prisoner_wait" && OpenWorldMenuView.Instance?.MenuViewContext != null,
                  $"the prisoner menu over the world ({Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            // Then: the player is led along with the captor.
            bool led = false;
            for (int i = 0; i < 16 && PlayerCaptivity.IsCaptive && !led; i++)
            {
                yield return 0.5f;
                led = held != null && held.Held && _world.MainAgent != null && _world.MainAgent.Controller != AgentControllerType.Player && held.DistanceToCaptor >= 0f && held.DistanceToCaptor < 40f;
            }
            Check(led || (held != null && held.WasLed),
                  $"in the world as a prisoner: {held?.Where}, {held?.DistanceToCaptor:F0} m from the captor, controller {_world.MainAgent?.Controller}{(PlayerCaptivity.IsCaptive ? "" : " (escaped natively meanwhile)")}");
            // Escape (native: the captivity behaviour's own action).
            if (PlayerCaptivity.IsCaptive) EndCaptivityAction.ApplyByEscape(Hero.MainHero);
            yield return 2f;
            seen.Clear();
            foreach (float w in DriveEncounter(() => !PlayerCaptivity.IsCaptive && Campaign.Current.CurrentMenuContext == null, seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            yield return 2f;
            Check(!Hero.MainHero.IsPrisoner && held != null && !held.Held && held.Releases >= 1 && _world.MainAgent != null && _world.MainAgent.Controller == AgentControllerType.Player,
                  $"escaped: free {!Hero.MainHero.IsPrisoner}, the player has control {_world.MainAgent?.Controller}");
            Check(WorldRunning(), "world running");
        }

        private IEnumerable<float> SaveLoad()
        {
            string name = "cwe_test_load_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            // Autosaves (entering a settlement, the timer) went to cwe_test_ saves in this test run.
            Record($"  autosaves this run: {SaveService.AutoSaves} ({SaveService.LastAutoSave ?? "none"}), test autosave files {string.Join(", ", SaveService.TestAutoSaves)}");
            Agent me = _world.MainAgent;
            Vec3 at = me.Position;
            // The ground before and after the reload (2026-10-19: countryside drew solid red after this load).
            SaveLoadShot("saveload_before");
            yield return 2f;
            Check(SaveService.SaveAs(name), $"save as {name} at ({at.x:F0},{at.y:F0})");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            Check(MBSaveLoad.IsSaveGameFileExists(name), "saved");
            // Back to the main menu, then load it: the world must open again where the player stood.
            GameplayPatches.AllowEndOpenWorld = true;
            Record("  ending the game (to the main menu)");
            MBGameManager.EndGame();
            for (int i = 0; i < 120 && !(Game.Current == null && GameStateManager.Current?.ActiveState is InitialState); i++) yield return 0.5f;
            GameplayPatches.AllowEndOpenWorld = false;
            Check(Game.Current == null, "back at the main menu");
            var loaded = MBSaveLoad.LoadSaveGameData(name);
            Check(loaded != null && loaded.Successful, $"loaded {name}");
            if (loaded == null || !loaded.Successful) yield break;
            MBGameManager.StartNewGame(new SandBox.SandBoxGameManager(loaded));
            Mission old = _world;
            for (int i = 0; i < 400 && !(OpenWorldCampaignContext.Current != null && OpenWorldCampaignContext.Current.Mission != old && OpenWorldCampaignContext.Current.Mission.MainAgent != null && OpenWorldCampaignContext.Current.Mission.CurrentTime > 10f); i++) yield return 0.5f;
            if (OpenWorldCampaignContext.Current != null) _world = OpenWorldCampaignContext.Current.Mission;
            for (int i = 0; i < 20; i++) yield return 0.5f;
            // 1.5.7's sky gate holds the War Sails loading screen for ~30 s after a load: shoot again every 5 s until the ground
            // shows (6 tries), so the ground check is never made on the loading screen (11-14: it passed on one, 17:45).
            // An earlier run's shot is taken away first: a shot that was not written must read as missing, not as that one.
            // Run 20261115_085926 (v1.5.7, MiniHy): "shots: before is the loading screen False, after False", the ground 0.4 %
            // before and after; that run did not say how many shots it took, so the line now does.
            try { System.IO.File.Delete(ShotPath("saveload_after")); } catch (Exception) { }
            int shots = 0;
            for (int tries = 0; tries < 6; tries++)
            {
                SaveLoadShot("saveload_after");
                shots++;
                yield return 2f;
                if (!IsLoadingScreen(ShotPath("saveload_after"))) break;
                yield return 5f;
            }
            float redBefore = RedShare("saveload_before"), redAfter = RedShare("saveload_after");
            bool loadingAfter = IsLoadingScreen(ShotPath("saveload_after"));
            Record($"  shots: before is the loading screen {IsLoadingScreen(ShotPath("saveload_before"))}, after {loadingAfter} ({shots} shot{(shots == 1 ? "" : "s")} after the load)");
            Check(!loadingAfter && redAfter >= 0f && redAfter < 0.08f,
                  loadingAfter
                      ? "the ground looks the same after the reload: VOID, the after shot is still the War Sails loading screen after 6 tries"
                      : $"the ground looks the same after the reload: red-dominant pixels in the lower half {redAfter * 100f:F1}% (before the save {redBefore * 100f:F1}%)");
            Agent again = _world?.MainAgent;
            float off = again == null ? -1f : (again.Position.AsVec2 - at.AsVec2).Length;
            Check(_world != old && again != null && off >= 0f && off < 3f && CalradiaWorldEngine.Gameplay.Save.OpenWorldSaveBehavior.Reopened >= 1,
                  $"the world opened again after the load ({CalradiaWorldEngine.Gameplay.Save.OpenWorldSaveBehavior.Reopened} reopen), the player {off:F1} m from where they saved");
            Check(MBSaveLoad.DeleteSaveGame(name) && !MBSaveLoad.IsSaveGameFileExists(name), $"test save {name} deleted");
            MobileParty.MainParty.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(60f));
        }

        /// <summary>The War Sails loading screen (2560x1600 key art, logo, a black bar along the bottom) as a saved shot. 1.5.7's sky
        /// gate holds it for ~30 s after a load, so a shot taken then is this picture, not the ground. Two tests: the exact file
        /// (SHA-256, 11-14 15:28 and 17:45, 5,138,471 bytes), then a tolerant one that also matches the same picture at other
        /// sizes (tools: the loading screen resized to 1280x800 to 2880x1800 all match; 200 in-game shots, none match). A
        /// different loading picture needs its own signature added here.</summary>
        private const string LoadingScreenSha256 = "661eb328ce9a51e64dc7b28dd48f85e59065f117507cfc42d896cabf1f4de72a";
        private static readonly double[] LoadingScreenMean = { 49.13, 53.36, 49.37 };
        private static readonly double[] LoadingScreenStd = { 49.91, 52.24, 52.79 };

        private static string ShotPath(string tag) => System.IO.Path.Combine(WorldData.Root, "screens", tag + ".png");

        /// <summary>True when the saved shot is the loading screen. Every 4th pixel: per-channel mean and std within 10 and 15 of
        /// the loading screen's, and the bottom 1/20 of the picture (its black bar) below 2.5 luminance. False when the file cannot
        /// be read (RedShare then reports -1).</summary>
        private static bool IsLoadingScreen(string file)
        {
            try
            {
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var stream = System.IO.File.OpenRead(file))
                    if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == LoadingScreenSha256)
                        return true;
                using (var bmp = new System.Drawing.Bitmap(file))
                {
                    double[] sum = new double[3], sq = new double[3];
                    double bottomSum = 0;
                    int n = 0, nBottom = 0, bottomFrom = bmp.Height - bmp.Height / 20;
                    for (int y = 0; y < bmp.Height; y += 4)
                        for (int x = 0; x < bmp.Width; x += 4)
                        {
                            System.Drawing.Color c = bmp.GetPixel(x, y);
                            double[] v = { c.R, c.G, c.B };
                            for (int k = 0; k < 3; k++) { sum[k] += v[k]; sq[k] += v[k] * v[k]; }
                            n++;
                            if (y >= bottomFrom) { bottomSum += (c.R + c.G + c.B) / 3.0; nBottom++; }
                        }
                    if (n == 0 || nBottom == 0 || bottomSum / nBottom >= 2.5) return false;
                    for (int k = 0; k < 3; k++)
                    {
                        double mean = sum[k] / n, std = Math.Sqrt(Math.Max(0, sq[k] / n - mean * mean));
                        if (Math.Abs(mean - LoadingScreenMean[k]) > 10 || Math.Abs(std - LoadingScreenStd[k]) > 15) return false;
                    }
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>The share of a screenshot's lower half (the ground) whose pixels are red-dominant -- the terrain drawn
        /// with a missing texture after a reload was solid dark red (2026-10-19). -1 when the file cannot be read.</summary>
        private static float RedShare(string tag)
        {
            try
            {
                string file = System.IO.Path.Combine(WorldData.Root, "screens", tag + ".png");
                using (var bmp = new System.Drawing.Bitmap(file))
                {
                    int red = 0, n = 0;
                    for (int y = bmp.Height / 2; y < bmp.Height; y += 8)
                        for (int x = 0; x < bmp.Width; x += 8)
                        {
                            System.Drawing.Color c = bmp.GetPixel(x, y);
                            n++;
                            if (c.R > 15 && c.R > 2f * c.G && c.R > 1.5f * c.B) red++;   // the red ground: ~(24-42, 2-4, 1-4); 32% of the red shot, 0.4% of normal ones
                        }
                    return n > 0 ? (float)red / n : -1f;
                }
            }
            catch (Exception)
            {
                return -1f;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void NavalAshoreFirst()
        {
            string done = Naval.NavalAtSea.Ashore();
            if (done != null) Record($"  (before the step: {done})");
        }

        private static void SaveLoadShot(string tag)
        {
            try
            {
                string dir = System.IO.Path.Combine(WorldData.Root, "screens");
                System.IO.Directory.CreateDirectory(dir);
                TaleWorlds.Engine.Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, tag + ".png"));
            }
            catch (Exception)
            {
            }
        }

        private IEnumerable<float> SettlementVisit()
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            if (presence == null || !centre.IsValid)
            {
                Fail($"settlement presence {(presence != null ? "up" : "MISSING")}, {town.Name} centre {(centre.IsValid ? "known" : "unknown")}");
                yield break;
            }
            Agent me = _world.MainAgent;
            Vec2 gate = me.Position.AsVec2;
            int autosaves = SaveService.AutoSaves;
            // Walk in (teleported: the test does not path through the streets).
            me.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 20 && presence.Inside == null; i++) yield return 0.5f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(presence.Inside == town && Settlement.CurrentSettlement == town && MobileParty.MainParty.CurrentSettlement == town,
                  $"walked into {town.Name}: inside {presence.Inside?.Name}, Settlement.CurrentSettlement {Settlement.CurrentSettlement?.Name}, party in {MobileParty.MainParty.CurrentSettlement?.Name}; refusals {presence.LastRefusal}");
            Check(PlayerEncounter.LocationEncounter != null && TaleWorlds.CampaignSystem.Settlements.Locations.LocationComplex.Current != null && CampaignMission.Current?.Location?.StringId == "center",
                  $"location encounter {PlayerEncounter.LocationEncounter?.GetType().Name}, CampaignMission.Current.Location {CampaignMission.Current?.Location?.StringId ?? "null"}");
            Check(menu?.GameMenu?.StringId == "town" && OpenWorldMenuView.Instance?.MenuViewContext == null, $"the visit's menu {menu?.GameMenu?.StringId} is kept unseen");
            Check(SaveService.AutoSaves == autosaves && !SaveService.IsSaving, $"no autosave on walking in (one due at the next pause: {SaveService.Due ?? "none"})");
            CampaignTime t0 = CampaignTime.Now;
            yield return 2f;
            Check(CampaignTime.Now > t0 && SaveService.Blocker() == null, $"time runs in town ({t0} -> {CampaignTime.Now}); saving allowed ({SaveService.Blocker() ?? "yes"})");
            // Talk to one of its notables: their dialogue has its settlement now.
            Hero notable = town.Notables.FirstOrDefault(h => h.IsAlive);
            if (notable != null && presence.Inside == town)
            {
                Agent agent = SpawnInFront(notable.CharacterObject, me, 2f);
                yield return 1f;
                string prompt = InteractionHub.Instance?.Prompt(agent);
                Check(prompt != null, $"{notable.Name} ({notable.Occupation}) in {town.Name}: prompt \"{prompt}\"");
                _world.OnAgentInteraction(me, agent, -1);
                yield return 1f;
                Check(Campaign.Current.ConversationManager.IsConversationInProgress, $"talking to {notable.Name}");
                foreach (float w in DriveConversation("notable")) yield return w;
                yield return 1f;
                Check(!Campaign.Current.ConversationManager.IsConversationInProgress && presence.Inside == town && _world.Mode != MissionMode.Conversation,
                      $"talk over, still in {presence.Inside?.Name}, mode {_world.Mode}");
                agent.FadeOut(true, true);
            }
            // Walk out of the gate and on.
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            me.TeleportToPosition(Ground(gate + outward * 120f));
            for (int i = 0; i < 20 && presence.Inside != null; i++) yield return 0.5f;
            yield return 1f;
            Check(presence.Inside == null && MobileParty.MainParty.CurrentSettlement == null && PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && CampaignMission.Current?.Location == null,
                  $"walked out: inside {presence.Inside?.Name}, party in {MobileParty.MainParty.CurrentSettlement?.Name}, encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            Check(presence.Entered >= 1 && presence.Left >= 1 && WorldRunning(), $"entered {presence.Entered}, left {presence.Left}, refused {presence.Refused}; world running");
        }

        private IEnumerable<float> Simulation()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty bandits = MobileParty.All.Where(p => p.IsActive && p.IsBandit && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.MemberRoster.TotalHealthyCount > 0)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (bandits == null)
            {
                Fail("no bandits to send troops against");
                yield break;
            }
            // Men to send (this test game only).
            CharacterObject troop = Hero.MainHero.Culture.BasicTroop;
            MobileParty.MainParty.MemberRoster.AddToCounts(troop, 30);
            bandits.Position = new CampaignVec2(here + new Vec2(0.05f, 0.05f), true);
            bandits.Ai.SetDoNotMakeNewDecisions(true);
            Record($"  {bandits.Name} ({bandits.MemberRoster.TotalHealthyCount} men) against the player's {MobileParty.MainParty.MemberRoster.TotalHealthyCount}");
            yield return 1f;
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            MapState map = Game.Current.GameStateManager.LastOrDefault<MapState>();
            try
            {
                // The encounter, its battle and "Send troops" -- what the encounter menu's option does.
                EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party);
                if (PlayerEncounter.Current != null && PlayerEncounter.Battle == null) PlayerEncounter.StartBattle();
                MenuHelper.EncounterOrderAttackConsequence(null);
            }
            finally
            {
                OpenWorldConversations.ForceSkipHostileMeetings = false;
            }
            yield return 1f;
            Battle.SimulationView view = Battle.SimulationView.Instance;
            Check(map.IsSimulationActive && view?.Scoreboard != null && !OpenWorldCampaignContext.InPlayerFight,
                  $"simulation {(map.IsSimulationActive ? "running" : "NOT running")}, scoreboard over the world {view?.Scoreboard != null} ({view?.Scoreboard?.GetType().Name}), in-place fight {OpenWorldCampaignContext.InPlayerFight}");
            if (view?.Scoreboard == null) yield break;
            view.Scoreboard.ExecuteEndSimulationAction();   // "skip"
            // Over on the scoreboard and finished in the simulation: "Done" before the simulation has finished is the
            // native "Retreat?" question.
            BattleSimulation sim = typeof(MapState).GetField("_battleSimulation", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(map) as BattleSimulation;
            for (int i = 0; i < 40 && view.Scoreboard != null && (!view.Scoreboard.IsOver || (sim != null && !sim.IsSimulationFinished)); i++) yield return 0.5f;
            Check(view.Scoreboard != null && view.Scoreboard.IsOver && (sim == null || sim.IsSimulationFinished), $"simulation over (finished {sim?.IsSimulationFinished})");
            view.Scoreboard?.ExecuteQuitAction();   // "Done"
            yield return 1.5f;
            Check(!map.IsSimulationActive, $"simulation ended; menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"} over the world");
            // The encounter's own menus: results, loot, prisoners.
            for (int i = 0; i < 10 && (Campaign.Current.CurrentMenuContext != null || !(Game.Current.GameStateManager.ActiveState is MissionState)); i++)
            {
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState) { Record("  loot screen: done"); InventoryScreenHelper.CloseScreen(false); yield return 2f; continue; }
                if (top is PartyState) { Record("  party screen: done"); PartyScreenHelper.CloseScreen(false, false); yield return 2f; continue; }
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null) { yield return 1f; continue; }
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                int pick = Enumerable.Range(0, n).Where(k => Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k))
                    .OrderBy(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString.Contains("continue") ? 0 : 1).DefaultIfEmpty(-1).First();
                Record($"  menu {menu.GameMenu.StringId}: option {pick} \"{(pick >= 0 ? Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, pick).ToString() : "-")}\"");
                if (pick < 0) break;
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
            Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null,
                  $"after the battle: encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, bandits {(bandits.IsActive ? $"{bandits.MemberRoster.TotalHealthyCount} left" : "gone")}");
            Check(WorldRunning() && view.Scoreboard == null, $"back in the world, scoreboard closed {view.Scoreboard == null}");
        }

        /// <summary>A point on the navmesh at or near p, at ground level.</summary>
        private Vec3 Ground(Vec2 p)
        {
            foreach (float r in new[] { 0f, 3f, 6f, 10f, 15f, 25f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 12); k++)
                {
                    float a = k * (float)Math.PI / 6f;
                    Vec2 q = p + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 g = new Vec3(q.x, q.y, _world.Scene.GetTerrainHeight(q, true) + 0.3f);
                    _world.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid()) return g;
                }
            }
            return new Vec3(p.x, p.y, _world.Scene.GetTerrainHeight(p, true) + 0.5f);
        }

        private IEnumerable<float> Save()
        {
            string name = "cwe_test_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var before = new HashSet<string>(MBSaveLoad.GetSaveFileNames());
            Check(SaveService.Blocker() == null, $"saving allowed now ({SaveService.Blocker() ?? "nothing in the way"})");
            Check(SaveService.SaveAs(name), $"save as {name} queued");
            int ticks = OpenWorldCampaignContext.Current.SaveTicks;
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            Check(!SaveService.IsSaving && OpenWorldCampaignContext.Current.SaveTicks > ticks && MBSaveLoad.IsSaveGameFileExists(name),
                  $"saved by our SaveTick ({OpenWorldCampaignContext.Current.SaveTicks - ticks} ticks); {name} in the save list {MBSaveLoad.IsSaveGameFileExists(name)}");
            Check(MBSaveLoad.ActiveSaveSlotName == name, $"active slot {MBSaveLoad.ActiveSaveSlotName}");
            ticks = OpenWorldCampaignContext.Current.SaveTicks;
            Check(SaveService.QuickSave(), "quicksave queued (into the test slot)");
            for (int i = 0; i < 60 && SaveService.IsSaving; i++) yield return 0.5f;
            var after = new HashSet<string>(MBSaveLoad.GetSaveFileNames());
            after.ExceptWith(before);
            Check(!SaveService.IsSaving && OpenWorldCampaignContext.Current.SaveTicks > ticks && after.SetEquals(new[] { name }),
                  $"quicksaved ({OpenWorldCampaignContext.Current.SaveTicks - ticks} ticks); new saves: {string.Join(", ", after)}");
            bool deleted = MBSaveLoad.DeleteSaveGame(name);
            Check(deleted && !MBSaveLoad.IsSaveGameFileExists(name), $"test save {name} deleted");
            Check(WorldRunning(), "world still running after saving");
        }

        private IEnumerable<float> Captivity()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            // An enemy: captivity by a party at peace ends at once ("menu_captivity_end_no_more_enemies"). A new
            // character is at war with bandits only.
            MobileParty captor = MobileParty.All.Where(p => p.IsActive && p.IsBandit && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.MemberRoster.TotalHealthyCount > 0)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            if (captor == null)
            {
                Fail("no party to be taken by");
                yield break;
            }
            TakePrisonerAction.Apply(captor.Party, Hero.MainHero);
            yield return 2f;
            Check(Hero.MainHero.IsPrisoner && PlayerCaptivity.IsCaptive, $"taken prisoner by {captor.Name}");
            Check(Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "prisoner_wait" && OpenWorldMenuView.Instance?.MenuViewContext != null,
                  $"captivity menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"} over the world");
            // Moved to a town's dungeon: the CaptorParty setter (patched: it asked the active state for its menu).
            PlayerCaptivity.CaptorParty = town.Party;
            // (checked at once: the setter switches the menu; a town at peace then lets the player go on its next tick)
            Check(PlayerCaptivity.CaptorParty == town.Party && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "settlement_wait",
                  $"moved to {town.Name}: menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            if (PlayerCaptivity.IsCaptive) EndCaptivityAction.ApplyByEscape(Hero.MainHero);
            yield return 2f;
            for (int i = 0; i < 5 && Campaign.Current.CurrentMenuContext != null; i++)
            {
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                int pick = Enumerable.Range(0, n).FirstOrDefault(k => Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k));
                Record($"  menu {menu.GameMenu.StringId}: option {pick} \"{(n > 0 ? Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, pick).ToString() : "-")}\"");
                if (n == 0) break;
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
            Check(!Hero.MainHero.IsPrisoner && Campaign.Current.CurrentMenuContext == null && WorldRunning(), $"free again, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, world running");
        }

        /// <summary>Campaign hours per real second over the last <see cref="MeasureRate"/>.</summary>
        private double _rate;

        private IEnumerable<float> MeasureRate(float seconds)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double h0 = CampaignTime.Now.ToHours;
            yield return seconds;
            _rate = (CampaignTime.Now.ToHours - h0) / Math.Max(0.001, clock.Elapsed.TotalSeconds);
        }

        private static float Median(IEnumerable<float> values)
        {
            List<float> v = values.OrderBy(x => x).ToList();
            return v.Count == 0 ? float.NaN : v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2f;
        }

        private sealed class PacingKpis
        {
            public double Hours;
            public int LordParties, LordTroops, Volunteers, Garrisons, Gold;
            public float Food;

            public static PacingKpis Take() => new PacingKpis
            {
                Hours = CampaignTime.Now.ToHours,
                LordParties = MobileParty.All.Count(p => p.IsActive && p.IsLordParty),
                LordTroops = MobileParty.All.Where(p => p.IsActive && p.IsLordParty).Sum(p => p.MemberRoster.TotalManCount),
                Volunteers = Settlement.All.SelectMany(s => s.Notables).Where(h => h.IsAlive && h.VolunteerTypes != null).Sum(h => h.VolunteerTypes.Count(v => v != null)),
                Garrisons = Settlement.All.Where(s => s.IsFortification && s.Town?.GarrisonParty != null).Sum(s => s.Town.GarrisonParty.MemberRoster.TotalManCount),
                Gold = Hero.MainHero.Gold,
                Food = MobileParty.MainParty.Food,
            };
        }

        /// <summary>Real-time pacing (Gameplay/Pacing): parties walk at walking speed, a day lasts what the arithmetic
        /// says, nothing fast-forwards but a wait, the camp and a town's wait skip time and give it back, and what a
        /// campaign day does to armies and the economy.</summary>
        private IEnumerable<float> PacingTest()
        {
            RealTimePacing.Override = true;
            try
            {
                GoHome();
                yield return 3f;
                float walk = RealTimePacing.WalkScale, mpu = RealTimePacing.MetersPerMapUnit;
                Check(RealTimePacing.Applied && !RealTimePacing.Waiting && Math.Abs(CampaignTicker.TimeScale - walk) < 1e-5f,
                      $"pacing on: time scale {CampaignTicker.TimeScale:F4} (walk scale {walk:F4}; {mpu:F0} m a map unit, reference party speed {RealTimePacing.ReferenceSpeed:F2})");
                Record($"  predicted: 100 men on foot {RealTimePacing.MetersPerSecond(RealTimePacing.ReferenceSpeed, walk):F2} m/s, mounted {RealTimePacing.MetersPerSecond(RealTimePacing.ReferenceSpeed * 1.3f, walk):F2} m/s; " +
                       $"a day {RealTimePacing.DaySeconds(walk) / 60f:F1} min");
                Check(BattleSettings.Pacing, "pacing is on by default for free play (battle_settings pacing, default 1; tests run at their own scale)");
                foreach (string line in SkyEaseChecks()) Check(!line.StartsWith("!"), line.TrimStart('!'));

                // Day length.
                foreach (float w in MeasureRate(10f)) yield return w;
                double walkRate = RealTimePacing.PlayDtPerSecond * RealTimePacing.HoursPerDt * walk;
                Check(_rate > walkRate * 0.7 && _rate < walkRate * 1.3,
                      $"walking time: {_rate:F4} campaign h/s (predicted {walkRate:F4}) -- a campaign day lasts {24.0 / Math.Max(1e-6, _rate) / 60.0:F1} real minutes");

                // Party speeds: campaign positions over 20 real seconds against the speed model's prediction.
                List<MobileParty> sample = MobileParty.All.Where(p => p.IsActive && !p.IsMainParty && !p.IsCurrentlyAtSea && p.MapEvent == null && p.CurrentSettlement == null &&
                                                                      p.AttachedTo == null && p.IsMoving).ToList();
                var start = sample.ToDictionary(p => p, p => (pos: p.Position.ToVec2(), speed: p.Speed));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                yield return 20f;
                double secs = clock.Elapsed.TotalSeconds;
                var rows = new List<(string kind, float mps, float predicted)>();
                foreach (MobileParty p in sample)
                {
                    if (!p.IsActive || !p.IsMoving || p.MapEvent != null || p.CurrentSettlement != null || p.IsCurrentlyAtSea) continue;
                    var s0 = start[p];
                    float predicted = RealTimePacing.MetersPerSecond((s0.speed + p.Speed) / 2f, walk);
                    if (predicted <= 0f) continue;
                    float mps = (p.Position.ToVec2() - s0.pos).Length * mpu / (float)secs;
                    string kind = p.IsLordParty ? "lords" : p.IsBandit ? "bandits" : p.IsCaravan ? "caravans" : p.IsVillager ? "villagers" : "others";
                    rows.Add((kind, mps, predicted));
                }
                foreach (var g in rows.GroupBy(r => r.kind).OrderBy(g => g.Key))
                {
                    Record($"  {g.Key}: {g.Count()} moving, median {Median(g.Select(r => r.mps)):F2} m/s (predicted {Median(g.Select(r => r.predicted)):F2}), " +
                           $"range {g.Min(r => r.mps):F2}-{g.Max(r => r.mps):F2}");
                }
                float ratio = Median(rows.Select(r => r.mps / r.predicted));
                float all = Median(rows.Select(r => r.mps));
                Check(rows.Count >= 10 && ratio > 0.75f && ratio < 1.15f, $"{rows.Count} parties measured over {secs:F1} s: median measured/predicted {ratio:F2}");
                Check(all > 0.7f && all < 3.5f, $"median party speed {all:F2} m/s (walking or riding pace)");
                float lords = Median(rows.Where(r => r.kind == "lords").Select(r => r.mps));
                if (!float.IsNaN(lords)) Check(lords > 0.7f && lords < 3.5f, $"lords' parties median {lords:F2} m/s");

                // Nothing else skips time: a fast-forward set by anyone is taken back the next frame.
                Campaign.Current.TimeControlMode = CampaignTimeControlMode.UnstoppableFastForward;
                foreach (float w in MeasureRate(5f)) yield return w;
                Check(_rate < walkRate * 1.3 && Campaign.Current.TimeControlMode == CampaignTimeControlMode.UnstoppablePlay,
                      $"a fast-forward outside a wait does not take: {_rate:F4} h/s, mode {Campaign.Current.TimeControlMode}");

                // The camp: the time skip.
                string refused = CampRest.TryRest();
                yield return 1f;
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                Check(refused == null && menu?.GameMenu?.StringId == CampRest.CampMenu && menu.GameMenu.IsWaitActive && OpenWorldMenuView.Instance?.MenuViewContext != null,
                      $"camp made (T): menu {menu?.GameMenu?.StringId ?? "none"} {(refused != null ? "refused: " + refused : "")}, waiting {menu?.GameMenu?.IsWaitActive}, shown {OpenWorldMenuView.Instance?.MenuViewContext != null}");
                if (menu?.GameMenu?.StringId != CampRest.CampMenu) yield break;
                foreach (float w in MeasureRate(5f)) yield return w;
                Check(RealTimePacing.Waiting && _rate > 0.5, $"resting skips time: {_rate:F2} campaign h/s, a day in {24.0 / Math.Max(1e-6, _rate):F0} s (time scale {CampaignTicker.TimeScale}, mode {Campaign.Current.TimeControlMode})");

                // Campaign-day KPIs over two days of rest: armies, volunteers, garrisons, the player's purse and food, and
                // how far lords' parties walk in a day.
                World.AtmosphereDirector sky = World.AtmosphereDirector.Current;
                sky?.ResetLightStats();
                PacingKpis k0 = PacingKpis.Take();
                var walked = new Dictionary<MobileParty, float>();
                var last = MobileParty.All.Where(p => p.IsActive && p.IsLordParty).ToDictionary(p => p, p => p.Position.ToVec2());
                for (int i = 0; i < 120 && CampaignTime.Now.ToHours - k0.Hours < 48.0 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu; i++)
                {
                    yield return 0.5f;
                    foreach (MobileParty p in last.Keys.ToList())
                    {
                        if (!p.IsActive) { last.Remove(p); continue; }
                        Vec2 now = p.Position.ToVec2();
                        if (p.CurrentSettlement == null && !p.IsCurrentlyAtSea) walked[p] = (walked.TryGetValue(p, out float d) ? d : 0f) + (now - last[p]).Length * mpu;
                        last[p] = now;
                    }
                }
                PacingKpis k1 = PacingKpis.Take();
                double days = (k1.Hours - k0.Hours) / 24.0;
                if (sky != null)
                {
                    float cap = BattleSettings.SkyMaxRate * (1f + sky.MaxLightLag / 2f);
                    Check(sky.LightSnaps == 0 && sky.MaxLightRate <= cap * 1.1f && sky.MaxLightLag < World.AtmosphereDirector.SnapHours,
                          $"the sky turns gradually through the rest: light hour at most {sky.MaxLightRate:F2} curve h/s (cap {cap:F2}), lag at most {sky.MaxLightLag:F2} h, {sky.LightSnaps} snaps; {sky.Report()}");
                }
                else Record("  (no atmosphere director: the sky follows CampaignTicker's curves)");
                Check(days >= 1.5 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu,
                      $"rested {days:F2} campaign days in the camp (ended early: {CampRest.LastEnd ?? "no"}; interrupts {CampRest.Interrupts})");
                if (days > 0.1)
                {
                    float kmPerDay = walked.Count > 0 ? walked.Values.Average() / 1000f / (float)days : 0f;
                    double troopsPerDay = (k1.LordTroops - k0.LordTroops) / days;
                    Record($"  KPI lords' parties {k0.LordParties} -> {k1.LordParties}, men {k0.LordTroops} -> {k1.LordTroops} ({troopsPerDay:+0;-0}/day, {troopsPerDay / Math.Max(1, k0.LordParties):+0.0;-0.0}/party/day)");
                    Record($"  KPI lords' parties walk {kmPerDay:F1} km a day on average ({walked.Count} parties): {kmPerDay * 1000f / 86400f:F2} m/s around the clock; " +
                           $"a day is {RealTimePacing.DaySeconds(walk) / 60f:F0} real minutes at walking time");
                    Record($"  KPI recruits per km walked: {(kmPerDay > 0 ? troopsPerDay / Math.Max(1, k0.LordParties) / kmPerDay : 0):F2} men per party per km");
                    Record($"  KPI notables' volunteers {k0.Volunteers} -> {k1.Volunteers} ({(k1.Volunteers - k0.Volunteers) / days:+0;-0}/day); garrisons {k0.Garrisons} -> {k1.Garrisons} ({(k1.Garrisons - k0.Garrisons) / days:+0;-0}/day)");
                    Record($"  KPI player gold {k0.Gold} -> {k1.Gold} ({(k1.Gold - k0.Gold) / days:+0;-0}/day), food {k0.Food:F1} -> {k1.Food:F1} ({(k1.Food - k0.Food) / days:+0.0;-0.0}/day)");
                }

                // "Rest until dawn": the camp ends by itself at 06:00.
                menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == CampRest.CampMenu)
                {
                    int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                    int dawn = Enumerable.Range(0, n).FirstOrDefault(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString == "cwe_camp_dawn");
                    menu.InvokeConsequence(dawn);
                    for (int i = 0; i < 80 && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == CampRest.CampMenu; i++) yield return 0.5f;
                    double hour = CampaignTime.Now.ToHours % 24.0;
                    Check(Campaign.Current.CurrentMenuContext == null && hour >= 6.0 && hour < 7.5 && (CampRest.LastEnd ?? "").Contains("dawn"),
                          $"rested until dawn: camp over at {hour:F2} h ({CampRest.LastEnd}), menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
                }
                yield return 1f;
                foreach (float w in MeasureRate(5f)) yield return w;
                Check(!RealTimePacing.Waiting && _rate < walkRate * 1.3 && WorldRunning(), $"back to walking time after the camp: {_rate:F4} h/s");

                // A town's wait: the native "Wait here for some time", from inside the town.
                foreach (float w in TownWait(walkRate)) yield return w;
            }
            finally
            {
                RealTimePacing.Override = false;
            }
            yield return 1f;
            Check(!RealTimePacing.Applied, $"pacing off again: time scale {CampaignTicker.TimeScale}");
        }

        /// <summary>The light-hour easing (AtmosphereDirector.EaseLightHour) on synthetic clocks, 60 frames a second:
        /// a wait's day in 20 s, a jump of three hours, walking time. Lines starting with "!" are failures.</summary>
        private static IEnumerable<string> SkyEaseChecks()
        {
            float tau = Math.Max(0.5f, BattleSettings.SkyEaseSeconds), rate = BattleSettings.SkyMaxRate, dt = 1f / 60f;
            float Run(float from, Func<float, float> clock, float seconds, out float maxStep, out float maxLag, out bool snapped)
            {
                float cur = from;
                maxStep = 0f; maxLag = 0f; snapped = false;
                for (float t = 0f; t < seconds; t += dt)
                {
                    float target = clock(t);
                    float next = World.AtmosphereDirector.EaseLightHour(cur, target, dt, tau, rate, World.AtmosphereDirector.SnapHours, out bool snap);
                    snapped |= snap;
                    maxStep = Math.Max(maxStep, Math.Abs(((next - cur + 36f) % 24f) - 12f) / dt);
                    maxLag = Math.Max(maxLag, Math.Abs(((target - next + 36f) % 24f) - 12f));
                    cur = next;
                }
                return cur;
            }
            // A wait: 24 curve hours in 20 s, then the clock stops.
            float end = Run(6f, t => (6f + 1.2f * Math.Min(t, 20f)) % 24f, 40f, out float step1, out float lag1, out bool snap1);
            float off = Math.Abs(((end - 6f + 36f) % 24f) - 12f);
            yield return $"{(snap1 || lag1 > 4f || off > 0.1f ? "!" : "")}  easing through a wait's day in 20 s: lag at most {lag1:F2} h, at most {step1:F2} curve h/s, back on the clock {off:F3} h after, no snap {!snap1}";
            // A jump of three hours (the old mapping's afternoon): turned over seconds, not at once.
            Run(13f, t => 16f, 1f, out float step2, out _, out bool snap2);
            float after1 = Run(13f, t => 16f, 1f, out _, out _, out _);
            yield return $"{(snap2 || after1 > 15f ? "!" : "")}  a 3-hour jump eases: {13f:F0} -> {after1:F2} after 1 s (at most {step2:F2} curve h/s), no snap {!snap2}";
            // Walking time: a day in 47 min -- the eased hour stays on the clock.
            Run(8f, t => 8f + 24f / (47f * 60f) * t, 60f, out _, out float lag3, out _);
            yield return $"{(lag3 > 0.05f ? "!" : "")}  at walking time the sky keeps to the clock (lag {lag3:F3} h)";
            // A load or a forced hour: a jump past SnapHours is taken at once.
            float jumped = Run(4f, t => 18f, dt * 1.5f, out _, out _, out bool snap4);
            yield return $"{(!snap4 || Math.Abs(jumped - 18f) > 1e-3f ? "!" : "")}  a 14-hour jump snaps ({jumped:F2})";
        }

        private IEnumerable<float> TownWait(double walkRate)
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First();
            Vec2 centre = loader != null ? loader.Centre(town.StringId) : Vec2.Invalid;
            if (presence == null || !centre.IsValid)
            {
                Fail($"town wait: settlement presence {(presence != null ? "up" : "MISSING")}, {town.Name} centre {(centre.IsValid ? "known" : "unknown")}");
                yield break;
            }
            Agent me = _world.MainAgent;
            Vec2 gate = me.Position.AsVec2;
            me.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 20 && presence.Inside == null; i++) yield return 0.5f;
            if (presence.Inside != town)
            {
                Fail($"town wait: not inside {town.Name} ({presence.LastRefusal})");
                yield break;
            }
            string refused = CampRest.TryRest();
            yield return 1f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(refused == null && menu?.GameMenu?.StringId == CampRest.TownWaitMenu && menu.GameMenu.IsWaitActive && OpenWorldMenuView.Instance?.MenuViewContext != null,
                  $"waiting in {town.Name} (T): menu {menu?.GameMenu?.StringId ?? "none"} {(refused != null ? "refused: " + refused : "")}, shown {OpenWorldMenuView.Instance?.MenuViewContext != null}");
            foreach (float w in MeasureRate(4f)) yield return w;
            Check(RealTimePacing.Waiting && _rate > 0.5, $"the town's wait skips time: {_rate:F2} campaign h/s");
            menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.StringId == CampRest.TownWaitMenu)
            {
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                int stop = Enumerable.Range(0, n).FirstOrDefault(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString == "wait_leave");
                menu.InvokeConsequence(stop);   // "Stop waiting"
                yield return 1.5f;
            }
            menu = Campaign.Current.CurrentMenuContext;
            foreach (float w in MeasureRate(4f)) yield return w;
            Check(menu?.GameMenu?.StringId == "town" && OpenWorldMenuView.Instance?.MenuViewContext == null && !RealTimePacing.Waiting && _rate < walkRate * 1.3,
                  $"stopped waiting: menu {menu?.GameMenu?.StringId ?? "none"} (unseen {OpenWorldMenuView.Instance?.MenuViewContext == null}), {_rate:F4} h/s");
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            me.TeleportToPosition(Ground(gate + outward * 120f));
            for (int i = 0; i < 20 && presence.Inside != null; i++) yield return 0.5f;
            Check(presence.Inside == null && Campaign.Current.CurrentMenuContext == null, $"walked out of {town.Name}");
        }

        /// <summary>A mission logic that asks for the mission's end from its own tick -- as PassageUsePoint, quests and
        /// SandBox logics do in a native mission (whose stack has MissionState and the engine's callbacks below it).</summary>
        private sealed class EndMissionProbe : MissionLogic
        {
            public bool Asked;
            public override void OnMissionTick(float dt)
            {
                if (Asked) return;
                Asked = true;
                Mission.EndMission();
            }
        }

        /// <summary>The static review's fixes (2026-10-14): EndMission from a mission tick, a campaign hook that throws
        /// every frame, a map conversation with the player knocked down, the player knocked down while their men win,
        /// and where a save made inside an interior puts the player.</summary>
        private IEnumerable<float> Fixes()
        {
            // 0. A campaign pop-up in free play (native: the player reads it and clicks): it takes the input with the mouse
            //    cursor, its button works, and the world has the input back after.
            PopupCloser.Suspended = true;
            try
            {
                var screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as TaleWorlds.MountAndBlade.View.Screens.MissionScreen;
                TaleWorlds.ScreenSystem.ScreenLayer before = TaleWorlds.ScreenSystem.ScreenManager.FocusedLayer;
                bool clicked = false;
                InformationManager.ShowInquiry(new InquiryData("Test pop-up", "A campaign pop-up over the open world.", true, false, "Continue", null, () => clicked = true, null));
                yield return 1f;
                var vm = PopupCloser.Active;
                TaleWorlds.ScreenSystem.ScreenLayer focused = TaleWorlds.ScreenSystem.ScreenManager.FocusedLayer;
                Check(InformationManager.IsAnyInquiryActive() && vm != null && focused != null && focused != screen?.SceneLayer && focused.InputRestrictions.MouseVisibility,
                      $"pop-up up: active {InformationManager.IsAnyInquiryActive()}, input to {focused?.Name ?? "none"} (was {before?.Name ?? "none"}), mouse cursor {focused?.InputRestrictions.MouseVisibility}");
                vm?.ExecuteAffirmativeAction();   // the click on Continue
                yield return 1f;
                TaleWorlds.ScreenSystem.ScreenLayer after = TaleWorlds.ScreenSystem.ScreenManager.FocusedLayer;
                Check(clicked && !InformationManager.IsAnyInquiryActive() && after == before && _world.MainAgent != null && _world.MainAgent.Controller == AgentControllerType.Player && WorldRunning(),
                      $"Continue clicked {clicked}: pop-up gone, input back to {after?.Name ?? "none"}, player control {_world.MainAgent?.Controller}");
            }
            finally
            {
                PopupCloser.Suspended = false;
            }
            Record($"  campaign pop-ups answered in this run: {PopupCloser.Closed} (last: {PopupCloser.LastClosed ?? "none"})");
            // War Sails' intro ("Call of the Oceans", after character creation) is off by default: its Continue taken unseen.
            // Continue has no action in the DLC, so its state is what a click leaves: the intro flag untouched, the
            // focus points granted by the same method.
            Type naval = PopupCloser.FindType("NavalDLC.CampaignBehaviors.NavalInitializationCampaignBehavior");
            if (naval != null && AutoTest.Mode == "livingnew")
            {
                object behaviour = Campaign.Current.CampaignBehaviorManager.GetType().GetMethods().FirstOrDefault(m => m.Name == "GetBehavior" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0)?.MakeGenericMethod(naval).Invoke(Campaign.Current.CampaignBehaviorManager, null);
                object shown = naval.GetField("_hasIntroductionPopUpBeenShown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(behaviour);
                bool closedByTests = (PopupCloser.LastClosed ?? "").Contains("Call of the Oceans");
                Check(BattleSettings.StoryPopups || (Patches.StoryPopups.Suppressed >= 1 && !closedByTests),
                      $"story pop-up off (story_popups={(BattleSettings.StoryPopups ? 1 : 0)}): {Patches.StoryPopups.Suppressed} not shown ({Patches.StoryPopups.LastSuppressed ?? "none"}); " +
                      $"the DLC's intro flag {shown ?? "?"} (as after Continue: False), unspent focus points {Hero.MainHero.HeroDeveloper.UnspentFocusPoints}");
            }

            // 1. EndMission from a MissionLogic's own tick: kept off the world.
            int blocked = GameplayPatches.BlockedEndMissions;
            var probe = new EndMissionProbe();
            _world.AddMissionBehavior(probe);
            for (int i = 0; i < 10 && !probe.Asked; i++) yield return 0.2f;
            yield return 1f;
            Check(probe.Asked && GameplayPatches.BlockedEndMissions == blocked + 1 && !_world.MissionEnded && WorldRunning(),
                  $"EndMission from a mission logic's tick ({GameplayPatches.LastBlockedEndMission}) kept off the world (ended {_world.MissionEnded})");
            _world.RemoveMissionBehavior(probe);

            // 2. A campaign hook throwing every frame: logged, backed off, and campaign time comes back.
            CampaignTime t0 = CampaignTime.Now;
            OpenWorldCampaignContext.TestThrowAfterTick = 60;
            for (int i = 0; i < 40 && OpenWorldCampaignContext.TestThrowAfterTick > 0; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.TestThrowAfterTick == 0, $"the throwing hook ran out ({OpenWorldCampaignContext.TestThrowAfterTick} left)");
            OpenWorldCampaignContext.TestThrowAfterTick = 0;
            CampaignTime t1 = CampaignTime.Now;
            yield return 8f;   // (past a 5 s back-off the last throws may have started)
            Check(CampaignTime.Now > t1 && CampaignTime.Now > t0, $"campaign time runs after 60 throws ({t0.ToHours:F2} -> {t1.ToHours:F2} -> {CampaignTime.Now.ToHours:F2} h)");

            // 3. A map conversation while the player is knocked down: they are back on their feet and the talk happens.
            Hero lord = Hero.AllAliveHeroes.Where(h => h.IsLord && h != Hero.MainHero && h.PartyBelongedTo != null && h.PartyBelongedTo.LeaderHero == h && !h.IsPrisoner)
                .OrderBy(h => (h.PartyBelongedTo.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (lord != null && _world.MainAgent != null)
            {
                _world.KillAgentCheat(_world.MainAgent);
                yield return 1f;
                bool down = _world.MainAgent == null || !_world.MainAgent.IsActive();
                OpenWorldConversations conv = OpenWorldConversations.Instance;
                int before = conv?.MapConversations ?? 0;
                Campaign.Current.ConversationManager.OpenMapConversation(new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty),
                    new ConversationCharacterData(lord.CharacterObject, lord.PartyBelongedTo.Party));
                for (int i = 0; i < 20 && !Campaign.Current.ConversationManager.IsConversationInProgress; i++) yield return 0.5f;
                Check(down && Campaign.Current.ConversationManager.IsConversationInProgress && conv?.MapConversations == before + 1 && _world.MainAgent != null && _world.MainAgent.IsActive(),
                      $"map conversation with {lord.Name} while knocked down (down {down}): talking {Campaign.Current.ConversationManager.IsConversationInProgress}, player agent {(_world.MainAgent?.IsActive() == true ? "back" : "MISSING")}");
                foreach (float w in DriveConversation("knocked down")) yield return w;
                yield return 1f;
                Check(!Campaign.Current.ConversationManager.IsConversationInProgress && _world.Mode != MissionMode.Conversation, $"talk over, mode {_world.Mode}");
            }
            else Record("  (no lord or no player agent for the knocked-down talk)");

            // 4. Knocked down while the player's men win: the fight goes on and is won, no captivity.
            foreach (float w in Settle()) yield return w;
            GoHome();
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.EliteBasicTroop ?? Hero.MainHero.Culture.BasicTroop, 40);
            yield return 1f;
            MobileParty bandits = BringBandits(6);
            if (bandits == null) { Fail("no bandits for the knocked-down fight"); yield break; }
            // Exactly 6 (the nearest band may be the 40 the defeat test brought).
            CharacterObject bandit = bandits.MemberRoster.GetTroopRoster().First(e => !e.Character.IsHero).Character;
            bandits.MemberRoster.RemoveIf(e => !e.Character.IsHero);
            bandits.MemberRoster.AddToCounts(bandit, 6);
            Agent me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Mortal);
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, bandits.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"in-place battle: 40 men and the player against {bandits.Name}");
            yield return 2f;
            if (_world.MainAgent != null && _world.MainAgent.IsActive()) _world.KillAgentCheat(_world.MainAgent);
            yield return 3f;
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            string early = battles?.LastOutcome ?? "";
            Check(OpenWorldCampaignContext.InPlayerFight || early.StartsWith("victory"), $"the player knocked down: the fight goes on (in fight {OpenWorldCampaignContext.InPlayerFight}, outcome so far \"{early}\")");
            for (int i = 0; i < 240 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check((battles?.LastOutcome ?? "").StartsWith("victory"), $"won without the player: {battles?.LastOutcome}");
            var seen = new List<string>();
            foreach (float w in DriveEncounter(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null, seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(!PlayerCaptivity.IsCaptive && !Hero.MainHero.IsPrisoner, "not taken prisoner");
            for (int i = 0; i < 20 && (_world.MainAgent == null || !_world.MainAgent.IsActive()); i++) yield return 0.5f;
            if (_world.MainAgent != null && _world.MainAgent.IsActive())
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
            }

            // 5. A save made inside an interior puts the player back outside its door, not in the pocket above.
            foreach (float w in Settle()) yield return w;
            Settlement town = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
            // On foot (native doors refuse riders; the player comes back from a fight on a horse).
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;   // (the real dismount: never a faded horse)
            var r = Interiors.Interiors.Enter(town.StringId, "tavern");
            for (int i = 0; i < 40 && !Interiors.Interiors.IsInside && r == Interiors.EnterResult.Loading; i++) yield return 0.5f;
            if (Interiors.Interiors.IsInside)
            {
                Vec3 pocket = _world.MainAgent.Position;
                Vec3 at = OpenWorldSaveBehavior.WhereToSave(_world, out Vec2 facing);
                Interiors.InteriorInfo inside = Interiors.Interiors.Current;
                float ground = _world.Scene.GetTerrainHeight(at.AsVec2, true);
                Check((at - inside.OutsideDoor).Length < 0.01f && Math.Abs(at.z - pocket.z) > 5f && Math.Abs(at.z - ground) < 15f,
                      $"a save in {town.Name}'s tavern puts the player outside its door ({at.x:F0},{at.y:F0},{at.z:F0}; the pocket is at z {pocket.z:F0}, the ground {ground:F0})");
                Interiors.Interiors.Exit();
                yield return 2f;
            }
            else Record($"  (no tavern interior in {town.Name}: {r}; interior save not checked)");
            Check(WorldRunning(), "world running");
        }

        /// <summary>Frame times (ms) collected every application tick, for <see cref="MeasureFrames"/>.</summary>
        private readonly List<float> _frames = new List<float>();
        private bool _collectFrames;
        private string _frameStats = "";
        private float _frameAvg;

        private IEnumerable<float> MeasureFrames(float seconds)
        {
            _frames.Clear();
            _collectFrames = true;
            yield return seconds;
            _collectFrames = false;
            List<float> f = _frames.OrderBy(x => x).ToList();
            _frameAvg = f.Count > 0 ? f.Average() : 0f;
            _frameStats = f.Count == 0 ? "no frames" : $"{f.Count} frames, avg {_frameAvg:F1} ms, p50 {f[f.Count / 2]:F1}, p95 {f[Math.Min(f.Count - 1, f.Count * 95 / 100)]:F1}";
        }

        /// <summary>Puts n men in the party's roster (riders from its culture for a share of them).</summary>
        /// <summary>Scouts caught (the user's "possible, not scripted"): mounted bandits sit across the scouts' way; the scouts,
        /// riding blind for the test, meet them. Logged: the bandits turning on them, the chase, who falls, the scouts riding
        /// home. A scout who falls leaves his horse, which trots back to the column; if none fell, one is struck down (a
        /// cheat blow) to see his horse come home.</summary>
        private IEnumerable<float> Ambush()
        {
            RealTimePacing.Override = true;
            try
            {
                foreach (float w in AmbushSteps()) yield return w;
            }
            finally
            {
                RealTimePacing.Override = false;
                Party.Scouts.TestBlind = false;
            }
        }

        private IEnumerable<float> AmbushSteps()
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            Party.Scouts scouts = Party.Scouts.Instance;
            if (pp == null || scouts == null || !Party.PartyPresence.Enabled) { Fail("party presence MISSING (party_presence=0?)"); yield break; }
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 30, 0.4f);
            int want = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            for (int i = 0; i < 120 && pp.PlayerShown < want * 0.95f; i++) yield return 0.5f;
            Record($"  the player's {want} men: {pp.PlayerShown} shown, {pp.PlayerMen.Count(a => a.HasMount)} mounted");

            // Out in open country (from the gate every straight line meets a wall), facing the longest clear way.
            Agent me = _world.MainAgent;
            Settlement startTown = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
            if (Settlements.SettlementPresence.Instance != null && Settlements.SettlementPresence.Instance.GateOf(startTown, out Vec2 tc, out Vec2 tg))
            {
                me.TeleportToPosition(Ground(tg + (tg - tc).Normalized() * 400f));
                yield return 25f;
            }
            Vec2 fwd = new Vec2(0f, 1f);
            float best = -1f;
            for (int k = 0; k < 8; k++)
            {
                float ang = k * (float)Math.PI / 4f;
                Vec2 dir = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang));
                var probe = new TaleWorlds.Engine.WorldPosition(_world.Scene, me.Position);
                float reach = (_world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref probe, me.Position.AsVec2 + dir * 600f).AsVec2 - me.Position.AsVec2).Length;
                if (reach > best) { best = reach; fwd = dir; }
            }
            me.LookDirection = new Vec3(fwd.x, fwd.y, 0f);
            Record($"  facing open country ({best:F0} m clear)");

            // The scouts ride out blind; once the lead scout is 120 m out, mounted bandits are set 200 m ahead of him.
            Party.Scouts.TestBlind = true;
            int ambushes0 = scouts.Ambushes, lost0 = scouts.ScoutsLost, horses0 = scouts.HorsesHome, chasersLost0 = scouts.ChasersLost;
            int sent = scouts.Send();
            Check(sent > 0, $"{sent} scouts ride out");
            if (sent == 0) yield break;
            Agent lead = null;
            for (int i = 0; i < 60; i++)
            {
                lead = scouts.Riders.OrderByDescending(a => (a.Position.AsVec2 - me.Position.AsVec2).Length).FirstOrDefault();
                if (lead == null || (lead.Position.AsVec2 - me.Position.AsVec2).Length > 120f) break;
                yield return 0.5f;
            }
            if (lead == null) { Fail("the scouts are gone before the ambush"); yield break; }
            Vec2 way = lead.Velocity.AsVec2.LengthSquared > 1f ? lead.Velocity.AsVec2.Normalized() : fwd;
            Vec2 spot = lead.Position.AsVec2 + way * 200f;
            var fromLead = new TaleWorlds.Engine.WorldPosition(_world.Scene, lead.Position);
            spot = _world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref fromLead, spot).AsVec2;
            MobileParty bandits = MobileParty.All.Where(p => p.IsActive && p.IsBandit && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea && p.MemberRoster.TotalHealthyCount > 0)
                .OrderByDescending(p => p.MemberRoster.GetTroopRoster().Count(e => e.Character.IsMounted)).ThenBy(p => (p.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).FirstOrDefault();
            if (bandits == null) { Fail("no bandits"); yield break; }
            CharacterObject banditRider = bandits.MemberRoster.GetTroopRoster().Select(e => e.Character).FirstOrDefault(c => c.IsMounted && !c.IsHero)
                ?? CharacterObject.All.FirstOrDefault(c => c.Occupation == Occupation.Bandit && c.IsMounted && !c.IsHero);
            if (banditRider != null && bandits.MemberRoster.TotalManCount < 16) bandits.MemberRoster.AddToCounts(banditRider, 16 - bandits.MemberRoster.TotalManCount);
            // PartyPresence never lets a man appear in view within PopDistance of the camera (as in play, where an ambush is
            // met coming from out of sight): the player looks back the way they came while the ambush is set (run
            // 20261021_173341: 0 of them shown in 70 s, 59 m away, straight ahead in view).
            if (TaleWorlds.ScreenSystem.ScreenManager.TopScreen is TaleWorlds.MountAndBlade.View.Screens.MissionScreen msBack)
                msBack.CameraBearing = new Vec3(-fwd.x, -fwd.y, 0f).RotationZ;
            me.LookDirection = new Vec3(-fwd.x, -fwd.y, 0f);
            bandits.Position = new CampaignVec2(LivingWorld.SceneToMap(spot), true);
            bandits.Ai.SetDoNotMakeNewDecisions(true);
            bandits.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(2f));
            Record($"  {bandits.Name} ({bandits.MemberRoster.TotalManCount} men, {bandits.MemberRoster.GetTroopRoster().Where(e => e.Character.IsMounted).Sum(e => e.Number)} mounted) wait {(spot - lead.Position.AsVec2).Length:F0} m ahead of the lead scout, {(spot - me.Position.AsVec2).Length:F0} m from the player");

            // The meeting, as it happens: up to 90 s, logged every 5 s.
            int peakChasers = 0;
            var trace = new List<string>();
            for (int i = 0; i < 180; i++)
            {
                peakChasers = Math.Max(peakChasers, Party.Scouts.ChasingNow);
                if (i % 10 == 0)
                {
                    float nearest = scouts.Riders.Select(r => pp.HostileMenNear(r.Position.AsVec2, 400f).Select(x => (x.Agent.Position.AsVec2 - r.Position.AsVec2).Length).DefaultIfEmpty(-1f).First()).DefaultIfEmpty(-1f).Max();
                    trace.Add($"t={i / 2}s: {scouts.Out} scouts out (nearest bandit to a scout {nearest:F0} m), {pp.ShownOf(bandits)} bandits shown, {Party.Scouts.ChasingNow} chasing, " +
                              $"scouts lost {scouts.ScoutsLost - lost0}, bandits cut down {scouts.ChasersLost - chasersLost0}");
                }
                if (scouts.Ambushes > ambushes0 && i > 40 && Party.Scouts.ChasingNow == 0) break;
                yield return 0.5f;
            }
            foreach (string s in trace) Record("  " + s);
            Check(scouts.Ambushes > ambushes0, $"the scouts ran into {bandits.Name}: {scouts.Ambushes - ambushes0} ambushes, up to {peakChasers} men chasing");
            Check(peakChasers > 0, "the bandits turned on the scouts (chasers on the enemy team)");
            Record($"  outcome: scouts lost {scouts.ScoutsLost - lost0}, bandits cut down by scouts {scouts.ChasersLost - chasersLost0}, horses home {scouts.HorsesHome - horses0}, " +
                   $"{scouts.Out} scouts still riding; reports: {string.Join(" | ", scouts.ReportLog.Skip(Math.Max(0, scouts.ReportLog.Count - 3)))}");

            // A fallen scout's horse comes home. If none fell, one riding is struck down where he is.
            if (scouts.ScoutsLost == lost0)
            {
                Agent victim = scouts.Riders.OrderBy(a => Math.Abs((a.Position.AsVec2 - me.Position.AsVec2).Length - 300f)).FirstOrDefault();
                if (victim != null)
                {
                    Record($"  no scout fell: one {(victim.Position.AsVec2 - me.Position.AsVec2).Length:F0} m out is struck down (a cheat blow)");
                    _world.KillAgentCheat(victim);
                    yield return 1f;
                }
            }
            Check(scouts.ScoutsLost > lost0, $"a scout fell ({scouts.ScoutsLost - lost0}); loose horses on their way {scouts.LooseHorsesNow}");
            // A horse trots home at ~4-5 m/s: the wait is as long as the way.
            Func<float> horseOut = () => scouts.LooseHorseAgents.Select(h => (h.Position.AsVec2 - me.Position.AsVec2).Length).DefaultIfEmpty(0f).Max();
            float limit = Math.Min(300f, 30f + horseOut() / 3f), waited = 0f;
            var homeway = new List<string>();
            while (waited < limit && scouts.HorsesHome == horses0 && scouts.LooseHorsesNow > 0)
            {
                if (((int)waited) % 10 == 0) homeway.Add($"{horseOut():F0}");
                yield return 2f;
                waited += 2f;
            }
            Check(scouts.HorsesHome > horses0, $"a riderless horse came back to the column ({scouts.HorsesHome - horses0} after {waited:F0} s of {limit:F0}; {scouts.LooseHorsesNow} still out; " +
                  $"its distance every 10 s: {string.Join(" ", homeway)} m)");

            // Back to normal for the next feature.
            Party.Scouts.TestBlind = false;
            scouts.Recall();
            bandits.Ai.SetDoNotMakeNewDecisions(false);
            yield return 2f;
            Check(WorldRunning(), "world running");
        }

        /// <summary>play:chargen (run as "livingnew native 1 play:chargen"): the native character creation was driven with
        /// choices that are not its defaults (AutoTest stage 4, Gameplay/Start/ChargenDriver); the world must show them --
        /// the culture, the face on the player's agent, the background's equipment and skills, the culture's starting
        /// point.</summary>
        private IEnumerable<float> Chargen()
        {
            Check(Start.ChargenDriver.Done && Start.ChargenDriver.Failure == null,
                  $"native character creation went through every stage: culture {Start.ChargenDriver.Culture}, {Start.ChargenDriver.Choices.Count} background choices{(Start.ChargenDriver.Failure != null ? $", FAILED: {Start.ChargenDriver.Failure}" : "")}");
            foreach (string c in Start.ChargenDriver.Choices) Record("  " + c);
            Hero hero = Hero.MainHero;
            Check(hero.Culture?.StringId == Start.ChargenDriver.Culture && Clan.PlayerClan.Culture == hero.Culture,
                  $"the culture carried: hero {hero.Culture?.StringId}, clan {Clan.PlayerClan.Culture?.StringId} (chosen {Start.ChargenDriver.Culture})");
            Agent me = _world.MainAgent;
            string chosenFace = Start.ChargenDriver.Face.StaticProperties.ToString();
            Check(hero.BodyProperties.StaticProperties.ToString() == chosenFace && me != null && me.BodyPropertiesValue.StaticProperties.ToString() == chosenFace,
                  $"the face carried: the hero's {(hero.BodyProperties.StaticProperties.ToString() == chosenFace ? "is" : "is NOT")} the one made, the player's agent's {(me != null && me.BodyPropertiesValue.StaticProperties.ToString() == chosenFace ? "is" : "is NOT")}");
            var heroItems = Enumerable.Range(0, (int)EquipmentIndex.NumEquipmentSetSlots).Select(i => hero.BattleEquipment[i].Item?.StringId).Where(x => x != null).OrderBy(x => x).ToList();
            var agentItems = me == null ? new List<string>() : Enumerable.Range(0, (int)EquipmentIndex.NumEquipmentSetSlots).Select(i => me.SpawnEquipment[i].Item?.StringId).Where(x => x != null).OrderBy(x => x).ToList();
            Check(heroItems.Count > 0 && heroItems.SequenceEqual(agentItems), $"the background's equipment on the player: {string.Join(", ", agentItems)}{(heroItems.SequenceEqual(agentItems) ? "" : $" (the hero has {string.Join(", ", heroItems)})")}");
            int skills = Start.ChargenDriver.SkillSum();
            Check(skills > Start.ChargenDriver.SkillsBefore, $"the background's skills: {Start.ChargenDriver.SkillsBefore} -> {skills} skill points");
            CultureObject culture = hero.Culture;
            if (culture != null && culture.StartingPoint.IsNonZero())
            {
                Vec2 startScene = LivingWorld.MapToScene(culture.StartingPoint.ToVec2());
                float off = me == null ? -1f : (me.Position.AsVec2 - startScene).Length;
                Check(me != null && off < 400f, $"the world opened at the {culture.Name} starting point: the player {off:F0} m from it");
            }
            else Record($"  {culture?.Name} has no starting point");
            yield return 1f;
            Check(WorldRunning(), "world running");
        }

        private static void FillParty(MobileParty p, int men, float mountedShare)
        {
            CultureObject culture = p.LeaderHero?.Culture ?? p.Party.Culture ?? Hero.MainHero.Culture;
            CharacterObject foot = culture.BasicTroop;
            CharacterObject rider = CharacterObject.All.Where(c => c.Culture == culture && !c.IsHero && c.IsMounted && c.Tier >= 2 && c.Tier <= 4).OrderBy(c => c.Tier).FirstOrDefault();
            int now = p.MemberRoster.TotalHealthyCount;
            int add = Math.Max(0, men - now);
            int riders = rider == null ? 0 : (int)(add * mountedShare);
            if (riders > 0) p.MemberRoster.AddToCounts(rider, riders);
            p.MemberRoster.AddToCounts(foot, add - riders);
        }

        /// <summary>Parties at their real size (Gameplay/Party/PartyPresence): the player's 200 men follow, on foot and on
        /// horseback over rough ground; a 300-man lord's party passing by shows its 300; frame times with one to three
        /// big armies near; nothing pops into or out of view.</summary>
        private IEnumerable<float> Parties()
        {
            // At walking time (real-time pacing): at the test runs' time scale 1 the campaign moves parties at ~55 m/s,
            // which no man on foot keeps up with (thousands of catch-ups); as played, they walk.
            RealTimePacing.Override = true;
            try
            {
                foreach (float w in PartiesSteps()) yield return w;
            }
            finally
            {
                RealTimePacing.Override = false;
            }
        }

        private IEnumerable<float> PartiesSteps()
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null || !Party.PartyPresence.Enabled) { Fail("party presence MISSING (party_presence=0?)"); yield break; }
            Record($"  full tier {Party.PartyPresence.FullRadius:F0} m, thin {Party.PartyPresence.ThinRadius:F0} m, world_walkers {Party.PartyPresence.WalkerCap}, " +
                   $"spawn budget {BattleSettings.PartySpawnMs} ms a frame, pop distance {Party.PartyPresence.PopDistance:F0} m");
            GoHome();
            yield return 2f;
            foreach (float w in MeasureFrames(10f)) yield return w;
            float baseline = _frameAvg;
            int walkers0 = pp.Walkers;
            Record($"  baseline: {walkers0} walkers in the world; {_frameStats}");

            // 1. The player's party of 200 (a third of them riders) walks behind the player. The party screen's formation
            //    choice is honoured: this test puts the culture's basic infantry into the skirmishers' formation.
            CharacterObject foot = Hero.MainHero.Culture.BasicTroop;
            Campaign.Current.SetPlayerFormationPreference(foot, FormationClass.Skirmisher);
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 200, 0.33f);
            int want = MobileParty.MainParty.MemberRoster.TotalHealthyCount - 1;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 240 && pp.PlayerShown < want * 0.95f; i++) yield return 0.5f;
            Check(pp.PlayerShown >= want * 0.95f, $"the player's {want} men walk behind the player: {pp.PlayerShown} shown after {clock.Elapsed.TotalSeconds:F0} s " +
                  $"({pp.PlayerMen.Count(a => a.HasMount)} mounted)");
            foreach (float w in MeasureFrames(10f)) yield return w;
            float with200 = _frameAvg;
            Record($"  with the player's column: {pp.Walkers} walkers; {_frameStats}");

            // Orders: the native order bar is up, the player commands the formations, each on the march (following in a
            // column); the basic infantry in the skirmishers' formation as the party screen said; a banner per formation.
            Party.PartyOrders orders = Party.PartyOrders.Instance;
            Team team = _world.PlayerTeam;
            var formed = team.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).ToList();
            Record("  formations: " + string.Join("; ", formed.Select(f => $"{f.FormationIndex} {f.CountOfUnits} men, {f.GetReadonlyMovementOrderReference().OrderEnum}, {f.ArrangementOrder.OrderEnum}, owner {(f.PlayerOwner == _world.MainAgent ? "you" : "AI")}")));
            Check(orders != null && orders.OrderViewsUp && _world.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.Order.OrderTroopPlacer>() != null && team.IsPlayerGeneral &&
                  team.PlayerOrderController.Owner == _world.MainAgent, $"the order bar is up and the player is general (views {orders?.OrderViewsUp}, general {team.IsPlayerGeneral})");
            Check(formed.Count >= 2 && formed.All(f => f.PlayerOwner == _world.MainAgent && f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Follow),
                  $"{formed.Count} formations, all the player's, all following the player on the march");
            int skirm = pp.PlayerMen.Count(a => a.Character == foot && a.Formation?.FormationIndex == FormationClass.Skirmisher);
            Check(skirm > 0 && pp.PlayerMen.Where(a => a.Character == foot).All(a => a.Formation?.FormationIndex == FormationClass.Skirmisher),
                  $"the party screen's choice: {skirm} {foot.Name} in the skirmishers' formation");
            // (A formation of heroes only -- a companion on his own -- has no troop to carry it: heroes' banners are the formation's.)
            int withTroops = pp.PlayerMen.Where(a => a.Formation != null && !(a.Character?.IsHero ?? false)).Select(a => a.Formation).Distinct().Count();
            Check(pp.BearersOf(MobileParty.MainParty) >= withTroops, $"banner bearers in the player's party: {pp.BearersOf(MobileParty.MainParty)} for {withTroops} formations with troops ({formed.Count} in all)");

            // A native order to one formation: the skirmishers move to a point 60 m off; the others keep following.
            Formation sk = team.GetFormation(FormationClass.Skirmisher);
            Vec2 there2 = _world.MainAgent.Position.AsVec2 + (_world.MainAgent.LookDirection.AsVec2.LengthSquared > 0.01f ? _world.MainAgent.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f)).RightVec() * 60f;
            var src = new TaleWorlds.Engine.WorldPosition(_world.Scene, _world.MainAgent.Position);
            Vec3 movePoint = _world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref src, there2);
            int ordersBefore = orders?.OrdersByPlayer ?? 0;
            team.PlayerOrderController.ClearSelectedFormations();
            team.PlayerOrderController.SelectFormation(sk);
            team.PlayerOrderController.SetOrderWithPosition(OrderType.Move, new TaleWorlds.Engine.WorldPosition(_world.Scene, movePoint));
            yield return 40f;   // 134 men at a walk
            float skAt = (sk.CachedAveragePosition - movePoint.AsVec2).Length;
            Check(sk.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Move && skAt < 30f && (orders?.OrdersByPlayer ?? 0) > ordersBefore,
                  $"ordered to a point 60 m off, the skirmishers stand {skAt:F0} m from it ({sk.GetReadonlyMovementOrderReference().OrderEnum}; the player's orders {orders?.OrdersByPlayer})");
            team.PlayerOrderController.SetOrderWithAgent(OrderType.FollowMe, _world.MainAgent);   // as the order bar gives it
            yield return 15f;
            Check(sk.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Follow, $"\"Follow me\": the skirmishers come back ({sk.GetReadonlyMovementOrderReference().OrderEnum}, {(sk.CachedAveragePosition - _world.MainAgent.Position.AsVec2).Length:F0} m from the player)");

            // Scouts: riders sent ahead report the parties they sight.
            Party.Scouts scouts = Party.Scouts.Instance;
            int sent = scouts?.Send() ?? 0;
            Check(sent > 0, $"{sent} scouts sent ahead");

            // 2. Over rough ground, on horseback if the player has a horse: 250 m along the navmesh at the player's pace -- out
            //    in open country 400 m beyond the start town's gate (from the gate every straight line meets a wall).
            Agent me = _world.MainAgent;
            Settlement startTown = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).LengthSquared).First();
            if (Settlements.SettlementPresence.Instance != null && Settlements.SettlementPresence.Instance.GateOf(startTown, out Vec2 tc, out Vec2 tg))
            {
                Vec2 open = tg + (tg - tc).Normalized() * 400f;
                me.TeleportToPosition(Ground(open));
                Record($"  out in open country, 400 m beyond {startTown.Name}'s gate; the column comes after the player");
                yield return 30f;
            }
            Record($"  the player is {(me.HasMount ? "mounted" : "on foot")}");
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            var from = new TaleWorlds.Engine.WorldPosition(_world.Scene, me.Position);
            // The direction with the longest clear way (a town wall or the sea stops the others), up to 250 m.
            Vec3 goal = me.Position;
            for (int k = 0; k < 8; k++)
            {
                float ang = k * (float)Math.PI / 4f;
                Vec2 dir = new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang));
                var probe = new TaleWorlds.Engine.WorldPosition(_world.Scene, me.Position);
                Vec3 reach = _world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref probe, me.Position.AsVec2 + dir * 250f);
                if ((reach.AsVec2 - me.Position.AsVec2).Length > (goal.AsVec2 - me.Position.AsVec2).Length) { goal = reach; fwd = dir; }
            }
            float zMin = float.MaxValue, zMax = float.MinValue;
            for (int k = 0; k <= 10; k++)
            {
                Vec2 q = me.Position.AsVec2 + (goal.AsVec2 - me.Position.AsVec2) * (k / 10f);
                float z = _world.Scene.GetTerrainHeight(q, true);
                zMin = Math.Min(zMin, z); zMax = Math.Max(zMax, z);
            }
            me.Controller = AgentControllerType.AI;
            var wp = new TaleWorlds.Engine.WorldPosition(_world.Scene, goal);
            me.SetScriptedPosition(ref wp, false);
            clock.Restart();
            for (int i = 0; i < 180 && (me.Position.AsVec2 - goal.AsVec2).Length > 4f; i++) yield return 0.5f;
            float ride = (float)clock.Elapsed.TotalSeconds;
            me.DisableScriptedMovement();
            me.Controller = AgentControllerType.Player;
            yield return 20f;
            // A column on the march trails behind its leader (199 men in column arrangement are a long file, the infantry
            // still walking up after a gallop): each formation's centre within 120 m, and 80% of the men within 150 m.
            var dists = pp.PlayerMen.Select(a => (a.Position.AsVec2 - me.Position.AsVec2).Length).ToList();
            float near = dists.Count == 0 ? 0f : dists.Count(d => d < 150f) / (float)dists.Count;
            var formCentres = _world.PlayerTeam.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0)
                .Select(f => (f.FormationIndex, D: (f.CachedAveragePosition - me.Position.AsVec2).Length)).ToList();
            Check(near >= 0.8f && formCentres.All(f => f.D < 120f),
                  $"after {(goal.AsVec2 - from.AsVec2).Length:F0} m in {ride:F0} s ({(me.HasMount ? "riding" : "walking")}, ground {zMin:F0}-{zMax:F0} m high) and 20 s: " +
                  $"{near * 100f:F0}% of the column within 150 m (mean {(dists.Count > 0 ? dists.Average() : 0f):F0} m); formation centres {string.Join(", ", formCentres.Select(f => $"{f.FormationIndex} {f.D:F0} m"))}; " +
                  $"caught up out of sight {pp.CatchUps}");

            // 3. A lord's party of 300 passes 100 m from the player.
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            float unit = LivingWorld.Scale;
            MobileParty lord = MobileParty.All.Where(p => p.IsActive && p.IsLordParty && p != MobileParty.MainParty && p.Army == null && p.MapEvent == null && !p.IsCurrentlyAtSea && p.LeaderHero != null &&
                                                         !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction))
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (lord == null) { Fail("no lord's party at peace with the player"); yield break; }
            FillParty(lord, 300, 0.25f);
            Vec2 side = fwd.RightVec();
            Vec2 start = here + (side * 100f - fwd * 300f) * (1f / unit), end = here + (side * 100f + fwd * 650f) * (1f / unit);
            lord.Position = new CampaignVec2(start, true);
            lord.Ai.SetDoNotMakeNewDecisions(true);
            lord.SetMoveGoToPoint(new CampaignVec2(end, true), MobileParty.NavigationType.Default);
            lord.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(1f));
            int lordMen = lord.MemberRoster.TotalHealthyCount;
            Record($"  {lord.Name}: {lordMen} men, from 300 m behind to 650 m ahead, 100 m to the side, at {Pacing.RealTimePacing.MetersPerSecond(lord.Speed, CampaignTicker.TimeScale):F1} m/s");
            clock.Restart();
            int best = 0;
            float bestAt = 0f;
            for (int i = 0; i < 300 && best < lordMen * 0.9f; i++)
            {
                yield return 1f;
                int shown = pp.ShownOf(lord);
                if (shown > best) { best = shown; bestAt = (LivingWorld.MapToScene(lord.Position.ToVec2()) - me.Position.AsVec2).Length; }
            }
            Check(best >= Math.Min(lordMen, Party.PartyPresence.WalkerCap - pp.PlayerShown) * 0.9f,
                  $"{lord.Name} passing by shows {best} of its {lordMen} men (closest {bestAt:F0} m, after {clock.Elapsed.TotalSeconds:F0} s)");
            Check(pp.BearersOf(lord) >= 1, $"{lord.Name}'s banner carried by {pp.BearersOf(lord)} of its men");
            for (int i = 0; i < 60 && (scouts?.Reports ?? 0) == 0; i++) yield return 1f;
            foreach (string r in scouts?.ReportLog.Take(5) ?? Enumerable.Empty<string>()) Record("  " + r);
            Check((scouts?.Reports ?? 0) > 0, $"the scouts reported {scouts?.Reports} parties");
            scouts?.Recall();
            for (int i = 0; i < 90 && (scouts?.Out ?? 0) > 0; i++) yield return 1f;
            Check((scouts?.Out ?? 0) == 0, $"recalled: scouts back in their formations ({scouts?.Out} still out)");
            foreach (float w in MeasureFrames(10f)) yield return w;
            float withLord = _frameAvg;
            int walkersLord = pp.Walkers;
            Record($"  with {lord.Name}: {walkersLord} walkers; {_frameStats}");

            // 4. Two more armies of 300 standing within 300 m: the walker cap shares them out nearest first.
            var armies = MobileParty.All.Where(p => p.IsActive && p.IsLordParty && p != lord && p != MobileParty.MainParty && p.Army == null && p.MapEvent == null && !p.IsCurrentlyAtSea && p.LeaderHero != null &&
                                                    !p.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)).Take(2).ToList();
            int n = 0;
            foreach (MobileParty a in armies)
            {
                FillParty(a, 300, 0.25f);
                Vec2 at = here + (fwd * (150f + 100f * n) - side * 120f) * (1f / unit);
                a.Position = new CampaignVec2(at, true);
                a.Ai.SetDoNotMakeNewDecisions(true);
                a.SetMoveModeHold();
                a.IgnoreByOtherPartiesTill(CampaignTime.DaysFromNow(1f));
                n++;
            }
            for (int i = 0; i < 90; i++) yield return 1f;
            foreach (float w in MeasureFrames(15f)) yield return w;
            float withArmies = _frameAvg;
            int walkersAll = pp.Walkers;
            Record($"  with {armies.Count} more armies: {walkersAll} walkers (cap {Party.PartyPresence.WalkerCap}); {_frameStats}");
            foreach (string r in pp.Report().Take(8)) Record("    " + r);
            Check(walkersAll <= Party.PartyPresence.WalkerCap, $"walkers within the cap: {walkersAll} <= {Party.PartyPresence.WalkerCap}");
            // The walkers' own cost, at this one spot: every walker but the player's column faded, the same 15 s measured.
            Party.PartyPresence.TestCap = pp.PlayerShown;
            Party.PartyPresence.TestIgnoreView = true;
            for (int i = 0; i < 10 && pp.Walkers > pp.PlayerShown + 5; i++) yield return 1f;
            yield return 3f;
            int walkersB = pp.Walkers;
            foreach (float w in MeasureFrames(15f)) yield return w;
            float without = _frameAvg;
            Record($"  A/B at this spot: {withArmies:F1} ms with {walkersAll} walkers, {without:F1} ms with {walkersB} ({_frameStats}) -- " +
                   $"{(walkersAll > walkersB ? (withArmies - without) * 100f / (walkersAll - walkersB) : 0f):F2} ms a frame per 100 walkers standing or marching");
            Party.PartyPresence.TestCap = null;
            Party.PartyPresence.TestIgnoreView = false;
            float per100 = walkersAll > walkers0 ? (withArmies - baseline) * 100f / (walkersAll - walkers0) : 0f;
            Record($"  KPI frame cost of walkers: {baseline:F1} ms with {walkers0}, {with200:F1} with the column, {withLord:F1} with {walkersLord}, {withArmies:F1} with {walkersAll} -- " +
                   $"{per100:F2} ms a frame per 100 walkers (fighters: ~1.2 ms per 100, big2000); spawning {pp.SpawnMs / Math.Max(1, pp.Spawns):F2} ms a man");

            // 5. Nothing popped: every spawn, fade and catch-up out of sight or beyond the pop distance.
            Check(pp.InViewEvents == 0, $"no man appeared or vanished in view: {pp.InViewEvents} in view (spawns {pp.Spawns}, fades {pp.Fades}, catch-ups {pp.CatchUps}; " +
                  $"nearest spawn {pp.NearestSpawn:F0} m from the camera; {pp.Deferred} spawns waited for the camera; whole parties faded walking into towns in view {pp.InViewDismissals})");

            // Back to normal for the next feature.
            foreach (MobileParty a in armies.Concat(new[] { lord })) a.Ai.SetDoNotMakeNewDecisions(false);
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            yield return 2f;
            Check(WorldRunning(), "world running");
        }

        /// <summary>The nearest point on a navmesh face (rings out to 40 m), with its face record; Vec3.Invalid if none.</summary>
        private Vec3 SnapFace(Vec2 p, out PathFaceRecord face)
        {
            for (float r = 0f; r <= 40f; r += 4f)
            {
                int steps = r == 0f ? 1 : 16;
                for (int i = 0; i < steps; i++)
                {
                    float a = i * (float)Math.PI * 2f / steps;
                    Vec2 q = p + new Vec2((float)Math.Cos(a) * r, (float)Math.Sin(a) * r);
                    Vec3 g = new Vec3(q.x, q.y, _world.Scene.GetTerrainHeight(q, true) + 0.3f);
                    face = PathFaceRecord.NullFaceRecord;
                    _world.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid()) return g;
                }
            }
            face = PathFaceRecord.NullFaceRecord;
            return Vec3.Invalid;
        }

        /// <summary>A path from a to b, as an AI agent would get one: the island ids of the two faces, whether the engine says
        /// a path exists, and the route between the faces (its length and whether it ends at b).</summary>
        private (bool Reaches, string Text) PathCheck(string label, Vec3 a, Vec3 b)
        {
            var fa = PathFaceRecord.NullFaceRecord;
            var fb = PathFaceRecord.NullFaceRecord;
            _world.Scene.GetNavMeshFaceIndex(ref fa, a, true);
            _world.Scene.GetNavMeshFaceIndex(ref fb, b, true);
            var wa = new TaleWorlds.Engine.WorldPosition(_world.Scene, a);
            var wb = new TaleWorlds.Engine.WorldPosition(_world.Scene, b);
            bool exists = _world.Scene.DoesPathExistBetweenPositions(wa, wb);
            var route = new NavigationPath();
            bool got = fa.IsValid() && fb.IsValid() && _world.Scene.GetPathBetweenAIFaces(fa.FaceIndex, fb.FaceIndex, a.AsVec2, b.AsVec2, 0.3f, route, new int[0], 1f);
            float len = 0f;
            Vec2 prev = a.AsVec2;
            for (int i = 0; got && i < route.Size; i++) { len += (route[i] - prev).Length; prev = route[i]; }
            bool reaches = got && route.Size > 0 && (prev - b.AsVec2).Length < 3f;
            return (reaches, $"{label}: faces {fa.FaceIndex} (island {fa.FaceIslandIndex}, id {fa.FaceGroupIndex}) -> {fb.FaceIndex} (island {fb.FaceIslandIndex}, id {fb.FaceGroupIndex}); " +
                             $"path exists {exists}, route {got} {route.Size} points {len:F0} m (straight {(b.AsVec2 - a.AsVec2).Length:F0} m), ends {(prev - b.AsVec2).Length:F1} m from the target -> {(reaches ? "REACHES" : "NO WAY")}");
        }

        /// <summary>Settlement gates and the countryside (cwe_naval_full after the ground rebuild): from inside each gate and
        /// from the centre, can an AI agent path out to open country 400 m beyond the gate? Straight-line probes from the
        /// gate (walls and buildings stop them) are logged beside the real path queries.</summary>
        private IEnumerable<float> Gates()
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            if (presence == null) { Fail("settlement presence MISSING"); yield break; }
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            var towns = Settlement.All.Where(s => s.IsTown).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).Take(4).ToList();
            int ok = 0, checkedN = 0;
            // By day: at night the curfew shuts some towns' gates (Gameplay/Routines), and no path leaves them then -- as meant
            // (combined run 2026-10-20: Epicrotea and Omor "NO WAY", both shut for the night minutes before).
            float hourBefore = CampaignTicker.ForcedHour;
            CampaignTicker.ForcedHour = 12f;
            yield return 3f;
            foreach (Settlement town in towns)
            {
                if (!presence.GateOf(town, out Vec2 centre, out Vec2 gate)) { Record($"  {town.Name}: no gate in the world data"); continue; }
                // Its pieces must be in the world for its navmesh faces: go there first.
                _world.MainAgent.TeleportToPosition(Ground(gate + (gate - centre).Normalized() * 30f));
                yield return 8f;
                Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
                Vec3 inside = SnapFace(gate - outward * 15f, out PathFaceRecord fIn);
                Vec3 justOut = SnapFace(gate + outward * 15f, out PathFaceRecord fOut);
                Vec3 far = SnapFace(gate + outward * 400f, out PathFaceRecord fFar);
                Vec3 mid = SnapFace(centre, out PathFaceRecord fMid);
                Record($"  {town.Name}: centre ({centre.x:F0},{centre.y:F0}), gate ({gate.x:F0},{gate.y:F0}), {(gate - centre).Length:F0} m out");
                // Straight probes from the gate: how far a line walk along the navmesh gets in 8 directions.
                Vec3 g0 = SnapFace(gate, out PathFaceRecord fGate);
                var probes = new List<string>();
                for (int k = 0; k < 8; k++)
                {
                    float ang = k * (float)Math.PI / 4f;
                    var start = new TaleWorlds.Engine.WorldPosition(_world.Scene, g0);
                    Vec3 end = _world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref start, g0.AsVec2 + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * 250f);
                    probes.Add($"{(end.AsVec2 - g0.AsVec2).Length:F0}");
                }
                Record($"    gate face {fGate.FaceIndex} (island {fGate.FaceIslandIndex}, id {fGate.FaceGroupIndex}); straight probes from the gate, m (E, NE, N, ...): {string.Join(" ", probes)}");
                if (!inside.IsValid || !far.IsValid) { Record($"    no navmesh {(inside.IsValid ? "400 m out" : "inside the gate")}"); continue; }
                checkedN++;
                var r1 = PathCheck("inside the gate -> 400 m out", inside, far);
                var r2 = justOut.IsValid ? PathCheck("inside the gate -> 15 m out", inside, justOut) : (false, "15 m out: no navmesh");
                var r3 = mid.IsValid ? PathCheck("centre -> 400 m out", mid, far) : (false, "centre: no navmesh");
                Record("    " + r1.Text);
                Record("    " + r2.Item2);
                Record("    " + r3.Item2);
                if (r1.Reaches) ok++;
                Check(r1.Reaches, $"{town.Name}: from inside its gate an AI path reaches open country 400 m out");
            }
            Record($"  gates connected to the countryside: {ok} of {checkedN}");
            CampaignTicker.ForcedHour = hourBefore;
            GoHome();
            yield return 3f;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Waits for a quiet world -- no conversation, menu or encounter -- and clears one that lingers.</summary>
        private Vec3? _home;

        /// <summary>Back to where the run started (battles there: the escort test leaves the player 40 m on, on ground the
        /// enemy may have no path to).</summary>
        private void GoHome()
        {
            if (_home != null && _world.MainAgent != null) _world.MainAgent.TeleportToPosition(_home.Value);
        }

        private IEnumerable<float> Settle()
        {
            // The escape menu up (the window lost focus, or a step pressed Esc) pauses the world and takes all input: every
            // later step stood still under it (play group B, 2026-10-19). Closed the way its own Esc does.
            var escape = _world.GetMissionBehavior<TaleWorlds.MountAndBlade.View.MissionViews.MissionEscapeMenuView>();
            if (escape != null && escape.IsActive)
            {
                escape.OnEscape();
                Record($"  (the escape menu was up over the world; closed: {(escape.IsActive ? "STILL UP" : "ok")})");
                yield return 0.5f;
            }
            if (_world.MainAgent == null || !_world.MainAgent.IsActive())
            {
                _world.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
                yield return 1f;
            }
            for (int i = 0; i < 20 && Busy() != null; i++) yield return 1f;
            string busy = Busy();
            if (busy == null) yield break;
            Record($"  (clearing before the next step: {busy})");
            // Walking in a settlement (its visit menu unseen): out of it first -- a Leave while the player still stands
            // inside only starts the visit again (integration run 2026-10-18: sixteen Leaves in Stathymos).
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            // (Not mid-talk: the talk is ended first, below -- teleported out of Epicrotea during one, its partner was
            // removed with the town's people and the game died silently; integration run 2026-10-18.)
            if (presence?.Inside != null && !Campaign.Current.ConversationManager.IsConversationInProgress &&
                Settlements.SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext))
            {
                Settlement inside = presence.Inside;
                GoHome();
                for (int i = 0; i < 4 && presence.Inside == inside; i++) yield return 1f;
                if (presence.Inside == inside) presence.Leave();
                for (int i = 0; i < 5 && Busy() != null; i++) yield return 1f;
                if (Busy() == null) yield break;
            }
            // A step that left its fight's aftermath (the loot screen over the world: the world does not tick under it,
            // so every later step's guards, fights and settlement visits stood still -- integration run 2026-10-17 15:06)
            // is played through as a player would, before anything is forced shut.
            if (PlayerEncounter.Current != null || !(Game.Current.GameStateManager.ActiveState is MissionState))
            {
                var seen = new List<string>();
                foreach (float w in DriveEncounter(() => Busy() == null, seen)) yield return w;
                if (seen.Count > 0) Record($"  (the aftermath played through: {string.Join("; ", seen)})");
            }
            if (Busy() == null) yield break;
            if (!(Game.Current.GameStateManager.ActiveState is MissionState)) CloseScreensOverWorld();
            if (Campaign.Current.ConversationManager.IsConversationInProgress) EndConversationForcibly();
            yield return 1f;
            try
            {
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish(false);
                if (Campaign.Current.CurrentMenuContext != null) Game.Current.GameStateManager.LastOrDefault<MapState>()?.ExitMenuMode();
            }
            catch (Exception e) { Fail($"  (clearing the encounter or menu threw {e.GetType().Name}: {e.Message})"); }
            for (int i = 0; i < 15 && Busy() != null; i++) yield return 1f;
            if (Busy() != null) Record($"  (still not quiet: {Busy()})");
            if (_world.MainAgent == null || !_world.MainAgent.IsActive()) _world.GetMissionBehavior<OpenWorldPlayer>()?.Respawn();
            yield return 1f;
        }

        /// <summary>The player's column brought to the player after a test teleport (a player walks with their men: left 950 m
        /// behind, they took six minutes to reach a raid's militia -- integration run 2026-10-18); their nerve back too, as
        /// after the rest between two real fights.</summary>
        private void BringColumn()
        {
            Agent me = _world.MainAgent;
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (me == null || pp == null || OpenWorldCampaignContext.InPlayerFight) return;
            int i = 0, brought = 0;
            foreach (Agent a in pp.PlayerMen.ToList())
            {
                i++;
                if (a.MountAgent != null && a.MountAgent == me) continue;
                if (a.GetMorale() < 50f) a.SetMorale(50f);
                float d = (a.Position.AsVec2 - me.Position.AsVec2).Length;
                // Only an old column left behind (60 m .. 1.5 km): a column just re-shown at the player is being spawned
                // -- teleporting its men in that frame preceded two silent deaths (integration runs 2026-10-19).
                if (d < 60f || d > 1500f) continue;
                float ang = i * 2.39996f, r = 4f + 1.2f * (float)Math.Sqrt(i);
                a.TeleportToPosition(Ground(me.Position.AsVec2 + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r));
                brought++;
            }
            if (brought > 0) Record($"  (the column brought along: {brought} men)");
        }

        /// <summary>Screens a step left over the world (inventory, party, any other state): closed, back to the world.</summary>
        private void CloseScreensOverWorld()
        {
            GameStateManager gsm = Game.Current.GameStateManager;
            for (int i = 0; i < 6 && !(gsm.ActiveState is MissionState); i++)
            {
                GameState top = gsm.ActiveState;
                Record($"  (closing {top?.GetType().Name} left over the world)");
                try
                {
                    if (top is InventoryState) InventoryScreenHelper.CloseScreen(false);
                    else if (top is PartyState) PartyScreenHelper.CloseScreen(false, false);
                    else gsm.PopState();
                }
                catch (Exception e) { Record($"  (closing it failed: {e.Message})"); break; }
            }
        }

        /// <summary>Ends a lingering conversation. A ConversationEndOneShot handler that throws does so before native clears
        /// the handlers, so every later EndConversation would throw again: the handlers are dropped and it is ended once more.</summary>
        private void EndConversationForcibly()
        {
            var cm = Campaign.Current.ConversationManager;
            try { cm.EndConversation(); return; }
            catch (Exception e) { Fail($"  (ending the conversation threw {e.GetType().Name}: {e.Message} -- its end handlers dropped)"); }
            var oneShot = typeof(ConversationManager).GetField("ConversationEndOneShot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            oneShot?.SetValue(cm, null);
            try { if (cm.IsConversationInProgress) cm.EndConversation(); }
            catch (Exception e) { Fail($"  (the conversation still cannot end: {e.GetType().Name}: {e.Message})"); }
        }

        private static string Busy()
        {
            GameState top = Game.Current.GameStateManager.ActiveState;
            if (!(top is MissionState)) return $"the {top?.GetType().Name} screen over the world";
            if (Campaign.Current.ConversationManager.IsConversationInProgress) return "a conversation";
            if (PlayerEncounter.Current != null) return $"an encounter with {PlayerEncounter.EncounteredParty?.Name}";
            if (Campaign.Current.CurrentMenuContext != null) return $"menu {Campaign.Current.CurrentMenuContext.GameMenu?.StringId}";
            if (OpenWorldCampaignContext.InPlayerFight) return "a battle";
            return null;
        }

        /// <summary>Plays a conversation through like a player: NPC lines continued, a leave option taken when offered.</summary>
        private IEnumerable<float> DriveConversation(string tag)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            string[] leave = { "player_is_leaving_neutral_or_friendly", "player_is_leaving_enemy_polite" };
            for (int step = 0; step < 40 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count > 0)
                {
                    int pick = options.FindIndex(o => leave.Contains(o.Id));
                    if (pick < 0) pick = options.FindIndex(o => o.Id != null && (o.Id.Contains("leave") || o.Id.Contains("nevermind") || o.Id.Contains("never_mind") || o.Id.Contains("goodbye") || o.Id.EndsWith("_bye")));
                    string[] avoid = { "barter", "_2", "work", "surrender", "attack", "fight", "marri", "hire", "join", "quest", "issue" };
                    if (pick < 0) pick = options.FindIndex(o => o.Id != null && !avoid.Any(a => o.Id.Contains(a)));
                    if (pick < 0) pick = options.Count - 1;
                    Record($"  [{tag}] options: {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))} -> {options[pick].Id}");
                    cm.DoOption(pick);
                }
                else
                {
                    cm.ContinueConversation();
                }
                yield return 0.7f;
            }
            if (cm.IsConversationInProgress)
            {
                Fail($"  [{tag}] conversation still going after 40 steps; ended by hand");
                cm.EndConversation();
                yield return 1f;
            }
        }

        private Agent SpawnInFront(CharacterObject c, Agent me, float distance, float side = 0f)
        {
            if (c == null) return null;
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 p = me.Position.AsVec2 + fwd * distance + fwd.RightVec() * side;
            Vec3 at = new Vec3(p.x, p.y, Math.Max(me.Position.z, _world.Scene.GetTerrainHeight(p, true)));
            Vec2 dir = -fwd;
            Agent a = _world.SpawnAgent(new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                .NoHorses(true).CivilianEquipment(true).Controller(AgentControllerType.AI));
            me.LookDirection = new Vec3(fwd.x, fwd.y, 0f);
            Record($"  spawned {c.Name} ({(c.IsHero ? "hero" : "troop")}) {distance:F1} m in front of the player");
            return a;
        }

        private bool WorldRunning() =>
            Mission.Current == _world && !_world.MissionEnded && Game.Current.GameStateManager.ActiveState is MissionState ms && ms.CurrentMission == _world;

        private void Check(bool ok, string what)
        {
            if (ok) Record("  ok   " + what.TrimStart());
            else Fail("  FAIL " + what.TrimStart());
        }

        private void Fail(string what)
        {
            _featureFailed = true;
            Record(what);
        }

        /// <summary>play:saveas_pause (hotfix row 20): the Esc menu's Save As screen over the world, as the menu item opens it
        /// (SaveMenu.Open). Off: logs how far the world and the campaign ran under the screen (the audit's finding). On: the world
        /// and the campaign must hold. Then the screen's own Save As click (SaveHandler.SaveAs, then PopScreen, as
        /// SaveLoadVM.OnSaveAsDone does): the hold must end, the world tick again and the save finish.</summary>
        private IEnumerable<float> SaveAsPause()
        {
            bool on = BattleSettings.SaveScreenPause;
            string blocker = SaveService.Blocker();
            Check(BattleSettings.ManualSave && blocker == null, $"Save As allowed now (manual_save {BattleSettings.ManualSave}, blocker {blocker ?? "none"}; save_screen_pause {on})");
            float w0 = _world.CurrentTime;
            CampaignTime c0 = CampaignTime.Now;
            SaveMenu.Open(true);
            yield return 3f;
            string top = TaleWorlds.ScreenSystem.ScreenManager.TopScreen?.GetType().Name;
            float ran = _world.CurrentTime - w0;
            double campaignHours = (CampaignTime.Now - c0).ToHours;
            Check(top == "GauntletSaveLoadScreen", $"the Save As screen is the top screen ({top})");
            string under = $"under the screen for 3 s: world time ran {ran:F2} s, campaign time {campaignHours:F3} h, held {SaveMenu.Holding}";
            if (on) Check(ran < 0.05f && campaignHours < 0.0001 && SaveMenu.Holding, "world held " + under);
            else Record("  as shipped (save_screen_pause 0): " + under);
            string name = "cwe_saveas_pause_" + DateTime.Now.ToString("HHmmss");
            Campaign.Current.SaveHandler.SaveAs(name);   // the screen's own Save As click: queue, then pop
            TaleWorlds.ScreenSystem.ScreenManager.PopScreen();
            yield return 1f;
            bool released = !SaveMenu.Holding && WorldRunning();
            float before = _world.CurrentTime;
            float waited = 0f;
            while (SaveService.IsSaving && waited < 20f) { waited += 0.5f; yield return 0.5f; }
            yield return 0.5f;
            Check(released && _world.CurrentTime > before && !SaveService.IsSaving,
                  $"after the click: released {released}, world ticking again {_world.CurrentTime > before}, save {name} finished {!SaveService.IsSaving} ({waited:F1} s)");
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
