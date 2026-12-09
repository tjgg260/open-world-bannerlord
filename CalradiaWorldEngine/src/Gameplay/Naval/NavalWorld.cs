using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// War Sails ships inside the open world. Enabled when the NavalDLC module is loaded, the world is a War Sails world
    /// (cwe_naval_*), and naval_world is on (the shipping profile: 1 since the user's "Ships on", 2026-11-15; the players'
    /// off line is naval_world=0). The empty naval_world.txt that opened it before is no longer read. With naval_world=0
    /// only a test opens it (NavalGateRules: a naval test word, or the sail_* words through their own file in a module copy,
    /// <see cref="TestGateFile"/>, never in the live module). Everything that touches NavalDLC types lives behind <see cref="AddNavalLogics"/>, so
    /// a vanilla run (no NavalDLC.dll loaded) never JIT-compiles a method that needs it.
    ///
    /// What the DLC's own naval missions do that a plain mission lacks (NavalMissions.OpenNaval*Mission,
    /// NavalMissionState.OpenNew), and how this class gives the open world the same:
    /// - AtmosphereOnCampaign.NauticalInfo.UsesNavalSimulatedWater = 1 (<see cref="PrepareRecord"/>). The engine reads
    ///   it once, at mission load: the water strength and the wind (velocity of the scene's global wind, which drives the
    ///   sails) come from the campaign's weather instead of the scene file, and the water's wind dependency stays 1
    ///   instead of being zeroed (calm, wind-less water). See GAMEPLAY_PLAN.md, Phase 3 research notes.
    /// - Mission.SetCloseProximityWaveSoundsEnabled(true): the wave sounds next to the camera.
    /// - Mission.ForceDisableOcclusion(true): NOT copied (the open world needs its occlusion culling); measured instead.
    /// - The ship logics: NavalShipsLogic (owns every MissionShip), NavalAgentsLogic (who is on which ship; adds the
    ///   naval agent components to every agent), NavalTrajectoryPlanningLogic (AI ship paths) and
    ///   NavalAgentMoraleInteractionLogic (ramming / sinking morale).
    /// </summary>
    public static class NavalWorld
    {
        private static bool? _enabled;

        public static bool Enabled => (_enabled ?? (_enabled = Resolve())).Value;

        /// <summary>The file that opens the gate for a run of the sail_* test words with naval_world=0: in a module copy's folder
        /// for that run only (run_autotest -RunFiles "sail_gate.txt=1", which removes it when the run ends).</summary>
        public const string TestGateFile = NavalGateRules.TestGateFile;

        /// <summary>How the gate was opened (the tests' first line): the profile, the test file, a naval test word, or why not.</summary>
        public static string GateHow { get; private set; } = "not asked yet";

        /// <summary>The rule is NavalGateRules.Decide (offline tests: NavalGateRulesTests). Asked once, when the first world
        /// opens; a set: word for naval_world is in force by then.</summary>
        private static bool Resolve()
        {
            bool autoTest = AutoTest.Enabled;
            bool open = NavalGateRules.Decide(TerrainExporter.NavalLoaded, () => LivingWorld.Scene, BattleSettings.NavalWorldOn, autoTest,
                () => AutoTest.Arguments, Path.GetFileName(ModulePaths.Own), () => File.Exists(Path.Combine(ModulePaths.Own, TestGateFile)), out string how);
            GateHow = how;
            Log.Info($"naval world: {(open ? "open" : "shut")} ({how})");
            return open;
        }

        /// <summary>The campaign's sea where the open world opened (its NauticalInfo): what the waves follow.</summary>
        public static Vec2 CampaignWind;
        public static float CampaignWaveStrength;

        /// <summary>The open world's record before the mission opens (LivingWorld.OpenWorldMission).</summary>
        public static void PrepareRecord(ref MissionInitializerRecord record)
        {
            if (!Enabled) return;
            record.AtmosphereOnCampaign.NauticalInfo.UsesNavalSimulatedWater = AutoTest.Enabled && AutoTest.Arguments.Contains("navalwater0") ? 0 : 1;
            CampaignWind = record.AtmosphereOnCampaign.NauticalInfo.WindVector;
            CampaignWaveStrength = record.AtmosphereOnCampaign.NauticalInfo.WaveStrength;
            Log.Info($"naval: open world opened with UsesNavalSimulatedWater = {record.AtmosphereOnCampaign.NauticalInfo.UsesNavalSimulatedWater}, " +
                     $"campaign wave strength {record.AtmosphereOnCampaign.NauticalInfo.WaveStrength:F2}, wind {record.AtmosphereOnCampaign.NauticalInfo.WindVector}");
        }

        /// <summary>SubModule.OnMissionBehaviorInitialize: the ship logics (and the spike test) for open-world missions.</summary>
        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            if (mission.SceneName == null || !mission.SceneName.StartsWith("cwe_naval") || !Enabled) return;
            AddNavalLogics(mission);
        }

