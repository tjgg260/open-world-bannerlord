using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Patches;
using CalradiaWorldEngine.Gameplay.Tests;
using HarmonyLib;
using SandBox.Conversation.MissionLogics;
using SandBox.Missions.MissionLogics;
using SandBox.View;
using SandBox.View.Missions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// Entry point of the gameplay layer (src/Gameplay/&lt;Feature&gt;/): the campaign played inside the open world.
    /// SubModule and LivingWorld only call the hooks here, so feature branches add their behaviours, views and patches
    /// in their own folders without touching the shared files.
    /// </summary>
    public static class GameplayHost
    {
        /// <summary>The one Harmony instance of the module; every gameplay patch is applied through it.</summary>
        public static Harmony Harmony => _harmony as Harmony;

        /// <summary>Typed object: a field of Harmony's type would need 0Harmony to load GameplayHost at all.</summary>
        private static object _harmony;

        /// <summary>Applied patches, "Type.Method (prefix)" each (logged, and checked by the play:harmony test).</summary>
        public static readonly List<string> Patched = new List<string>();
        public static readonly List<string> PatchFailures = new List<string>();

        /// <summary>SubModule.OnSubModuleLoad.</summary>
        public static void OnSubModuleLoad()
        {
            try
            {
                ApplyPatches();
            }
            catch (Exception e)
            {
                // Bannerlord.Harmony not loaded (an old launch list): the world still runs, without campaign gameplay.
                Log.Info("gameplay: Harmony unavailable, campaign gameplay hooks off: " + e.Message);
            }
            SystemGuard.Start(() => InteractionHub.Register(new Wilderness.InnDoorHandler()));   // "Enter the inn" / "Leave" at an inn room's door (inn_rooms)
            SystemGuard.Start(() => InteractionHub.Register(new Wilderness.WildTalkHandler()));   // the wilderness sites' people (before the generic talk)
            SystemGuard.Start(() => InteractionHub.RegisterFirst(new Alive.IncidentTalk.Handler()));   // incidents_dialogue: talk again to an incident's speaker (claims only him)
            SystemGuard.Start(() => InteractionHub.Register(new Alive.RoadsideTalkHandler()));   // roadside encounters' people (before the generic talk)
            SystemGuard.Start(() => InteractionHub.Register(new Alive.FishHandler()));   // "Fish" at a fishing point by the water
            SystemGuard.Start(() => InteractionHub.Register(new Alive.WoodChopHandler()));   // R-137: "Split firewood" at a chopping block (alive_woodchop)
            SystemGuard.Start(() => InteractionHub.Register(new Alive.FellHandler()));   // R-137: "Fell the tree" at a cell tree faced (tree_felling)
            SystemGuard.Start(() => InteractionHub.Register(new Alive.WorkSiteHandler()));   // "Lend a hand" / "Buy" at a work site (alive_work_tasks)
            SystemGuard.Start(() => InteractionHub.Register(new Alive.NoticeBoardHandler()));   // "Read the notices"
            SystemGuard.Start(() => InteractionHub.Register(new Alive.PlaceHandler()));   // "Search" a ruin, "Pray" at a shrine
            SystemGuard.Start(() => InteractionHub.Register(new Alive.TaleTalkHandler()));   // the people of the wayside tales
            SystemGuard.Start(() => InteractionHub.Register(new Alive.ContestHeraldHandler()));   // the contest herald
            SystemGuard.Start(() => InteractionHub.Register(new Alive.TavernHostHandler()));   // a host or a musician the tavern set out (alive_tavern_fixes; before the generic talk)
            SystemGuard.Start(() => InteractionHub.Register(new Hideouts.HideoutSignalHandler()));   // loose the signal at a camp half cleared in a sneak
            SystemGuard.Start(() => InteractionHub.Register(new Alive.GateArrivalHandler()));   // a traveller at the gate post (alive_jobs_gate_traffic)
            SystemGuard.Start(() => InteractionHub.Register(new Alive.TavernYardHandler()));   // a drinker before a shut tavern door (alive_tavern_yard)
            SystemGuard.Start(() => InteractionHub.Register(new TalkHandler()));
            SystemGuard.Start(() => InteractionHub.Register(new Battle.JoinBattleHandler()));   // ride into another party's battle: native's join menu
            SystemGuard.Start(() => Party.PartyHail.Register());
            SystemGuard.Start(() => Compat.SaSWorld.RegisterHandlers());   // compat_sas_world: the sergeant's and paymaster's handlers (inert unless SaS serves him)
            SystemGuard.Start(() => Party.CallHelpHandler.Register());   // "Call {party} to help" in the player's fight (switch party_call_help)
            SystemGuard.Start(() => Naval.Harbour.Register());   // the harbourmaster at a port town's docks: native's port menu over the world   // hail / confront any shown party at one of its men (after Talk: a lord speaks for himself)
            SystemGuard.Start(() => InteractionHub.Register(new Raids.VillageHandler()));   // threaten / buy on villagers (VC2; switch vc2_raids)
            SystemGuard.Start(() => InteractionHub.Register(new Raids.DefendHandler()));   // defend a village from its raiders (VC2)
            SystemGuard.Start(() => InteractionHub.Register(new Looting.HorseHandler()));   // lead a loose horse to the herd (switch physical_loot)
            SystemGuard.Start(() => InteractionHub.Register(new Routines.CurfewGateHandler(), first: true));   // a guard at a shut gate: the watch, not his small talk
            SystemGuard.Start(() => InteractionHub.Register(new Properties.HouseDoorHandler(), first: true));   // a house for sale: its door sells it (ahead of Enter)
            SystemGuard.Start(() => InteractionHub.Register(new Hideouts.HideoutOrders.SendHandler(), first: true));   // at a bandit camp: one of your men, "Send the men in"
            SystemGuard.Start(() => InteractionHub.Register(new Alive.PleadHandler()));   // plead for a condemned criminal (alive_events)
            SystemGuard.Start(() => InteractionHub.Register(new Realm.HermitHandler()));   // the hermit at The Retreat (retirement_place)
        }

        /// <summary>Everything that touches 0Harmony, in its own method: without Bannerlord.Harmony loaded, the JIT fails on
        /// this method when it is called (inside OnSubModuleLoad's try), not on OnSubModuleLoad itself.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ApplyPatches()
        {
            var h = new Harmony("calradiaworldengine.gameplay");
            _harmony = h;
            SystemGuard.Start(() => WorkerTripwire.Install(h));   // first: every patch of ours after it carries the tripwire (worker_tripwire)
            SystemGuard.Start(() => GameplayPatches.Apply(h));
            SystemGuard.Start(() => Battle.FieldTeamAI.Apply(h));   // the enemy as an army in field fights (switch: enemy_formations)
            SystemGuard.Start(() => Battle.TeamPowerGuard.Apply(h));   // D165: native's team power for a team on no side (battle_power_side_guard)
            SystemGuard.Start(() => KingdomClan.KingdomLayer.Apply(h));   // Phase 4 kingdom and clan (switch: phase4_fixes)
            SystemGuard.Start(() => Arena.ArenaPatches.Apply(h));
            SystemGuard.Start(() => Ambush.AmbushPatches.Apply(h));   // bandits patrol their hideout's road ambush sites (R6c; switch ambushes)
            SystemGuard.Start(() => Looting.LootPatches.Apply(h));   // the native loot laid on the field (switch physical_loot)
            SystemGuard.Start(() => Battle.BattleSummary.Apply(h));   // R-146: a fight's screens answered as take-all (battle_summary_in_world, loot_screens_take_all; after LootPatches)
            SystemGuard.Start(() => Sieges.ProximityGuard.Apply(h));   // 0.2's siege crash: siege objects' agent searches in managed code in the world (siege_proximity_managed)
            SystemGuard.Start(() => Roads.RoadSpeed.Apply(h));   // roads R6a: road speed (roads_speed)
            SystemGuard.Start(() => Party.PursuitAi.Apply(h));   // native's engage decision sees the player's real speed (party_pursuit_real_speed)
            SystemGuard.Start(() => Party.MarchCampaign.Apply(h));   // R-89: the going, the march day, rest days, forced marches, the campaign gait (march_going, march_day, ...)
            SystemGuard.Start(() => Party.MarchPaces.Apply(h));   // R-89: quick march and all-out move a party at the pace (march_paces)
            SystemGuard.Start(() => World.OwnEconomy.Apply(h));   // R-156: our mills, inns and abbeys feed their root's native economy (own_economy)
            SystemGuard.Start(() => Party.RiderFocusPatch.Apply(h));   // a ridden horse in the sights gives its rider's prompt (party_hail_riders)
            SystemGuard.Start(() => Roads.RoadRouting.Apply(h));   // roads R6b: AI paths along the road graph (roads_ai)
            SystemGuard.Start(() => QuestScroll.QuestScrollPatch.Apply(h));   // the quests screen (J) as a parchment scroll (quest_style)
            SystemGuard.Start(() => Cameras.CameraSway.Apply(h));   // one writer for a swaying camera (camera_sway; the drunk, a fever)
            SystemGuard.Start(() => Weather.ModelPatches.Apply(h));   // mud, fog, fatigue into the native speed, morale and spotting models (weather_effects, fatigue)
            SystemGuard.Start(() => Knowledge.KnowledgePatches.Apply(h));   // world events as facts; news held back (news_physical)
            SystemGuard.Start(() => Night.Torches.Apply(h));   // D12: torchlight and night spotting (switch: torch_spotting)
            SystemGuard.Start(() => Baggage.BaggagePatches.Apply(h));   // a cut-off train: the party can't eat what it carries (baggage_train)
            SystemGuard.Start(() => World.WaterFieldSpawnPatch.Apply(h));   // ship spawn paths at the water field's level (water_field_query only)
            DeferredPatches.AtLoad("WarMarks.BattleSites.Apply", () => WarMarks.BattleSites.Apply(h));   // the player's battles leave native battle sites too (switch war_marks)
            SystemGuard.Start(() => Properties.Court.Apply(h));   // your court in your hall, your family in your house (switches: properties, court)
            SystemGuard.Start(() => Alive.PhysicalIncidents.Patch(h));   // native incidents offered to the lanes that stage them in the world (incidents_in_world)
            SystemGuard.Start(() => Alive.ExecutionsBehavior.Patch(h));   // a captured lord's execution held over to the town's square (alive_events)
            SystemGuard.Start(() => Tests.PopupCount.Apply(h));   // R-157: popups and menus shown on a test ride (autotest launches only)
            SystemGuard.Start(() => Alive.TaleNamePatch.Apply(h));   // a wayside tale's person shows their own name in the talk (alive_wayside_tales)
            DeferredPatches.AtLoad("Playtest.MountProbe.Apply", () => Playtest.MountProbe.Apply(h));   // playtest: the player's mount attempts logged   // tournaments and practice fights in each town's arena (VC3)
            DeferredPatches.AtLoad("Playtest.TeamProbe.Apply", () => Playtest.TeamProbe.Apply(h));   // tests: who takes a battle's man off his team (the stalled fight after a break)
            SystemGuard.Start(() => KingdomClan.KingdomBuild.Apply(h));   // Phase 4 builds on the fixes (switch: phase4_build, a draft)
            SystemGuard.Start(() => KingdomClan.DeathHandover.Apply(h));   // the clan's leader dying in the world (death_fixes; no effect off)
            SystemGuard.Start(() => Realm.RetirementPlace.Apply(h));   // the hermit's last word in the world (retirement_place; no effect off)
            SystemGuard.Start(() => Realm.CampaignOptionsView.Apply(h));   // Campaign Options in the Esc menu (campaign_options_menu; no effect off)
            SystemGuard.Start(() => Hideouts.HideoutPatches.Apply(h));   // hideout raids in place, spotting as rumours, no camps filled in sight (5b)
            SystemGuard.Start(() => Raids.RaidPatches.Apply(h));
            SystemGuard.Start(() => World.WorldExit.Apply(h));   // leaving the world: what it costs, and the switches that cut it (exit_skip_agent_notify, quit_skip_scene_clear)
            SystemGuard.Start(() => MapBarKeyGuard.Apply(h));   // keys shared with the native map-bar keys (Ctrl+B/G, the single-order pad, the notices key)   // village raids in place: the land-raid mission kept off the world (VC2)
            SystemGuard.Start(() => Quests.QuestScenes.Apply(h));   // VC4: quest scenes in place (switch: quest_scenes)
            SystemGuard.Start(() => Compat.ModScenes.Apply(h));   // R-163 B5: a mod's own MissionState.OpenNew named in the log (switch: mod_scenes_in_place)
            SystemGuard.Start(() => Hideouts.HideoutOrders.Apply(h));   // a camp's "send troops" and its wait until nightfall over the world
            SystemGuard.Start(() => Pacing.VillageWaitPatch.Apply(h));   // waiting in a village: the walk-in visit stays in when the wait stops
            SystemGuard.Start(() => PartyAiGuard.Apply(h));   // one bad party (a null engage target) cannot stop the campaign tick
            SystemGuard.Start(() => Naval.NavalGateOff.Apply(h));   // naval play off: Set sail disabled, saying why (no effect with the gate open)
            SystemGuard.Start(() => Naval.PortagePatches.Apply(h));   // the portage model postfixes (naval_portage_speed / _launch / _tracks)
            SystemGuard.Start(() => { if (BattleSettings.MainPartyMoving) Party.MainPartyMoving.Apply(h); });   // the main party counts as moving while the agent does (switch main_party_moving)
            SystemGuard.Start(() => Save.SaveMenu.Apply(h));   // Save / Save As / Load in the Esc menu, a load from inside the world (switch manual_save)
            DeferredPatches.AtLoad("WorkerMarshal.Install", () => WorkerMarshal.Install(h));
            DeferredPatches.AtLoad("Wildlife.StrikeDeathGuard.Apply", () => Wildlife.StrikeDeathGuard.Apply(h));   // a beast dying mid-strike: the strike ended first (wildlife_strike_guard)
            DeferredPatches.AtLoad("WieldIndexGuard.Apply", () => WieldIndexGuard.Apply(h));   // a man whose wielded slot is out of range drops nothing on a hit (wield_index_guard)
            DeferredPatches.AtLoad("Battle.StaleOriginGuard.Apply", () => Battle.StaleOriginGuard.Apply(h));   // a man removed after his troop left its map event: native's OnAgentRemoved skipped (battle_stale_origin_guard)
            DeferredPatches.AtLoad("DeadAgentGuard.Apply", () => DeadAgentGuard.Apply(h));   // our code never hands a removed agent AI, movement or a team again (dead_agent_guard)   // native's agent callbacks from its workers: replayed on the main thread (worker_marshal)
            DeferredPatches.AtLoad("Battle.ChargeLineFast.Apply", () => Battle.ChargeLineFast.Apply(h));   // a widening line rebuilds its unit list once and drops its empty rear ranks in one (charge_line_fast; no patch off)
            DeferredPatches.AtLoad("Battle.WidenSearchFast.Apply", () => Battle.WidenSearchFast.Apply(h));   // a widening line's search asks a table of its filled gaps, not their list (widen_search_fast; no patch off)
            DeferredPatches.AtLoad("Battle.FrameChangeFast.Apply", () => Battle.FrameChangeFast.Apply(h));   // a line's re-fit rebuilds its unit list late and drops its empty rear ranks in one (frame_change_fast; no patch off)
            DeferredPatches.AtLoad("Battle.FormationRecache.Apply", () => Battle.FormationRecache.Apply(h));   // a breaking formation's caches for its last men, not for every man (formation_recache_once; no patch off)
            SystemGuard.Start(() => Sight.SightAi.Apply(h));   // R-92: AI parties act only on the enemies they see or hear (line_of_sight_ai; no patch off)
            // last: one system throwing does not take the others down (system_guard). With defer_anim_patches the mission
            // systems' half waits for the game's initialisation (HOTFIX row 51); the campaign systems' half stays here.
            SystemGuard.Apply(h, missions: !BattleSettings.DeferAnimPatches, campaigns: true);
            if (BattleSettings.DeferAnimPatches) DeferredPatches.AtLoad("SystemGuard.Apply (mission systems)", () => SystemGuard.Apply(h, missions: true, campaigns: false));
            Log.Info($"gameplay: Harmony {typeof(Harmony).Assembly.GetName().Version}: {Patched.Count} patches applied, {PatchFailures.Count} failed");
        }

        /// <summary>SubModule.OnApplicationTick: runs in every game state (a test drives screens pushed over the world).</summary>
        public static void OnApplicationTick(float dt)
        {
            System.Threading.Interlocked.Increment(ref Ticks);
            AppFrameClock();
            WorkerTripwire.MainThreadTick();   // the game loop's thread is the main thread (not the loading thread)
            WorkerMarshal.MainThreadTick();
            PopupCloser.Tick(dt);   // test runs only: campaign pop-ups answered and logged
            AutoTestPlay.Current?.Tick(dt);
            Sieges.SiegeCampaignTest.AppTick(dt);
            if (!TickOff[0]) try { Menus.OpenWorldMenus.AppTick(); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[0] = SystemGuard.TickFailed("open-world menus", e); }   // back from a screen over the world: the menu refreshed (MapState.OnActivate)   // sieges: loot / party screens over the world closed in test runs
            People.AutoTestPeople.Current?.Tick(dt);   // people: tests (Phase 1 people and commerce)
            WorldStory.AutoTestWorldStory.Current?.Tick(dt);   // story: tests (the world story)
            if (!TickOff[1]) try { Save.OpenWorldSaveBehavior.TryReopen(); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[1] = SystemGuard.TickFailed("save reopen", e); }
            if (!TickOff[2]) try { Start.NewCampaignStart.Tick(dt); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[2] = SystemGuard.TickFailed("new campaign start", e); }
            if (!TickOff[3]) try { Arena.PocketTournament.AppTick(); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[3] = SystemGuard.TickFailed("pocket tournament", e); }   // a tournament closing (outside the mission's behaviour loop)
            if (!TickOff[4]) try { World.CampaignNight.Tick(dt); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[4] = SystemGuard.TickFailed("campaign night", e); }   // night_follows_sun: gameplay night by the real sun (off by default)
            if (!TickOff[6]) try { Save.SaveMenu.Tick(dt); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[6] = SystemGuard.TickFailed("save menu", e); }   // a load from the Esc menu: the main menu is up, start the game
            if (OpenWorldCampaignContext.Current != null && !(TaleWorlds.Core.Game.Current?.GameStateManager?.ActiveState is MissionState))
            {
                if (!TickOff[5]) try { Save.SaveService.NoteScreenOpen(); } catch (Exception e) when (BattleSettings.SystemGuard) { TickOff[5] = SystemGuard.TickFailed("save service", e); }   // a screen over the world: the world coming back is a pause to save at
            }
        }

        private static long _lastAppStamp;
        private static double _worstAppFrameMs;

        /// <summary>The last whole frame by wall clock, application tick to application tick: it runs under every screen and
        /// through the Esc menu's pause, where the mission does not tick.</summary>
        public static double LastAppFrameMs { get; private set; }

        private static void AppFrameClock()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (_lastAppStamp != 0)
            {
                LastAppFrameMs = (now - _lastAppStamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (LastAppFrameMs > _worstAppFrameMs) _worstAppFrameMs = LastAppFrameMs;
                if (LastAppFrameMs > CampaignTicker.TestWorstWallMs) CampaignTicker.TestWorstWallMs = LastAppFrameMs;
            }
            _lastAppStamp = now;
            if (OpenWorldCampaignContext.Current != null) Patches.ScreenPrejit.Tick();
        }

        /// <summary>The worst single frame since the last call (CampaignTicker's frame clock).</summary>
        public static double TakeWorstAppFrameMs()
        {
            double w = _worstAppFrameMs;
            _worstAppFrameMs = 0;
            return w;
        }

        /// <summary>The application-tick steps that threw, each off for the session (system_guard).</summary>
        private static readonly bool[] TickOff = new bool[7];

        /// <summary>Application ticks so far (the quit watcher reads it from its own thread).</summary>
        public static long Ticks;

        /// <summary>SubModule.OnGameEnd / OnSubModuleUnloaded: the shutdown steps, logged (a quit that never finished).</summary>
        public static void OnShutdownStep(string step)
        {
            Log.Info($"shutdown: {step} (active state {TaleWorlds.Core.Game.Current?.GameStateManager?.ActiveState?.GetType().Name ?? "none"}, mission {(Mission.Current != null ? Mission.Current.SceneName : "none")})");
            if (step.StartsWith("game end"))
            {
                Save.OpenWorldSaveBehavior.Reset();   // nothing pending leaks into the next game
                Save.SaveService.Reset();
            }
        }

        /// <summary>SubModule.OnGameStart: the campaign behaviours of the gameplay layer.</summary>
        public static void OnGameStart(TaleWorlds.Core.Game game, TaleWorlds.Core.IGameStarter starter)
        {
            Save.OpenWorldSaveBehavior.Reset();   // a load sets it again (SyncData runs after this)
            Save.SaveService.Reset();
            Naval.PortageBehavior.Reset();
            Naval.PortageCampaignBehavior.Reset();
            Roads.RoadRouting.OnRoadRoute.Clear();   // (MobileParty references of the last game)
            Alive.PhysicalIncidents.ResetRoutes();   // incidents_in_world: handlers bound to the last game's behaviours
            if (game.GameType is Campaign && starter is CampaignGameStarter campaign)
            {
                // mod_places (MOD_COMPAT_PLAN workstream 4): a mod's quest takes place somewhere real; diplomacy_news: Diplomacy's pacts and factions are told.
                Add(campaign, () => new Compat.ModPlacesBehavior());
                // compat_fourberie_rumours / _witnesses (workstream 8, F3 and F4): a Fourberie scheme's end told to the world (native menu event only; inert without the mod).
                if ((BattleSettings.CompatFourberieRumours || BattleSettings.CompatFourberieWitnesses) && Compat.FourberieWorldBehavior.Loaded)
                    Add(campaign, () => new Compat.FourberieWorldBehavior());
                SystemGuard.Start(() => Compat.DiplomacyCompat.Apply(Harmony));
                // compat_customspawns: the Custom Spawns API's night spawns stepped over frames, capped near the player (only when its DLL is loaded).
                Compat.CustomSpawnsCompat.Reset();
                Compat.ServeAsSoldierCompat.Detect();
                Compat.SaSWorld.Start(campaign, b => Add(campaign, () => b), Harmony);   // compat_sas_world: SaS's service in the world (only when its API is found)   // compat_serveassoldier: Serve as Soldier replaces our Enlist (when its assembly is loaded)
                SystemGuard.Start(() => Compat.RetinuesCombatCache.Apply(Harmony));   // compat_retinues: its combat-mission cache pinned to our fights (only when Retinues is loaded)
                if (BattleSettings.CompatCustomSpawns && Compat.CustomSpawnsCompat.Loaded)
                {
                    SystemGuard.Start(() => Compat.CustomSpawnsCompat.Apply(Harmony));
                    Add(campaign, () => new Compat.CustomSpawnsCompatBehavior());
                }
                // compat_model_reattach: our postfixes on native's Default* models put on a mod model that cuts native off (session launch).
                Compat.ModelReattach.OnGameStart(campaign);
                if (BattleSettings.CompatModelReattach) Add(campaign, () => new Compat.ModelReattachBehavior());
                if (BattleSettings.CompatHub) Add(campaign, () => new Compat.CompatHub());   // the master compat patch: every loaded mod matched to its bridges, compat_report.txt (compat_hub)
                // compat_living_economy: Living Economy's deficits, caravans, people and events read by name (only when BetterEconomy.dll is loaded).
                Compat.LivingEconomyBridge.Reset();
                SystemGuard.Start(Compat.LivingEconomyBridge.TryStart);
                // Compat workstream 8 (tools/design/COMPAT_DIPLOMACY.md, COMPAT_BELLUM.md): Diplomacy's envoys ride and its pacts are
                // cried; Bellum Civile's risings are cried and rally their lords (each only when that mod is loaded).
                if (BattleSettings.CompatDiplomacy && Compat.Diplomacy.DiplomacyCompat.Loaded) SystemGuard.Start(() => Compat.Diplomacy.DiplomacyCompat.Apply(Harmony));
                if (BattleSettings.CompatBellum && Compat.Bellum.BellumCompat.Loaded)
                {
                    SystemGuard.Start(() => Compat.Bellum.BellumCompat.Apply(Harmony));
                    Add(campaign, () => new Compat.Bellum.BellumCompatBehavior());
                }
                // FeastMod (COMPAT_FEASTMOD.md): its gatherings cried, filling the lord's hall, a toast with each guest (no patches).
                if (BattleSettings.CompatFeastMod && Compat.FeastMod.FeastModCompat.Loaded) Add(campaign, () => new Compat.FeastMod.FeastModCompatBehavior());
                // compat_aiinfluence_bridge (R-158): AI Influence told where its people stand and what they know (only when it is loaded).
                SystemGuard.Start(Compat.AiiFacts.TryStart);
                // compat_mod_data_repair: mod clans and characters without a defined culture get one before new-game (Compat/ModDataRepair.cs).
                if (BattleSettings.CompatModDataRepair) SystemGuard.Start(() => Compat.ModDataRepair.Apply(Harmony));
                // R-160 living_letters_aii (LIVING_LETTERS.md): AI Influence's own letter path carried by our bearers (hooks found by
                // type, signature and IL string; each falls back).
                if (BattleSettings.LivingLettersAii && Compat.AiiLetterHooks.Loaded) SystemGuard.Start(() => Compat.AiiLetterHooks.Apply(Harmony));
                Add(campaign, () => new Naval.PortageBehavior());
                Add(campaign, () => new Naval.PortageCampaignBehavior());   // portage in the campaign: speed, launch, damage, drag marks, AI hauling (naval_portage_*, naval_ai_portage)   // portage: the hauling state (saved)
                Add(campaign, () => new Save.OpenWorldSaveBehavior());
                Add(campaign, () => new Wilderness.WildernessBehavior());   // tolls paid, ruins looted (saved); the sites' dialogue
                Add(campaign, () => new Wilderness.FrontierBehavior());   // forts held by real parties, their patrols, caravan tolls (saved)
                Add(campaign, () => new Knowledge.KnowledgeBehavior());   // who knows what: news, messengers, dialogue (saved)
                Add(campaign, () => new Wildlife.WildlifeBehavior());   // hunting pressure per cell (saved)
                Add(campaign, () => new WorldMap.TravelFamiliarityBehavior());   // the world map: visits, fixes, pencil, fog (saved)
                if (BattleSettings.CompassItem) Add(campaign, () => new Compass.CompassKit());   // the needle in a bowl: one saved flag and a trader's line (compass_item, R-95)
                Add(campaign, () => new Pacing.CampMenuBehavior());
                if (BattleSettings.PbLateEra) Add(campaign, () => new Pb.PbArms.LateEraMarkets());   // late era: towns keep guns and balls (pb_late_era, R-141)
                Add(campaign, () => new Pacing.CampaignHeartbeat());   // logs when hourly or daily ticks stop (campaign_heartbeat)
                Add(campaign, () => new Arena.ArenaTalk());   // the arena master's "Watch the tournament" and the leaderboard (world only)
                Add(campaign, () => new Interiors.DoorGuardTalk());   // the barred hall / dungeon doors' guards: native's guard talk, the bribe in it
                Add(campaign, () => new Menus.ModMenuTalk());   // other mods' visit-menu options offered in talk by the right person (mod_menus_as_talk)
                Add(campaign, () => new Menus.PopupTalk());   // other mods' popups said by a person near you (mod_popups_as_talk)
                Add(campaign, () => new Hideouts.HideoutBossTalk());   // the camp boss's words (native's text) for the world's boss phase
                Add(campaign, () => new Sieges.Breach.BreachPlan());   // breach points chosen in the siege camp (saved; siege_breach_points)
                Add(campaign, () => new Hideouts.HideoutRumours());   // rumoured and seen camps, each camp's shown look (saved)
                Add(campaign, () => new Survival.SurvivalBehavior());   // fatigue, water, fodder, foraging (switch fatigue; saved)
                Add(campaign, () => new Party.MarchCampaignBehavior());   // R-89: a host's rest days and forced marches, by the hour (march_rest_days, march_forced; saved)
                Add(campaign, () => new Party.MarchPacesBehavior());   // R-89: what a quick march and an all-out run cost, by the hour (march_paces; saved)
                Add(campaign, () => new Society.SocietyBehavior());   // heraldry, recognition, law, parley: what society knows of the player (saved)
                Add(campaign, () => new WarMarks.TownScarsBehavior());   // sacks recorded for their scars (switch war_marks; saved)
                Add(campaign, () => new WarMarks.BattleMoundsBehavior());   // the ledger of battle sites that outlives their wreckage (switch war_mounds; saved)
                Add(campaign, () => new Alive.FellingBehavior());   // R-137: the felled cell trees (tree_felling; saved, cwe_felled)
                Add(campaign, () => new Alive.LandMarksBehavior());   // R-142: the lasting marks' ledger (land_marks; saved, cwe_land_marks)
                Add(campaign, () => new Companions.CompanionsBehavior());   // deeds, the campfire (after the camp menu: its option)
                Add(campaign, () => new Properties.PropertiesBehavior());   // houses (saved), household, foremen
                Add(campaign, () => new KingdomClan.DeathHandover());   // the clan's leader dying: what the world holds back until the heir (death_fixes)
                Add(campaign, () => new Realm.RetirementPlace.WayBehavior());   // a notable knows the way to the hermit (retirement_place)
                Add(campaign, () => new Camp.CampIncidents());   // R-151: native incidents held for the evening fire (camp_incidents; routes by id at session launch)
                Add(campaign, () => new Camp.AiCampsBehavior());   // lords halt at night near the player (camp_ai; saved)
                Add(campaign, () => new Compat.Tournaments.TournamentHeralds());   // a new tournament cried by the realm's criers (compat_tournaments; Tournaments XPanded / Arena Overhaul / More Arena Events loaded)
                Add(campaign, () => new Alive.ProclamationsBehavior());   // the realm's news for the criers (not saved)
                Add(campaign, () => new Alive.ShownInWorldBehavior());   // R-163 B3: council matters and clans' standing cried; the money-changer (shown_council_news, shown_money_changer)
                Add(campaign, () => new Alive.TownEventsBehavior());   // weddings and funerals the campaign makes (not saved)
                Add(campaign, () => new Properties.PrisonTalk());   // the dungeon guard: donate / manage prisoners (prison_talk)
                Add(campaign, () => new Alive.BeggarTalk());   // a coin for a beggar's rumour (beggar_rumours)
                Add(campaign, () => new Alive.TriumphBehavior());   // victories that earn a triumph in the capital (triumph)
                Add(campaign, () => new Alive.MarketSteer());   // villager parties set out the evening before their market town's market day (market_steer)
                Add(campaign, () => new Alive.VillagerWarmStart());   // R-159: a new game's first villager parties sent at once (villager_warmstart; not saved)
                Add(campaign, () => new Alive.ExecutionsBehavior());      // executions due on town squares (not saved)
                Add(campaign, () => new Start.NewCampaignStart());   // after native character creation: into the world
                Add(campaign, () => new Combat.LastingWounds());   // saved per hero; inert unless combat_lasting_wounds=1
                Add(campaign, () => new Enlisted.EnlistBehavior());   // R-112: serving as a soldier in a lord's army (enlist; the service record is saved)
                Add(campaign, () => new Alive.HappeningsBehavior());   // roadside encounters: battles, cooldowns, outcomes (saved), their dialogue
                Add(campaign, () => new Alive.FishingBehavior());   // "Send men fishing" in camp
                Add(campaign, () => new Alive.QuestLinesBehavior());   // written quest lines per culture (alive_quest_lines)
                Add(campaign, () => new WorldStory.WorldStoryBehavior());   // the campaign's chronicle, arising quests, town moods (world_story; saved; after the camp menu: its option)
                Add(campaign, () => new Alive.JobsBehavior());   // odd jobs as native issues (alive_jobs)
                Add(campaign, () => new Wildlife.HuntingJobsBehavior());   // village headmen's hunting contracts (jobs_hunting)
                Add(campaign, () => new Naval.CoastWrecks.SalvageBehavior());   // wrecks salvaged (saved; naval_shipwrecks)
                Add(campaign, () => new Naval.TavernSailorsBehavior());   // sailors among a port tavern's patrons (naval_tavern_sailors)
                Add(campaign, () => new Naval.NavalContractsBehavior());   // port towns' sea work: pirate hunts, escorts, cargo, smuggling (naval_contracts, naval_smuggling)
                Add(campaign, () => new Wildlife.RideAlongBehavior());   // riding with a patrol (ask_hunt)
                Add(campaign, () => new Alive.PlacesBehavior());   // found places, caches, prayers (saved)
                Add(campaign, () => new Alive.WaysideBehavior());   // wayside finds used (saved; alive_wayside)
                Add(campaign, () => new Alive.TalesBehavior());   // wayside tales under way (saved; alive_wayside_tales)
                Add(campaign, () => new Ambush.StretchAmbushes());   // R-125: native's own encounters at a lonely stretch are ambushes there (ambush_lurks)
                Add(campaign, () => new Alive.LandRobberies());   // R-125: the real robberies of the last days (saved; land_meetings)
                Add(campaign, () => new Sieges.SiegeAttritionBehavior());   // fever and desertion in long sieges (switch siege_attrition)
                Add(campaign, () => new Sieges.SiegeSurrender());   // a starved garrison offers terms (siege_surrender_terms)
                Add(campaign, () => new Sieges.SiegeByWordDialogs());   // R-146: the captain's siege lines (siege_by_dialogue)
                Add(campaign, () => new Battle.BattleSummaryDialogs());   // R-146: the captain's report after a fight (battle_summary_in_world)
                Add(campaign, () => new Sieges.SiegeNews());   // R-146: word of a host reaches a town at a rider's or refugee's pace (siege_alarm_news)
                Add(campaign, () => new Sieges.SiegeStealthEffects());   // a night infiltration's open gate / sabotage (siege_stealth_effects)
                // Our voiced lines: a model over NavalDLC's (newest wins, the one before it is its base). Only with voice_lines on.
                if (BattleSettings.VoiceLines) campaign.AddModel<TaleWorlds.CampaignSystem.ComponentInterfaces.VoiceOverModel>(new Conversation.CweVoiceOverModel());
            }
        }

        /// <summary>A campaign behaviour made in its own guard: one whose constructor throws is left out (system_guard).</summary>
        private static void Add<T>(CampaignGameStarter campaign, Func<T> make) where T : CampaignBehaviorBase
        {
            T b = SystemGuard.Make(make);
            if (b != null) campaign.AddBehavior(b);
        }

        /// <summary>The open world: our built scenes (cwe_*).</summary>
        public static bool IsOpenWorld(Mission mission) => mission?.SceneName != null && mission.SceneName.StartsWith("cwe_");

        /// <summary>SubModule.OnMissionBehaviorInitialize, for open-world missions only.</summary>
        public static void OnOpenWorldMissionBehaviorInitialize(Mission mission)
        {
            if (Campaign.Current != null && AutoTestPlay.Requested && mission.GetMissionBehavior<OpenWorldCampaignContext>() != null && AutoTestPlay.Current == null)
            {
                AutoTestPlay.Current = new AutoTestPlay(mission);
            }
            if (Campaign.Current != null && mission.GetMissionBehavior<OpenWorldCampaignContext>() != null) WorldStory.AutoTestWorldStory.Create(mission);
        }

        /// <summary>Logic behaviours of the living open world (LivingWorld.OpenWorldMission): what native campaign code
        /// expects of a campaign mission -- CampaignMission.Current, mission modes, conversations -- plus ours.</summary>
        public static IEnumerable<MissionBehavior> CampaignWorldBehaviors()
        {
            yield return SystemGuard.Make(() => new CampaignMissionComponent());
            yield return SystemGuard.Make(() => new MissionConversationLogic());
            yield return SystemGuard.Make(() => new OpenWorldCampaignContext());
            yield return SystemGuard.Make(() => new OpenWorldConversations());
            yield return SystemGuard.Make(() => new InteractionHub());
            if (Compat.AiiFacts.Bridge != null) yield return SystemGuard.Make(() => new Compat.AiiFactsLogic());
            if (Compat.AiiFacts.Bridge != null && BattleSettings.CompatAiiHailed) yield return SystemGuard.Make(() => new Compat.AiiHailLogic());   // R-147 x R-158 wave 2   // R-158: the AI Influence bridge's snapshot
            yield return SystemGuard.Make(() => new WorkerTripwire.WorldLog());   // the main thread at world open, worker-called patches at close
            yield return SystemGuard.Make(() => new Settlements.SettlementPresence());
            if (Quests.QuestScenes.Enabled)
            {
                yield return SystemGuard.Make(() => new Quests.QuestScenes());
                yield return SystemGuard.Make(() => new Quests.WorldFightHandler());   // before any agent navigator is made (they cache it)
                yield return SystemGuard.Make(() => new Quests.PocketDuel());
                yield return SystemGuard.Make(() => new Quests.WorldAlleys());
                yield return SystemGuard.Make(() => new Quests.WorldPrisonBreak());
                SystemGuard.Start(() => Quests.VisitMissionEvents.Hook());
                SystemGuard.Start(() => Quests.WorldAlleys.Hook());
                SystemGuard.Start(() => Quests.WorldPrisonBreak.Hook());
                SystemGuard.Start(() => Quests.QuestMenuBridges.Hook());   // revenue farming, garrison troops, the camp boss: native's buttons at a place (quest_menu_bridges)
            }
            yield return SystemGuard.Make(() => new Captivity.CaptivityPresence());
            yield return SystemGuard.Make(() => new Party.PartyPresence());
            yield return SystemGuard.Make(() => new Party.PartyPursuit());   // AI parties chase and flee at what they can do (switch party_pursuit)
            yield return SystemGuard.Make(() => new Party.MarchPacesLogic());   // R-89: AI parties' paces and the player's pace key (switch march_paces)
            yield return SystemGuard.Make(() => new Party.PartyOrders());
            yield return SystemGuard.Make(() => new Party.Scouts());
            yield return SystemGuard.Make(() => new Sight.SightLogic());   // R-92 line of sight (line_of_sight, line_of_sight_ai; nothing without them)
            yield return SystemGuard.Make(() => new Party.PartyHail());   // a blow at a hostile party's man starts its encounter
            yield return SystemGuard.Make(() => new Party.Witnesses());   // parties that see a fight join a side, flee or keep out (switch party_witnesses)
            yield return SystemGuard.Make(() => new Party.SingleOrders());   // orders for one man: look at him, tap/hold the order key
            yield return SystemGuard.Make(() => new Pacing.CampRest());
            yield return SystemGuard.Make(() => new Save.QuickSaveKey());   // the map's quicksave key (switch manual_save)
            yield return SystemGuard.Make(() => new Party.MainPartyMoving());   // IsMoving of the main party while the agent moves (switch main_party_moving)
            yield return SystemGuard.Make(() => new Combat.HeroCombatXp());   // heroes' skill XP and CharacterDefeated in the player's fights (switch hero_combat_xp)
            yield return SystemGuard.Make(() => new Battle.BattleViewGate());
            yield return SystemGuard.Make(() => new Arena.ArenaPocket());   // arena fights: teams, sets, knock-outs (also the agent state decider)
            yield return SystemGuard.Make(() => new Arena.PocketTournament());
            yield return SystemGuard.Make(() => new Arena.ArenaPractice());
            yield return SystemGuard.Make(() => new Looting.LootField());   // physical looting and captured horses (switch physical_loot)
            yield return SystemGuard.Make(() => new Roads.RoadMountCap());   // roads R6a: the player's mount off road (roads_speed)
            yield return SystemGuard.Make(() => new Roads.Signposts());   // roads R6d: signposts at junctions and gates (roads_signposts)
            yield return SystemGuard.Make(() => new Weather.WeatherDirector());   // live rain and snow at the player (switch weather_live)
            yield return SystemGuard.Make(() => new Weather.RiverFloods());   // river floods in the thaw and the heavy rain (switch floods)
            yield return SystemGuard.Make(() => new Weather.MudWorld());   // the player's stride in the mud (switch mud_world)
            yield return SystemGuard.Make(() => new World.PartyBurden());   // the player's stride under the party's wounded, prisoners and cargo (switch party_burden)
            yield return SystemGuard.Make(() => new Compat.BattleModGate());   // battle mods' behaviours run only in our battles (battle_mod_gate)
            yield return SystemGuard.Make(() => new Camp.PlayerCamp());   // the camp laid out while resting (switch camp_pitch)
            yield return SystemGuard.Make(() => new Camp.CampEvening());   // R-151 the evening at camp, a companion comes to talk (camp_life_fire, companion_requests)
            yield return SystemGuard.Make(() => new Knowledge.NewsPage());   // the journal as a list to read (news_page)
            yield return SystemGuard.Make(() => new WorldStory.ChronicleBook());   // the campaign's history as a book (world_story)
            yield return SystemGuard.Make(() => new Audio.PlaceSounds());   // place_sounds (R-94): the land's places make their sounds
            yield return SystemGuard.Make(() => new Audio.FarSounds());   // far_sounds (R-149): bells, forge, woodcutting, dogs, the gate, heard from far off
            yield return SystemGuard.Make(() => new Audio.AmbientEmitters());   // the country's own sounds: surf, rivers, birds, crickets, wind (ambient_emitters)
            yield return SystemGuard.Make(() => new Camp.AiCamps());   // the held lords' camps drawn (camp_ai)
            yield return SystemGuard.Make(() => new Survival.Wells());   // wells, fountains and troughs to drink at (water_wells)
            yield return SystemGuard.Make(() => new Survival.HorseWind());   // the player's horse gets winded (switch fatigue)
            yield return SystemGuard.Make(() => new Survival.RunWind());   // the player's own run winds him (switch party_pursuit_run_wind, with party_pursuit)
            yield return SystemGuard.Make(() => new Alive.Guide());   // a hired local who walks ahead on the road (switch ask_guide)
            yield return SystemGuard.Make(() => new Survival.BattleFatigue());   // tired men fight slower (switch fatigue_battle)
            yield return SystemGuard.Make(() => new Survival.Gathering());   // greens, berries, mushrooms and herbs to gather on foot (switch alive_foraging)
            yield return SystemGuard.Make(() => new World.WorldExit());   // the world's end: agents logged, the sampler's label, the scene's entity-removed callback (exit_skip_agent_notify)
            yield return SystemGuard.Make(() => new Society.HeraldryLogic());   // society_heraldry (after InteractionHub: its focus text runs first)
            yield return SystemGuard.Make(() => new Society.LawLogic());   // society_law / society_recognition
            yield return SystemGuard.Make(() => new Society.Parley());   // society_parley
            yield return SystemGuard.Make(() => new Battle.FieldDeployment());   // the hosts form up before a field fight (battle_deployment)
            yield return SystemGuard.Make(() => new Battle.BattleChoices());   // send troops, surrender, demand theirs (battle_choices)
            yield return SystemGuard.Make(() => new Battle.CorePlacement());
            yield return SystemGuard.Make(() => new Battle.MoverBodies());   // windmill/floater bodies parked while nothing can reach them (physx_park_movers)   // P-cores for the main and job threads (battle_core_placement; logs the job threads always)
            yield return SystemGuard.Make(() => new Battle.FarStaticParking());   // every far stepped-world static parked (physx_park_far_statics)
            yield return SystemGuard.Make(() => new Battle.FramePad());   // TEST ONLY: the main thread spins diag_frame_pad_ms a tick (default 0)
            yield return SystemGuard.Make(() => new Routines.RoutineDirector());   // the hour's crowds, dawn/dusk cast, guard shifts, occasions (routines)
            yield return SystemGuard.Make(() => new Routines.CurfewGates());   // gates shut after dark, the watch's pass (curfew)
            yield return SystemGuard.Make(() => new Night.Torches());   // torch_key, the column's torch-bearers (torches)
            yield return SystemGuard.Make(() => new Night.TownLights());   // the towns' torches follow the sun (town_lights)
            yield return SystemGuard.Make(() => new Wildlife.WildlifeLogic());   // herds and flocks in the country, hunting (wildlife)
            yield return SystemGuard.Make(() => new Wildlife.SkyBirds());   // rooks over the fields, a buzzard, swallows over water (sky_birds)
            yield return SystemGuard.Make(() => new Wildlife.Dogs());   // village, shepherds' and hunting dogs (alive_dogs)
            yield return SystemGuard.Make(() => new Baggage.BaggageTrain());   // the party's pack train at the rear (baggage_train)
            yield return SystemGuard.Make(() => new Party.PartyPacks());   // pack animals behind caravans, villagers and lords' hosts (caravan_loads, village_donkeys, baggage_ai_trains)
            yield return SystemGuard.Make(() => new Aftermath.PrisonWagons());   // R-143: a mule-drawn prison wagon behind lords holding prisoners (party_prison_wagon, pb_assets)
            yield return SystemGuard.Make(() => new WarMarks.BattleSites());   // battlefields: the dead, crows, then graves (switch war_marks)
            yield return SystemGuard.Make(() => new WarMarks.BattleMoundsView());   // the grassed mounds of expired sites (switch war_mounds)
            yield return SystemGuard.Make(() => new WarMarks.VillageScars());   // burning, ruined and rebuilt villages (switch war_marks)
            yield return SystemGuard.Make(() => new WarMarks.TownScars());   // sacked towns (switch war_marks)
            yield return SystemGuard.Make(() => new WarMarks.WallScaffolds());   // scaffolds on the walls a siege broke (switch war_wall_scaffolds)
            yield return SystemGuard.Make(() => new WarMarks.RepairCrews());   // workers at the scaffolds and the repair spots (switch war_repair_crews)
            yield return SystemGuard.Make(() => new WarMarks.RaidFlames());   // a flame on the map where a raid is known (switch raid_flame_marker)
            yield return SystemGuard.Make(() => new Companions.Banter());   // companions' remarks on the march (banter)
            yield return SystemGuard.Make(() => new Wilderness.WildernessLife());   // inns, posts, forts, camps along the roads (wilderness)
            yield return SystemGuard.Make(() => new Wilderness.InnRooms());   // rooms inside our own inns (inn_rooms)
            yield return SystemGuard.Make(() => new Wilderness.BeaconChain());   // the warning fires passed tower to tower to the castle (beacon_chain)
            yield return SystemGuard.Make(() => new Realm.RealmBridges());   // VC6: the gates (besiege) and the keep (garrison, stash) (switch vc6_realm)
            yield return SystemGuard.Make(() => new Realm.RetirementPlace());   // the hermit at The Retreat (retirement_place)
            yield return SystemGuard.Make(() => new Realm.PartyTracks());   // detected tracks as marks on the ground (party_tracks)
            yield return SystemGuard.Make(() => new Properties.WorkshopWorkers());   // your workshop's people in its quarter (workshop_workers)
            yield return SystemGuard.Make(() => new World.FastHorse());   // player_horse_speed / explore.ps1 -FastHorse
            yield return SystemGuard.Make(() => new Ambush.Ambushes());   // road ambushes both ways (R6c + the wishlist ambush system; switch ambushes)
            yield return SystemGuard.Make(() => new Wilderness.InnTelling());   // R-88: a rider is told of an inn ahead (switch alive_inn_told)
            yield return SystemGuard.Make(() => new Ambush.PartyAmbushes());   // parties lying in wait for each other at road sites (switch ambush_parties)
            yield return SystemGuard.Make(() => new Alive.WorkLife());   // alive_work: the native work spots in use, children, carriers, flocks
            yield return SystemGuard.Make(() => new Alive.CastleWatch());   // castle_garrison_outside: a castle's garrison on its posts, seen from outside (R-119, default 0)
            yield return SystemGuard.Make(() => new Alive.WorkSiteTasks());   // alive_work_tasks: something to do at the work sites
            yield return SystemGuard.Make(() => new Alive.Crier());      // alive_events: the town crier
            yield return SystemGuard.Make(() => new Alive.TownEvents()); // alive_events: weddings and funerals held in the towns
            yield return SystemGuard.Make(() => new Alive.MarketLook()); // market_look: the visited town's market goods follow its supply
            yield return SystemGuard.Make(() => new Alive.WorkshopLook()); // workshop_look: the workshop quarters show their workshops' types
            yield return SystemGuard.Make(() => new Alive.ConstructionSites());   // town_construction: a building site by the project's progress
            yield return SystemGuard.Make(() => new Alive.Millers());   // alive_millers: a miller carries a sack from the country mill
            yield return SystemGuard.Make(() => new Alive.ChildPlay()); // child_play: children at play in the square, indoors in rain
            yield return SystemGuard.Make(() => new Alive.NightWatch()); // night_watch: two guards walk a round of the streets after dark
            yield return SystemGuard.Make(() => new Alive.ClosingDrunks()); // closing_drunks: the tavern's patrons stumble out at closing
            yield return SystemGuard.Make(() => new Alive.AmbientTalk()); // ambient_talk (R-94): townsfolk talk out loud as you pass
            yield return SystemGuard.Make(() => new Conversation.CaptainVoice()); // captain_voice: the captain's report after a fight, said aloud
            yield return SystemGuard.Make(() => new Alive.PassReactions()); // pass_reactions / player_greet (R-148): people react as you pass; a key greets
            yield return SystemGuard.Make(() => new Alive.EveningLife()); // evening_life (D161): the town goes home from 17 h until dark
            yield return SystemGuard.Make(() => new Alive.TownIdles()); // town_idles: idle people stand, talk, sit, cheer and dance by place and hour
            yield return SystemGuard.Make(() => new Alive.TownBells()); // town_bells: noon, dusk curfew and market-day bells
            yield return SystemGuard.Make(() => new Alive.BreadQueue()); // bread_queue: a queue at the baker's at dawn
            yield return SystemGuard.Make(() => new Alive.WellWashDay()); // well_wash_day: wash day at the well
            yield return SystemGuard.Make(() => new Alive.Lamplighter()); // lamplighter: a man with a torch round the streets at dusk and dawn
            yield return SystemGuard.Make(() => new Alive.MarketCarts()); // market_carts: villagers' hand-carts on market day
            yield return SystemGuard.Make(() => new Properties.HouseholdRound()); // household_round: the household's daily round in your hall and house
            yield return SystemGuard.Make(() => new Alive.DistrictCrowd()); // district_crowd: a city's new districts get a crowd to the tier's budget
            yield return SystemGuard.Make(() => new Alive.Triumph()); // triumph: the army's return to its capital received in the Byzantine order
            yield return SystemGuard.Make(() => new Alive.TownDecor());  // town_decor: banners on the square on a feast day or a tournament
            yield return SystemGuard.Make(() => new Alive.RoomLife());   // town_events_feast, tavern_night: extra people in the hall and the tavern
            yield return SystemGuard.Make(() => new Alive.HolyDayLife()); // holy_procession: the feast day's procession to the shrine
            yield return SystemGuard.Make(() => new Alive.Executions()); // alive_events: public executions on town squares
            yield return SystemGuard.Make(() => new Alive.SpiltGoods());   // caravan_spill: a beaten caravan's goods lie where it fell
            yield return SystemGuard.Make(() => new Alive.PhysicalIncidents());   // alive_incidents: native incidents met on the road
            yield return SystemGuard.Make(() => new Alive.Happenings());   // roadside encounters and native incidents (alive_encounters, alive_incidents)
            yield return SystemGuard.Make(() => new Alive.TavernLife());   // tavern music and board games (alive_tavern)
            yield return SystemGuard.Make(() => new Alive.Fishing());   // fishing at banks and docks (alive_fishing)
            yield return SystemGuard.Make(() => new Alive.WoodChop());   // R-137: the chopping block by village yards and in camp (alive_woodchop)
            yield return SystemGuard.Make(() => new Alive.Felling());   // R-137: felling the mod's own cell trees (tree_felling)
            yield return SystemGuard.Make(() => new Alive.LandMarksView());   // R-142: kilns, mine faces and spoil at the work sites (land_marks_kilns, land_marks_mines)
            yield return SystemGuard.Make(() => new Alive.ShoreDressing());   // a fishing village's smoking racks, nets and hut (alive_fishing_shore)
            yield return SystemGuard.Make(() => new Alive.TavernExtras());   // rounds, dice, dancing, the bard, the board game's audience (alive_tavern_*)
            yield return SystemGuard.Make(() => new Alive.ArmWrestle());   // arm-wrestling at the board-game table (alive_tavern_armwrestle)
            yield return SystemGuard.Make(() => new Alive.FistFights());   // brawls and wrestling bouts: fists only, nobody dies
            yield return SystemGuard.Make(() => new Alive.NoticeBoards());   // notice boards at the gates (alive_jobs)
            yield return SystemGuard.Make(() => new Alive.Places());   // discoverable places (alive_places)
            yield return SystemGuard.Make(() => new Alive.MeetingDirector());   // R-125: when the rider is told of something (meetings_director)
            yield return SystemGuard.Make(() => new Alive.Wayside());   // finds beside the road (alive_wayside)
            yield return SystemGuard.Make(() => new Alive.Tales());   // their tales' people (alive_wayside_tales)
            yield return SystemGuard.Make(() => new Alive.Contests());   // festival contests (alive_contests)
            yield return SystemGuard.Make(() => new Alive.GateTraffic());   // travellers during a gate-duty shift (alive_jobs_gate_traffic)
            yield return SystemGuard.Make(() => new Alive.RoadTraffic());   // R-159: ordinary people walking the roads near the player (road_traffic)
            yield return SystemGuard.Make(() => new Playtest.PlaytestSnap());   // tools/snap.ps1: a screenshot and where the player is, on request   // the arena master's lines need it in the mission
            foreach (MissionBehavior b in SystemGuard.Each(KingdomClan.KingdomBuild.Behaviors)) yield return b;   // Phase 4 build (none when off)
            yield return SystemGuard.Make(() => new Hideouts.HideoutPresence());   // hideouts as places: look, people, spotting, the walk-in visit (5b)
            yield return SystemGuard.Make(() => new Hideouts.HideoutRaid());
            yield return SystemGuard.Make(() => new Hideouts.HideoutBoss());   // the raid's boss: walk-out, native's talk, the duel or all-in
            yield return SystemGuard.Make(() => new Naval.Harbour());   // the harbourmaster at a port town's docks: War Sails' port menu (vanilla completeness)
            yield return SystemGuard.Make(() => new Raids.RaidPresence());   // village raids, defence and foraging in place (VC2; switch vc2_raids)
            yield return SystemGuard.Make(() => new Raids.VolunteersFallIn());   // forced volunteers walk out and fall in (raid_volunteers)
        }

        /// <summary>Views for the living open world's mission screen: the ones a town-centre mission has that are safe on
        /// a 50 km world (no name markers, boundary walls or leave view), and ours. "SimpleMountedPlayer" brings none.</summary>
        public static IEnumerable<MissionView> CampaignWorldViews(Mission mission)
        {
            yield return SystemGuard.Make(() => new MissionCampaignView());
            yield return SystemGuard.Make(() => new MissionConversationCameraView());
            yield return SystemGuard.Make(() => SandBoxViewCreator.CreateMissionConversationView(mission));
            yield return SystemGuard.Make(() => SandBoxViewCreator.CreateMissionBarterView());
            yield return SystemGuard.Make(() => ViewCreator.CreateMissionSingleplayerEscapeMenu(CampaignOptions.IsIronmanMode));
            yield return SystemGuard.Make(() => ViewCreator.CreateOptionsUIHandler());
            yield return SystemGuard.Make(() => ViewCreator.CreateMissionMainAgentEquipDropView(mission));
            yield return SystemGuard.Make(() => new MissionSingleplayerViewHandler());   // the map-bar keys: I, P, C, L, K, J, N, B
            yield return SystemGuard.Make(() => ViewCreator.CreateMissionAgentStatusUIHandler(mission));   // HUD, with the interaction prompt
            yield return SystemGuard.Make(() => ViewCreator.CreateMissionMainAgentEquipmentController(mission));
            yield return SystemGuard.Make(() => ViewCreator.CreateMissionAgentLockVisualizerView(mission));
            yield return SystemGuard.Make(() => new MissionAgentContourControllerView());
            yield return SystemGuard.Make(() => new OpenWorldMenuView());
            yield return SystemGuard.Make(() => new Battle.SimulationView());
            yield return SystemGuard.Make(() => new Battle.BattleHudView());   // native's power bar, table, results and kill feed in a fight (battle_hud)
            yield return SystemGuard.Make(() => new WorldMap.WorldMapView());   // M: the world map
            yield return SystemGuard.Make(() => new Combat.CombatHudView());   // stamina and wounds (combat_stamina / combat_injuries)
            if (BattleSettings.StatusStrip || BattleSettings.QuestTracker) yield return SystemGuard.Make(() => new StatusStrip.StatusStripView());   // date, hour, denars, influence, food, morale, daily balance (status_strip); the quests the player is on (quest_tracker)
            yield return SystemGuard.Make(() => new Compass.CompassView());   // the parchment bearing strip at the top centre (compass_hud, R-95)
            yield return SystemGuard.Make(() => new WorldMap.MinimapView());   // R-162: the minimap disc, bottom-left, with what quests and mods track (minimap, mod_map_ui; idle at 0)
            yield return SystemGuard.Make(() => new Alive.ArmWrestleView());   // the arm-wrestling bars (alive_tavern_armwrestle)
            yield return SystemGuard.Make(() => new Realm.CampaignOptionsView());   // native's difficulty panel from the Esc menu (campaign_options_menu)
            yield return SystemGuard.Make(() => Naval.NavalWorld.ShipControlView(mission));   // War Sails steering + ship camera (null unless naval)
            yield return SystemGuard.Make(() => new Party.HorseCall());   // R-153 horse_call: idle at 0 (looks the switch up about once a second)
            foreach (MissionView v in SystemGuard.Each(KingdomClan.KingdomBuild.Views)) yield return v;   // notice panel, army management (Phase 4 build)
            if (BattleSettings.WorldMusic || Tests.AutoTestPlay.Plays("sound")) yield return SystemGuard.Make(() => new Audio.WorldMusicDirector());   // §11: battle music in place, indoors, ambience
            if (BattleSettings.WorldCamera || Tests.AutoTestPlay.Plays("camera")) yield return SystemGuard.Make(() => new Cameras.WorldCameraView());   // §12: free camera (Home), first-person start
            if (BattleSettings.WorldCamera && BattleSettings.FreeCameraOrders) yield return SystemGuard.Make(() => new Cameras.FreeCameraOrders());   // §12: RTS orders from the free camera (Enter: the command view)
            if (BattleSettings.PhotoMode || Tests.AutoTestPlay.Plays("camera")) yield return SystemGuard.Make(() => ViewCreator.CreatePhotoModeView());   // §12: native photo mode (escape menu)
            if (BattleSettings.SkyOwn == 5 && BattleSettings.SkyOwnGate) yield return SystemGuard.Make(() => new World.OwnSkyLoadGate());   // sky_own=5: the loading screen stays up until our sky has compiled
            if (BattleSettings.WorldQuests) yield return SystemGuard.Make(() => new WorldStory.WorldQuestsWarm());   // R-126 world_quests_warm: the first offer's code compiled ahead (idle at 0)
            if (BattleSettings.LoadHold || AutoTest.Enabled) yield return SystemGuard.Make(() => new World.WorldLoadGate());   // load_hold: ... until the world round the start is in (a test: notes what was not, either way)
        }

        /// <summary>The views above minus any type the mission already has.</summary>
        internal static MissionView[] NewViews(Mission mission, IEnumerable<MissionView> existing)
        {
            var have = new HashSet<Type>(existing.Where(v => v != null).Select(v => v.GetType()));
            var add = new List<MissionView>();
            foreach (MissionView v in CampaignWorldViews(mission))
            {
                if (v != null && have.Add(v.GetType()))
                {
                    add.Add(v);
                    Battle.BattleViewGate.AddedViewTypes.Add(v.GetType());
                }
            }
            return add.ToArray();
        }
    }
}
