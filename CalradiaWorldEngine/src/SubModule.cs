using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.InputSystem;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    public class SubModule : MBSubModuleBase
    {
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();
            Gameplay.DeferredPatches.LogAnimCache("module load", withCache: false);   // HOTFIX row 51: has the engine its actions yet?
            Gameplay.SystemGuard.Start(() => CrashProbe.Install());
            // Which modules this run loaded (e.g. whether the War Sails DLC is in: run_autotest.ps1 -Naval).
            Gameplay.SystemGuard.Start(() => Log.Info("modules: " + string.Join(", ", TaleWorlds.Engine.Utilities.GetModulesNames())));
            Gameplay.SystemGuard.Start(() => XmlPoolPatch.Apply());
            Gameplay.SystemGuard.Start(() => FloraPatch.Apply());
            Gameplay.SystemGuard.Start(() => AStarCapPatch.Apply());
            Gameplay.SystemGuard.Start(() => NavFaceWindowPatch.Apply());   // nav_face_above_m / nav_face_below_m (0 = off)
            Gameplay.SystemGuard.Start(() => NavmeshImportPatch.Apply());
            Gameplay.SystemGuard.Start(() => OcclusionLeakPatch.Apply());
            Gameplay.SystemGuard.Start(() => PhysxShapeSets.Apply());   // physx_uncached_sets (0 = off)
            Gameplay.SystemGuard.Start(() => Gameplay.World.WindRenderPatch.Apply());   // flora_wind_fixed (0 = off)
            Gameplay.SystemGuard.Start(() => FloraStream.Apply());
            Gameplay.SystemGuard.Start(() => AllocTrace.Install());
            Gameplay.SystemGuard.Start(() => AllocTrace.InstallTextureArrayTrace());
            Gameplay.SystemGuard.Start(() => NodeCapPatch.Apply());
            Gameplay.SystemGuard.Start(() => TerrainLodScalePatch.Apply());   // 15a: nodes finer than level 10 drawn (terrain_lod_fine_scale; off by default)
            Gameplay.SystemGuard.Start(() => TerrainPaletteTest.Apply());   // experiment: one node draws another slot's textures (terrain_palette_test.txt; off without it)
            Gameplay.SystemGuard.Start(() => TerrainWeightLists.Apply());   // more weight slices than one array holds (terrain_weight_lists.txt; off without it)
            Gameplay.SystemGuard.Start(() => TerrainPalettes.Apply());      // per-tile ground textures (terrain_palettes.txt; off without it; after the weight lists: it chains their cave)
            Gameplay.SystemGuard.Start(() => TerrainFloraMasks.Apply());    // flora masks apart from the textures' weights (terrain_flora_masks*.bin; off without it)
            Gameplay.SystemGuard.Start(() => FloraPalettes.Apply());        // per-node grass lists (terrain_flora_palette*.txt/.bin, flora_palettes=1; after the masks: their block holds its cave)
            Gameplay.SystemGuard.Start(() => TerrainSeasonShaders.Apply()); // a live season switch gets fresh terrain shaders (terrain_season_shaders.txt or terrain_season_shaders=1; off without them)
            Gameplay.SystemGuard.Start(() => ShadowScratchPatch.Apply());   // the point-light shadow scratch (shadow_scratch_kb; D056, the crash at load in dense worlds)
            Gameplay.SystemGuard.Start(() => RenderAllocPatch.Apply());   // the per-frame render-object allocators (render_alloc_shift; the first-frames freeze)
            Gameplay.SystemGuard.Start(() => NativePatcher.ApplyConfigured());
            Gameplay.SystemGuard.Start(() => Gameplay.GameplayHost.OnSubModuleLoad());
            Gameplay.SystemGuard.Start(() => NavIslandPatch.Apply(Gameplay.GameplayHost.Harmony));
            Gameplay.SystemGuard.Start(() => Gameplay.Pb.PbMusic.Apply(Gameplay.GameplayHost.Harmony));   // PB tunes into native travel themes, or out (pb_music; only with the companion loaded)
            if (BattleSettings.PbGunCompany) Gameplay.SystemGuard.Start(() => Gameplay.Pb.PbArms.Apply(Gameplay.GameplayHost.Harmony));   // the Sulphur Company in big towns' taverns (pb_gun_company)
            Gameplay.SystemGuard.Start(() => Gameplay.World.ScreenReturnPreload.Apply(Gameplay.GameplayHost.Harmony));   // D120: no whole-world preload on each return from a screen (screen_return_no_preload)
            Gameplay.SystemGuard.Start(() => ForcedGcPatch.Apply(Gameplay.GameplayHost.Harmony));   // no blocking GC.Collect per state/screen change in the open world (forced_gc)   // siege scopes: no whole-map island re-floods (nav_island_patch)
            Gameplay.SystemGuard.Start(() => CampaignAtmospherePatch.Apply(Gameplay.GameplayHost.Harmony));   // pair harness: battle half in the campaign's atmosphere
            Gameplay.SystemGuard.Start(() => CampaignAtmospherePatch.ApplyTown(Gameplay.GameplayHost.Harmony));   // pair harness: town half at the launch's hour
            Gameplay.SystemGuard.Start(() => Gameplay.World.WorldAtmosphere.OnSubModuleLoad());
            Gameplay.SystemGuard.Start(() => Gameplay.World.LightSwitcher.Patch());   // torches and fires lit by the night, out by day (light_switcher)   // day/night and seasons (off unless switched on)
            Gameplay.DeferredPatches.AtLoad("SiegeModule.OnSubModuleLoad", () => Gameplay.Sieges.SiegeModule.OnSubModuleLoad());   // in-place sieges: Harmony scoping patches (defer_anim_patches: after the game's initialisation)
            Gameplay.SystemGuard.Start(() => Gameplay.World.WorldReady.LogStartup());   // every engine patch and reflection target with its status (the gate at world open)
        }

        /// <summary>The main menu is about to show: every module is loaded (the HotKeyManager's native categories are in), so the
        /// mod's keys can be listed in Options > Keys from the menu, not only once a world is open (pad_keys).</summary>
        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            Gameplay.SystemGuard.Start(() => Gameplay.WorldMap.CweMapKeys.Register());
            Gameplay.SystemGuard.Start(() => Gameplay.WorldMap.CweMapKeys.AddTexts());
            Gameplay.SystemGuard.Start(() => Gameplay.Pb.PbMusic.OnBeforeInitialModuleScreenSetAsRoot());   // the soundtrack rebuilt if it loaded before the merge (pb_music)
        }

        /// <summary>The application-tick steps that threw, each off for the session (system_guard).</summary>
        private static readonly bool[] TickOff = new bool[5];

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            Gameplay.Tests.SimInput.Tick();   // (tests: simulated keys move on a frame; nothing when not installed)
            if (!TickOff[0]) try { OcclusionLeakPatch.Tick(); } catch (System.Exception e) when (BattleSettings.SystemGuard) { TickOff[0] = Gameplay.SystemGuard.TickFailed("occlusion leak patch", e); }
            if (!TickOff[4]) try { QuietGc.Tick(); } catch (System.Exception) when (BattleSettings.SystemGuard) { TickOff[4] = true; }
            if (!TickOff[3]) try { PhysxShapeSets.Tick(); } catch (System.Exception e) when (BattleSettings.SystemGuard) { TickOff[3] = Gameplay.SystemGuard.TickFailed("physx shape sets", e); }
            if (!TickOff[1]) try { RenderAllocPatch.Tick(); } catch (System.Exception e) when (BattleSettings.SystemGuard) { TickOff[1] = Gameplay.SystemGuard.TickFailed("render alloc patch", e); }   // (the render objects a frame, logged every 10 s)
            if (!TickOff[2]) try { Gameplay.GameplayHost.OnApplicationTick(dt); } catch (System.Exception e) when (BattleSettings.SystemGuard) { TickOff[2] = Gameplay.SystemGuard.TickFailed("gameplay", e); }
            if (AutoTest.Enabled)
            {
                AutoTest.Tick(dt);
            }
            // Ctrl+O on the campaign map: into the open world where the party stands (the campaign runs on underneath;
            // leaving the mission returns to the map).
            if (Mission.Current == null && Campaign.Current != null && Input.IsKeyPressed(InputKey.O) &&
                (Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl)) &&
                TaleWorlds.Core.Game.Current?.GameStateManager.ActiveState is TaleWorlds.CampaignSystem.GameState.MapState)
            {
                try
                {
                    LivingWorld.OpenWorldMission();
                }
                catch (System.Exception e)
                {
                    Log.Info("opening the open world failed: " + e, onScreen: true);
                }
            }
            if (Mission.Current == null && Campaign.Current != null && Input.IsKeyPressed(InputKey.F9))
            {
                try
                {
                    TerrainExporter.ExportCampaignMap();
                }
                catch (System.Exception e)
                {
                    Log.Info("export failed: " + e, onScreen: true);
                }
            }
        }

        public override void OnGameEnd(TaleWorlds.Core.Game game)
        {
            Gameplay.GameplayHost.OnShutdownStep("game end");
            base.OnGameEnd(game);
        }

        /// <summary>The game is initialised (before character creation, or a loaded save's map): the engine has its action
        /// types, so the patch groups that touch agents and animations go on here, once (defer_anim_patches; HOTFIX row 51).</summary>
        public override void OnAfterGameInitializationFinished(TaleWorlds.Core.Game game, object starterObject)
        {
            base.OnAfterGameInitializationFinished(game, starterObject);
            Gameplay.DeferredPatches.RunOnce();
        }

        /// <summary>Every module's types and data are in (SandBox registered MusicTrack before us: it is a dependency).</summary>
        public override void OnGameInitializationFinished(TaleWorlds.Core.Game game)
        {
            base.OnGameInitializationFinished(game);
            if (!(game.GameType is Campaign)) return;
            Gameplay.SystemGuard.Start(() => Gameplay.Pb.PbMusic.OnGameInitializationFinished());   // PB tavern and hall tracks (pb_music)
            Gameplay.SystemGuard.Start(() => Gameplay.Pb.PbArms.OnGameInitializationFinished());    // guns scaled to the loaded crossbows; the late era's troops (pb_gun_company, pb_late_era)
        }

        protected override void OnGameStart(TaleWorlds.Core.Game game, TaleWorlds.Core.IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            Gameplay.GameplayHost.OnGameStart(game, gameStarterObject);
        }

        protected override void OnSubModuleUnloaded()
        {
            Gameplay.GameplayHost.OnShutdownStep("module unloaded");
            base.OnSubModuleUnloaded();
        }

        /// <summary>A world system made in its own guard: one whose constructor throws is left out (system_guard).</summary>
        private static void Add<T>(Mission mission, System.Func<T> make) where T : MissionBehavior
        {
            T b = Gameplay.SystemGuard.Make(make);
            if (b != null) mission.AddMissionBehavior(b);
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            // Mission.Initialize runs every behaviour's OnBehaviorInitialize BEFORE the sub-modules' OnMissionBehaviorInitialize
            // (Mission.cs, the loop at ~3818), so a behaviour added here never gets it. Run it ourselves, once, for the
            // behaviours of ours added in this call, before native's EarlyStart loop (late_behavior_init).
            int before = mission.MissionBehaviors.Count;
            try { InitializeBehaviors(mission); }
            finally { if (BattleSettings.LateBehaviorInit) Gameplay.SystemGuard.Start(() => LateBehaviorInit(mission, before)); }
        }

        /// <summary>OnBehaviorInitialize for the behaviours of this assembly added during OnMissionBehaviorInitialize: native
        /// only calls it for the ones present before that hook. Each in its own guard; one log line names them.</summary>
        private static void LateBehaviorInit(Mission mission, int before)
        {
            var asm = typeof(SubModule).Assembly;
            var names = new System.Collections.Generic.List<string>();
            int count = mission.MissionBehaviors.Count;
            for (int i = before; i < count; i++)
            {
                MissionBehavior b = mission.MissionBehaviors[i];
                if (b == null) continue;
                System.Type t = b.GetType();
                System.Reflection.MethodInfo m = t.GetMethod("OnBehaviorInitialize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                if (m == null || m.DeclaringType == null || m.DeclaringType.Assembly != asm) continue;
                try { b.OnBehaviorInitialize(); names.Add(t.Name); }
                catch (System.Exception e) { Log.Info($"late behaviour init: {t.Name} threw {e.GetType().Name}: {e.Message}"); }
            }
            if (names.Count > 0) Log.Info($"late behaviour init: OnBehaviorInitialize run for {names.Count} behaviours added in OnMissionBehaviorInitialize ({string.Join(", ", names)})");
        }

        private void InitializeBehaviors(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);
            Gameplay.SystemGuard.Start(() => Gameplay.Combat.CombatMechanics.OnMissionBehaviorInitialize(mission));
            if (Gameplay.Pb.PbArms.GunsOn || BattleSettings.PbBombard) Add(mission, () => new Gameplay.Pb.PbArms.PbShots());   // a gun's bang, smoke and fright; the bombard's shot (R-141)   // new combat mechanics (switches combat_*)
            Gameplay.SystemGuard.Start(() => Gameplay.Combat.AgentLodGuard.OnMissionBehaviorInitialize(mission));   // when an agent's LOD may be forced (spawn grace)
            Gameplay.SystemGuard.Start(() => Gameplay.Combat.BattleLod.OnMissionBehaviorInitialize(mission));   // cheaper distant soldiers in big battles (battle_lod)
            Gameplay.SystemGuard.Start(() => Gameplay.Interiors.RoomsDormant.OnMissionBehaviorInitialize(mission));   // rooms the player isn't in go dormant (rooms_dormant)
            Gameplay.SystemGuard.Start(() => Gameplay.World.GcLowLatency.OnMissionBehaviorInitialize(mission));   // no blocking full GCs in the open world (gc_low_latency)
            Gameplay.SystemGuard.Start(() => Gameplay.Movement.MovementFeel.OnMissionBehaviorInitialize(mission));   // faster movement, sprint (switches move_*)
            // Its recorded blocks point into the previous mission's (freed) navmesh -- unless the open world is still up
            // underneath this mission (a mission opened over it): those blocks are the world's, still live.
            Mission world = Gameplay.Context.OpenWorldCampaignContext.Current?.Mission;
            if (world == null || world == mission || world.MissionEnded) NavmeshImportPatch.Reset();
            SamplingProfiler.OnMissionStart();
            // Open worlds: a battle's deployment boundary is the whole map, and the custom battle's boundary marker view
            // plants a flag every few metres round it (tens of thousands round a 52 km map). Removing them when
            // deployment ends walked the scene's entity set once per flag -- a 30 s freeze on the first frame. They are
            // spaced 1000 km apart before it plants any (its AfterStart has not run yet; removing the view instead left
            // the mission screen calling it).
            // The world systems belong to our open-world scenes (cwe_*), and to the engine tests' custom battles (no
            // campaign: the streamed-world tests stream cells into a stock battle scene). Native campaign missions
            // (conversations, towns, arenas) get none of them.
            bool openWorld = Gameplay.GameplayHost.IsOpenWorld(mission);
            if (!openWorld && AutoTest.Enabled && AutoTestPair.IsBattleHalf)
            {
                // The pair harness' battle half: native's own scene as native renders it -- none of the world systems.
                // (The town half is the next branch: IsNativeHalf here took it too, so its NativeCeiling measurement was
                // never added -- run 20261025_085814 has none.)
                mission.AddMissionBehavior(new AutoTestPair());
                return;
            }
            if (!openWorld && AutoTest.Enabled && AutoTest.Arguments.Contains("nativetown") && Campaign.Current != null)
            {
                mission.AddMissionBehavior(new Gameplay.Tests.NativeCeiling());   // native's own town: frame times
                if (AutoTestPair.IsTownHalf) mission.AddMissionBehavior(new AutoTestPair());   // then the pair shots (native half)
                return;
            }
            if (!openWorld && !(AutoTest.Enabled && Campaign.Current == null))
            {
                return;
            }
            if (openWorld)
            {
                Add(mission, () => new OpenWorldFlee());   // routing men flee locally, no whole-map path search
                foreach (MissionBehavior b in mission.MissionBehaviors.Where(b => b.GetType().Name == "MissionDeploymentBoundaryMarker"))
                {
                    b.GetType().GetField("MarkerInterval")?.SetValue(b, 1.0e6f);
                    Log.Info("open world: deployment boundary markers spaced 1000 km apart");
                }
            }
            Add(mission, () => new Gameplay.World.FrameGovernor());   // first: the frame's streaming headroom and the one anchor
            Add(mission, () => new Gameplay.World.WorldHealth());     // the failure policy and the health line at world open
            if (openWorld && BattleSettings.CompatSasWorld && Gameplay.Compat.SaSBridge.Ready) Add(mission, () => new Gameplay.Compat.SaSWorldLogic());   // compat_sas_world: the sergeant's dawn call
            if (openWorld && BattleSettings.CompatRetinues && Gameplay.Compat.RetinuesCombatCache.Loaded) Add(mission, () => new Gameplay.Compat.RetinuesCombatCacheLogic());   // Retinues told when a fight begins and ends
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Contains("worldtown")) mission.AddMissionBehavior(new Gameplay.Tests.NativeCeiling());   // the ceiling's pair
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Any(a => a == "ringhop" || a.StartsWith("ringhop:"))) mission.AddMissionBehavior(new Gameplay.Tests.RingHop());   // ring demotions
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("standstill:"))) mission.AddMissionBehavior(new Gameplay.Tests.StandStill());   // the player's stand, frame by frame
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("approachshots:"))) mission.AddMissionBehavior(new Gameplay.Tests.ApproachShots());   // shots on a moving approach
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("marginlook:"))) mission.AddMissionBehavior(new Gameplay.Tests.MarginLook());   // the margin swap, before and after
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("occprobe:"))) mission.AddMissionBehavior(new Gameplay.Tests.OccProbe());   // occlusion flicker probe
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Any(a => a.StartsWith("townlevel:"))) mission.AddMissionBehavior(new Gameplay.Tests.TownLevel());   // one node finer than level 10
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Contains("budget")) mission.AddMissionBehavior(new Gameplay.Tests.BudgetProbe());   // a batch's frame and memory cost (tools/perf/batch_cost.ps1)
            Add(mission, () => new CellStreamer());
            if (!(AutoTest.Enabled && AutoTest.Arguments.Contains("noloader"))) Add(mission, () => new NativeSettlementLoader());   // "noloader": the terrain alone (the mini worlds' reading)
            if (openWorld) Add(mission, () => new Gameplay.World.FarShells());
            if (openWorld) Add(mission, () => new Gameplay.World.RiverFlow());   // river planes flow downstream, foam at rapids (river_flow)
            if (openWorld && (!string.IsNullOrEmpty(BattleSettings.WaterSpikePlanes) || !string.IsNullOrEmpty(BattleSettings.WaterSpikeShip))) Add(mission, () => new Gameplay.World.WaterSpike());   // spike R4a (RIVERS_DESIGN 2.4); a ship alone: R-133 river probe (on the water field)
            if (openWorld) Add(mission, () => new Gameplay.World.LightSwitcher());   // torches follow the night (light_switcher)   // each town's and castle's own largest pieces on the skyline (far_shells)
            if (openWorld) Add(mission, () => new Gameplay.World.VineLook());   // our vine bays without the native shine (vine_leaf_matte)
            Gameplay.SystemGuard.Start(() => Gameplay.Interiors.Interiors.Register(mission));   // settlement interiors (tavern, lord's hall, dungeon)
            // disable_behaviors.txt (tests only, e.g. "roads townsfolk"): leave those world systems out of the mission.
            string off = System.IO.File.Exists(System.IO.Path.Combine(ModulePaths.Own, "disable_behaviors.txt"))
                ? System.IO.File.ReadAllText(System.IO.Path.Combine(ModulePaths.Own, "disable_behaviors.txt")) : "";
            if (!off.Contains("roads")) Add(mission, () => new RoadStreamer());
            Add(mission, () => new BakedSiegeNav());   // the world bake's siege-layer faces: off until a siege
            // Headless-made models (RuntimeAssets) placed by the builder; "customassets" in disable_behaviors.txt leaves them out.
            if (!off.Contains("customassets")) Add(mission, () => new Gameplay.World.CustomAssets());
            if (openWorld) Add(mission, () => new Gameplay.World.HearthSmoke());   // smoke over the houses (hearth_smoke)
            if (!off.Contains("waterstream")) Add(mission, () => new Gameplay.World.WaterStreamer());   // water planes near the player only
            if (openWorld && BattleSettings.WaterRibbons) Add(mission, () => new Gameplay.World.WaterRibbons());   // R-50 stage 3: sloped rivers as ribbons (water_ribbons)
            if (openWorld && BattleSettings.ShipLevels && !BattleSettings.WaterFieldQuery) Add(mission, () => new Gameplay.World.ShipLevels());   // ships float on upland water (ship_levels)
            if (openWorld && BattleSettings.DryLandQuery && !BattleSettings.WaterFieldQuery) Add(mission, () => new Gameplay.World.DryLand());   // dry land under the sea level, step 1 (dry_land_query)
            if (openWorld && BattleSettings.WaterFieldQuery && (BattleSettings.WaterDryDraw || BattleSettings.WaterDryProbeOnly)) Add(mission, () => new Gameplay.World.WaterDryDraw());   // OWF V1: no sea drawn over DRY cells (after the field is published)
            if (openWorld && BattleSettings.WaterFieldQuery) Add(mission, () => new Gameplay.World.WaterFieldQuery());   // One Water Field S1: the field loaded, self-tested, published (water_field_query)
            if (!off.Contains("tickgate")) Add(mission, () => new Gameplay.World.TickGate());   // far static roots don't tick their children
            Add(mission, () => new Gameplay.World.StreamFade());
            Add(mission, () => new Gameplay.World.TerrainRing());   // fine heights near the player (terrain_ring)   // streamed roots fade in (fade_seconds; 0 = pop)
            if (openWorld) Add(mission, () => new Gameplay.World.GroundPlates());   // native ground plates as decals (ground_plates_<world>.tsv)
            if (openWorld && BattleSettings.RoadRuts) Add(mission, () => new Gameplay.World.RoadRuts());   // road phase 2: ruts as mesh decals near the player (road_ruts_<world>.tsv)
            if (openWorld) Add(mission, () => new Gameplay.World.FlickerAb());   // flicker A/B keys (Ctrl+Shift+O/P/T/F), stand-in check
            if (BattleSettings.RenderPrepGrain > 0) ParallelGrainPatch.Set(BattleSettings.RenderPrepGrain);   // render prep's per-view entity pass chunk
            if (openWorld && AutoTest.Enabled && AutoTest.Arguments.Contains("campaignprofile")) CampaignTickProfile.Apply(Gameplay.GameplayHost.Harmony);
            if (!off.Contains("flora")) Add(mission, () => new FloraStream());   // native grass around the camera
            if (!off.Contains("townsfolk")) Add(mission, () => new Townsfolk());
            if (off.Length > 0) Log.Info("disabled for this run: " + off.Trim());
            Add(mission, () => new SiegeTransition());
            Add(mission, () => new ReachabilityGuard());
            if (openWorld) Gameplay.GameplayHost.OnOpenWorldMissionBehaviorInitialize(mission);
            if (openWorld) Gameplay.SystemGuard.Start(() => Gameplay.World.PerfAll.Apply());   // every world system's tick in the 10 s log line (perf_all_systems)
            if (openWorld) Gameplay.SystemGuard.Start(() => Gameplay.Sieges.SiegeModule.OnMissionBehaviorInitialize(mission));
            if (openWorld) Gameplay.SystemGuard.Start(() => Gameplay.Naval.NavalWorld.OnMissionBehaviorInitialize(mission));
            if (openWorld) Gameplay.SystemGuard.Start(() => Gameplay.World.WorldAtmosphere.OnMissionBehaviorInitialize(mission));   // sky director, day/night tests   // War Sails ships (opt-in)
            if (AutoTest.Enabled)
            {
                if (AutoTest.Mode == "nativetest")
                {
                    mission.AddMissionBehavior(new AutoTestNative());
                }
                else if (AutoTest.Mode == "roadview" || AutoTest.Mode == "terraincheck")
                {
                    mission.AddMissionBehavior(new AutoTestRoad());
                }
                else if (AutoTest.Mode == "agenttest")
                {
                    mission.AddMissionBehavior(new AutoTestAgents());
                }
                else if (AutoTest.Mode == "living" || AutoTest.Mode == "livingnew")
                {
                    // ("play:<features>" runs Gameplay/Tests/AutoTestPlay instead, from the application tick; "pair:<requests>"
                    // the pair harness' world half.)
                    if (AutoTestPair.IsWorldHalf) mission.AddMissionBehavior(new AutoTestPair());
                    // ("line:..." -- the walk test along a line, in the living world: the custom battle the walktest mode opens
                    // crashed in the flora on a windowed world, 2026-11-07.)
                    else if (AutoTest.Arguments.Any(a => a.StartsWith("line:"))) mission.AddMissionBehavior(new AutoTestWalk());
                    else if (!Gameplay.Tests.AutoTestPlay.Requested) mission.AddMissionBehavior(new AutoTestLiving());
                    // ("pondprobe:x,y,half,w;..." / "pondmarkers:x,y;..." -- the hybrid ponds' probe, beside whichever of the above runs.)
                    if (AutoTest.Arguments.Any(a => a.StartsWith("pondprobe:") || a.StartsWith("pondmarkers:"))) mission.AddMissionBehavior(new AutoTestPondProbe());
                    // ("facecensus": the humans by how the engine holds them on the navmesh, every 2 s, beside whichever runs.)
                    if (AutoTest.Arguments.Contains("facecensus")) mission.AddMissionBehavior(new NavFaceCensus());
                }
                else if (AutoTest.Mode == "siegetest")
                {
                    mission.AddMissionBehavior(new AutoTestSiege());
                }
                else if (AutoTest.Mode == "walktest")
                {
                    mission.AddMissionBehavior(new AutoTestWalk());
                }
                else if (AutoTest.Mode == "explore" || AutoTest.Mode == "explorenative")
                {
                    mission.AddMissionBehavior(new ExploreMission());
                }
                else if (AutoTest.Mode == "town")
                {
                    mission.AddMissionBehavior(new AutoTestTown());
                }
                else if (AutoTest.Mode == "playnew" || AutoTest.Mode == "livingplay")
                {
                    // Free play (explore.ps1 -New / -Living): no test behaviour. Its launch flag is only deleted after
                    // OpenWorldMission returns, so it is still there now -- the engine test below teleported the
                    // player and quit the game.
                }
                else
                {
                    mission.AddMissionBehavior(new AutoTestMission());
                }
            }
        }
    }
}