/// <summary>The DLC's ship steering and ship camera view for the open world's screen (null when naval play is off):
        /// keys W/S oars, A/D rudder, sail settings, its camera modes, and its Gauntlet HUD (resolved through
        /// ViewCreatorManager, so MissionGauntletShipControlView comes with it). It does nothing until the hero takes a
        /// helm (OnObjectUsed). The DLC adds it only to its own mission names; it is built here with the screen, because
        /// adding it to a running screen crashed the game (spike 2026-10-14).</summary>
        public static TaleWorlds.MountAndBlade.View.MissionViews.MissionView ShipControlView(Mission mission)
        {
            if (mission?.SceneName == null || !mission.SceneName.StartsWith("cwe_naval") || !Enabled) return null;
            return CreateShipControlView(mission);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static TaleWorlds.MountAndBlade.View.MissionViews.MissionView CreateShipControlView(Mission mission) =>
            TaleWorlds.MountAndBlade.View.NavalViewCreator.CreateMissionShipControlView(mission);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddNavalLogics(Mission mission)
        {
            // Mission.Initialize calls OnBehaviorInitialize on its behaviours BEFORE the submodules'
            // OnMissionBehaviorInitialize, so behaviours added here never get it: call it ourselves, in order (each of
            // these finds the ones before it: NavalAgentsLogic subscribes to NavalShipsLogic's events, and
            // NavalWorldLogic builds the sail wind table every ship needs).
            var added = new System.Collections.Generic.List<MissionBehavior>
            {
                SystemGuard.Make(() => new NavalWorldLogic()),
                SystemGuard.Make(() => new NavalDLC.Missions.MissionLogics.NavalShipsLogic()),
                SystemGuard.Make(() => new NavalDLC.Missions.MissionLogics.NavalAgentsLogic()),
                SystemGuard.Make(() => new NavalDLC.Missions.MissionLogics.NavalTrajectoryPlanningLogic()),
                SystemGuard.Make(() => new NavalDLC.Missions.MissionLogics.NavalAgentMoraleInteractionLogic()),
                SystemGuard.Make(() => new NavalPortStreamer()),     // ports and moored ships
                SystemGuard.Make(() => new NavalPartyMirror()),      // campaign parties at sea as ships
                SystemGuard.Make(() => new NavalFight()),            // the player's sea battles in place (VC1; battle_settings naval_battles)
                SystemGuard.Make(() => new ShoreLaunch()),           // embark anywhere: launch at any shore, go ashore anywhere (embark_anywhere)
                SystemGuard.Make(() => new Portage()),               // light ships hauled overland (portage)
                SystemGuard.Make(() => new RiverShips()),            // ships on the rivers: lanes, current, pilot, heads of navigation (river_ships)
                SystemGuard.Make(() => new Ferry()),                 // War Sails' ferries: the ferryman at a village's landing, the crossing on deck
                SystemGuard.Make(() => new NavalBlockade()),         // a besieged port's blockade: the besiegers' ships off it
                SystemGuard.Make(() => new ShipBoardPrompt()),       // "[F] Board" (naval_board_prompt)
                SystemGuard.Make(() => new FishingFleets()),         // village boats out by day, your own nets at sea (naval_fishing_boats)
                SystemGuard.Make(() => new SeaWeather()),            // War Sails' storms felt on the water: swell and wind (naval_sea_weather)
                SystemGuard.Make(() => new CoastalRaids()),          // land a raiding party at a hostile coastal village from your ship (naval_coastal_raids)
                SystemGuard.Make(() => new PortLife()),              // sailors by the moored ships, dockers with torches after dark (naval_port_life)
                SystemGuard.Make(() => new CoastWrecks()),           // wrecks on the coast, flotsam where ships sink (naval_shipwrecks)
                SystemGuard.Make(() => new RoadFerry()),             // the roads' ferry landings: a ferryman rows you across (naval_road_ferry)
                SystemGuard.Make(() => new NavalAtSea()),            // at sea on the map = aboard: "Set sail" from the port menu, a save made at sea
                SystemGuard.Make(() => new SeaBattlesShown()),   // other parties' sea battles near the player, ship to ship (naval_ai_battles)
                SystemGuard.Make(() => new SeaRaids()),          // raids from the sea: the raider's ship off the beach (naval_sea_raids)
                SystemGuard.Make(() => new SeaRaiderCamps()),    // real ships at occupied sea-raider camps (naval_raider_camps)
            };
            added.RemoveAll(b => b == null);   // (one whose constructor threw: left out, system_guard)
            Ferry.Register();
            RoadFerry.Register();
            ReachabilityGuard.ShipExempt = NavalWorldLogic.OnShipOrInSeaBattle;   // crews cross boarding bridges
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("navalspike")) added.Add(new NavalSpikeTest());
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("navalspawn")) added.Add(new NavalSpawnTest());
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("navalplay")) added.Add(new NavalPlayTest());
            // Ship spawns: switch the deck navmesh's faces by index, not by scene-wide id walks (ShipNavmeshFaces).
            ShipNavmeshFaces.FastPath = !(AutoTest.Enabled && AutoTest.Arguments.Contains("navalfacefix0"));
            ShipNavmeshFaces.Reset();
            ShipNavmeshFaces.Apply(GameplayHost.Harmony);
            NavalViewPatches.Apply(GameplayHost.Harmony);   // the ship HUD without an enemy team (open world outside battles)
            HelmFirstPerson.Apply(GameplayHost.Harmony);    // helm_first_person: first person kept at the helm (R-108 a)
            NavalBattlePatches.Apply(GameplayHost.Harmony); // sea battle openers -> NavalFight, ship tutorials off, ShipOrder guard
            // ... and attach them (AttachNavigationMeshFaces) without walking the whole face array (NavmeshScanPatch).
            if (!(AutoTest.Enabled && AutoTest.Arguments.Contains("navalscan0"))) NavmeshScanPatch.Apply(GameplayHost.Harmony);
            // ... and take deck navmeshes imported ahead of time instead of importing at the spawn (ShipNavmeshPool).
            if (!(AutoTest.Enabled && AutoTest.Arguments.Contains("navalpool0"))) ShipNavmeshPool.Apply(GameplayHost.Harmony);
            // ... and spawns prepared over the frames before them (ShipPrewarm: prefab, upgrades, deck navmesh).
            ShipPrewarm.Reset();
            ShipPrewarm.Apply(GameplayHost.Harmony);
            if (AutoTest.Enabled && AutoTest.Arguments.Contains("navalspawn")) SpawnProfiler.Apply(GameplayHost.Harmony);
            foreach (MissionBehavior b in added) mission.AddMissionBehavior(b);
            foreach (MissionBehavior b in added) b.OnBehaviorInitialize();
            // The ship control view (built with the screen, GameplayHost.CampaignWorldViews) ran its OnBehaviorInitialize
            // before these logics existed; again now, so it finds NavalShipsLogic.
            foreach (MissionBehavior b in mission.MissionBehaviors)
            {
                if (b is NavalDLC.View.MissionViews.MissionShipControlView) b.OnBehaviorInitialize();
            }
            Log.Info("naval: ship logics added to " + mission.SceneName);
        }
    }
}
