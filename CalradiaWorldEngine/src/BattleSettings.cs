using System;
using System.Collections.Generic;
using System.IO;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Player-facing battle settings, from battle_settings.txt in the module folder ("key=value" lines, '#' comments):
    ///   battle_size=2000   most soldiers on the field at once, both sides together (the rest of a bigger army comes up
    ///                      as men fall). 2000 runs at 30+ fps on a 32 GB machine; raise it on stronger hardware --
    ///                      10000 is tested. Above the engine's 2040-agent limit the native agent pools are re-laid out
    ///                      for it at start-up (NativePatcher), so the change takes a game restart.
    ///   spawn_budget_ms=4  milliseconds a frame spent bringing men onto the field (more = armies form up faster).
    ///   battle_engine_patches=1  our engine patches (memory pools, terrain lists, navmesh imports, ...); 0 = none.
    ///   battle_fidelity_trades=0 the three battle-speed trades of XmlPoolPatch.BattlePatches (0 = the engine's own behaviour).
    ///   grass_far_distance=0     metres where grass thins to its sparsest (FloraPatch); 0 = the engine's own bands.
    /// </summary>
    internal static class BattleSettings
    {
        private const int DefaultBattleSize = 2000;
        private static Dictionary<string, string> _values;

        public static int BattleSize => Math.Max(20, Int("battle_size", DefaultBattleSize));
        /// <summary>Cheaper distant soldiers (Gameplay/Combat/BattleLod): in a mission of more than battle_lod_min_agents
        /// agents, a soldier beyond battle_lod_far metres from the camera is drawn at his coarsest LOD (back to full within
        /// battle_lod_near) and our combat sampling visits him one round in three. Everyone still fights.</summary>
        public static bool BattleLod => Int("battle_lod", 0) != 0;
        public static int BattleLodMinAgents => Math.Max(50, Int("battle_lod_min_agents", 1200));
        /// <summary>The same in the open world (its walking parties, townsfolk and caravans): from this many agents; 0 = never.</summary>
        public static int BattleLodWorldMinAgents => Int("battle_lod_world_min_agents", 0) <= 0 ? int.MaxValue : Int("battle_lod_world_min_agents", 0);
        public static float BattleLodFar => Math.Max(40f, Float("battle_lod_far", 160f));
        /// <summary>A streamed settlement's siege / occupied swap spawns only the rows its pieces lack (NativeSettlementLoader.InPieces); 0 (default) = every row of the new state.</summary>
        public static bool SiegeRowsSkipStreamed => Int("siege_rows_skip_streamed", 1) != 0;
        /// <summary>scratch_skip_oninit (default 0, off): a piece read into the loader's scratch scene runs no script OnInit -- the
        /// world copy (CopyFrom createScripts) runs the one OnInit each entity gets, as native does for a scene it loads. The scratch
        /// instances are thrown away (PurgeMissionObjects, the scratch drop); their OnInit was duplicate work: 27 % of R1H's piece-read
        /// samples, DestructableComponent's physics preload twice per piece among it (ENGINE_PIECE_LOADS step 2A).</summary>
        public static bool ScratchSkipOnInit => Int("scratch_skip_oninit", 1) != 0;
        /// <summary>A diagnostic (no behaviour change): the scratch drop's time in the engine's managed tick lists, per drop and per holder
        /// (Gameplay/Patches/ScriptListTrace).</summary>
        public static bool ScriptListTrace => Int("script_list_trace", 0) != 0;
        /// <summary>1 = Scene.Read keeps its xml pool (512 MB) and script-pass list pool (64 MB) for the next read instead of a
        /// VirtualAlloc / VirtualFree pair each per read (ReadPoolReuse; engine 6aeb01c6 only).</summary>
        public static bool ReadPoolReuse => Int("read_pool_reuse", 1) != 0;
        /// <summary>1 = the patch groups that touch agents, missions and animations (the Agent guards, the probes, the worker
        /// marshal, the formation fast paths, sieges, battle sites, SystemGuard's mission systems) are applied once, at the first
        /// OnAfterGameInitializationFinished, not at OnSubModuleLoad; and the static ActionIndexCache reads at load are gone.
        /// Patching at load can run native ActionIndexCache's type initialiser before the engine has its actions: every native
        /// action stays -1 for the session and characters lie sideways in the bind pose in character creation and the
        /// inventory (HOTFIX row 51). Owner: row51-anim-cache. Proven 2026-11-21: one-DLL pair on 20261121_164210
        /// (cache 4211, upright) / off 20261121_164428 (cache -1, sideways). Shipped on.</summary>
        public static bool DeferAnimPatches => Int("defer_anim_patches", 1) != 0;
        /// <summary>1 = the scratch scene's drop skips Mission.OnMissionObjectRemoved's two list scans for its (already purged)
        /// mission objects (Gameplay/Patches/ScratchUnlist): the same false, without walking every mission object of the world.</summary>
        public static bool ScratchDropSkipUnlist => Int("scratch_drop_skip_unlist", 1) != 0;
        /// <summary>A diagnostic (no behaviour change): a Campaign.Tick over this many ms logs its parts, the periodic signals that fired, its top
        /// event listeners and the GCs in it; every finished map event logs one line whatever its cost (Gameplay/Patches/CampaignTrace); 0 = off.</summary>
        public static float CampaignTraceMs => Math.Max(0f, Float("campaign_trace_ms", 0f));
        /// <summary>save_trace (default 0; diagnostic): each save logs its split -- the parts, the GCs and bytes inside it, the dearest SyncData.</summary>
        public static bool SaveTrace => Int("save_trace", 0) != 0;
        /// <summary>autosave_wait_menus_s (default 0 = today; light-4, D064): a due autosave is made only under an open wait menu (resting,
        /// waiting in town), not the frame the player gets control back; after this many real seconds without one it falls back to that
        /// frame (Gameplay/Save/AutoSaveMoment). Runs 20261124_212423 / _213543 (shipped 600).</summary>
        public static float AutoSaveWaitMenusS => Math.Max(0f, Float("autosave_wait_menus_s", 600f));
        /// <summary>autosave_calm_late_s (D087; owner things-todo-wild, 2026-11-30): a due autosave that no wait menu, menu, talk or
        /// screen came for is made at a calm frame of the open world (no fight, encounter, menu, talk or open field of bodies): the
        /// frame the field of bodies is brought in, or any calm frame once it has been due this many real seconds (Save/AutoSaveMoment
        /// .NowOrCalm). The audit saw 20-30 minutes of valley play with no save: the one try found the loot field open and was refused.
        /// 0 = off. The vc13 value is 900 (15 minutes). Proof: a ride-and-fight word with no menu logs "made at a calm frame".</summary>
        public static float AutoSaveCalmLateS => Math.Max(0f, Float("autosave_calm_late_s", 900f));
        /// <summary>prt_vis_per_frame (default 0 = native's 64): probes whose visibility the engine renders a frame after a grid loads
        /// (Gameplay/World/PrtVisPacing; the first world frames' GPU load after the shader pack's restore).</summary>
        public static int PrtVisPerFrame => Math.Max(0, Int("prt_vis_per_frame", 0));
        /// <summary>1 = at mission start (under the loading screen) the campaign's battle-end code is compiled ahead: MapEvent / MapEventSide /
        /// MapEventManager and what they call, down battle_warmup_depth levels, with the listeners of every campaign event they raise
        /// (Gameplay/Patches/BattleWarmup). JIT only: nothing runs, so the same handlers, order and outcome. 0 = compiled at first use (vanilla).</summary>
        public static int BattleWarmup => Int("battle_warmup", 1);
        public static int BattleWarmupDepth => Math.Max(1, Int("battle_warmup_depth", 6));
        public static int BattleWarmupCap => Math.Max(100, Int("battle_warmup_cap", 20000));
        /// <summary>1 = the frontier forts' first garrisoning (FrontierBehavior's first hour in the world) runs at mission start under the loading
        /// screen instead (the same forts, the same parties, less than a campaign hour earlier). 0 = in the first hourly tick.</summary>
        public static bool FrontierFortsAtLoad => Int("frontier_forts_at_load", 1) != 0;
        /// <summary>1 = in a game, script components skip their holder's editor tick list (only TickComponentsEditor reads it, an
        /// editor call; nothing flushes it in a game, so every script removal scanned ~20k waiting adds): Gameplay/Patches/EditorListSkip.</summary>
        public static bool EditorListSkip => Int("editor_list_skip", 1) != 0;
        /// <summary>PhysX's step rate in Hz while the player's own fight is on; 0 (default) = the configured rate always (OpenWorldBattles.BattlePhysicsRate).</summary>
        public static float BattlePhysicsHz => Math.Max(0f, Math.Min(120f, Float("battle_physics_hz", 0f)));
        public static float BattleLodNear => Math.Max(20f, Float("battle_lod_near", 90f));
        /// <summary>Cheaper distant soldiers by gameplay means (Gameplay/Combat/CombatFarAI): in a mission of at least
        /// battle_ai_far_min_agents agents, an AI man beyond battle_ai_far_m metres from the camera re-plans (native's four AI
        /// check intervals) battle_ai_far_factor times less often, back to native within battle_ai_near_m. Everyone still
        /// fights at full skill.</summary>
        public static bool BattleAiFar => Int("battle_ai_far", 1) != 0;
        public static int BattleAiFarMinAgents => Math.Max(50, Int("battle_ai_far_min_agents", 800));
        public static float BattleAiFarM => Math.Max(40f, Float("battle_ai_far_m", 120f));
        public static float BattleAiNearM => Math.Max(20f, Math.Min(BattleAiFarM - 10f, Float("battle_ai_near_m", 90f)));
        public static float BattleAiFarFactor => Math.Max(1f, Math.Min(4f, Float("battle_ai_far_factor", 2f)));
        public static float SpawnBudgetMs => Math.Max(0.5f, Int("spawn_budget_ms", 4));
        public static bool EnginePatches => Int("battle_engine_patches", 1) != 0;
        /// <summary>The three battle-speed trades in XmlPoolPatch.BattlePatches: crowd contact solver 3 passes instead of 9-10,
        /// at most 2 physics substeps a frame, AI not remounting loose horses. 0 (default since 2026-11-08) = the engine's own
        /// behaviour. The user: "I don't want to lose any functionality to make fps better. Like battles should work as expected
        /// with collisions" (chose "restore all three"). 1 = the old trades, only with battle_engine_patches on.</summary>
        public static bool BattleFidelityTrades => Int("battle_fidelity_trades", 0) != 0;
        /// <summary>Where the main thread and the engine's job threads run on a hybrid CPU (Gameplay/Battle/CorePlacement, G3 2026-11-08):
        /// 0 = as the engine and Windows place them (default; the job threads and the P-core set are still logged once a mission);
        /// 1 = an ideal processor on a P-core each (a hint); 2 = the P-cores as their affinity mask. Scheduling only.
        /// Priced 2026-11-08 (fixedfight, mode 2): 2x500 49.3 ms vs 51.9 off, 2x1000 56.0 vs 54.6 -- within noise; stays 0.</summary>
        public static int BattleCorePlacement => Int("battle_core_placement", 0);
        /// <summary>A static PhysX actor's setGlobalPose is skipped when it would store the pose it already has (Gameplay/Battle/
        /// PhysxPoseSkip, G3 2026-11-08): each such call made ABP merge all 1.1 M static boxes that frame. 0 = off (default).
        /// Set at mission start; the same poses are stored.</summary>
        public static bool PhysxStaticPoseSkip => Int("physx_static_pose_skip", 1) != 0;
        /// <summary>Windmill fans and floating buckets (native WindMill / WaveFloater, with static bodies) park their stepped-world
        /// bodies while nothing that can touch them (agents, missiles, siege weapons, PhysX dynamics) is within
        /// physx_park_movers_m; they keep turning and bobbing (Gameplay/Battle/MoverBodies, G3 2026-11-08). 0 = off (default).</summary>
        public static bool PhysxParkMovers => Int("physx_park_movers", 1) != 0;
        public static float PhysxParkMoversM => Math.Max(50f, Float("physx_park_movers_m", 300f));
        /// <summary>Every stepped-world static that nothing simulated can reach (agents, missiles, siege weapons, PhysX dynamics
        /// beyond 1.15 x physx_park_far_statics_m + a cell) has simulation disabled: no broadphase box, still in the scene queries;
        /// unparked as reach comes within the radius (Gameplay/Battle/FarStaticParking, G3 phase 1, 2026-11-09). ABP then merges
        /// a few thousand boxes instead of 1.1 M. Guarded: the world lock, liveness and flag checks, the engine's flag changes win.
        /// 0 = off (default).</summary>
        public static bool PhysxParkFarStatics => Int("physx_park_far_statics", 1) != 0;
        public static float PhysxParkFarStaticsM => Math.Max(100f, Float("physx_park_far_statics_m", 300f));
        /// <summary>physx_park_far_statics' liveness checks trust PhysX's own pool slabs (PhysxPools) before VirtualQuery (default 1).</summary>
        public static bool PhysxParkFarStaticsPools => Int("physx_park_far_statics_pools", 1) != 0;
        public static int GrassFarDistance => Int("grass_far_distance", 0);
        public static bool DayNight => Int("day_night", 1) != 0;

        // Day/night and seasons (Gameplay/World, tools/re/DAYNIGHT_SEASONS.md). On by default after spikes S0/S1
        // (2026-10-15): the director (solar sun, moon, forced copy with masking, night darkening, stealth light) and gameplay
        // night by the sun with the bandit rescale. Still off until their spikes: envmap far/follow/refresh, static shadows,
        // season path, pole star.
        /// <summary>The AtmosphereDirector owns the sky (solar sun, light-level curves, forced render copy, night darkness,
        /// moon, weather and season hooks) instead of CampaignTicker's curve-only day/night.</summary>
        public static bool AtmosphereDirector => Int("atmo_director", 1) != 0;
        /// <summary>After the version is put back, force the render copy (scene+0x3AA0 = -1) so the renderer sees the new
        /// values (DAYNIGHT_SEASONS correction 1). On whenever the director runs.</summary>
        public static bool AtmosphereForcedCopy => Int("atmo_forced_copy", 0) != 0;
        /// <summary>Live dirty bits kept set before each forced copy (not redone): 0x18 = skybox rebuild and weather
        /// recreate.</summary>
        public static int AtmosphereKeepBits => Int("atmo_keep_bits", 0x18);
        public static float SunLatitude => Float("sun_latitude", 46f);
        /// <summary>sun_clock_offset (1, D163, S2 12-02; ON: playeye pair 20261202_120621 off / 20261202_190404 on): the campaign clock is a 46 N town's civil time, sun time
        /// + 0.33 h (midwinter) .. 1.33 h (midsummer), smoothly (Logic/SunClockRules). Summer 1's 19:00 is golden hour (14 deg) instead of
        /// sunset (2 deg); the gameplay night (CampaignNight) moves with it. 0: the clock is sun time.</summary>
        public static bool SunClockOffset => Int("sun_clock_offset", 1) != 0;
        /// <summary>The sun direction moves in steps of this many degrees (shadows still between steps).</summary>
        public static float SunStepDegrees => Math.Max(0f, Float("sun_step", 0.05f));
        /// <summary>The sky's hour moves every frame, carried on at the campaign's own rate from its last tick (never past
        /// one tick interval, never backwards), instead of in campaign-tick steps (~12 Hz in play): the sun and the cloud
        /// shadows cast along it glide rather than stutter.</summary>
        public static bool SunSmoothHour => Int("sun_smooth_hour", 1) != 0;
        /// <summary>Night darker than native (exposure cap, sky, ambient) by the sun's depth below the horizon.</summary>
        public static bool NightDarkness => Int("night_dark", 1) != 0;
        /// <summary>Stealth sight (AlarmedBehaviorGroup) uses the director's sun and moon light instead of the 02-22 switch.</summary>
        public static bool NightStealth => Int("night_stealth", 1) != 0;
        public static bool Moon => Int("moon", 1) != 0;
        /// <summary>Gameplay night (party speed, spotting, bandits, hideouts, shops, stealth, night stats) follows the real
        /// sun: dark below civil twilight, instead of Native's 22:00-02:00 (Gameplay/World/CampaignNight).</summary>
        public static bool NightFollowsSun => Int("night_follows_sun", 1) != 0;
        /// <summary>With night_follows_sun: bandits' nightly spawn ratio x 4 h / tonight's length, so longer nights spawn
        /// Native's daily total (Gameplay/World/NightBandits).</summary>
        public static bool NightBanditRescale => Int("night_bandit_rescale", 1) != 0;
        public static bool PoleStar => Int("pole_star", 1) != 0;
        /// <summary>A material for the pole-star sprite (empty = default material, additive, lens-flare star texture).</summary>
        public static string PoleStarMaterial
        {
            get
            {
                Load();
                return _values.TryGetValue("pole_star_material", out string v) ? v.Trim() : "";
            }
        }
        /// <summary>The culture's interpolated atmosphere (semicloudy_&lt;culture&gt;, and the weather files by the campaign's
        /// WeatherEvent) instead of campaign_map, blended by the cultures of the settlements around the player
        /// (Gameplay/World/CultureAtmospheres; needs the name patch at 0x62B8D1).</summary>
        public static bool CultureAtmospheres => Int("atmo_cultures", 1) != 0;
        /// <summary>Metres: a settlement's culture pull falls to 1/e this far beyond its outer ring (borders blend over 1-2 km).</summary>
        /// <summary>A skybox texture change (a curve keyframe crossed) is hidden in a sky-brightness dip: down to skybox_fade_dip
        /// over half this many seconds, the texture swapped at the bottom, back up over the other half (0 = the hard cut).</summary>
        public static float SkyboxFadeSeconds => Math.Max(0f, Float("skybox_fade_s", 20f));
        /// <summary>A skybox swap (and its brightness dip) only when the texture name changes: culture borders and curve keys
        /// that keep the same skybox do nothing.</summary>
        public static bool SkyboxSwapByName => Int("skybox_swap_by_name", 1) != 0;
        public static float SkyboxFadeDip => Math.Min(1f, Math.Max(0f, Float("skybox_fade_dip", 0.35f)));
        public static float AtmosphereBlendMetres => Float("atmo_blend_m", 1500f);
        /// <summary>Native's rule for the culture file: inside a settlement's ring only, fading to semicloudy_field_battle
        /// over atmo_native_fade_m outside it (CultureAtmospheres.NativeRuleWeights); 0 = the regional blend (atmo_blend_m).</summary>
        public static bool AtmoNativeRule => Int("atmo_native_rule", 1) != 0;
        /// <summary>The daytime environment multiplier (ambient and image light). 1, as native's own town block has it (v4
        /// .atmo dumps, 2026-10-26): the engine does not apply the campaign's AmbientInfo.EnvironmentMultiplier (0.5) in a
        /// mission, it loads a TOD_photo preset (tools/re/NATIVE_MISSION_ATMOSPHERE.md). Kept as a lever.</summary>
        public static float AtmoDayEnvironment => Float("atmo_day_environment", 1f);
        /// <summary>The environment multiplier inside a settlement's ring (eased by its ring blend): it stands in for native's
        /// baked probe occlusion, which our world lacks (the envmap ambient fills every town shadow). 1 = off, as before.
        /// Value set by the pairs after build 50.</summary>
        public static float AtmoTownEnvironment => Float("atmo_town_environment", 1f);
        /// <summary>The ambient floor (g_minimum_ambient, block+0xA8) scaled after each curve evaluation. 1 = as the curves and
        /// presets give it. A diagnostic lever for the town shadow fill (with atmo_town_environment).</summary>
        public static float AtmoMinAmbientScale => Float("atmo_min_ambient_scale", 1f);
        /// <summary>Diagnostic, 0 = off: when the atmosphere director's frame passes this many ms, one log line with each
        /// step's ms (AtmosphereDirector.Mark; up to 200 lines a session). For G3's 39 ms director frame (fcfship, 11-12).</summary>
        public static float AtmoSlowFrameMs => Float("atmo_slow_frame_ms", 0f);
        /// <summary>A settlement's own baked probe grid (the builder's --prt-pilot prt_data.bin) loaded in the open world through
        /// the engine's own reload once the scene has loaded; 0 = none loaded (the build sets gi_data_exists false), the
        /// pilot-less look exactly (Gameplay/World/BakedGi). Off until the Sargot pilot's pairs.</summary>
        public static bool BakedGi => Int("baked_gi", 1) != 0;
        /// <summary>R-121 light (the light lane), live: a grid the engine loaded itself at scene load (a world whose scene lacks
        /// gi_data_exists=false) takes prt_pilot.txt's multiplier and fallback, as our own load sets them, instead of the
        /// scene's (0.70 on the 11-22 window worlds). 0: as the engine loaded it. A test and repair lever for window worlds
        /// built before window_light.py's fix (2fc997d7); no effect on a world our load lights. Not yet run in a game.</summary>
        public static bool BakedGiPilot => Int("baked_gi_pilot", 1) != 0;
        /// <summary>R-121 light, live, a test lever: the scene's prt_multiplier held at this value (0 = the grid's own; 0.7 = the
        /// dimmed light of the 2026-11-22 window worlds, for a same-load before / after). Not a feature.</summary>
        public static float BakedGiMultiplier => Float("baked_gi_multiplier", 0f);
        /// <summary>terrain_lod_stride (1): with node_cap.txt, the terrain LOD pass's per-node arrays index by the real grid width (NodeCapPatch); 0 = the engine's y*16+x.</summary>
        public static bool TerrainLodStride => Int("terrain_lod_stride", 1) != 0;
        /// <summary>15a (S5 12-01): the terrain LOD pass and balance write a node's draw scale 2^(10 - level) as a float
        /// (TerrainLodScalePatch): right above level 10 (terrain_ring_town_level=12 drew see-through), the same up to 10. Read once at
        /// load. 0 (default): the engine's own.</summary>
        public static bool TerrainLodFineScale => Int("terrain_lod_fine_scale", 0) != 0;

        /// <summary>terrain_list_padding (1): TerrainPalettes fills a texture list up to its next power of two from the world's "fill" lines, so 0x450800 leaves it one list and every season ends on the same counts; 0 = the engine's counts.</summary>
        public static bool TerrainListPadding => Int("terrain_list_padding", 1) != 0;
        /// <summary>The probe grid as a window following the camera, needing baked_gi=1 and prt_window.bin (Gameplay/World/PrtWindow,
        /// LIGHTING_OWN_BAKER.md step 2). 0 = nothing runs; off in a load, the engine's own grid comes back. Its parts:
        /// the sky colours by hour; the sun's bounce recomputed.</summary>
        public static bool LightWindow => Int("light_window", 1) != 0;
        public static bool LightWindowSky => Int("light_window_sky", 1) != 0;
        /// <summary>Frames after a light-window swap before the swapped-out buffers are released (0 = in the swap, as before). The
        /// grid the shader reads is the same either way; R1_HITCHES: 8 of ~121 swaps a ride followed by a frame over 100 ms.</summary>
        public static int LightWindowReleaseAfter => Math.Max(0, Int("light_window_release_after", 0));
        public static bool LightWindowSun => Int("light_window_sun", 1) != 0;
        /// <summary>The light window's open-sky slot (colour slot 0: what every pixel beyond the window, or in a cell with no probe near
        /// it, is lit by) with its four sideways faces at this per cent, sky visibility and bounce alike (PrtWindow.ProbeFile.Colours);
        /// 0 = as built (100). That slot sees the sky like open ground (sideways w 0.39-0.48) and gives a wall ~86 luma at 13:00 where
        /// native Sargot's own probes give a median 57 (w 0.24): far castles and towns beyond ~256 m read pale and flat (look-qa D010).
        /// A test lever (light-2): up faces, the window's probes and the tiles are untouched.</summary>
        public static int LightOpenSidePct => Math.Max(0, Math.Min(100, Int("light_open_side_pct", 0)));
        /// <summary>Indoors (an indoor room's lighting on, a probe grid loaded) the grid in use -- ours or the engine's, both outdoor
        /// light -- is kept aside and a one-probe grid put in whose every direction is the room's fog_ambient_color x
        /// light_window_indoor_ambient, no sky; it goes back at the door. 0 = the outdoor grid lights the room (S5's sweep
        /// 20261107_151833: Sargot's tavern, hall and dungeon white, 2-3x 11-04's brightness).</summary>
        public static bool LightWindowIndoor => Int("light_window_indoor", 1) != 0;
        /// <summary>Frames longer than this (ms) get a "long frame" log line: GCs in it and the world systems' time (LivingWorld).
        /// The route tests (ridetour, battleframes) set 100 for the hitch breakdown.</summary>
        public static float LongFrameMs => Math.Max(50f, Float("long_frame_ms", 300f));
        /// <summary>The room's ambient multiplier: 0 (the user, 2026-11-07, on run 20261107_165415's x0 shots: "Ambient 0 looks great") = the rooms
        /// lit by their own torches, candles and windows only; 1 = x1 of the room's fog_ambient_color.</summary>
        public static float LightWindowIndoorAmbient => Math.Max(0f, Float("light_window_indoor_ambient", 0f));
        /// <summary>Probes baked in play round the camera, on top of light_window (Gameplay/World/ProbeTiles): needs prt_proxies_scene.bin.
        /// The chance a ray passes a tree card, per mille (fitted at bandit_forest_sv, to judge by eye on the world's trees); the bounce's
        /// flat albedo, per mille (the calibration's fitted scale for sideways and down). 0 = nothing runs.</summary>
        public static bool LightTiles => Int("light_tiles", 1) != 0;
        /// <summary>Native's own baked probes for every settlement, read as tiles from prt_native_scene.bin (tools/world/prt_native_store.py);
        /// needs light_tiles. 0 = Sargot's only.</summary>
        public static bool LightNativeProbes => Int("light_native_probes", 1) != 0;
        /// <summary>A tile whose cell columns are at least this % held by native probes isn't baked. 0 = every tile bakes.</summary>
        public static int LightTileSkipNative => Int("light_tile_skip_native", 0);
        /// <summary>Seconds of travel the tile queue looks ahead of the camera, at most 120 m; 0 = nearest the camera first.</summary>
        public static float LightTileLead => Int("light_tile_lead", 8);
        /// <summary>A bake's most triangles: over it, the props in the tile's margin that look smallest from the tile are left out
        /// (a dense town's 5.5 million took 27 s). 0 = no cap.</summary>
        public static int LightTileTriangles => Int("light_tile_triangles", 1000000);
        /// <summary>Proxies of over 2000 triangles (houses, walls, ships) clustered at load to this many cm: shade at 4 m probe spacing
        /// keeps no finer detail. 0 = as built.</summary>
        public static float LightProxyClusterM => Int("light_proxy_cluster_cm", 50) / 100f;
        /// <summary>1: a swap's buffers are filled on a worker and made a frame apart. 0: filled and made in one tick.</summary>
        public static bool LightWindowFillWorker => Int("light_window_fill_worker", 1) != 0;
        public static float LightTileCanopyPass => Int("light_tile_canopy_pass", 975) / 1000f;
        public static float LightTileAlbedo => Int("light_tile_albedo", 280) / 1000f;
        /// <summary>light_tile_fill (0): a baked probe also takes the other 7 cells of its 2 x 2 x 2 block in the window's cell buffer
        /// (cells nobody else holds). The tiles stand one probe in every second cell along x, y and z, and the shader reads the 8 cells
        /// round a pixel, so it found one probe and took it whole: no interpolation (light steps at the layers' heights) and, where
        /// that one probe is behind the surface or near the ground, a dark wall (prt_functions.rsh: its n.l weight is normalised
        /// away when it is the only one). With the blocks filled it reads up to 8 probes and weighs them as it weighs native's
        /// (trilinear x n.l). No new bake and no new memory; native's probes keep their cells. 0 = one cell a probe.</summary>
        public static bool LightTileFill => Int("light_tile_fill", 1) != 0;
        /// <summary>The window grid's experiments (Gameplay/World/LightTest, LIGHTING_OWN_BAKER.md E2, E3), run on a loaded grid
        /// when the value changes. 0 = nothing runs.</summary>
        public static int LightTestBoxCells => Int("light_test_box_cells", 0);
        public static int LightTestStepCells => Int("light_test_step_cells", 0);
        public static int LightTestFlat => Int("light_test_flat", 0);
        public static int LightTestCreateMb => Int("light_test_create_mb", 0);
        /// <summary>E1b, the probes' sky colours: log them; hold the brightest seen. 0 = nothing runs.</summary>
        public static int LightTestSkyLog => Int("light_test_sky_log", 0);
        /// <summary>E3b: step this many cells and back every 6 s, for a step's frames with no shot near them. 0 = nothing runs.</summary>
        public static int LightTestStepCycle => Int("light_test_step_cycle", 0);
        public static int LightTestSkyHold => Int("light_test_sky_hold", 0);
        /// <summary>The sky as native's missions show it: the TOD_photo preset native's chooser picks for the hour, eased
        /// across hours, instead of the culture curves (Gameplay/World/PhotoAtmosphere; our clock's sun, the weather files
        /// and the night unchanged). Off until the v5 pairs decide (coordinator, 2026-10-26).</summary>
        public static bool AtmoPhotoPresets => Int("atmo_photo_presets", 1) != 0;
        /// <summary>Under the photo presets: the shader's fog thins with absolute height (atmosphere_functions.rsh
        /// compute_volumetric_fog_amount: exp(-falloff * (camera z - offset))). Native's scenes sit at z 300-390 and our world
        /// at 50-240, so the same preset is up to twice as thick here. This much is taken off the falloff offset; 0 = as written.</summary>
        public static float AtmoFogHeightM => Float("atmo_fog_height_m", 250f);
        /// <summary>The sun's height above the horizon softened to A tanh(e / A) degrees, A = this (WorldClock.Cap; 0 = the
        /// clock's solar height). Native's town presets light noon with a ~43-degree sun, ours stood at 58 in summer (LOOK_DEFECTS
        /// L1a, the flat noon); 55 gives native's 43 / 36 / 12 at 13 / 9 / 18 h at Sargot. Owner: light-2. Off until its pair.</summary>
        public static float AtmoSunHeightCapDeg => Float("atmo_sun_height_cap_deg", 0f);
        /// <summary>The photo presets' fog_density and scatter_strength are tuned for a native scene's short views; these
        /// scale them for the world's long ones (PhotoAtmosphere.FillHourValues). 1 = native's.</summary>
        public static float AtmoPhotoFogScale => Float("atmo_photo_fog_scale", 0.5f);
        public static float AtmoPhotoScatterScale => Float("atmo_photo_scatter_scale", 0.5f);
        /// <summary>The presets' fog_scatter scaled: fully fogged ground takes the sky's bright colour at native's 0.86, which
        /// shows as a white line at the world's far horizon; lower leans to the preset's darker fog_color. 1 = native's.</summary>
        public static float AtmoPhotoFogScatterScale => Float("atmo_photo_fog_scatter_scale", 1f);
        /// <summary>The presets' fog_color scaled. The white line at the far horizon is fully fogged ground about 25 levels brighter
        /// than the skybox just above it (H1, J1); fog_scatter 0.43 didn't move it, so the fog colour is the next lever. 1 = native's.</summary>
        public static float AtmoPhotoFogColorScale => Float("atmo_photo_fog_color_scale", 1f);
        /// <summary>The presets' skybox_distance replaced, in m (0 = the preset's, 4500 at 9:00): the distance the sky is fogged at
        /// (PhotoAtmosphere.FillHourValues). Ground fogged out to the far plane comes out lighter than a sky fogged at 4.5 km.</summary>
        public static float AtmoPhotoSkyboxDistance => Float("atmo_photo_skybox_distance", 9000f);
        /// <summary>A skybox swap always reaches the renderer (AtmosphereDirector): off, it lands only on a curve evaluation's frame.</summary>
        public static bool SkyboxSwapSure => Int("skybox_swap_sure", 1) != 0;
        /// <summary>A sky panorama of our own on the skybox (Gameplay/World/OwnSky.cs, tools/design/OWN_SKY.md): 0 = native's,
        /// 1 = procedural (made at load), 2 = sky_own_file (a DDS in RuntimeAssets/sky), 4 = the game's texture sky_own_name.</summary>
        public static int SkyOwn => Int("sky_own", 5);
        /// <summary>The shader hooks' route, read once a session (SkyShaderHook.Shared): 0 (default) = the own sky's own hooks as
        /// before (SkyShaderHookV1, SkyCreateHookV1); 1 = the shared hooks (ShaderCompileHook, ShaderCreateFail), the sky one entry
        /// and one target among others (R-133's river shader). Another entry may register only with 1.</summary>
        public static bool ShaderHooksShared => Int("shader_hooks_shared", 1) != 0;
        public static string SkyOwnFile => Str("sky_own_file", "cwe_sky_noon.dds");
        public static string SkyOwnName => Str("sky_own_name", "goegap_4k");
        /// <summary>360 (equirectangular, native's type 1) or dome (native's type 0: the upper hemisphere fills the texture).</summary>
        public static string SkyOwnLayout => Str("sky_own_layout", "360");
        public static float SkyOwnGain => Math.Max(0f, Float("sky_own_gain", 1f));
        public static bool SkyOwnSrgb => Int("sky_own_srgb", 0) != 0;
        public static float SkyOwnCover => Math.Max(0f, Math.Min(1f, Float("sky_own_cover", 0.45f)));
        public static int SkyOwnWidth => Math.Max(256, Math.Min(8192, Int("sky_own_width", 2048)));
        /// <summary>Refresh the environment probe after our sky goes on or off (its reflections and ambient see the skybox).</summary>
        public static bool SkyOwnEnvmap => Int("sky_own_envmap", 1) != 0;
        /// <summary>Turn the panorama every frame so its own sun (made at the live sun, or the DDS's sidecar sun_angle_deg)
        /// stands under the engine's disc as the sun moves.</summary>
        public static bool SkyOwnFollowSun => Int("sky_own_follow_sun", 1) != 0;
        /// <summary>More skybox shader flags on our material, comma-separated (route A's runtime-compile test, OWN_SKY.md).</summary>
        public static string SkyOwnFlags => Str("sky_own_flags", "");
        /// <summary>sky_own=5 with the vanilla pack present (SkyCreateHook): the pack's skybox use_cubemap + use_360_panaroma
        /// pixel shader as "size:dxbc checksum" (';' between several), failed once so the engine compiles ours; its input
        /// signature as a second check (empty = size and checksum only); how long the hook may stay armed without a match.</summary>
        /// The default is v1.5.6's pack (Shaders\D3D11\compressed_shader_cache.sack, 1,568,068,268 B): the blob at offset
        /// 1,290,019,792, byte-equal to native skybox.rs (USE_CUBEMAP + USE_360_PANAROMA, the engine's defines) compiled with
        /// the game's d3dcompiler_47 and stripped as the pack is (2026-11-12, scratchpad look/skybox_match.py).
        /// v1.5.7 (Native 6af2ff4c): its pack (1,568,268,676 B), the blob at offset 1,289,891,708 is the same shader (same size and checksum), so the one value serves both builds.
        public static string SkyOwnPackPs => Str("sky_own_pack_ps", "5032:d2dce717a22c94032e035b6903e567c6");
        public static string SkyOwnPackPsSig => Str("sky_own_pack_ps_sig", "SV_POSITION0,COLOR0,TEXCOORD0,TEXCOORD1,TEXCOORD2");
        public static int SkyOwnArmMs => Math.Max(1000, Math.Min(120000, Int("sky_own_arm_ms", 20000)));
        /// <summary>sky_own=5: the loading screen stays up until our sky's compiles have landed (OwnSkyLoadGate, a mission
        /// view whose IsReady holds MissionScreen's countdown), so the ~0.7 s compiles fall in the load, never in play. 0 = off.</summary>
        public static bool SkyOwnGate => Int("sky_own_gate", 1) != 0;
        /// <summary>The gate lets the loading screen go after this many seconds whatever happened (logged).</summary>
        public static float SkyOwnGateSeconds => Math.Max(5f, Math.Min(60f, Float("sky_own_gate_s", 30f)));
        /// <summary>load_hold (things-todo-wild, 2026-11-27; the audit's popin 2 / gap4_first_launch 3, sev 1): the world's loading screen stays up until every
        /// streamed unit within 1 km of the start is in, the far shells have settled and the grass round the camera is built (Gameplay/World/WorldLoadGate,
        /// Logic/LoadHoldRules), with the streamers on <see cref="LoadHoldBudgetMs"/> a frame meanwhile. Today the screen lifts on Sargot half built and no grass.
        /// Off until play:load_hold passes.</summary>
        public static bool LoadHold => Int("load_hold", 1) != 0;
        /// <summary>load_hold_cap_s: the most the world's load gate holds the screen (5-60 s); whatever is missing then is logged.</summary>
        public static double LoadHoldCapSeconds => Float("load_hold_cap_s", 60f);
        /// <summary>load_hold_budget_ms: the streamers' budget a frame while the world's load gate holds the screen (0: their normal budget).</summary>
        public static double LoadHoldBudgetMs => Float("load_hold_budget_ms", 50f);
        /// <summary>load_hold_units_m (0, D160, S2 12-02; 0 until its R1 pair): with load_hold, the loading screen waits for every streamed unit within this
        /// ring (and its own stream-in radius), not only 1 km; the far pacing steps aside meanwhile. 0: 1000 m. Logic/LoadHoldRules.RingFor.</summary>
        public static float LoadHoldUnitsM => Float("load_hold_units_m", 2500f);
        /// <summary>After our first compile (the main view's pass), how long the gate waits for the second (the environment
        /// probe's pass, a permutation without depth flipping) before it lets the loading screen go.</summary>
        public static float SkyOwnGateSecondSeconds => Math.Max(0f, Math.Min(20f, Float("sky_own_gate_second_s", 8f)));
        /// <summary>sky_own=5's fail-safe (always on, OwnSky.FailSafe): in a session that has never compiled our sky, no compile
        /// of ours within this long (ms) of our material going on puts native's sky back for the session. With the create
        /// hook armed the wait is sky_own_arm_ms + 5 s instead (the hook's own timeout comes first).</summary>
        public static int SkyOwnNoCompileMs => Math.Max(2000, Math.Min(60000, Int("sky_own_no_compile_ms", 6000)));
        /// <summary>The gate in a later world of a session whose earlier world compiled both passes: with our material on and
        /// no new compile within this many seconds the loading screen goes (the engine still holds the shaders).</summary>
        public static float SkyOwnGateEarlierSeconds => Math.Max(1f, Math.Min(20f, Float("sky_own_gate_earlier_s", 4f)));
        /// <summary>Test only: forces a failure of sky_own=5 to prove the fail-safe. 1 the compile hook's install fails; 2 our
        /// compile never comes (the create hook is not armed and the compile is not redirected: native's shader on our
        /// material); 3 our compile fails; 4 an exception in OwnSky's frame, 120 frames after our material went on (this
        /// world only). 0 (default): off.</summary>
        public static int SkyOwnFailsafeTest => Math.Max(0, Math.Min(4, Int("sky_own_failsafe_test", 0)));
        /// <summary>sky_own_shader_cache (light-4, R-121, 2026-11-27; 0 = off): our sky's compiled bytecode is kept in our module's
        /// ShaderCache folder, keyed by our source, the game's and the compiler's builds and the permutation, and handed to the
        /// engine from there instead of a 1.4-1.7 s compile on every load (SkyShaderHook, SkyShaderCacheRules; probes
        /// 20261126_224359 / 20261127_002756). Never written to the game's shader cache. Unproven in a run.</summary>
        public static bool SkyOwnShaderCache => Int("sky_own_shader_cache", 1) != 0;
        /// <summary>sky_own_noise_file (light-4, R-121, 2026-11-27; 0 = off): the cloud noise atlas is read from the shipped
        /// RuntimeAssets/sky/cwe_cloud_noise.dds (the same bytes, CloudNoiseFileTests) instead of made on the main thread at every
        /// load (650-763 ms). Missing or wrong file: made as before. Unproven in a run.</summary>
        public static bool SkyOwnNoiseFile => Int("sky_own_noise_file", 1) != 0;
        /// <summary>sky_own=5 (our sky shader): the scattered sky's gain over the sun's intensity, the clouds' gain, and the
        /// cloud layer's height above the eye in km.</summary>
        public static float SkyOwnSkyGain => Math.Max(0f, Math.Min(16f, Float("sky_own_sky_gain", 2.5f)));
        public static float SkyOwnCloudGain => Math.Max(0f, Math.Min(16f, Float("sky_own_cloud_gain", 1.5f)));
        public static float SkyOwnCloudKm => Math.Max(0.3f, Math.Min(8f, Float("sky_own_cloud_km", 1.5f)));
        // sky_own=5's own night (cwe_sky.rs v10): 1 = stars on the turning celestial sphere, the moon lit by the real sun, the
        // moonlit air and a base glow at native's night level; 0 = native's night texture as before. The gains are against
        // native's night radiance (its night texture's mean x the engine's sky brightness).
        public static bool SkyOwnNight => Int("sky_own_night", 1) != 0;
        public static float SkyOwnStarGain => Math.Max(0f, Math.Min(32f, Float("sky_own_star_gain", 4f)));
        // (v12, sky_own_points_after_fog: the star, Milky Way and moon gains are against the fogged sky's own luminance, not
        // native's night radiance; the moon's default 40 -> 20 there; v13 10: s_night3's full moon at 20 was a blown white disc,
        // at 10 its maria show and the halo is moderate)
        public static float SkyOwnMoonGain => Math.Max(0f, Math.Min(64f, Float("sky_own_moon_gain", SkyOwnPointsAfterFog ? 10f : 40f)));
        /// <summary>v12: the stars, the Milky Way and the moon drawn after native's sky fog, in units of the fogged sky's luminance.
        /// Before it (v10-v11) the fog covered them: at 02:00 ours and native's frames matched to 0.4 levels whatever the star gain
        /// (run s_night2). 0 = before the fog, against native's night radiance (v11).</summary>
        public static bool SkyOwnPointsAfterFog => Int("sky_own_points_after_fog", 1) != 0;
        public static float SkyOwnMoonDeg => Math.Max(0.05f, Math.Min(2f, Float("sky_own_moon_deg", 0.3f)));   // the disc's radius
        public static float SkyOwnNightBase => Math.Max(0f, Math.Min(8f, Float("sky_own_night_base", 1f)));
        public static float SkyOwnMilkyWay => Math.Max(0f, Math.Min(8f, Float("sky_own_milky_way", 0.6f)));
        public static float SkyOwnMoonSky => Math.Max(0f, Math.Min(8f, Float("sky_own_moon_sky", 0.8f)));
        // v11 (run s_night1, 2026-11-12): our look direction came from the skybox's fog position, which carries the skybox
        // entity's scale -- elevations came out steeper than the screen's, so our moon stood 3-4.5 degrees under the engine's
        // and the sky's sun glow under the sun disc. 1 = the render position's direction (what the screen shows; native's sun
        // and moon disc use it), 0 = the fog position's (v4-v10).
        public static bool SkyOwnTrueDir => Int("sky_own_true_dir", 1) != 0;
        /// <summary>v11: the clouds' ray-march start offset turns every frame (the blue noise shifted by a per-frame hash), so
        /// TAA averages it away; 0 = the fixed pattern (v5-v10), which drew grain on moonlit cloud edges.</summary>
        public static bool SkyOwnCloudJitterAnim => Int("sky_own_cloud_jitter_anim", 1) != 0;
        /// <summary>v11: the moon drawn with native's own moon picture (the skybox's sun-flare texture, mapped as native maps
        /// it, so native's size) lit as a sphere by the real sun; 0 = v10's small procedural disc (sky_own_moon_deg). With our
        /// night on, native's flare is left out while the engine's light is the moon (it drew a second, phaseless moon).</summary>
        public static bool SkyOwnMoonTexture => Int("sky_own_moon_texture", 1) != 0;
        /// <summary>v11: the moon's disc radius as a share of its texture's half width (the sphere the phase is lit on).</summary>
        public static float SkyOwnMoonFill => Math.Max(0.2f, Math.Min(2f, Float("sky_own_moon_fill", 1f)));   // (with sky_own_moon_tex_deg: the picture's share of the disc's sphere)
        /// <summary>v13: the textured moon's angular radius in degrees, ours, not native's sun size (g_sun_size_inv): native sets
        /// that per hour -- at 02:30 (run s_night3) it drew no moon at all and ours was a halo without a disc. 2.3 = native's
        /// full moon at 23:00 (s_night3: ours at native's size and gain 10 covers 9,751 px at 1600 px, fov 60 -- a 55.7 px
        /// radius, 2.30 degrees; native's own disc spans ~105-112 px). 0 = native's size, as v11-v12. Up to 4.</summary>
        public static float SkyOwnMoonTexDeg => Math.Max(0f, Math.Min(4f, Float("sky_own_moon_tex_deg", 2.3f)));
        /// <summary>v11: the stars' width in pixels (Gaussian e^-1 radius) -- under 1 TAA's jitter moves a star off its pixel in
        /// some frames and the history clamp then dims it (v10's 0.6-1.0 left ~17 visible stars a frame).</summary>
        public static float SkyOwnStarSize => Math.Max(0.3f, Math.Min(4f, Float("sky_own_star_size", 1.2f)));
        /// <summary>sky_own=5: the cloud field's scale and drift speed (the ground's cloud shadows follow; 0 = the curves' own).</summary>
        public static float SkyOwnCloudScale => Math.Max(0f, Float("sky_own_cloud_scale", 0.012f));
        public static float SkyOwnCloudSpeed => Math.Max(0f, Float("sky_own_cloud_speed", 0f));
        /// <summary>sky_own=5 with sky_own_cloud_speed 0: the clouds drift at the live wind x this (they run faster aloft).</summary>
        public static float SkyOwnCloudWind => Math.Max(0f, Float("sky_own_cloud_wind", 1.6f));
        /// <summary>sky_own=5: the cloud field's amount and contrast (cover; the ground shadows follow), 0 = the preset's own.</summary>
        public static float SkyOwnCloudAmount => Math.Max(0f, Math.Min(1f, Float("sky_own_cloud_amount", 0f)));
        public static float SkyOwnCloudContrast => Math.Max(0f, Float("sky_own_cloud_contrast", 0f));
        /// <summary>sky_own=5 with no fixed cover: the hour's own amount x this and contrast x sky_own_contrast_gain.</summary>
        public static float SkyOwnCoverGain => Math.Max(0f, Float("sky_own_cover_gain", 1.33f));
        public static float SkyOwnCoverMin => Math.Max(0f, Math.Min(1f, Float("sky_own_cover_min", 0.5f)));
        public static float SkyOwnContrastGain => Math.Max(0.05f, Float("sky_own_contrast_gain", 0.4f));
        /// <summary>sky_own=5: the ground's cloud shadow keeps the preset's own amount and contrast; only the drawn clouds take the
        /// cover gains (OwnSky.CloudField; R-121 light). 0 = both take the gains (the noon sun then averages 0.38 over the land);
        /// 1 = the preset's; 2 = a test: the same sky, no cloud shadow.</summary>
        /// <remarks>The user's choice for the daily Sargot build, 2026-11-22: 1 with floor 0.25 (run 20261122_141320).</remarks>
        public static int SkyOwnShadowPreset => Int("sky_own_shadow_preset", 1);
        public static float AtmoDuskSun => Math.Max(0f, Math.Min(1f, Float("atmo_dusk_sun", 0f)));
        public static float AtmoDuskSky => Math.Max(0f, Math.Min(1f, Float("atmo_dusk_sky", 0f)));
        public static float AtmoDuskSunGain => Math.Max(0.1f, Math.Min(4f, Float("atmo_dusk_sun_gain", 1f)));
        public static float HearthSmokeRate => Math.Max(0.1f, Math.Min(40f, Float("hearth_smoke_rate", 1f)));
        /// <remarks>The user's choice for the daily Sargot build, 2026-11-22: 1 (run 20261122_163333).</remarks>
        public static float SkyOwnDuskMatch => Math.Max(0f, Math.Min(1f, Float("sky_own_dusk_match", 1f)));
        /// <summary>With sky_own_shadow_preset 1: the least share of the sun left under a cloud (0 = the preset's own height fade).</summary>
        public static float SkyOwnShadowFloor => Math.Max(0f, Math.Min(0.95f, Float("sky_own_shadow_floor", 0.25f)));
        public static bool SkyOwnProbe => Int("sky_own_probe", 0) != 0;
        public static float AtmoNativeFadeMetres => Float("atmo_native_fade_m", 300f);
        /// <summary>Outside settlements, the battle scene the campaign map names for the place (its map patch) lends its
        /// own scene properties (wind; fog start and falloff) as a native battle there has them.</summary>
        public static bool SceneLookBattleTiles => Int("scene_look_battle_tiles", 1) != 0;
        /// <summary>The campaign's weather grid drives the sky file and the rain and snow (atmo_cultures=1 needed).</summary>
        public static bool AtmosphereWeather => Int("atmo_weather", 1) != 0;
        /// <summary>Seconds a weather change takes to fade in or out (file weight, rain and snow density).</summary>
        public static float AtmosphereWeatherFadeSeconds => Math.Max(0f, Float("atmo_weather_fade_s", 30f));
        /// <summary>Each settlement's own scene properties (fog start, fog falloff offset, enforced colour grade, wind)
        /// blended in over its outer ring (Gameplay/World/SceneLook).</summary>
        public static bool SceneLook => Int("scene_look", 1) != 0;
        /// <summary>Metres beyond a settlement's outer ring over which its scene properties fade out.</summary>
        public static float SceneLookFadeMetres => Float("scene_look_fade_m", 300f);
        /// <summary>The world's fog_start_distance away from settlements (metres; native scenes mostly 50, our world 0).</summary>
        public static float FogStartBase => Float("fog_start_base", 50f);
        /// <summary>The world scene's enforced colour grade (color_grade_empire_harsh everywhere) switched off in the open
        /// world, so the culture curves' own grade shows as in native towns; settlements that enforce one blend it in.</summary>
        public static bool SceneLookClearGrade => Int("scene_look_clear_grade", 1) != 0;
        /// <summary>River flow (Gameplay/World/RiverFlow): the builder's river planes (named cwe_rflow_*) get a flow-map
        /// material copy pointing downstream at their speed; foam at rapids is baked into their arguments either way.</summary>
        public static bool RiverFlow => Int("river_flow", 1) != 0;
        /// <summary>The flow texture's v the other way round (the water ran upstream).</summary>
        public static bool RiverFlowFlipV => Int("river_flow_flip_v", 0) != 0;
        /// <summary>The plane's texture coordinate spans it once (0..1): the direction is corrected for its size.</summary>
        public static bool RiverFlowUvPerPlane => Int("river_flow_uv_per_plane", 1) != 0;
        /// <summary>The flow texture's strength multiplier (1 = speed-based, 0.2..1 after it).</summary>
        public static float RiverFlowStrength => Float("river_flow_strength", 1f);
        /// <summary>The water planes' waves in world metres (a material copy with use_world_space_uv): each plane is one 1 m mesh
        /// stretched to its 13-430 m rectangle, so in its own texture coordinates neighbours carried waves of different scale and
        /// met in a straight line (build 62's watermill). 0: as before.</summary>
        public static bool WaterWorldUv => Int("water_world_uv", 1) != 0;
        /// <summary>With water_world_uv: the plane size (m) whose native look the waves keep (the planes' arguments 10 and 6 tiles
        /// over it).</summary>
        public static float WaterWorldUvMetres => Math.Max(1f, Float("water_world_uv_m", 40f));
        /// <summary>Cloud shadows over a fair sky (clear / scattered / broken by 4 km region and half-day), up to this amount;
        /// rain and snow files keep their own (Gameplay/World/SkyLevers).</summary>
        public static bool CloudShadows => Int("cloud_shadows", 1) != 0;
        public static float CloudShadowMax => Float("cloud_shadow_max", 0.8f);
        /// <summary>A diagnostic: the cloud shadow amount (block+0x2F0) forced over the sky's own after every curve
        /// evaluation; -1 = as the sky gives it (tools/re/SUN_SHADOW.md).</summary>
        public static float AtmoCloudShadowAmount => Float("atmo_cloud_shadow_amount", -1f);
        /// <summary>Inside a settlement's ring the cloud shadow's begin and end heights move by its level offset, so the town
        /// fades its cloud shadow as its native scene does (SkyLevers.CloudShadows.TownHeights; tools/re/SUN_SHADOW.md). Off
        /// until the sun split shows cloud shadow is what takes the town's sun.</summary>
        public static bool CloudShadowTownHeight => Int("cloud_shadow_town_height", 0) != 0;
        /// <summary>The scene's wind by the campaign weather, the hour and slow gusts, blended with the nearest town's own.</summary>
        public static bool WeatherWind => Int("weather_wind", 1) != 0;
        /// <summary>Gust amplitude (0.2 = +-20%) and the cap on the visible wind strength's multiplier.</summary>
        public static float WindGust => Float("wind_gust", 0.2f);
        public static float WindStrengthMax => Float("wind_strength_max", 2.5f);
        /// <summary>The wind keeps the world's own direction; the tile's and town's winds change only its strength. The engine
        /// scrolls the cloud shadows along normalize(wind) x speed x scene time (shadow_functions.rsh compute_cloud_shadow_at),
        /// so with the time in thousands of seconds a turn of the wind swings the whole cloud pattern -- each quarter-second
        /// wind write a jump. Off until the A/B shows the jumps.</summary>
        public static bool WindFixedDirection => Int("wind_fixed_direction", 1) != 0;
        /// <summary>The cloud shadows' scale and speed held at cloud_scroll_scale / cloud_scroll_speed every frame (the amount and
        /// contrast still follow the sky). The shader's uv is world xy x 0.006 x scale + wind x speed x time x 0.07 x scale, so the
        /// photo presets' hour-to-hour scale and speed (11:00 0.27 / 0.15, 10:00 0.30 / 0.23), written each quarter second,
        /// zoom the pattern about the world origin (26 km from Sargot: ~9 m a write at 13-14 h) and jump its scroll. On since the A/B
        /// (2026-11-04: shifts up to 46.6 m a frame with it off, none with it on).</summary>
        public static bool CloudScrollFixed => Int("cloud_scroll_fixed", 1) != 0;
        public static float CloudScrollScale => Float("cloud_scroll_scale", 0.27f);
        public static float CloudScrollSpeed => Float("cloud_scroll_speed", 0.15f);
        /// <summary>Tests: a line every 10 s with the cloud-shadow pattern's largest jump per frame (Gameplay/World/CloudProbe).</summary>
        /// <summary>1 = the shaders' wind (grass / leaves / cloud shadows) is held at its settled value for each mission
        /// (Gameplay/World/WindRenderPatch: the render fill reads our block); sails, cloth and physics keep the live wind.
        /// 0 = not installed (every wind write jumps the grass pattern by d(wind) x time).</summary>
        public static int FloraWindFixed => Math.Max(0, Int("flora_wind_fixed", 1));
        /// <summary>Seconds into a mission at which the shaders' wind is held (the weather wind has settled by then).</summary>
        public static float FloraWindHoldSeconds => Math.Max(1f, Float("flora_wind_hold_s", 8f));
        public static bool CloudProbe => Int("cloud_probe", 0) != 0;
        /// <summary>Sun shafts through forest at a low sun: the curve's shaft intensity times up to sun_shaft_boost.</summary>
        public static bool SunShaftBoostOn => Int("sun_shafts_forest", 1) != 0;
        public static float SunShaftBoost => Float("sun_shaft_boost", 2f);
        /// <summary>Snow in any season: a snowy campaign event outside native winter snows (the director holds the live season
        /// at winter for the one render copy that rebuilds the weather object) instead of showing the wet sky.</summary>
        public static bool SnowAnySeason => Int("snow_any_season", 1) != 0;
        /// <summary>Snow settling while it snows: the winter factor (snow on ground and roofs) rises toward this x the fall's
        /// density over snow_cover_minutes, and melts at half that pace.</summary>
        public static float SnowCoverMax => Float("snow_cover_max", 0.6f);
        public static float SnowCoverMinutes => Float("snow_cover_minutes", 10f);
        /// <summary>Sea fog: fog banks over the sea and coast, storm fog near War Sails' storms, morning mist on water, by the
        /// atmosphere director's fog (Gameplay/World/SeaFog).</summary>
        public static bool SeaFog => Int("sea_fog", 1) != 0;
        /// <summary>Fog density of a full bank (the curves' own is ~1-2; dense_snowy's 5.4) and its falloff (low: it stands tall).</summary>
        public static float SeaFogDensity => Float("sea_fog_density", 6f);
        public static float SeaFogFalloff => Float("sea_fog_falloff", 0.15f);
        /// <summary>Morning mist's density and falloff (high: it lies on the water).</summary>
        public static float SeaMistDensity => Float("sea_mist_density", 4f);
        public static float SeaMistFalloff => Float("sea_mist_falloff", 2f);
        /// <summary>Valley mist at dawn (R-121 light, the light lane; Gameplay/World/SeaFog): the valley round the player
        /// fills with white mist from before sunrise, the high ground clear of it, burned off two to three hours after
        /// sunrise. The fog's height offset moves to the valley floor (the lowest ground or water on rings 200-1000 m out)
        /// plus valley_mist_top_m. 0 until its dawn pair on the Sargot window (tools/design/R121_LIGHT.md).</summary>
        public static bool ValleyMist => Int("valley_mist", 1) != 0;
        /// <summary>Thin smoke over the ridge of Vlandian houses near the player (HearthSmoke; R-121 light).</summary>
        public static bool HearthSmoke => Int("hearth_smoke", 1) != 0;
        public static string HearthSmokePrefab => Str("hearth_smoke_prefab", "prt_smoke_flue_tall");
        public static float HearthSmokeRadius => Math.Max(50f, Float("hearth_smoke_radius", 400f));
        public static int HearthSmokeMax => Math.Max(0, Int("hearth_smoke_max", 16));
        public static int HearthSmokeBattleAgents => Int("hearth_smoke_battle_agents", 700);
        /// <summary>The valley mist's fog density at its thickest, and its falloff (shader: x 0.01 per metre; 15 = thins
        /// by e every ~7 m above the mist's top).</summary>
        public static float ValleyMistDensity => Float("valley_mist_density", 25f);
        public static float ValleyMistFalloff => Float("valley_mist_falloff", 15f);
        /// <summary>Metres above the valley floor where the mist stands at valley_mist_density (thinner above it).</summary>
        public static float ValleyMistTopM => Float("valley_mist_top_m", 8f);
        /// <summary>Wind (m/s) above which the valley mist thins (gone at 4 m/s more).</summary>
        public static float ValleyMistWind => Float("valley_mist_wind", 4f);
        /// <summary>The chance of a misty dawn per 3 km region and day (x1.3 in spring and autumn, x0.7 in winter; 1 = always).</summary>
        public static float ValleyMistChance => Float("valley_mist_chance", 0.6f);
        /// <summary>Chance of a bank over a 2 km stretch of sea in a half-day (x1.5 in spring and autumn, x1.5 at dawn and dusk).</summary>
        public static float SeaFogChance => Float("sea_fog_chance", 0.25f);
        /// <summary>Metres out the eight terrain samples that measure how much water is around the player.</summary>
        public static float SeaFogProbeMetres => Float("sea_fog_probe_m", 400f);
        /// <summary>Torches and fires follow the night: kept whole by day and switched by the director's darkness
        /// (Gameplay/World/LightSwitcher); 0 = native LightCycle's decide-once rule.</summary>
        public static bool LightSwitcher => Int("light_switcher", 1) != 0;
        public static int LightSwitchPerFrame => Int("light_switch_per_frame", 16);
        /// <summary>Far shells: each town's and castle's own largest pieces (walls, towers, keep, big houses, cliffs) stand in
        /// for it on the skyline instead of the campaign map's model (Gameplay/World/FarShells; needs the builder's
        /// native_far_shells_&lt;world&gt;.tsv).</summary>
        public static bool FarShells => Int("far_shells", 1) != 0;
        /// <summary>Metres within which a settlement's far shell is loaded (it goes again beyond this plus the hysteresis).</summary>
        public static float FarShellRadius => Math.Max(1500f, Float("far_shell_radius_m", 8000f));
        public static float FarShellHysteresis => Math.Max(100f, Float("far_shell_hysteresis_m", 1000f));
        /// <summary>Settlement ids (comma-separated) whose far shell is never loaded: they keep the map model. The far13 stopgap
        /// (2026-10-27): town_V7_port's shell crashed the game on its second read, 4 of 4 runs.</summary>
        /// <summary>Spikes R4a/R4c: "x,y,z,size,material[,+flag|-flag...];..." plain planes (Gameplay/World/WaterSpike), flag fields
        /// editing a copy of the material's shader flags; empty = off.</summary>
        public static string WaterSpikePlanes => Str("water_spike_planes", "");
        /// <summary>Spike R5a (NativeRiverWater): water_spike_planes rows with the material "native" drawn in the engine's own water pass
        /// (sites 0x1A6932, 0xCC5C4, 0xCC15F). 0: those rows are skipped and nothing is patched.</summary>
        public static bool RiverWaterNative => Int("river_water_native", 0) != 0;
        /// <summary>Spike R5a's diagnostics (comma-separated): "dump" logs our first shaded item beside the sea's once (flags, mask,
        /// header bytes, where our frame's numbers sit), "nodepth" builds and draws no depth-only items of ours. Empty = neither.</summary>
        public static string RiverWaterNativeTest => Str("river_water_native_test", "");
        /// <summary>Spike R4b: "hull,x,y,heading" a ship put on the spike planes, its height logged for 30 s (WaterSpike); empty = none.</summary>
        public static string WaterSpikeShip => Str("water_spike_ship", "");
        /// <summary>Spike R4b: the engine's water level from a level table, so ships float above the sea (Gameplay/World/ShipLevelPatch;
        /// read at start-up). The table is empty unless the spike planes fill it.</summary>
        public static bool ShipLevelPatch => Int("ship_level_patch", 0) != 0;
        /// <summary>Upland water (rivers.py --river-upland): the builder's ship_levels_&lt;scene&gt;.bin into that table at mission start
        /// (Gameplay/World/ShipLevels; needs ship_level_patch=1). 0: the table stays as the spike leaves it.</summary>
        public static bool ShipLevels => Int("ship_levels", 0) != 0;
        /// <summary>Dry land under the sea level, step 1 (Gameplay/World/DryLand; s5_region1/DRY_LAND_ENGINE_ROUTE.md): the builder's
        /// dry_land_&lt;scene&gt;.bin into the engine's water level table (-10000 on campaign land under the sea), so the central water
        /// query, the agents' movement mode and our WorldWater.SeaLevelAt read it dry. Also applies ShipLevelPatch. 0 (default): off.</summary>
        public static bool DryLandQuery => Int("dry_land_query", 0) != 0;
        /// <summary>One Water Field S1 (Gameplay/World/WaterField + WaterFieldPatch; s5_region1/WATER_SYSTEM_REPORT.md 2.4-2.5): read at
        /// start-up, the engine's two water-level loads (the central point query and ships' buoyancy) look the point up in the builder's
        /// water_field_&lt;scene&gt;.bin (DRY -10000, local water at its own level, the sea native), and WorldWater reads the same field.
        /// Published only after the field's self-test passes. Replaces ship_level_patch, ship_levels and dry_land_query (same hooks:
        /// with this on, those three do nothing). 0 (default): off, nothing patched.</summary>
        public static bool WaterFieldQuery => Int("water_field_query", 1) != 0;
        /// <summary>A fallback test, for a window's field built before 2026-11-22 (origin in map metres; the builder writes scene
        /// metres since): with water_field_query, read it in scene metres, as the engine asks. 0 (default): such a field is
        /// refused, and the log says so. Fields at origin 0, 0 read the same either way.</summary>
        public static bool WaterFieldSceneFrame => Int("water_field_scene_frame", 0) != 0;
        /// <summary>With water_field_query: the caves count their hits (plain increments, logged at mission end). 0 (default): off.</summary>
        public static bool WaterFieldCounters => Int("water_field_counters", 0) != 0;
        /// <summary>With water_field_query: the sea-surf ambience's listener query reads the sea on perched water (no surf on rivers
        /// and ponds); DRY stays dry. 1 (default): on.</summary>
        public static bool WaterFieldSurfFilter => Int("water_field_surf_filter", 1) != 0;
        /// <summary>One Water Field V1 (s5_region1/OWF_VISIBLE_PLAN.md, the report's S6): with water_field_query published, the
        /// War Sails sea is not drawn over the field's DRY cells within water_dry_draw_m of the camera (our copy of
        /// water_surface_macro.rs through the shared route A, a wet mask in the sea materials' slot 4). 0 (default): off.</summary>
        public static bool WaterDryDraw => Int("water_dry_draw", 1) != 0;
        /// <summary>Test only (S5 11-30, V1's on/off pair): with water_field_query and water_dry_draw=0, WaterDryDraw arms only a
        /// pixel-shader create probe (logs each create, fails none) and compiles, binds and patches nothing: the off arm draws
        /// native and names the pack's sea pixel shaders for the on arm's water_dry_pack_ps. 0 (default): off.</summary>
        public static bool WaterDryProbeOnly => Int("water_dry_probe_only", 0) != 0;
        /// <summary>water_dry_draw's reach round the camera (m): the mask window is 8,192 m, rebuilt when the camera has moved
        /// 8192/2 - this - 100 m; past the reach the sea draws as native. Default 2500.</summary>
        public static float WaterDryDrawM => Math.Max(500f, Math.Min(3900f, Float("water_dry_draw_m", 2500f)));
        /// <summary>water_dry_draw: the pack's water_surface_macro pixel shaders to fail once each so the engine compiles ours,
        /// "size:checksum" pairs (DXBC checksum, 32 hex digits), ';'-separated; taken offline with tools/sky/compile_check.py.
        /// Empty (default): no create is failed, and ours is compiled only where the pack misses the permutation.</summary>
        public static string WaterDryPackPs => Str("water_dry_pack_ps", "");
        /// <summary>water_dry_draw (S5 12-01): the sea's pack pixel shaders found at run time by their DXBC input signature (each
        /// failed once, ours never), so no per-build checksum list is needed. "1" (default) = the sea's
        /// (WaterDryPackRules.SeaSignature); "0" = off (water_dry_pack_ps alone); else the signature text itself.</summary>
        public static string WaterDryPackSig => Str("water_dry_pack_sig", "1");
        /// <summary>Test only (S5 16-11): a field file read in place of the world's water_field_&lt;scene&gt;.bin (its vectors file beside it,
        /// water_field_vectors_&lt;scene&gt;.bin) -- a field rebuilt into scratch, tried in game without writing into the world module. Read
        /// per mission (WaterFieldQuery), so set: works. Empty = the world's own.</summary>
        public static string WaterFieldFile => Str("water_field_file", "");
        /// <summary>Test only (S5 16-11): "x,y" -- V1's mask drawn as a known pattern instead of the field: DRY on an L at (x, y)
        /// (x..x+200 by y..y+400, and x+200..x+400 by y..y+100), wet elsewhere; a top-down shot over open sea shows any flip or
        /// offset between the mask and the world. Empty = the field.</summary>
        public static string WaterDryMaskTest => Str("water_dry_mask_test", "");
        /// <summary>Test only (S5 16-11): 0 = water_dry_draw never arms the caves (cave C, the underwater gate, and cave B, ships
        /// over DRY, stay native) -- the gate's on / off pair at eye height in a dry hollow under the sea (hw3 tour: blue fog there).
        /// 1 = as before.</summary>
        public static bool WaterDryGate => Int("water_dry_gate", 1) != 0;
        /// <summary>One Water Field V2 (OWF_VISIBLE_PLAN.md "V2 design"): with water_dry_draw, our sea copy also moves its surface to
        /// the field's level on perched cells (lakes, pools, settlement water above the sea), which needs our vertex and domain
        /// stages too. 0 (default): off -- V1 stays pixel-only.</summary>
        public static bool WaterGlobalHeight => Int("water_global_height", 0) != 0;
        /// <summary>water_global_height: the pack's water_surface_macro vertex / hull / domain shaders to fail once each,
        /// "stage:size:checksum" (stage vs, hs, ds), ';'-separated. Empty (default, while the list is unknown): the water target
        /// is a probe over all four stages that fails nothing (one load gives the list). "probe" (test only): that probe with
        /// water_global_height off too, so the off arm of a pair gives the on arm's list.</summary>
        public static string WaterHeightPack => Str("water_height_pack", "");
        /// <summary>V2 on rivers (the probe of 2026-11-22, the relay): with water_global_height, the sloped rivers' cells too are
        /// drawn as the sea's own surface, at their bilinear level, easing from calm to the sea's waves over the last 200 m
        /// (WaterMaskRivers); the river ribbons step aside near the camera. 0 (default): off, ribbon cells stay the ribbons'.</summary>
        public static bool WaterGlobalHeightRivers => Int("water_global_height_rivers", 0) != 0;
        /// <summary>water_global_height: our perched surface is drawn this many metres above the field's level, so it wins the
        /// depth test over today's land-water plane at the same level inside the projected grid (+-512 m round the camera),
        /// while the plane still shows beyond it. Default 0.05, 0..0.5.</summary>
        public static float WaterGlobalHeightLift => Math.Max(0f, Math.Min(0.5f, Float("water_global_height_lift", 0.05f)));
        /// <summary>With water_field_query: a ship's hull over a DRY cell floats on the sea level (the sea is drawn there today),
        /// not at -10000 (no lift: the hull would drop through the drawn sea; the 12-12 audit). 1 (default, the 0.1.1 hotfix): on;
        /// 0: the 0.1 behaviour.</summary>
        public static bool WaterFieldShipsDrySea => Int("water_field_ships_dry_sea", 1) != 0;
        public static string FarShellsSkip => Str("far_shells_skip", "");
        /// <summary>A shell chunk's read is started only when the settlements' frame slice has this many ms left.</summary>
        /// <summary>Battle-tile ground plates ("tile:..." rows, BATTLE_STAMP_PILOT (c)) come in within this many metres of the
        /// player and go beyond it plus the hysteresis.</summary>
        public static float GroundPlatesTileRadius => Float("ground_plates_tile_radius", 400f);
        public static float GroundPlatesTileHysteresis => Float("ground_plates_tile_hysteresis", 100f);
        public static float FarShellChunkMs => Math.Max(1f, Float("far_shell_chunk_ms", 12f));
        /// <summary>far_shells_drop_own_frame (light-4, R-121, 2026-11-25; 0 = off): a full scratch scene is dropped on a frame of
        /// its own before the next far-shell chunk, not inside that chunk's read (Gameplay/World/FarShellRules; town_V6's
        /// 101-117 ms frames, rm89vc6 pair 20261125_011516 / _015856). Unproven in a run.</summary>
        public static bool FarShellsDropOwnFrame => Int("far_shells_drop_own_frame", 1) != 0;
        /// <summary>The far shells in the world at once, in the builder's xml entities (nearest first; prefabs expand a few
        /// times when loaded: 1500 xml is roughly the plan's 4k entities).</summary>
        public static int FarShellBudgetXml => Int("far_shell_budget_xml", 6000);
        /// <summary>A far shell that goes (beyond the radius plus the hysteresis, or its room taken by a nearer one) is hidden
        /// at once and its chunk copies then leave the scene this many a frame, the emptied holder with the last, instead of
        /// the whole shell in the frame of the drop (R1, 2026-11-10: town_V1's shell, 1,325 entities, took 89-100 ms in that
        /// one frame, a frame over 100 ms in every ring ride; with 1 the same shell left as 19 copies in 19 frames, worst
        /// copy 13.7 ms). What is drawn is the same: the map model stands in from the frame of the drop either way. No
        /// chunk is read while copies are leaving. 0 = the whole shell in one frame.</summary>
        public static int FarShellsDropSlice => Math.Max(0, Int("far_shells_drop_slice", 1));
        /// <summary>Native ground plates over each settlement as projected deferred mesh decals (Gameplay/World/GroundPlates;
        /// needs ground_plates_&lt;world&gt;.tsv from the builder).</summary>
        public static bool GroundPlates => Int("ground_plates", 0) != 0;
        /// <summary>Road phase 2 (S5 11-26, Gameplay/World/RoadRuts; D067 reopened): the ruts of road_ruts_&lt;world&gt;.tsv (the builder's --road-ruts)
        /// laid near the player as deferred mesh decals -- rutted strips on roads, two wheel lines on tracks. The packed road_part decal
        /// components draw nothing in a built world (no decal atlas holds their material: decalab A/B 20261126_224854). Built, not run (0).</summary>
        public static bool RoadRuts => Int("road_ruts", 0) != 0;
        /// <summary>Metres from the player within which ruts lie; they fade over the last quarter.</summary>
        public static float RoadRutsRadius => Float("road_ruts_radius", 150f);
        /// <summary>Most rut decals in the world at once (the frame budget: road phase 2's pair, +0.5 ms mean / +1 ms p95).</summary>
        public static int RoadRutsMax => Int("road_ruts_max", 400);
        /// <summary>Rut decals made a tick (two ticks a second).</summary>
        public static int RoadRutsPerTick => Int("road_ruts_per_tick", 40);
        /// <summary>Half the decal box's height in metres: holds a crowned, sunk road bed on a slope.</summary>
        public static float RoadRutsDepth => Float("road_ruts_depth_m", 1.5f);
        /// <summary>D079 (vc10 run 20261127_153159: planks and black rectangles): 1 = the pieces keep the native _n / _s maps (as
        /// built in vc10). 0 = a flat normal and a low specular, GroundPlates' recipe: deferred_decal.rsh builds its tangent frame
        /// from the box's UNNORMALIZED columns (half length 3.15 m x half width 0.15 m on a rut), so the groove map's tilt is
        /// stretched along the way into ridges (p90 43 deg vs 25, cwe_s5\roads\d079\rut_normals.py), and _s's shine reads pale.</summary>
        public static bool RoadRutsNativeMaps => Int("road_ruts_native_maps", 0) != 0;
        /// <summary>D079: the alpha blend mode set on each rut material (Material.MBAlphaBlendMode by number; -1 = leave the base's).
        /// Default 10 = GbufferAlphaBlend: vc10 drew every piece opaque -- the puddle atlas's clear ground (rgb 69, linear 0.06)
        /// came out as black rectangles and the damp patches' 0.4 alpha did nothing.</summary>
        public static int RoadRutsBlendMode => Int("road_ruts_blend_mode", 10);
        /// <summary>D079: an alpha test on each rut material (the "alpha_test" shader flag and the material's test value; 0 = none):
        /// whatever the blend does, a piece's clear texels are cut, so a puddle is a puddle's shape, never its square.</summary>
        public static float RoadRutsAlphaTest => Float("road_ruts_alpha_test", 0.08f);
        /// <summary>D079: ask the engine to stream each rut texture in when its material is made (Texture.PreloadTexture, not
        /// blocking); a native texture no scene entity uses may otherwise draw black. The log says whether it was loaded at the ask.</summary>
        public static bool RoadRutsPreload => Int("road_ruts_preload", 1) != 0;
        /// <summary>Metres from a plate's edge at which it has faded out.</summary>
        public static float GroundPlatesFadeMetres => Float("ground_plates_fade_m", 600f);
        /// <summary>Another plates tsv (e.g. a debug checkerboard); empty = the builder's ground_plates_&lt;world&gt;.tsv.</summary>
        public static string GroundPlatesFile => Str("ground_plates_file", "");
        /// <summary>Plates created per half-second tick (a settlement's plates spread over seconds).</summary>
        public static int GroundPlatesPerTick => Int("ground_plates_per_tick", 4);
        /// <summary>Metres added above and below the builder's ground range for the projection box.</summary>
        public static float GroundPlatesDepthMargin => Float("ground_plates_depth_margin_m", 3f);
        /// <summary>The native material each plate's material is copied from (its diffuse replaced by the plate): the
        /// deferred decal ScenePropDecal uses.</summary>
        public static string GroundPlatesMaterial => Str("ground_plates_material", "deferred_decal_material");
        /// <summary>The box mesh the decal is drawn with (the campaign map's ground decals: drawn inside out).</summary>
        public static string GroundPlatesMesh => Str("ground_plates_mesh", "decal_mesh_flipped");
        /// <summary>Image row 0 on the plate's +y edge (the builder's convention; the decal's v runs from -y to +y).</summary>
        public static bool GroundPlatesFlipV => Int("ground_plates_flip_v", 1) != 0;
        /// <summary>A PNG plate is scaled down to at most this many pixels a side (a .dds is used as it is).</summary>
        public static int GroundPlatesMaxPx => Int("ground_plates_max_px", 512);
        /// <summary>Plates project onto the terrain only (not props, grass or people).</summary>
        public static bool GroundPlatesTerrainOnly => Int("ground_plates_terrain_only", 1) != 0;
        /// <summary>At world open, every engine patch and reflection target is listed and a missing load-bearing one
        /// refuses to open the world, on screen (Gameplay/World/WorldReady). 0 = log only.</summary>
        public static bool WorldReadyGate => Int("world_ready_gate", 1) != 0;
        /// <summary>Environment-probe far plane in metres (0 = the engine's 50 km; applied at start-up, EnvmapPatch).</summary>
        public static float EnvmapFar => Math.Max(0f, Float("envmap_far", 2000f));
        /// <summary>Move the world's environment probe to the player before a deliberate refresh.</summary>
        public static bool EnvmapFollow => Int("envmap_follow", 1) != 0;
        /// <summary>Deliberate environment refreshes at hidden moments (a door crossed, camp broken), at most once per two
        /// game hours; dn:s2 (2026-10-24): a refresh is one ~200 ms frame whatever the far plane, so never in the open.</summary>
        public static bool EnvmapRefresh => Int("envmap_refresh", 1) != 0;
        /// <summary>No baked terrain shadow from the load-time sun (Scene.DisableStaticShadows).</summary>
        public static bool StaticShadowsOff => Int("static_shadows_off", 0) != 0;
        /// <summary>Run OnBehaviorInitialize for our behaviours added in SubModule.OnMissionBehaviorInitialize (native skips them).</summary>
        public static bool LateBehaviorInit => Int("late_behavior_init", 1) != 0;
        /// <summary>Season change at a rest: 0 off, 1 split path (field, terrain, near flora), 2 native SetSeason, 3 native's work a stage a frame, timed per layer (Gameplay/World/SeasonFlora).</summary>
        public static int SeasonPath => Int("season_path", 0);
        /// <summary>season_path=3: the tree groups' thinning in C# on a fine grid, off the main thread (SeasonFlora.TreeThin); 0 = the engine's call, 10 s on the whole map; 2 = the world's load too (SeasonFlora.LoadGroups).</summary>
        public static bool SeasonThinFast => Int("season_thin_fast", 1) != 0;
        /// <summary>A season switch's video memory in the log: on each stage's line, and every 100 ms until 15 s after it (Gameplay/World/SeasonGpuLog).</summary>
        public static bool SeasonGpuLog => Int("season_gpu_log", 0) != 0;
        /// <summary>The terrain nodes' compiled shader maps keyed per season (TerrainSeasonShaders), so the ground is not drawn with the old
        /// season's slices (blue) after a live switch. Read at module load, and again on the autotest's first main-menu tick for a
        /// mode line's set: (AutoTest.Tick). The module folder's terrain_season_shaders.txt turns it on too. 0 = the engine's maps.</summary>
        public static bool TerrainSeasonShadersSetting => Int("terrain_season_shaders", 0) != 0;
        public static bool SeasonThinLoad => Int("season_thin_fast", 1) == 2;
        public static int PathSearchCap => Int("path_search_cap", 0);
        /// <summary>How far over / under his navmesh face's plane an agent keeps it (NavFaceWindowPatch); 0 = the engine's 1.5 m,
        /// and with both 0 the patch is not installed. The world's 32 m grid leaves 1.5 m on hills (the hill walks 2026-11-08).</summary>
        public static float NavFaceAboveM => Math.Max(0f, Float("nav_face_above_m", 0f));
        public static float NavFaceBelowM => Math.Max(0f, Float("nav_face_below_m", 0f));
        /// <summary>The player's party shown walking with them (Gameplay/Party/PartyPresence), men at most; -1 (default) =
        /// the whole party.</summary>
        public static int EscortSize => Math.Max(-1, Int("escort_size", -1));
        /// <summary>Parties at their real size near the player (Gameplay/Party/PartyPresence); 0 = the old PartyMirror.</summary>
        public static bool PartyPresence => Int("party_presence", 1) != 0;
        /// <summary>Orders for one soldier (Gameplay/Party/SingleOrders): look at one of your men, tap the key to cycle the
        /// order, hold it to give it. 0 = off.</summary>
        public static bool SingleOrders => Int("single_orders", 1) != 0;
        /// <summary>Single orders: an Attack order to a man with a bow, crossbow or throwing weapons and their ammunition is
        /// shot from where he stands (within 90 m) instead of closing in.</summary>
        public static bool SingleOrdersShoot => Int("single_orders_shoot", 1) != 0;
        /// <summary>Single orders: "use that gate / ladder / engine" -- the man walks to a free standing point of the machine
        /// under the aim; the machine's own AI starts him using it where it ticks (sieges).</summary>
        public static bool SingleOrdersUse => Int("single_orders_use", 1) != 0;
        /// <summary>Keyboard key for single-soldier orders (an InputKey name).</summary>
        public static string SingleOrderKey => Str("single_order_key", "D9");
        /// <summary>Controller button for single-soldier orders (an InputKey name). Default the View/Back button
        /// (ControllerLOption): the only pad button a singleplayer battle leaves unbound.</summary>
        public static string SingleOrderPad => Str("single_order_pad", "ControllerLOption");
        public static bool Routines => Int("routines", 1) != 0;
        public static bool Curfew => Int("curfew", 1) != 0;
        public static bool CurfewCastles => Int("curfew_castles", 1) != 0;
        public static int CurfewBribe => Math.Max(0, Int("curfew_bribe", 50));
        public static bool MarketDays => Int("market_days", 1) != 0;
        public static bool HolyDays => Int("holy_days", 1) != 0;
        public static string HolyDayBells => Str("holy_day_bells", "event:/mission/ambient/detail/distant_bells");
        public static bool Torches => Int("torches", 1) != 0;
        public static string TorchKey => Str("torch_key", "Home");
        public static string TorchPad => Str("torch_pad", "");
        public static int TorchColumnEvery => Math.Max(0, Int("torch_column_every", 10));
        public static bool TorchSpotting => Int("torch_spotting", 1) != 0;
        public static int Banter => Math.Max(0, Math.Min(2, Int("banter", 2)));
        public static bool Campfire => Int("campfire", 1) != 0;
        public static bool Properties => Int("properties", 1) != 0;
        public static bool Court => Int("court", 1) != 0;
        public static bool PropertyChildren => Int("property_children", 1) != 0;
        /// <summary>Your house's servant tells the town's talk, your hall's scribe the realm's news (Properties/Household).</summary>
        public static bool HouseNews => Int("house_news", 1) != 0;
        /// <summary>Letters written at your house's table or by your hall's scribe: "come to me", "ride with me", "meet me at ...", and a
        /// letter home to the family, answered with home news (needs messengers; Properties/LetterTable, Knowledge/Couriers).</summary>
        public static bool Letters => Int("letters", 1) != 0;
        /// <summary>A town's workshop quarters show its workshops' types: shop props and signs swapped as native's WorkshopMissionHandler
        /// does (Gameplay/Alive/WorkshopLook; needs native_workshops_&lt;world&gt;.tsv from tools/world/workshop_areas.py for the real radii).</summary>
        public static bool WorkshopLook => Int("workshop_look", 1) != 0;
        /// <summary>Town life depth (Gameplay/Alive/TownLife, BeggarTalk): children at play in the square (and indoors in rain), street vendors
        /// calling by what the market holds, the night watch's rounds with torches, drunkards out of the tavern at closing, the day's bells
        /// (noon, dusk curfew, market day), a coin for a beggar's rumour. Each its own switch.</summary>
        public static bool ChildPlay => Int("child_play", 1) != 0;
        public static bool NightWatch => Int("night_watch", 1) != 0;
        public static bool ClosingDrunks => Int("closing_drunks", 1) != 0;
        public static bool TownBells => Int("town_bells", 1) != 0;
        public static bool BeggarRumours => Int("beggar_rumours", 1) != 0;
        /// <summary>Test only: one of our lines mapped to native clips (Gameplay/Conversation/VoiceProbe, ModuleData/VoiceTest, tools/design/VOICE_LIPSYNC.md).</summary>
        public static bool VoiceTestMapping => Int("voice_test_mapping", 0) != 0;
        /// <summary>Our synthetic voices with lip sync (Gameplay/Conversation/VoiceLines, CweVoiceOverModel; the pack in ModuleData/Voice from
        /// tools/voice/voice_pack.py): the model is added at game start, so a change needs a restart.</summary>
        public static bool VoiceLines => Int("voice_lines", 1) != 0;
        /// <summary>A conversation partner removed while its clip plays: the clip and its lip sync let go first (VoiceLines.ReleaseSpeaker).</summary>
        public static bool VoiceRemovedGuard => Int("voice_removed_guard", 1) != 0;
        /// <summary>A text language other than English: a voiced line that reuses native's words (a door guard's) is shown translated, so it
        /// is found by its English source words instead (VoiceLines.SourceKey). Our own lines have no translation and are found either way.</summary>
        public static bool VoiceLinesOtherLanguages => Int("voice_lines_other_languages", 1) != 0;
        /// <summary>R-94 ambient talk (Gameplay/Alive/AmbientTalk, AmbientTalkRules; tools/design/AMBIENT_TALK.md; owner: ambient-talk lane): townsfolk
        /// who stand together talk to each other out loud as the player walks by, people bark as the player passes, hawkers call, in the voice
        /// pack's voices with lip sync, reacting to the town's news, weather, hour and the player. Only voiced lines play. Needs voice_lines.
        /// Proof: not yet (offline tests AmbientTalkRulesTests).</summary>
        public static bool AmbientTalk => Int("ambient_talk", 1) != 0;
        /// <summary>Ambient talk's chances in percent (100 as designed, 50 half as often, 200 twice; 0 silent).</summary>
        public static int AmbientTalkRate => Int("ambient_talk_rate", 100);
        /// <summary>Ambient talk's lines also shown in the chat log within 12 m.</summary>
        public static bool AmbientTalkSubtitles => Int("ambient_talk_subtitles", 1) != 0;
        /// <summary>Ambient talk's clips as 3D sounds (min 4 m, max 25 m), not flat as native's conversation clips; 0 = flat, heard only within 25 m.</summary>
        public static bool AmbientTalk3d => Int("ambient_talk_3d", 1) != 0;
        /// <summary>Ambient talk in 3D: metres within which a line plays at full volume (the user, 11-14: "audible"; a conversation at
        /// 10-15 m must be heard over the market).</summary>
        public static float AmbientTalkNear => Int("ambient_talk_near", 8);
        /// <summary>Ambient talk in 3D: metres at which a line has faded to nothing.</summary>
        public static float AmbientTalkFar => Int("ambient_talk_far", 30);
        /// <summary>D107 (R-94, owner ambient-talk lane): someone walking past who faces the player within bark reach (5 m on foot, 8 m
        /// riding) may remark in passing, looking at the player as they go; the voice follows them. Before, only people standing still
        /// in a settlement could speak, and townsfolk mostly walk, so the streets stayed quiet. Conversations still need two standing
        /// together. Needs ambient_talk. Proof: offline AmbientTalkRulesTests (Passing_*); in game play:things_passing (off arm
        /// play:things_passing_off). Not yet run.</summary>
        public static bool AmbientTalkPassing => Int("ambient_talk_passing", 1) != 0;
        /// <summary>More life by the hour (Gameplay/Alive/TownHours; the evening service is HolyDayLife's, the packed stalls MarketLook's): the bread queue
        /// at dawn, wash day at the well, the priest's evening service, stalls packed at market close, the lamplighter, market-day hand-carts.</summary>
        /// <summary>A city's new districts (People/Districts: native_districts_&lt;world&gt;.tsv from the world builder) are part of the visit area and get a
        /// crowd to the tier's budget within a bubble of the player (Alive/DistrictCrowd); lower_town_houses: two of the city's house doors stand in
        /// its lower town (native_house_doors_&lt;world&gt;.tsv; Interiors/InteriorCatalog). Both do nothing without their files.</summary>
        public static bool DistrictCrowd => Int("district_crowd", 1) != 0;
        /// <summary>One crowd budget for the visited town (People/SettlementPeople.CrowdBudget): the native cast's generic strollers are the budget; every
        /// extra the life systems spawn outdoors (children's play, queues, carts, the work life, events...) sends one native stroller home for as long as it
        /// stands, so the town stays as full as native, not fuller. Logged per settlement by system.</summary>
        public static bool TownCrowdBudget => Int("town_crowd_budget", 1) != 0;
        /// <summary>Properties, round two (Gameplay/Properties): a house can be rented for 30 days at the door (and the rent paid at the servant) instead
        /// of bought; the household's daily round in your hall and house (steward at his desk, captain on patrol, chaplain at prayers, ...);
        /// your children's own lines in the hall and house.</summary>
        public static bool HouseRent => Int("house_rent", 1) != 0;
        public static bool HouseholdRound => Int("household_round", 1) != 0;
        public static bool ChildrenLines => Int("children_lines", 1) != 0;
        /// <summary>Village raid leftovers (Gameplay/Raids): the village's cast runs for the doors when a raid ends the visit instead of vanishing;
        /// volunteers forced from the village walk out and fall in behind you; the looters bend to the houses' doorsteps with native clips.</summary>
        public static bool RaidCastRuns => Int("raid_cast_runs", 1) != 0;
        public static bool RaidVolunteers => Int("raid_volunteers", 1) != 0;
        public static bool RaidLootPose => Int("raid_loot_pose", 1) != 0;
        /// <summary>The map's army overlay over the world (KingdomClan/ArmyOverlayView): the native ArmyOverlay movie and ArmyMenuOverlayVM while you are
        /// in an army (cohesion, food, the members; manage it); a key gives it the cursor (needs phase4_build).</summary>
        public static bool ArmyOverlay => Int("army_overlay", 1) != 0;
        public static string ArmyOverlayKey => Str("army_overlay_key", "SemiColon");
        public static bool LowerTownHouses => Int("lower_town_houses", 1) != 0;
        /// <summary>The triumph (Alive/Triumph; CITIES_1200.md 1.3 and 4.6): after a won campaign the army returns to its capital and is received
        /// in the Byzantine order. triumph_crowd_max live agents at most (marchers and spectators); triumph_at the capitals that hold one (ids,
        /// comma separated, * for all); triumph_standin stages the Empire's triumph at Epicrotea's main street while Diathma has no route plan.</summary>
        public static bool Triumph => Int("triumph", 1) != 0;
        public static int TriumphCrowdMax => Math.Max(60, Int("triumph_crowd_max", 400));
        public static string TriumphAt => Text("triumph_at", "town_EN2");
        public static bool TriumphStandin => Int("triumph_standin", 1) != 0;
        public static bool BreadQueue => Int("bread_queue", 1) != 0;
        public static bool WellWashDay => Int("well_wash_day", 1) != 0;
        public static bool EveningService => Int("evening_service", 1) != 0;
        public static bool MarketClose => Int("market_close", 1) != 0;
        public static bool Lamplighter => Int("lamplighter", 1) != 0;
        public static bool MarketCarts => Int("market_carts", 1) != 0;
        public static bool HallScribe => Int("hall_scribe", 1) != 0;
        /// <summary>Your hall's steward opens the clan's books (the native clan screen: fiefs, parties, governors, income) and your hall's
        /// scribe lays the realm's business before you (the native kingdom screen on the open decision: votes, policies, proposals, armies);
        /// the screens' actions are the phase4 fixes' (needs phase4_fixes).</summary>
        public static bool HallRealm => Int("hall_realm", 1) != 0;
        /// <summary>The dungeon guard takes prisoners left in the keeping of a fortification of your realm and shows the prisoners of
        /// your own (Properties/PrisonTalk): native's donate / manage prisoners screens from the guard instead of a menu.</summary>
        public static bool PrisonTalk => Int("prison_talk", 1) != 0;
        /// <summary>Metres within which a party shows all its men; out to party_thin_radius a few representatives.</summary>
        public static float PartyFullRadius => Math.Max(50f, Int("party_full_radius", 350));
        public static float PartyThinRadius => Math.Max(PartyFullRadius + 50f, Int("party_thin_radius", 700));
        /// <summary>AI parties the campaign has engaging or fleeing the player move at what their men can do, not at the clock's
        /// march, and their men ride or run with them (Gameplay/Party/PartyPursuit); 0 = every party marches. Off until a
        /// perf run passes (play:pursuit; not run in game, 2026-10-31).</summary>
        public static bool PartyPursuit => Int("party_pursuit", 1) != 0;
        /// <summary>A 100-man party's speed in a chase, m/s, by day: all on foot (a man's run); all riders (a pack's gallop,
        /// below a good horse alone). Native's own party speed scales it (PartyPursuit.ChaseSpeed).</summary>
        public static float PartyPursuitFootSpeed => Math.Max(1f, Float("party_pursuit_foot_speed", 4.4f));
        public static float PartyPursuitHorseSpeed => Math.Max(PartyPursuitFootSpeed, Float("party_pursuit_horse_speed", 9f));
        /// <summary>The navmesh A* cap (faces per search) while a chase runs (AStarCapPatch.Scope); 0 = none.</summary>
        public static int PartyPursuitPathCap => Math.Max(0, Int("party_pursuit_path_cap", 16384));
        /// <summary>New move targets for men in a chase, per update (2 a second), over all parties.</summary>
        public static int PartyPursuitRetargets => Math.Max(1, Int("party_pursuit_retargets", 60));
        /// <summary>With party_pursuit: native's engage decision sees the player's real speed, not his roster's model speed
        /// (Gameplay/Party/PursuitAi).</summary>
        public static bool PartyPursuitRealSpeed => PartyPursuit && Int("party_pursuit_real_speed", 1) != 0;
        /// <summary>With party_pursuit: the player's own run winds him (Gameplay/Survival/RunWind), down to party_pursuit_jog_speed
        /// m/s after party_pursuit_run_seconds of a full run at Athletics 0.</summary>
        public static bool PartyPursuitRunWind => PartyPursuit && Int("party_pursuit_run_wind", 1) != 0;
        public static float PartyPursuitRunSeconds => Math.Max(10f, Float("party_pursuit_run_seconds", 120f));
        public static float PartyPursuitJogSpeed => Math.Max(1f, Float("party_pursuit_jog_speed", 3f));
        /// <summary>A man without a formation in a fight walks to his enemy as soon as he stands out of his reach, target or not, and
        /// keeps after him (OpenWorldBattles.CloseStep): the player's fights and the battles the world shows. Off until play:closein
        /// has run (not run in game, 2026-11-01).</summary>
        public static bool FightCloseIn => Int("fight_close_in", 1) != 0;
        /// <summary>Seconds a man stands out of his reach before he is walked in.</summary>
        public static float FightCloseInSeconds => Math.Max(0.5f, Float("fight_close_in_s", 1.5f));
        /// <summary>The navmesh A* cap (faces per search) while a fight runs with fight_close_in; 0 = none.</summary>
        public static int FightCloseInPathCap => Math.Max(0, Int("fight_close_in_path_cap", 16384));
        /// <summary>With fight_close_in: as a shown battle ends the beaten run and the winners walk on, nobody fades in view.</summary>
        public static bool FightShownEnds => FightCloseIn && Int("fight_close_in_shown_ends", 1) != 0;
        /// <summary>Nobody of a fight vanishes before the player's eyes (finish list 16): as any fight here ends -- the player's own, a
        /// stale one, a shown one with fight_close_in off -- whoever nobody sees goes, the beaten run and go once unseen, everyone else
        /// stands down and walks back into his party's column (OpenWorldBattles.StandDown); the stall's "they flee" and the stragglers
        /// run instead of fading where they stand; and no give-up timer fades a man in view: he walks away until nobody sees him. Off
        /// until play:permanent has run (not run in game, 2026-11-04).</summary>
        public static bool PartyPermanent => Int("party_permanent", 1) != 0;
        /// <summary>fade_mount_after_rider (HOTFIX row 33; 0 = 0.1 exactly): native's FadeOut(false, true) removes the horse at once
        /// while its rider fades, and native then reads the removed horse through him (Native+0x6E6D4D, run 20261114_192032).
        /// 1: PartyPresence's five fades keep the horse under a slowly fading rider and fade it once he has gone (read per call); 2: also a
        /// prefix on Agent.FadeOut for every caller (applied at the mission's start). Either: our party formation set skips a rider
        /// whose horse has already gone (Gameplay/SafeFade). On at 1 since the 1.5.7 release (pair 20261114_203038 / 20261114_204140).</summary>
        public static int FadeMountAfterRiderLevel => Int("fade_mount_after_rider", 1);
        /// <summary>fade_unseen_together (HOTFIX row 45; default 0 while being proven): PartyPresence's five fades remove an UNSEEN man
        /// and his horse at once (Agent.FadeOut(true, true)); a man in view keeps fade_mount_after_rider's slow fade. Native removes an
        /// unseen agent at once even on a slow fade, so level 1's rider-alone fade removed mounted riders while their horses stayed,
        /// and the parallel agent tick then touched a removed agent: Native+0x32978B, runs 20261115_163047, 20261116_002928,
        /// 20261116_010459 (crash trail: riders spawned and faded unseen in 7 ms, the crash 39 ms later). Gameplay/SafeFade.Out.
        /// Owner: the faster-builds lane (for the relay). Proof (set: pair, one DLL 74107283): on 20261116_013650 STORY PASS, the
        /// whole soak with no native exception; off 20261116_014041 crashed (Native+0x60053B). On in the profile; a profile-only
        /// proof run still to come.</summary>
        public static bool FadeUnseenTogether => Int("fade_unseen_together", 1) != 0;
        public static bool FadeMountAfterRider => FadeMountAfterRiderLevel > 0;
        /// <summary>Past PopDistance (200 m) a man in the camera's view cone counts as seen unless something solid hides him or he is
        /// farther than party_pop_far_m (Gameplay/Party/PartyPresence.Hidden): men there wait to appear or go. A ray per such man and
        /// look; off until perf's frame check.</summary>
        public static bool PartyPopOccluded => Int("party_pop_occluded", 1) != 0;
        public static float PartyPopFarMetres => Math.Max(200f, Float("party_pop_far_m", 450f));
        /// <summary>pop_view (D069, D075; the user 11-27 "no visible pop in for anything"; owner things-todo-wild): past 200 m a thing in
        /// the camera's view cone may appear or vanish only when it would be under 4 px tall at 1080 lines with the camera's real field of
        /// view, or the land (or a solid body at its top and middle) hides it (Gameplay/Logic/PopView, Party/PartyPresence.PopView.cs).
        /// Every spawner that asks PartyPresence.Hidden (parties, townsfolk, dogs, hideout men), animals (no more "past 380 m unseen") and
        /// bird flocks (placed and removed out of sight). Rays at most 16 a tick, answers kept 0.3 s. Replaces party_pop_occluded and
        /// party_pop_far_m once it ships. 0 until its R1 pair (pop counts and frames).</summary>
        public static bool PopView => Int("pop_view", 0) != 0;
        /// <summary>party_inside_built_land (army-movement-roads, relay 11-27; claude/customspawns-compat): a party whose campaign spot maps
        /// outside the built scene (a window build such as rm89*, a piece of the map) is not shown, so no man is spawned over nothing
        /// at the window's edge. For every party; Custom Spawns adds more of them near gates. 0 = as before. Unproven: offline
        /// (CustomSpawnsRulesTests); its run is things_customspawns' pair.</summary>
        public static bool PartyInsideBuiltLand => Int("party_inside_built_land", 1) != 0;
        /// <summary>compat_customspawns (army-movement-roads, relay 11-27 approved; claude/customspawns-compat): optional compatibility with
        /// the Custom Spawns API and its packs (Calradia at War), only when CustomSpawns.dll is loaded (Gameplay/Compat/CustomSpawnsCompat):
        /// its night's spawns stepped one party a frame instead of all in one tick (est. 25-100 ms at its multiplier 6), at most
        /// compat_customspawns_near_max of its parties within 3 km of the player, its Win32 error box sent to our log. We never bundle
        /// it or edit its config. 0 = Custom Spawns runs as it is. Unproven: offline only (CustomSpawnsRulesTests); its run is
        /// things_customspawns with -ExtraModules "CustomSpawns*CalradiaAtWar", paired with the same word without them.</summary>
        public static bool CompatCustomSpawns => Int("compat_customspawns", 1) != 0;
        /// <summary>compat_model_reattach (mod-compat workstream 1, owner mod-audit, 12-06): our rule lines are postfixes on native's
        /// Default* models; when another mod's model in the 1.5.7 model stack neither calls down nor calls native, native never runs and
        /// our line is lost. At session launch the live stack is walked (ModelReattachRules) and the same postfix is put on the override
        /// where the call ends. Nothing happens without such a model (the game without mods is unchanged). Offline only so far
        /// (ModelReattachRulesTests; the 12-06 static scan found one case: AdonnaysTroopChanger's volunteer model over own_economy).</summary>
        public static bool CompatModelReattach => Int("compat_model_reattach", 1) != 0;
        /// <summary>compat_hub (the master compat patch, the user 12-06: "a master patch that makes all our mods compatible and also ensures
        /// they all have a way to interact well with our open world mod"; owner relay; tools/design/MASTER_COMPAT.md): once per campaign the
        /// loaded modules are matched to ModuleData/compat_manifest.tsv (every mod of tools/design/MOD_AUDIT.md: its bridges and our
        /// integration submod) and compat_report.txt is written; one line on screen only when a mod needs attention (left off by the audit,
        /// too old for 1.5.7, our world not last). Changes no behaviour. Off: no report. Proof: xUnit CompatHubRulesTests; no game run yet.</summary>
        public static bool CompatHub => Int("compat_hub", 1) != 0;
        /// <summary>compat_rewriter (mod-compat workstream 1, owner mod-audit, relay GO 12-06): the separate module CalradiaWorldEngine.Compat
        /// loads before other authors' mods and hands the game a 1.5.7 rewrite of each allowlisted DLL (pinned by name and SHA-256;
        /// Living Wanderers, Kingdom Politics Expanded, Promoted): removed calls go to shims, missing abstract members forward to the
        /// model under. That module loads before this one, so it reads only a player's own line (compat_rewriter=0 in this module's
        /// battle_settings.txt); this key records the default. Proven offline (CompatRewriterTests; harmonycheck on the rewrites: no
        /// TypeLoad, no missing ref on a live path). Not in a release package until each listed mod's licence is checked.</summary>
        public static bool CompatRewriter => Int("compat_rewriter", 1) != 0;
        /// <summary>mod_places (MOD_COMPAT_PLAN workstream 4, owner things-todo-wild; tools/design/MOD_PLACES.md): a quest a mod starts (any
        /// QuestBase from an assembly that is neither the game's nor ours: Weekly Quests, Dramalord, Fourberie...) takes place somewhere
        /// real, read as native knows it (its giver, the objects it tracks, the settlements, heroes and parties it holds): the start is news
        /// at the settlement it names (a Knowledge fact the people there tell), its end too, and each named place is a marker for R-162's
        /// minimap (ModPlacesBehavior.Markers). Inert without a mod's quest in the game. Offline only (ModPlaceRulesTests).</summary>
        public static bool ModPlaces => Int("mod_places", 1) != 0;
        /// <summary>mod_quest_scenes (mod_places): a mod's quest still going has its mission listeners replayed on each visit to a settlement
        /// (BeforeMissionOpened and the rest, where a quest puts its people into a settlement's locations), as the four native quests
        /// already have (Quests/VisitMissionEvents.Allowed), so its characters stand in the cast. Each listener's failure is caught and logged.</summary>
        public static bool ModQuestScenes => Int("mod_quest_scenes", 1) != 0;
        /// <summary>diplomacy_news (MOD_COMPAT_PLAN workstream 4): with Diplomacy loaded, a faction a clan raises in a kingdom (its civil war; no
        /// native event) is told: a Knowledge fact. Patched by type name, no reference to its DLL. Its treaties are living-letters' crier_treaties,
        /// not this. Offline only.</summary>
        public static bool DiplomacyNews => Int("diplomacy_news", 1) != 0;
        /// <summary>shown_crowd_wealth (R-163 B3, owner things-todo-wild; tools/design/MOD_SHOWN_IN_WORLD.md): the strollers of a town, castle or
        /// village (Townsfolk) scale with its live prosperity or hearth (ShownInWorldRules.CrowdFactor: rich 1.2, poor 0.8, looted 0.45,
        /// hungry 0.8), read every 30 s, so any mod's change to prosperity shows as a busier or thinner place. Offline only (ShownInWorldRulesTests).</summary>
        public static bool ShownCrowdWealth => Int("shown_crowd_wealth", 1) != 0;
        /// <summary>shown_herd_wealth (R-163 B3): a farm's beasts (R-145 farm_livestock rows, built for a middling village) follow the nearest
        /// village's live hearth at stocking time: thin pens when poor, a quarter more when rich, none when looted (HerdSize). Offline only.</summary>
        public static bool ShownHerdWealth => Int("shown_herd_wealth", 1) != 0;
        /// <summary>shown_place_relation (R-163 B3): pass reactions (R-148) read what the place thinks of the player -- its lord's relation and
        /// its notables', 6 to 4 (PlaceRelation) -- not the lord's alone, so mods that raise relation with a town's notables show in
        /// greetings and snubs. Offline only.</summary>
        public static bool ShownPlaceRelation => Int("shown_place_relation", 1) != 0;
        /// <summary>shown_hall_relation (R-163 B3): the lord's hall door (InteriorAccess) reads the player's live relation with the lord: a friend
        /// (30+) is let past native's clan-tier bar, an enemy (-40 or worse) must pay the guard (ColdBribe) where native would open. War and
        /// crime stay native's. Off: native's verdict only. Offline only.</summary>
        public static bool ShownHallRelation => Int("shown_hall_relation", 1) != 0;
        /// <summary>shown_council_news (R-163 B3): the crier (alive_events) also reads a matter put to a kingdom's council (KingdomDecisionAdded:
        /// native's or any mod's decision) and a clan's sharp rise in influence or fall into disgrace (a daily look at Clan.Influence; one cry
        /// per clan a week), each also a Knowledge fact the realm's towns hold. Offline only.</summary>
        public static bool ShownCouncilNews => Int("shown_council_news", 1) != 0;
        /// <summary>shown_money_changer (R-163 B3): with a money mod loaded (BannerLord Banks, Simple Bank, Agriculture Estate, Dynamic War
        /// Banks, Banks of Calradia, Banner Kings), the town's richest merchant notable is its money-changer: the bank options of
        /// mod_menus_as_talk are offered by them (kind mod_moneychanger), they greet by the player's purse, and any townsman can say where
        /// to find them. Inert without a money mod. Offline only.</summary>
        public static bool ShownMoneyChanger => Int("shown_money_changer", 1) != 0;
        /// <summary>minimap (R-162, the user 12-04: "a mini map that lives in the bottom left so people know where they are"; R-163 B2, owner the
        /// relay's map-UI agent; tools/design/MOD_MAP_UI.md): a round parchment disc in the bottom-left (WorldMap/MinimapView), drawn from the baked
        /// precise sheet and atlas (GUI/MapTextures), with the player's arrow, the towns, castles and villages about, spotted camps and a north
        /// mark; hidden in talk, menus, fights, pop-ups, indoors and under the open map; the minimap key hides it. Offline only
        /// (MinimapRulesTests); not compiled or seen in a game yet. Player off line: minimap=0.</summary>
        public static bool Minimap => Int("minimap", 1) != 0;
        /// <summary>minimap_rotate (minimap): 1 the disc turns so the way the camera faces is up; 0 north up.</summary>
        public static bool MinimapRotate => Int("minimap_rotate", 1) != 0;
        /// <summary>minimap_radius_m (minimap): metres on the ground from the disc's middle to its rim (at least 150).</summary>
        public static float MinimapRadiusM => Math.Max(150f, Float("minimap_radius_m", 900f));
        /// <summary>minimap_key (minimap): the key that hides and shows the disc; NumpadMultiply (the numpad's *) is free of every key table and
        /// of the keys our code polls (KeyRulesTests). Rebindable in Options > Keys > Open world.</summary>
        public static string MinimapKey => Str("minimap_key", "NumpadMultiply");
        /// <summary>mod_map_ui (R-163 B2, the map-UI adapter; tools/design/MOD_MAP_UI.md): whatever a quest or another author's mod tracks for the
        /// campaign map (VisualTrackerManager, MapTrackerManager's followed parties, mod_places' markers) is a wax pin, a banner or an army
        /// mark on the minimap (beyond the disc, on its rim, so its bearing shows), the nearest is named under the disc, and people answer
        /// "I'm looking for... on an errand" with the way to it (AskDialogue's errand topic). Reads three game lists twice a second; no patch.
        /// Inert with nothing tracked. Offline only (MinimapRulesTests, TrackedWayRulesTests). Player off line: mod_map_ui=0.</summary>
        public static bool ModMapUi => Int("mod_map_ui", 1) != 0;
        /// <summary>compat_fourberie_rumours (F3; MOD_COMPAT_PLAN workstream 8, owner things-todo-wild; tools/design/COMPAT_FOURBERIE.md): with Fourberie
        /// loaded, a scheme of persuasion or pressure that ends (a scam, an incited rebellion, a forced tribute, extortion, a gang trial: read from the
        /// result game menu's id on the native GameMenuOpened event, no patch) leaves a rumour a Knowledge fact at the place, told by the market
        /// 10-22 hours later, at most 3 a day. Changes none of Fourberie's state. Offline only (FourberieRulesTests).</summary>
        public static bool CompatFourberieRumours => Int("compat_fourberie_rumours", 1) != 0;
        /// <summary>compat_fourberie_witnesses (F4; same design page): a Fourberie crime (a murder, a heist, a robbery, sabotage, a prison break) that
        /// someone saw (LawLogic.Witness: within 30 m, a clear line) or that failed is the player's R-150 Crime deed (held by those in sight, told by the
        /// keeper, shifting prices), and the town notes the sighting for its guards; one nobody saw is news of an unnamed crime. Fourberie's own
        /// crime-rating changes are not repeated. Offline only.</summary>
        public static bool CompatFourberieWitnesses => Int("compat_fourberie_witnesses", 1) != 0;
        /// <summary>Compat workstream 8 (tools/design/COMPAT_DIPLOMACY.md; owner living-letters): Diplomacy in the world, only when it is
        /// loaded (Compat/Diplomacy). 0 = Diplomacy runs as it is. Built 12-06, offline-tested (DiplomacyRulesTests); no game run (the
        /// user, 12-05: build whole, the user playtests).</summary>
        public static bool CompatDiplomacy => Int("compat_diplomacy", 1) != 0;
        /// <summary>Diplomacy D2: its "send a messenger" rides as our envoy under a white banner on the roads; the lord rides to parley
        /// or sends word of where he waits (Knowledge/Couriers.Envoy). 0 = its own invisible messenger (which waits for the campaign
        /// map state: it does not arrive while the player is in our world).</summary>
        public static bool CompatDiplomacyEnvoys => Int("compat_diplomacy_envoys", 1) != 0;
        /// <summary>Diplomacy D1: alliances made and ended, calls to arms and trade pacts (native events, with or without Diplomacy), and
        /// Diplomacy's non-aggression pacts, are cried in the towns of both realms (Alive.ProclamationsBehavior).</summary>
        public static bool CrierTreaties => Int("crier_treaties", 1) != 0;
        /// <summary>Compat workstream 8 (tools/design/COMPAT_BELLUM.md; owner living-letters): Bellum Civile in the world, only when it is
        /// loaded (Compat/Bellum). 0 = Bellum runs as it is. Built 12-06, offline-tested (BellumRulesTests); no game run.</summary>
        public static bool CompatBellum => Int("compat_bellum", 1) != 0;
        /// <summary>Bellum B1: a rising formed, each house that joins it, its war and its end are cried in the realm's towns and kept as facts.</summary>
        public static bool CompatBellumCries => Int("compat_bellum_cries", 1) != 0;
        /// <summary>Bellum B2: in a rising's first week its member lords with free parties ride to the leader's town and stay up to three
        /// days (held as courier errands, released by HoldUntil).</summary>
        public static bool CompatBellumRally => Int("compat_bellum_rally", 1) != 0;
        /// <summary>Compat workstream 8 (tools/design/COMPAT_FEASTMOD.md; owner living-letters): FeastMod (Feast and Gatherings 2.5.0) in the
        /// world, only when it is loaded (Compat/FeastMod; no patches, its state read). 0 = FeastMod runs as it is. Built 12-06,
        /// offline-tested (FeastRulesTests, HallRulesTests); no game run.</summary>
        public static bool CompatFeastMod => Int("compat_feastmod", 1) != 0;
        /// <summary>compat_mod_data_repair (relay 12-07, Compat/ModDataRepair.cs): before new-game, clans and characters with no defined
        /// culture (InterestingClans names "Culture.neutral") get the kingdom's or neutral_culture. Proof: pending (bisect runs 20261207_1111xx).</summary>
        public static bool CompatModDataRepair => Int("compat_mod_data_repair", 1) != 0;
        /// <summary>FeastMod F2: a feast, wedding, funeral or birthday gathering begun is cried in the host realm's towns; the player's own
        /// also when it ends.</summary>
        public static bool CompatFeastModCries => Int("compat_feastmod_cries", 1) != 0;
        /// <summary>FeastMod F3: its gatherings fill the lord's hall (RoomLife's hall gathering, its tone by kind); castles get its guests
        /// in the hall too (FeastMod adds them for towns only).</summary>
        public static bool CompatFeastModHall => Int("compat_feastmod_hall", 1) != 0;
        /// <summary>FeastMod F4: a guest met at a gathering takes one toast (or condolence) from the player: +1 relation, +2 of his culture,
        /// once per guest per gathering (its "Mingle" menu in talk).</summary>
        public static bool CompatFeastModTalk => Int("compat_feastmod_talk", 1) != 0;
        /// <summary>compat_customspawns: the most Custom Spawns parties within 3 km of the player before a spawn site that near is refused
        /// (their sites favour the player's area 4:1; at multiplier 6 about 32 bands would be born within 2 km of Sargot).</summary>
        public static int CompatCustomSpawnsNearMax => Math.Max(0, Int("compat_customspawns_near_max", 6));
        /// <summary>compat_living_economy (r138-variety, relay 12-06 approved; tools/design/COMPAT_LIVING_ECONOMY.md, MOD_COMPAT_PLAN workstream 8):
        /// with Bannerlord Living Economy (ISKL, Nexus 10796, BetterEconomy) loaded, its numbers show in the world (Gameplay/Compat/
        /// LivingEconomyBridge, read-only, by name): a market's stalls thin and heap by its stock over target (MarketLook), the bread
        /// queue stands all day in a food dearth up to ten long, taking its places from the town's strollers (BreadQueue), a caravan's
        /// animals carry the load its specialty names (PartyPacks), and a rich town's square is busier than a poor one's (SettlementPeople's
        /// crowd budget). We never bundle, edit or patch it. 0 = as before. Unproven: offline (LivingEconomyRulesTests); its run is
        /// compat_living_economy (-ExtraModules BetterEconomy), paired with the same word without it.</summary>
        public static bool CompatLivingEconomy => Int("compat_living_economy", 1) != 0;
        /// <summary>R-158 (tools/design/AII_BRIDGE.md; owner: the R-137 lane, relay 12-01): the AI Influence bridge. With AI Influence
        /// loaded, loads CalradiaWorldEngine.AII.dll from our bin (never without it: nothing of R-158 runs) and feeds AI Influence's
        /// official Modding API (7) where its people stand, what is in sight, who they are and what they know; one voice per person.
        /// No LLM calls of our own. On (relay 12-02): offline proof (AiiRulesTests); the user's next play checks it (AII_BRIDGE.md).</summary>
        public static bool CompatAiInfluenceBridge => Int("compat_aiinfluence_bridge", 1) != 0;
        /// <summary>R-158: with the bridge on, the world rule, turn context and character notes. 1 (inert unless the bridge is on).</summary>
        public static bool CompatAiiContext => Int("compat_aii_context", 1) != 0;
        /// <summary>R-158 1b (the user 12-02: "You should be able to talk to all characters with ai influence"; owner r137-route-a;
        /// tools/design/AII_BRIDGE.md "Talk to everyone"): a Talk prompt on every friendly person of ours no other talk takes (field
        /// workers, farm families, travellers, carters, camp men, roadside people) opens AI Influence's talk with them
        /// (Scene.ApproachPlayer); people keep one stable id across visits. Inert unless the bridge is on. Being built: unproven.</summary>
        public static bool CompatAiiTalkAll => Int("compat_aii_talk_all", 1) != 0;
        /// <summary>R-158 1b: our people remember the player: the last 3 exchanges per person (AI Influence's own words), saved, fed back
        /// in their notes; forgotten after 60 days unseen. Inert unless the bridge is on. Being built: unproven.</summary>
        public static bool CompatAiiPersonMemory => Int("compat_aii_person_memory", 0) != 0;
        // R-158 wave 1 (the user 12-02: "Yes go ahead with everything for ai influence"; owner: the aii-wave1 lane; tools/design/
        // AII_BRIDGE.md "Wave 1"). All inert unless the bridge is on; none makes AI Influence send a request. Being built: proven
        // offline only (AiiWave1Tests); the talk itself is the user's play (the doc's checklist, a line per switch).
        /// <summary>R-158 wave 1: the veto table. A resident's reply loses AI Influence's party orders and its own "attack" (its
        /// settlement fight is unproven in our in-place world, audit AII-6). Our own actions are validated with or without it.</summary>
        public static bool CompatAiiVeto => Int("compat_aii_veto", 0) != 0;
        /// <summary>R-158 wave 1 #1: every talk gets the weather now and over the last six hours, and the day's work from our work
        /// calendar; a worker's notes name his own labour. The world rule forbids inventing weather.</summary>
        public static bool CompatAiiWeatherWork => Int("compat_aii_weather_work", 0) != 0;
        /// <summary>R-158 wave 1 #2: an innkeeper's notes carry up to four real leads: standing troubles (R-126 jobs) and the valley's
        /// places told of (the land table). Nothing invented; a lead given is not offered again for an hour.</summary>
        public static bool CompatAiiInnNews => Int("compat_aii_inn_news", 0) != 0;
        /// <summary>R-158 wave 1 action cwe_point_way: the speaker turns to a listed place and the player is told where it lies.</summary>
        public static bool CompatAiiPointWay => Int("compat_aii_point_way", 0) != 0;
        /// <summary>R-158 wave 1 action cwe_mark_place: a listed place is pencilled on the player's map.</summary>
        public static bool CompatAiiMarkPlace => Int("compat_aii_mark_place", 0) != 0;
        /// <summary>R-158 wave 1 action cwe_give_lead: a standing R-126 job is told to the player (the rumour learned, its giver's
        /// place and the stretch pencilled). Any resident carries one from near his home; the innkeeper more (compat_aii_inn_news).</summary>
        public static bool CompatAiiGiveLead => Int("compat_aii_give_lead", 0) != 0;
        /// <summary>R-158 wave 1 action cwe_offer_work: a worker at a site sets the player to work beside him (alive_work_tasks' "Lend
        /// a hand", once a site a day).</summary>
        public static bool CompatAiiOfferWork => Int("compat_aii_offer_work", 0) != 0;
        /// <summary>R-158 wave 1: our true local facts (raids, robberies, deaths, prices, deeds) go to AI Influence's heroes nearby as
        /// local news (World.ReportLocalNews): 2 a settlement and 8 in all a day, none twice in 3 days.</summary>
        public static bool CompatAiiLocalNews => Int("compat_aii_local_news", 0) != 0;
        /// <summary>R-158 wave 1: a deed of the player's goes into the history of up to 3 heroes who were where it was seen
        /// (Npcs.AddHistoryNote); a hero holds at most 3 in 30 days.</summary>
        public static bool CompatAiiDeeds => Int("compat_aii_deeds", 0) != 0;
        /// <summary>R-158: with the bridge on, a person AI Influence has voiced gets no voice from our pack (text only). 1 (inert
        /// unless the bridge is on).</summary>
        public static bool CompatAiiVoiceOwner => Int("compat_aii_voice_owner", 1) != 0;
        /// <summary>R-158 test lever (not a feature): play:things_aiinfluence's talk arm. 1 = the word says two lines to a resident
        /// through AI Influence, which spends the player's own AI backend (Player2 credits): the user's call (relay 12-01). 0 = the
        /// word sends no request.</summary>
        public static bool CompatAiiTestTalk => Int("compat_aii_test_talk", 0) != 0;
        /// <summary>R-158 test lever (not a feature): the freeze probe. With the bridge on, each frame over 100 ms gets an "aii probe" line:
        /// our timed work in it (world systems, the bridge's snapshot, our conversation name-plate patch) and the AI Influence events that
        /// landed in it, so a half-second stall per AI line can be put on them or on us (audit AII-2).</summary>
        public static bool CompatAiiFreezeProbe => Int("compat_aii_freeze_probe", 0) != 0;
        /// <summary>R-147 x R-158 wave 2, hailed on the road (owner things-todo-wild; tools/design/R147_AII_WAVE2.md): with AI Influence,
        /// the person of a live roadside scene (the broken wagon, the wounded man, refugees, pilgrims, the lost child) walks up to a
        /// passing player and speaks first (Scene.ApproachPlayer), their reason the scene's real state; agreeing to help runs our
        /// own consequence (mod:cwe_help_here). One hail per 4 minutes, never the same kind twice in a row (AiiHailRulesTests).
        /// Inert unless the bridge is on. Gated on AII-2 (the stall per AI line) before it is turned on. Offline only.</summary>
        public static bool CompatAiiHailed => Int("compat_aii_hailed", 0) != 0;
        /// <summary>pop_view_props (D122; owner things-todo-wild, 2026-11-30): the props and lights pop_view left out wait for the
        /// player not to see them change (Gameplay/Logic/PopWaitRules, asking PartyPresence.Hidden with each thing's size). A lord's
        /// camp past 520 m is struck a prop at a time, each unseen (not packed in one frame), and packed at once only past the range
        /// where a tent is under 4 px (about 950 m); a breaking camp no longer drops what is left after 3 minutes; tents are judged
        /// 4.5 m tall. Town torches and braziers light at dusk, go out at dawn and at the 450 m reach only unseen (5 minutes at most).
        /// An inn yard's door torches and fire go up and down only unseen. A stuck worker is put at his work point only when he and
        /// the point are both unseen (no 77 m jump after 45 s). Signposts are made and taken away only unseen. Needs pop_view=1
        /// for an honest answer (off, past 200 m counts as unseen). 0 until its game word play:popin_ride (pop_gate_log=1) shows the
        /// camp, torch and signpost kinds with no POP; xUnit PopWaitRulesTests.</summary>
        public static bool PopViewProps => Int("pop_view_props", 0) != 0;
        /// <summary>Parties that see a fight here react to it (finish list 17, Gameplay/Party/Witnesses): join a side native's own rule
        /// lets them (MapEvent.CanPartyJoinBattle) by role, odds, faction, their leader's character and relations; flee; or keep out.
        /// Joining is native's own join (the party on the MapEvent's side), so the campaign decides the outcome. Off until
        /// play:witnesses has run (not run in game, 2026-11-04).</summary>
        public static bool PartyWitnesses => Int("party_witnesses", 1) != 0;
        /// <summary>In a fight, "Call {party} to help" at a man of a party outside it: it decides at once by the witnesses' rule, being
        /// asked counting for something (Gameplay/Party/CallHelp). Off until play:callhelp has run (not run in game, 2026-11-04).</summary>
        public static bool PartyCallHelp => Int("party_call_help", 1) != 0;
        /// <summary>Looking at a ridden horse gives the prompt for its rider (native focus drops a horse with a rider altogether:
        /// MissionMainAgentInteractionComponent.FocusTick; Gameplay/Party/RiderFocusPatch). Off until the playtest's eye check.</summary>
        public static bool PartyHailRiders => Int("party_hail_riders", 1) != 0;
        /// <summary>A lord leading his party in the field is met through the native party encounter ("Hail" / "Confront", the meeting
        /// talk with its field options), not a plain mission talk. Off until play:haillords has run (not run in game, 2026-11-04).</summary>
        public static bool PartyHailLords => Int("party_hail_lords", 1) != 0;
        /// <summary>Audit 1201 item 13 (0; owner medieval-research lane; tools/design/NO_MENU_SWEEP.md): hailing a party at peace
        /// is a talk only. Native's meeting menu is kept unseen, and when the talk ends with no other choice (Escape, "Never mind",
        /// after a trade) the encounter is left, not turned into native's encounter menu (leave / attack) over the road. A hostile
        /// choice in the talk stays native. Rules Party/HailRules (xUnit NoMenuRulesTests). Offline only so far.</summary>
        public static bool HailNoMenu => Int("hail_no_menu", 0) != 0;
        /// <summary>A party going into a settlement in the player's view walks on through its gate to the market or square, and one
        /// coming out comes through the gate (Gameplay/Party/PartyPresence.Arrivals). Off until play:arrivals has run (not run in
        /// game, 2026-11-01).</summary>
        public static bool PartyArrivals => Int("party_arrivals", 1) != 0;
        /// <summary>A lord's party (or an army) in a town, castle or village: its heroes go in to the keep (the square in a village), its
        /// men camp in a field outside the gate; a short stay is a rest by the road, tents go up past party_visit_rest_hours or by evening;
        /// an enemy near sends the men inside; leaving, the heroes come out and the camp is struck. An army waiting for its members
        /// musters the same way where it holds (Gameplay/Camp/AiCamps.Visits; ARMY_MOVEMENT 5.2, 5.2b). The campaign is untouched: only what
        /// the world shows. Off until play:visitcamps has run (not run in game, 2026-11-04).</summary>
        public static bool PartyVisitCamps => Int("party_visit_camps", 1) != 0;
        public static float PartyVisitRestHours => Math.Max(0.5f, Float("party_visit_rest_hours", 4f));
        /// <summary>A party on a road route shows on the road itself, within this many metres of its campaign position, where its
        /// simplified path cuts the road's bends (Gameplay/Party/PartyPresence.RoadSnap). Off until play:roadsnap has run (not run in
        /// game, 2026-11-01).</summary>
        public static bool PartyRoadSnap => Int("party_road_snap", 1) != 0;
        public static float PartyRoadSnapMetres => Math.Max(20f, Float("party_road_snap_m", 100f));
        /// <summary>An AI party takes the road if its time is at most the native path's x this (Roads/RoadRouting). A higher value puts
        /// more parties on roads, and makes their trips longer than the campaign's AI reckons.</summary>
        public static float RoadsAiSlack => Math.Max(1f, Float("roads_ai_slack", 1.15f));
        /// <summary>A party whose trip's road leg was not built when it pathed (the campaign's worker threads only ask for it) re-paths on
        /// the main thread once it is, at most 4 a frame (Roads/RoadRouting). 0: the native path for that whole trip, as before
        /// 2026-11-08 (run 20261108_134050: 273 of 328 trips near roads were left so).</summary>
        public static bool RoadsAiRepath => Int("roads_ai_repath", 1) != 0;
        /// <summary>A road leg whose straight cut leaves walkable campaign ground is cut again at the road's farthest point until it walks
        /// (Roads/RoadRouting). 0: the whole road is invalid for the trip, as before 2026-11-08.</summary>
        public static bool RoadsAiSplit => Int("roads_ai_split", 1) != 0;
        /// <summary>A road that itself crosses ground the campaign lets no land party walk (a pass over Mountain faces, a village's
        /// RuralArea: 293 of 1,419 segments on cwe_naval_hyw, road_route_census.py 2026-11-14) no longer voids the whole road route: the
        /// party leaves the road there by native's own path and rejoins it where it is walkable again (Roads/RoadRouting.Detoured).
        /// 0: such a route is invalid, as before (a third of the decided trips in run 20261114_234110). Owner: the r-89 lane.
        /// ON since 2026-11-16 (with march_route_going). Proven: run 20261115_235627 (160 trips, road legs walkable 17 -> 154); frame
        /// pair R1 off 20261116_025843 / on 20261116_044705, same DLL, gc 99: mean 20.6 / 20.6 ms, p95 32.6 / 32.8, p99 44.3 / 44.5, over
        /// 100 ms 5 / 5. The arms ran about 2 h apart, not back to back, and the GPU power limit was not read at either. README off line.</summary>
        public static bool RoadsAiDetour => Int("roads_ai_detour", 1) != 0;
        /// <summary>R-159 part A (army-movement-build; tools/design/ROAD_TRAFFIC.md): AI parties take the road from the first minute. Every
        /// pair of the road graph's gate nodes gets its leg built at the load, nearest first (under the loading screen at 8 ms a frame, then
        /// behind the asked pairs), each published both ways; and a walk onto or off the road that is not one straight walkable line follows
        /// native's own path instead of refusing the road (Roads/RoadRouting.WarmStep, RoadRoutingMove.NativeWay; rules Roads/RoadWarmRules,
        /// xUnit RoadWarmRulesTests). 0: legs built only when first asked for, as before (the user's session 12-01: 12 of 46 first trips
        /// on roads, 23 waiting for a leg, 17 refused onto or off). Not proven yet.</summary>
        public static bool AiRoadWarmstart => Int("ai_road_warmstart", 0) != 0;
        /// <summary>R-159 B1 (army-movement-build; tools/design/ROAD_TRAFFIC.md): a new game opens with villagers on the roads. On a new game each village of the
        /// world without a villager party runs native's own CreateVillagerParty and LoadAndSendVillagerParty once, half leaving their village
        /// within the first six hours and half placed part-way along the road to their town out of the player's sight (Alive/VillagerWarmStart;
        /// rules Alive/VillagerWarmRules, xUnit VillagerWarmRulesTests). Native makes the first only when a storehouse fills, days in (run
        /// 20261201_163329: 0 village parties moving in the valley at the start). A loaded game is left alone. Not proven yet.</summary>
        public static bool VillagerWarmstart => Int("villager_warmstart", 0) != 0;
        /// <summary>R-159 B2, LAND_MODEL step 9 (army-movement-build; tools/design/ROAD_TRAFFIC.md): ordinary people walk the ways near the player,
        /// the runtime of SARGOT_PEOPLE.md P3 fed by the settlement ledger's trips and ways (ledger_<world>/trips.tsv, ways.tsv; land_trips and the
        /// road graph until a world has a ledger). RoadLifeRules decides how many groups a stretch shows (LAND_MODEL caps: 4 groups, 20 people) and of what kind; a group
        /// is spawned 400-700 m off where it can't be seen, walks its trip's road edges, and is dropped beyond 700 m once out of sight
        /// (Alive/RoadTraffic; rules Alive/RoadTrafficRules, xUnit RoadTrafficRulesTests). Not proven yet.</summary>
        public static bool RoadTraffic => Int("road_traffic", 0) != 0;
        /// <summary>R-125 (army-movement-build; tools/design/ROAD_PARTIES.md): parties take the road for trips from 200 m (a third of a short
        /// trip to reach it), join and leave it at its nearest point, and a trip that leaves the road graph rides as far as it goes
        /// (Roads/RoadRouting.TryMove, rules Roads/RoadJoin, RoadKnots, xUnit RoadJoinTests, RoadKnotsTests); a villager party goes in knots. A tier raster that does not hold the roads is dropped.
        /// Needs roads_ai. Ride pair on MiniHy (hyw), same DLL c26d666e, warm:6, by road Sargot-V6_2-V1_1-Sargot, gc 99, back to back:
        /// off 20261123_164248 / on 20261123_171312: trips on roads 1,561 / 14,451 (14,003 by this rule); met within 60 m of a road 4 / 8 (4 / 5 without bandits),
        /// mean gap 78 / 86 s; frames mean 20.8 / 20.3, p95 30.6 / 29.9, p99 40.7 / 40.2, over 100 ms 5 / 6 (none in road code).
        /// Valley window pair on Hybrid rm89v4, DLL 17a64649, same settings, gc 99, GPU limit 140 W, back to back, least free 9.8 GB:
        /// off 20261123_174649 / on 20261123_180637: met within 60 m of a road 4 / 8 (3 / 5 without bandits), longest gap 424 / 316 s;
        /// frames mean 17.8 / 17.8, p95 21.0 / 21.3, p99 30.0 / 30.5, over 100 ms 3 / 1; road main thread worst 4.4 ms a frame.
        /// Eye-height shots 20261123_184042. ON since 2026-11-23 (relay); README off line.</summary>
        public static bool RoadsMove => Int("roads_move", 1) != 0;
        /// <summary>A shown party marches in order: scouts, vanguard, the lord and his banners, foot, archers, the train, rearguard, down the road
        /// or its own track; village parties in a loose file, bandits in a knot and off the roads (Gameplay/Party/PartyPresence.Column; ARMY_MOVEMENT.md).
        /// No agents added. Off until play:marchcolumn has run (not run in game, 2026-11-01).</summary>
        public static bool PartyColumn => Int("party_column", 1) != 0;
        /// <summary>With party_column: riders of the party ride ahead and on the flanks.</summary>
        public static bool PartyColumnScouts => PartyColumn && Int("party_column_scouts", 1) != 0;
        /// <summary>With party_column: the pack train walks between the main body and the rearguard; a host's is sized by its men.</summary>
        public static bool PartyColumnTrain => PartyColumn && Int("party_column_train", 1) != 0;
        /// <summary>R-89 (ARMY_MOVEMENT_TERRAIN 4.12, the world part): the men of a shown party walk at their kind's gait (foot 1.3 m/s, riders
        /// 1.7) whatever the host's size; a host the campaign moves slower than 1.0 m/s walks and halts like a column (halts of 45 s or more, its
        /// head never more than 50 m behind its campaign position), closing up and opening out from the head. The campaign is untouched.
        /// Owner: the r-89 lane. Not yet proven in a run (Gameplay/Party/PartyPresence.Gait; rules in MarchRules, xUnit MarchRulesTests).</summary>
        public static bool MarchGaitWorld => Int("march_gait_world", 1) != 0;
        /// <summary>R-89 (ARMY_MOVEMENT_TERRAIN 4.13): three paces for every party. Walk; quick march (foot 2.0 m/s, riders 2.6: tiredness from
        /// the third hour, then stragglers and lame horses, a slower walk the day after); all-out (a run at party_pursuit_foot_speed, a gallop at
        /// party_pursuit_horse_speed, for 1.5 and 1 game hours, then exhausted). AI parties choose by what they are about; the player sets his
        /// party's with march_pace_key. Owner: the r-89 lane. Not yet proven in a run (Gameplay/Party/MarchPaces; rules in MarchRules).</summary>
        public static bool MarchPaces => Int("march_paces", 1) != 0;
        /// <summary>With march_paces: the key that cycles the player's party through walk, quick march and all-out (an InputKey name).
        /// OpenBraces is the [ key: free of every key table and of the keys our own code polls (the census of run 20261114_223703;
        /// xUnit KeyRulesTests). It was N at first, which the free camera's orders poll.</summary>
        public static string MarchPaceKey => Str("march_pace_key", "OpenBraces");
        /// <summary>R-112 (tools/design/ENLISTED.md): serve as a soldier in a lord's army. Talk to a lord who leads an army ("I want to serve"),
        /// hand your own men over first, take the oath; the main party is then attached to his army (ArmyMembership), you march in his column
        /// and fight in his line as a recruit (no orders; the sergeant calls them). Slice A: enlisting, the column, the line, discharge.
        /// Owner: the fieldcraft lane. ON (slice A: proven by play:enlist, runs 20261117_045859 and 20261117_051128; Gameplay/Enlisted; rules in ServiceRules, xUnit ServiceRulesTests). Off line: enlist=0.</summary>
        public static bool Enlist => Int("enlist", 1) != 0 && !ServeAsSoldierDown;
        /// <summary>R-112, with enlist: the discharge a soldier asks of his lord ("I would like my discharge": honourable after the term, a release
        /// before it in a town, refused in the field). The army ending and desertion (crime rating with his kingdom, relation, the realm's patrols)
        /// are part of enlist itself, so a soldier can never be stuck. Owner: the fieldcraft lane. ON (proven by play:enlist, runs 20261117_045859 and 20261117_051128; off line: enlist_discharge=0).
        /// (ServiceRules.Decide; xUnit ServiceRulesTests).</summary>
        public static bool EnlistDischarge => Int("enlist_discharge", 1) != 0 && !ServeAsSoldierDown;
        /// <summary>compat_serveassoldier (R-112, army-movement-roads, the relay 12-06; Gameplay/Compat/ServeAsSoldierCompat): Serve as Soldier (module
        /// ServeAsSoldier, 1.5.7.6) replaces our Enlist. With it loaded at the start of a campaign, enlist and enlist_discharge act as 0 and
        /// the other parts of the compat hold (its wait menu unseen while the army moves, shown when it halts or camps, the army-fight adapter for any attached member, our loot
        /// of prisoners and the plundered gold yielding while it serves him). 0 = both run side by side. Not proven in a game yet.</summary>
        public static bool CompatServeAsSoldier => Int("compat_serveassoldier", 1) != 0;
        /// <summary>compat_sas_world (workstream 8 slice A, army-movement-build, the relay 12-06; Gameplay/Compat/ServeAsSoldier; tools/design/COMPAT_SERVEASSOLDIER.md):
        /// with Serve as Soldier loaded, its service shown in the world: the sergeant names the day's duty at dawn (sas_dawn_call), reads you your
        /// record when asked (sas_ask_sergeant), and the paymaster pays its wage weekly into your hand (sas_paymaster: SaS's daily wage is held
        /// back and kept in a ledger; a missed pay day is entered after two days; a discharge pays all). Inert without SaS. 0 = SaS plain. Not
        /// proven in a game yet.</summary>
        public static bool CompatSasWorld => Int("compat_sas_world", 1) != 0;
        public static bool SasDawnCall => CompatSasWorld && Int("sas_dawn_call", 1) != 0;
        public static bool SasAskSergeant => CompatSasWorld && Int("sas_ask_sergeant", 1) != 0;
        public static bool SasPaymaster => CompatSasWorld && Int("sas_paymaster", 1) != 0;
        /// <summary>compat_sas_world slice B (army-movement-build, the relay 12-06): sas_duty_scenes = the dawn call names where the duty's post is in the camp
        /// (picket, cooking fire, wounded tent, baggage cart) and a word is said when he stands there; sas_quartermaster = the quartermaster at the cart opens SaS's
        /// own weaponsmith talk (its equipment screen); sas_farewell = the sergeant's word when the service ends; sas_promotion_word = his word after SaS's promotion
        /// talk. Places and words only: SaS keeps every rule and number. Inert without SaS. 0 = SaS plain. Not proven in a game yet.</summary>
        public static bool SasDutyScenes => CompatSasWorld && Int("sas_duty_scenes", 1) != 0;
        public static bool SasQuartermaster => CompatSasWorld && Int("sas_quartermaster", 1) != 0;
        public static bool SasFarewell => CompatSasWorld && Int("sas_farewell", 1) != 0;
        public static bool SasPromotionWord => CompatSasWorld && Int("sas_promotion_word", 1) != 0;
        /// <summary>Set by ServeAsSoldierCompat.Detect at the start of a campaign while Serve as Soldier is loaded; Enlist and EnlistDischarge read it.</summary>
        public static bool ServeAsSoldierDown;
        /// <summary>A member of an army can save: native's army_wait menu is current but unseen while he walks with the army (ArmyMembership.HidesMenu), and SaveService.Blocker took it for "a menu is open", so the save, the quicksave and the autosaves were all refused (run 20261117_053402, an enlisted player; the same for a lord's army the player joined by talk). Owner: the fieldcraft lane. Proven by play:enlist_save (run 20261117_054451). Off line: save_in_army=0.</summary>
        public static bool SaveInArmy => Int("save_in_army", 1) != 0;
        /// <summary>R-89 (ARMY_MOVEMENT_TERRAIN 4.1): the ground, the slope along a party's way and lying snow slow it on the campaign, by its
        /// kind (a foot host, riders, a small band, a camel caravan), from the builder's going raster (going_&lt;scene&gt;.bin, tools/world/going_raster.py).
        /// Native's own forest and desert factors are not counted twice. Owner: the r-89 lane. Not yet run in a game (Gameplay/Party/MarchCampaign;
        /// rules MarchGoing, xUnit MarchGoingTests).</summary>
        public static bool MarchGoing => Int("march_going", 1) != 0;
        /// <summary>R-30 / R-89 (4.4): parties halt at night, by the real sun (option B). Not while chasing or fleeing; bandits keep moving; an
        /// Aserai caravan on desert ground in summer goes by night and rests through midday; a lord's host stops an hour before dark.
        /// Owner: the r-89 lane. Not yet run in a game; B's balance patches are not built (they wait for the soak).</summary>
        public static bool MarchDay => Int("march_day", 1) != 0;
        /// <summary>R-89 (4.10, D3): a lord's host of 100 or more halts an hour at noon, three in summer heat, none in winter or when chasing,
        /// fleeing or relieving. Owner: the r-89 lane. Not yet run in a game.</summary>
        public static bool MarchMidday => Int("march_midday", 1) != 0;
        /// <summary>R-89 (4.10, D3): a lord's host rests a day in camp after four marching days at home, after two in enemy land or on a hard
        /// stretch (a forced march lately, food under three days, under half its men healthy, morale under 30); never while chasing, fleeing,
        /// relieving or late for a muster. Morale +2 on a rest day. Owner: the r-89 lane. Not yet run in a game.</summary>
        public static bool MarchRestDays => Int("march_rest_days", 1) != 0;
        /// <summary>R-89 (4.5): with march_day, a party chasing, fleeing, relieving a siege or late for a muster marches on up to three hours
        /// past dark; the next day it moves at 85 % and loses 1 % of its mounts and foot (two nights running: 70 % and 2 %).
        /// Owner: the r-89 lane. Not yet run in a game.</summary>
        public static bool MarchForced => Int("march_forced", 1) != 0;
        /// <summary>R-89 (4.12, the campaign part, D10 d): a party's campaign speed comes from its kind's gait (foot 1.3 m/s, riders 1.7), not
        /// its size; native's cargo, herd, wounded, prisoner and morale factors stay. The day's friction hours and B's patches are not built.
        /// Owner: the r-89 lane. Not yet run in a game; it changes the campaign's balance, so it goes on only with the soak.</summary>
        public static bool MarchGait => Int("march_gait", 1) != 0;
        /// <summary>R-89 (4.2), the realistic road choice: an AI party takes the road when the road's time is within 1.5 x (a caravan
        /// 2.0 x) its native path's time on the going (forest, slope, snow from the going raster; in a world without one, the path's length
        /// x 1.27), instead of within roads_ai_slack (1.15) x the path's bare length. As shipped in 0.1 about 1 trip in 8 took the road
        /// (run 20261114_234110); the road census gives 77 % for hosts and 92 % for caravans at these figures. Needs roads_ai.
        /// Owner: the r-89 lane (Roads/RoadRouting.TryRoad, MarchCampaign.OffRoadTime; rule MarchGoing.TakesRoad, xUnit MarchGoingTests).
        /// ON since 2026-11-16 (with roads_ai_detour). Proven: run 20261115_235627 (160 trips: the road taken on 1 as shipped, 101 with
        /// both on); frame pair R1 off 20261116_025843 / on 20261116_044705, same DLL, gc 99: mean 20.6 / 20.6 ms, p95 32.6 / 32.8, p99
        /// 44.3 / 44.5, over 100 ms 5 / 5; road routes in the ride 7 of 44 decided off, 44 of 64 on. The arms ran about 2 h apart, not back
        /// to back, and the GPU power limit was not read at either. README off line.</summary>
        public static bool MarchRouteGoing => Int("march_route_going", 1) != 0;
        /// <summary>R-89 (4.3): a party that has crossed a bridge halts on the far side while its tail closes up: the extra time its men
        /// take over the open road's four lanes (300 foot on a 2-lane bridge: 2 game minutes; 1,000: 7). Not when chasing or fleeing.
        /// Owner: the r-89 lane. Not yet run in a game (MarchCampaign.CrossingScan; rules MarchCrossings).</summary>
        public static bool MarchCrossings => Int("march_crossings", 1) != 0;
        /// <summary>R-89 (4.3): with march_crossings, in a battle the campaign resolves by itself a defender caught astride a bridge by an
        /// attacker it failed to spot strikes with only the share of its host that is across (a third to two thirds).
        /// Owner: the r-89 lane. Not yet run in a game (MarchCampaign.SimPostfix on DefaultCombatSimulationModel.SimulateHit).</summary>
        public static bool MarchCrossingsSim => MarchCrossings && Int("march_crossings_sim", 1) != 0;
        /// <summary>The camp of a host or caravan held for the night (camp_ai): pitched from early evening, on clear ground off the road, in lines with
        /// fires, sentries and a picket line; its men in their places; struck at dawn out of the player's sight (Gameplay/Camp/AiCamps). Off until
        /// play:aicamp has run (not run in game, 2026-11-01).</summary>
        public static bool PartyCamp => Int("party_camp", 1) != 0;
        public static int PartyCampTents => Math.Max(1, Int("party_camp_tents", 16));
        public static int PartyCampFires => Math.Max(1, Int("party_camp_fires", 4));
        /// <summary>Prisoners walk behind their captors' column, chained neck to neck (Gameplay/Party/PartyPresence.Prisoners);
        /// 0 = not shown. Untested in game (2026-10-15).</summary>
        public static bool PrisonerColumn => Int("prisoner_column", 1) != 0;
        /// <summary>Prisoners walking behind one party at most (its column's full tier; a few in the thin tier).</summary>
        public static int PrisonerWalkers => Math.Max(0, Int("prisoner_walkers", 12));   // 40 until the 2026-10-16 frame-time regression
        /// <summary>Dirt-floor patches laid along the roads by RoadStreamer (two mesh entities every 3 m within 600 m). Off by
        /// default since roads R2 paint the roads into the terrain: with the R1 network the patches were ~2,400 entities
        /// around town_EN1 (frame-time regression 2026-10-16).</summary>
        public static bool RoadPatches => Int("road_patches", 0) != 0;
        /// <summary>Roads R6a (Gameplay/Roads/RoadSpeed): campaign parties faster on roads (T1 +20 %, T2 +12 %, T3 +6 %, the
        /// forest penalty cancelled on a road) and the player's mount held to 85 % off road in forest or on steep ground.
        /// Off by default until played (play:roads turns it on for its run).</summary>
        public static bool RoadsSpeed => RoadsForced || Int("roads_speed", 1) != 0;   // on since 2026-10-24 (G5)
        /// <summary>Roads R6b (Gameplay/Roads/RoadRouting): AI parties' campaign paths laid along the road graph when the
        /// road is at most 15 % slower than the native path. Off by default until played.</summary>
        public static bool RoadsAi => RoadsForced || Int("roads_ai", 1) != 0;   // on since 2026-10-24 (G5)
        /// <summary>Roads R6d (Gameplay/Roads/Signposts): signposts at junctions and gates near the player, read with the use key.</summary>
        public static bool RoadsSignposts => RoadsForced || Int("roads_signposts", 1) != 0;   // on since 2026-10-24: the loop is ridden by signpost
        /// <summary>R-127 asset 8 (Gameplay/Roads/Signposts): the signpost is our own carpentry, RuntimeAssets cwe_signpost_post with one
        /// cwe_signpost_arm a road turned along it (tools/assets/models/carpentry.py), in place of native's pole and shop signs. Owner: the
        /// asset lane. Off: proven offline only (tools/assets/models/test_carpentry.py, the sheet roadmap/assets/wayside_carpentry_sheet.jpg);
        /// no game run yet. If an asset does not load, the native pieces stand as before.</summary>
        public static bool SignpostCarpentry => Int("signpost_carpentry", 1) != 0;
        /// <summary>R-127 asset 8 (Gameplay/Alive/NoticeBoards): the board by a town's gate is RuntimeAssets cwe_notice_board_timber (posts, a
        /// boarded face under a lapped roof, pinned sheets) in place of native's shop sign on its base. Owner: the asset lane. Off: proven
        /// offline only, as signpost_carpentry. If the asset does not load, the shop sign stands as before.</summary>
        public static bool NoticeBoardTimber => Int("notice_board_timber", 1) != 0;
        /// <summary>play:roads: all of the above for the test run.</summary>
        public static bool RoadsForced;
        /// <summary>Bigger towns (CITIES_1200.md, tools/world/city_build.py): only these towns' district cells (city_* units) are shown (comma-separated ids, e.g. town_EN1); empty = every city built (city_districts below).</summary>
        public static string CityDistrictsAt => Str("city_districts_at", "");
        /// <summary>The scanned-rock pilot (tools/world/rock_pilot.py, NATIVE_GROUND_DESIGN 9): G3's Poly Haven rocks round
        /// Seonon's forest loop and Epicrotea's dry hills, merged per countryside cell (stream units tile_k*). 0: left out,
        /// for the side-by-side against native's rocks.</summary>
        public static bool RockPilot => Int("rock_pilot", 1) != 0;
        /// <summary>The streamed flora cells (tile_fn / tile_ff units: the pilots' hand-placed and tree-layer flora as merged
        /// entities, FLORA_ENTITY_STREAMING.md); 0 = not loaded. Present only in worlds built with --flora-cells.</summary>
        public static bool FloraCells => Int("flora_cells", 1) != 0;
        /// <summary>EntityFlags OR'ed onto the flora cells' entities as they come in (NativeSettlementLoader.FloraCellFlags; test for the
        /// trees' hard LOD switch: 1048576 = SmoothLodTransitions, 2048 = ComputePerComponentLod); 0 = none.</summary>
        public static uint FloraCellsEntityFlags => (uint)Math.Max(0, Int("flora_cells_entity_flags", 0));
        /// <summary>1 = the flora cells' trees (a world built --flora-trees-native: each cell's "t" blob) as native flora objects through the
        /// engine's flora renderer (FloraTrees.cs), the fix for build 65's tree blink; 0 = off (such a world's trees are then missing).</summary>
        public static bool FloraCellsTreesNative => Int("flora_cells_trees_native", 1) != 0;
        /// <summary>Main-thread ms a tick for making the cells' native trees (the engine update after them not counted).</summary>
        public static double FloraTreesBudgetMs => Math.Max(0.5, Float("flora_trees_budget_ms", 3f));
        /// <summary>flora_cells_trees_native: how far the cells' trees come in (m). 0 = as far as the far cells
        /// (flora_cells_far_out_m, 950 by default). More moves the seam to the layer far trees (x0.341 density) further out; each
        /// cell change re-chunks the touched kinds' resident trees (~0.27 us each: about 5 ms at N4 at 950 m, 8 ms at 1300 m).</summary>
        public static float FloraTreesOutM => Float("flora_trees_out_m", 0f);
        /// <summary>Test: N placed trees through the engine's flora system at the world's start (Gameplay/World/FloraCostTest); 0 = off.</summary>
        public static int FloraCostTest => Math.Max(0, Int("flora_cost_test", 0));
        public static string FloraCostTestKind => Str("flora_cost_test_kind", "tree_high_r_pine");
        public static float FloraCostTestSpacing => Math.Max(1f, Float("flora_cost_test_spacing", 10f));
        /// <summary>"x,y" scene metres: the test grid's centre.</summary>
        public static string FloraCostTestAt => Str("flora_cost_test_at", "22729,5300");
        /// <summary>Test (R-137 Route A's frame probe, FloraTreesProbe.cs): N probe managers for frameab's "tree probe" groups;
        /// 0 = off. Owner: the r137-route-a lane. Not yet run.</summary>
        public static int FloraTreesProbe => Math.Max(0, Int("flora_trees_probe", 0));
        public static int FloraTreesProbeTrees => Math.Max(1, Int("flora_trees_probe_trees", 720000));
        public static float FloraTreesProbeRadius => Math.Max(100f, Float("flora_trees_probe_radius", 5000f));
        public static float FloraTreesProbeBlock => Math.Max(32f, Float("flora_trees_probe_block", 512f));
        public static string FloraTreesProbeKind => Str("flora_trees_probe_kind", "flora_tree_spruce_mix");
        /// <summary>The same for the settlements' own pieces and far shells (test for the buildings' flicker on approach, the user
        /// 2026-11-03; 1048576 = SmoothLodTransitions, 2048 = ComputePerComponentLod); 0 = none.</summary>
        public static uint PiecesEntityFlags => (uint)Math.Max(0, Int("pieces_entity_flags", 0));
        /// <summary>Near flora cells (kinds seen to 100 m: rocks, brushwood, green mixes) streamed in within this, out beyond the next.</summary>
        public static float FloraCellsNearInM => Math.Max(120f, Float("flora_cells_near_in_m", 320f));
        public static float FloraCellsNearOutM => Math.Max(170f, Float("flora_cells_near_out_m", 320f));
        /// <summary>Far flora cells (shrubs, trees) streamed in within this, out beyond the next.</summary>
        public static float FloraCellsFarInM => Math.Max(300f, Float("flora_cells_far_in_m", 800f));
        public static float FloraCellsFarOutM => Math.Max(350f, Float("flora_cells_far_out_m", 950f));
        /// <summary>The near props' units (the rock pilot tile_k*: small things on the ground) load within
        /// this many metres of the player, like the flora round the camera, not at the settlements' 2,500 m.</summary>
        public static float NearPropsInM => Math.Max(200f, Float("near_props_in_m", 450f));
        /// <summary>... and go beyond this many (at least near_props_in_m + 50).</summary>
        public static float NearPropsOutM => Math.Max(250f, Float("near_props_out_m", 600f));
        /// <summary>Whether a city's district cells are shown (city_districts, city_districts_at).</summary>
        public static bool CityDistrictsShown(string town)
        {
            if (!CityDistricts) return false;
            string at = CityDistrictsAt.Trim();
            if (at.Length == 0) return true;
            foreach (string id in at.Split(','))
                if (id.Trim() == town) return true;
            return false;
        }
        public static bool SocietyHeraldry => SocietyForced || Int("society_heraldry", 1) != 0;
        /// <summary>R-102 (G3): a party's men spawned into the world carry its banner on their shields and wear its colours (Gameplay/Party/
        /// Livery), as native's battle troops do (Mission.GetAgentBuildDataToSpawnTroop); 0 = each spawner's own choice, as before.</summary>
        public static bool TroopLivery => Int("troop_livery", 1) != 0;
        /// <summary>D168 (army-movement-roads, 12-05): a party's banner bearers wield the banner in the off hand, as native bearers hold it
        /// (Mission.SpawnTroop wields; PartyPresence's SpawnAgent did not, so the pole lay across the man). 0 = as before. Not proven in a
        /// game yet (the user playtests the whole world).</summary>
        public static bool PartyBannerHeld => Int("party_banner_held", 1) != 0;
        /// <summary>D170 (army-movement-roads, 12-05): a party's rider at, or past, a place that stands halts where he is
        /// (<see cref="Gameplay.Party.MarchRules.RiderHolds"/>) instead of steering back for it, which made riders and small caravan
        /// escorts circle on the spot. 0 = as before. Not proven in a game yet.</summary>
        public static bool PartyRiderHold => Int("party_rider_hold", 1) != 0;
        /// <summary>D169 (army-movement-roads, 12-05): a foot column's men catch up on an even ramp from a brisk walk to a jog
        /// (<see cref="Gameplay.Party.MarchRules.FootColumnLimit"/>) rather than jumping to a jog at 8 m and sprinting past 40 m, which broke
        /// the column into runs and clumps. 0 = as before. Not proven in a game yet.</summary>
        public static bool PartyColumnEven => Int("party_column_even", 1) != 0;
        /// <summary>D171 (army-movement-roads, 12-05): the man the player hailed speaks for his party when he can
        /// (<see cref="Gameplay.Party.HailRules.AddressedSpeaks"/>), else a shown man of the partner's character, instead of a new foot
        /// soldier spawned in front who vanished after. 0 = as before. Not proven in a game yet.</summary>
        public static bool PartyTalkSameMan => Int("party_talk_same_man", 1) != 0;
        /// <summary>D172 (army-movement-roads, 12-05): while the player's meeting with a party is open, or he talks to it, its shown men
        /// stand (a lord rode on while his dialogue was open). 0 = as before. Not proven in a game yet.</summary>
        public static bool PartyTalkHalt => Int("party_talk_halt", 1) != 0;
        /// <summary>D167 (army-movement-roads, 12-05): a damaging blow on a peaceful party's man or horse warns; the next within a minute,
        /// or a man down, is native's hostile action (crime, relation, war) and its encounter. 0 = no reaction, as before. Not proven in a
        /// game yet.</summary>
        public static bool PartyStrikeReaction => Int("party_strike_reaction", 1) != 0;
        /// <summary>D167: a party's man or pack animal the player kills stays dead (off the roster, the train place left empty) instead of
        /// being shown again behind him. 0 = as before. Not proven in a game yet.</summary>
        public static bool PartyFallenStay => Int("party_fallen_stay", 1) != 0;
        /// <summary>D167 (army-movement-roads, 12-05): a pack animal or rider's horse the player kills can be searched on foot: a share of
        /// the party's goods (pack animals) or the horse's harness, to the player's inventory. 0 = no loot, as before. Not proven in a game
        /// yet.</summary>
        public static bool PartyCarcassLoot => Int("party_carcass_loot", 1) != 0;
        /// <summary>D167: a rider who loses his horse keeps his place with the riders instead of walking off to the foot column. 0 = as
        /// before. Not proven in a game yet.</summary>
        public static bool PartyUnhorsedStays => Int("party_unhorsed_stays", 1) != 0;
        /// <summary>compat_retinues (workstream 8, army-movement-build, the relay 12-06; Gameplay/Compat/Retinues): with Retinues loaded, its
        /// "is this a combat mission" answer, cached once per Mission and always no in our one open-world mission, is pinned to the truth (yes while a
        /// fight of ours runs), so the player's custom troops take their chosen field, siege or naval kit in our in-place fights. Inert without
        /// Retinues. 0 = left as it is. Not proven in a game yet.</summary>
        public static bool CompatRetinues => Int("compat_retinues", 1) != 0;
        /// <summary>Mod compatibility workstream 3 (army-movement-roads, the relay 12-06): a speaker whose culture native does not know (a mod's) or has
        /// none is cast in his side's accent, else the town's, else one the pack has, the same each time (ModPartyRules.AccentFor), instead of
        /// throwing in native's accent model (a null culture) or staying silent on the road; native cultures are untouched. 0 = as before.</summary>
        public static bool VoiceAccentFallback => Int("voice_accent_fallback", 1) != 0;
        /// <summary>Workstream 3: a man of a mod's party whose troop has no battle clothes is given his culture's basic troop's kit (PartyKit) instead of
        /// spawning bare. Troops with a kit are untouched. 0 = as before.</summary>
        public static bool PartyKitFallback => Int("party_kit_fallback", 1) != 0;
        /// <summary>Workstream 3: at most party_groups_per_update new party groups are made each half second (PartyPresence), so a mod that drops a
        /// crowd of parties beside the player is built up over a few updates, not in one frame. 0 = all at once, as before.</summary>
        public static bool PartyGroupsSpread => Int("party_groups_spread", 1) != 0;
        public static int PartyGroupsPerUpdate => Math.Max(1, Int("party_groups_per_update", 4));
        public static bool SocietyRecognition => SocietyForced || Int("society_recognition", 1) != 0;
        public static bool SocietyLaw => SocietyForced || Int("society_law", 1) != 0;
        /// <summary>Town fights (user, 2026-10-19; Gameplay/Society/LawLogic): a blow on a townsman, villager or guard is a
        /// crime when seen -- the victim flees or fights back, the guards come, native crime rating, capture on defeat. On by
        /// default; society_law adds contraband searches and bounty hunters.</summary>
        public static bool TownFights => SocietyLaw || Int("town_fights", 1) != 0;
        public static bool SocietyParley => SocietyForced || Int("society_parley", 1) != 0;
        public static bool SocietyForced, SocietyForceSearch, SocietyForceSurrender, SocietyForceDuel;
        public static bool? SocietyForceDisguise;
        /// <summary>The world's water planes shown within this many metres of the player (Gameplay/World/WaterStreamer;
        /// the water fill bakes tens of thousands); 0 = all, always. 1500 m: 1,870 of 48,778 planes shown at Epicrotea, light test 116-125 ms -> 22-36 ms (2026-10-19).</summary>
        public static float WaterDrawRadius => Math.Max(0f, Float("water_draw_radius", 1500f));
        /// <summary>The world's water falls (build_native_scene --water-falls; Gameplay/World/WaterStreamer): 1 = as built,
        /// 0 = the fall sheets are not streamed and the cwe_falls props (foam, sounds, waterfall_a) are removed at load --
        /// build 68's falls showed sheets over dry slopes (look68 fall_2, 2026-11-04).</summary>
        public static bool WaterFalls => Int("water_falls", 1) != 0;
        /// <summary>R-50 stage 3 (owner: the sloped-rivers lane; built 2026-11-14, not yet proven -- no run id): 1 = a world built
        /// with --river-slope-reaches draws its sloped rivers as ribbons near the player (Gameplay/World/WaterRibbons, from
        /// water_ribbons_&lt;scene&gt;.tsv); 0 = off (such a world then shows no water on those channels: the kill switch for
        /// diagnosis). Worlds without the file: nothing either way.</summary>
        public static bool WaterRibbons => Int("water_ribbons", 1) != 0;
        /// <summary>water_ribbons: metres of river a texture repeat spans (u downstream, v across).</summary>
        public static float WaterRibbonsUvM => Float("water_ribbons_uv_m", 10f);
        /// <summary>water_ribbons: main-thread ms a frame for making ribbon meshes and the streaming pass.</summary>
        public static float WaterRibbonsBudgetMs => Float("water_ribbons_budget_ms", 0.5f);
        /// <summary>R-133 step 4 (owner: the water-physics lane; built 2026-11-29, offline only -- no run id): 1 = the ribbons take
        /// the 2D water bake (water_flow_&lt;scene&gt;.tsv, tools/world/water_bake.py): each chunk's speed from the simulated water,
        /// and the per-vertex flow and foam in the vertex colours (alpha kept 255 for native's shader, which reads nothing else
        /// of them; our river shader reads all four). 0 = as before. No file: as before, logged.</summary>
        public static bool WaterRibbonsFlow => Int("water_ribbons_flow", 1) != 0;
        /// <summary>water_ribbons_end_taper (R-133 step 5, owner R-133, built 2026-12-01 offline, no run id): a ribbon end that meets no
        /// other water narrows to a point over its last two sections (RibbonEnds) instead of a straight cut (vc13 river_fast).</summary>
        public static bool WaterRibbonsEndTaper => Int("water_ribbons_end_taper", 0) != 0;
        /// <summary>R-133 step 5 (owner: the water-physics lane; built 2026-11-29, offline only -- no run id): 1 = the ribbons' water
        /// drawn by our river shader (Shaders/cwe_river_water_surface.rs, tools/water/make_river_shader.py) through the shared shader
        /// hooks: the baked flow per vertex, rougher fast water, white water where the bake says. Needs shader_hooks_shared=1
        /// (else logged, native's shader) and water_ribbons=1. 0 = native's shader.</summary>
        public static bool WaterRiverShader => Int("water_river_shader", 1) != 0;
        /// <summary>R-133 (relay 12-02, "the shader from War Sails sea"): the ribbons' water material by name, drawn with
        /// wat_canal_clear_2's flags (only its colours and textures change). Default wat_canal_clear_2 = as before.</summary>
        public static string WaterRibbonsMaterial => Str("water_ribbons_material", "wat_canal_clear_2");
        /// <summary>water_river_shader: the defines a water.rs compile must have on to be ours (comma-separated).</summary>
        public static string WaterRiverShaderDefines => Str("water_river_shader_defines", "");   // (empty: every water_surface.rs compile; run 20261201_003055)
        /// <summary>water_river_shader: the pack's local-water pixel shaders failed once so the stage compiles ours ("size:checksum",
        /// ';'-separated; empty = none). The DLL decides, as sky_own_pack_ps: not in the profile. Default: the ribbons'
        /// permutation computed offline (RiverShaderRules.PackSums, tools/water/river_pack_proof.py; vc13 run 2 drew native's
        /// shader because this list was empty).</summary>
        public static string WaterRiverShaderPack => Str("water_river_shader_pack", Gameplay.World.RiverShaderRules.PackSums);
        /// <summary>Test: 1 = while the first ribbons are made, log every pixel shader create and every unclaimed compile (to find
        /// water_river_shader_pack and the defines); nothing is failed.</summary>
        public static bool WaterRiverShaderProbe => Int("water_river_shader_probe", 0) != 0;
        /// <summary>Test (R-133 step 5 diagnosis, after run 20261201_043917 drew native's look with ours compiled): 1 = our river
        /// shader's debug variant, which tints the water by what the flow branch finds (blue: no placement; magenta: outside the
        /// flow texture; yellow: placed and inside, no water there; green: the flow). Never on in a release.</summary>
        public static bool WaterRiverShaderDebug => Int("water_river_shader_debug", 0) != 0;
        /// <summary>Milliseconds a frame the settlement loader may spend reading pieces (at least one piece a frame while one
        /// is due); 4 by default.</summary>
        public static double StreamBudgetMs => Math.Max(0.5, Float("stream_budget_ms", 4f));
        /// <summary>No piece read on a frame that follows one longer than this many ms (0 = off).</summary>
        public static float StreamSkipOverMs => Math.Max(0f, Float("stream_skip_over_ms", 0f));
        /// <summary>stream_far_gap_frames (0, D160, S2 12-02; 0 until its R1 pair): a settlement beyond stream_far_pacing_m reads its pieces at least
        /// this many frames apart, each on a frame with room for it (Logic/StreamPaceRules), at 3x whatever the frame. 0: every other frame.</summary>
        public static int StreamFarGapFrames => Int("stream_far_gap_frames", 0);
        /// <summary>stream_far_target_ms (32, D160): the frame a far piece may make (last frame + the usual piece step), with stream_far_gap_frames.</summary>
        public static float StreamFarTargetMs => Float("stream_far_target_ms", 32f);
        /// <summary>stream_bodies_own_frame=ms (0 = off): a frame whose deferred settlement bodies took at least this long reads no
        /// piece (the next one does: never two such frames in a row), so a body batch and a piece read don't land on one frame.</summary>
        public static float StreamBodiesOwnFrameMs => Math.Max(0f, Float("stream_bodies_own_frame", 0f));
        /// <summary>physics_adds_window=F frames (0/1 = off: bodies every frame, as before). The loader's deferred settlement
        /// bodies (pieces copied without physics) wait until the oldest has waited F frames, then all that wait go into the
        /// physics world on that one frame, within physics_adds_cap_ms. Every frame that adds a static body makes PhysX
        /// re-merge its whole static box manager on one thread (~1.1 M boxes, G3's BATTLE_SCALING.md), so the same bodies on
        /// fewer frames = fewer merges. The same bodies, in the same order, at most F frames later (they belong to settlements
        /// streaming in 1-4 km out; agents meet them hundreds of metres later). Nothing is dropped.</summary>
        public static int PhysicsAddsWindow => Math.Max(0, Math.Min(120, Int("physics_adds_window", 0)));
        /// <summary>The main-thread time a physics_adds_window release frame may spend switching bodies on (the rest go the
        /// next frame; one piece always goes).</summary>
        public static double PhysicsAddsCapMs => Math.Max(0.5, Float("physics_adds_cap_ms", 8f));
        /// <summary>physics_adds_window's reach guard: a waiting piece whose box is within this many metres of an agent, a
        /// missile, a siege weapon or a stepped-world PhysX dynamic gets its bodies at once (as with the switch off). The same
        /// reach set and radius as G3's mover parking (physx_park_movers_m).</summary>
        public static float PhysicsAddsReachM => Math.Max(50f, Float("physics_adds_reach_m", 300f));
        /// <summary>Beyond this many metres a settlement being streamed in reads at most one piece every other frame within
        /// stream_far_budget_ms (0 = every settlement at the full stream_budget_ms rate).</summary>
        public static float StreamFarPacingM => Math.Max(0f, Float("stream_far_pacing_m", 1000f));
        /// <summary>The per-frame read budget of a settlement beyond stream_far_pacing_m (one piece is always read).</summary>
        public static double StreamFarBudgetMs => Math.Max(0.1, Float("stream_far_budget_ms", 2f));
        /// <summary>A piece whose read took stream_stall_read_ms or more means the disk or a lock is stalling (the same pieces read
        /// in 5 ms on other rides): settlements beyond stream_far_pacing_m read nothing for this many ms after it, so the next
        /// reads are not on the main thread in the same stall (0 = off).</summary>
        public static double StreamStallBackoffMs => Math.Max(0f, Float("stream_stall_backoff_ms", 0f));
        public static double StreamStallReadMs => Math.Max(50f, Float("stream_stall_read_ms", 250f));
        /// <summary>1 = every piece file is read ahead on a worker before the main thread's Scene.Read touches it (settlement and
        /// tile pieces after their unpack, nearest first; far-shell chunks before their shell loads), and the main thread reads
        /// only pieces whose read-ahead is done: a stalled disk or antivirus scan then stalls the worker, not a frame
        /// (perf_piece_reads.md: a 4.1 s piece read in play, 2026-11-03). 0 = as before. On from 11-15 (pair ra0 / ra1).</summary>
        public static bool StreamReadAhead => Int("stream_read_ahead", 1) != 0;
        /// <summary>stream_margin_standin_m (light-4, R-121, 2026-11-24; 0 = off): a settlement whose pieces are all in, once the
        /// player is this many metres beyond its load radius (StreamIn 2,500 m), hides its pieces and shows its far stand-in
        /// (far shell or map model) until it is removed at StreamOut (3,200 m) or the player comes back within the load radius.
        /// Visibility only: nothing is read or removed. Run 20261124_124122 rode 4.5 min with town_B5's 246 pieces held at
        /// 2.5-3.2 km: ~15k more render objects a frame (31-37k against 14k standing there), window p95 36.3 ms. It shows and
        /// hides the stand-in the way the loader's own load-in does (fade_what), and only while the settlement is more than 70
        /// degrees off the camera's view (StreamMarginRules.InView: the swap seen at 2.6 km pops, run 20261124_180016). Pair
        /// 20261124_154659 / _160617 (=100, before the view rule): forest stretch p95 36.7 -> 28.2 ms.</summary>
        public static float StreamMarginStandinM => Math.Max(0f, Float("stream_margin_standin_m", 100f));
        /// <summary>A settlement's pieces merged k at a time as they are unpacked (on the worker): k neighbouring pieces' entities
        /// in one scene file, read with one Scene.Read. A piece read costs ~13 ms whatever is in it (R1 runs 20261107_181706
        /// and _204057, 50 loads: read+copy = 13.1 ms a piece, no per-entity term), so fewer, fuller reads load the same
        /// content in fewer milliseconds. Settlements only (not tiles, flora or city cells); not with stream_read_ahead.
        /// 1 = as built. Default 3 since 2026-11-08: R1 mean 35.1 -> 30.4 ms, loading 42.5 -> 20.4 s; interiors and siege
        /// smokes clean, siege-layer counts identical to 1 (runs 20261108_004403 / _011532).</summary>
        public static int StreamPieceMerge => Math.Max(1, Math.Min(8, Int("stream_piece_merge", 3)));
        /// <summary>interiors_piece_merge=k (0 or 1 = off): an interior scene's pieces merged k at a time as it unpacks, as
        /// stream_piece_merge does for settlements -- one read per k pieces at the interiors' own cadence (not ring arenas).
        /// Default 3 since 2026-11-08 (S2's three INT pairs): unmerged, the core rooms were not ready at 60 s in 3 of 3 runs; merge 2
        /// at 42.8 s, merge 3 at 22-28 s. Loading frames could not be told apart at the day's ~6 ms noise, and the entry spike
        /// (98-204 ms) comes unmerged too. All runs were clean (20261108_002639 .. _104624).</summary>
        public static int InteriorsPieceMerge => Math.Max(1, Math.Min(8, Int("interiors_piece_merge", 3)));
        /// <summary>A read-ahead this slow (ms) means the disk is stalling: settlements beyond stream_far_pacing_m read nothing
        /// for stream_read_ahead_backoff_ms after it.</summary>
        public static double StreamReadAheadSlowMs => Math.Max(10f, Float("stream_read_ahead_slow_ms", 100f));
        public static double StreamReadAheadBackoffMs => Math.Max(0f, Float("stream_read_ahead_backoff_ms", 2000f));
        /// <summary>1 = the settlement loader's scratch scene is dropped on a frame of its own that reads no piece, and logged apart
        /// ("scratch drop N ms"): its Scene.ClearAll first waits for an engine job thread to run everything queued before it, up to
        /// 449 ms on a stalling machine, and that wait was being counted (and felt) as a piece read (tools/re/SCRATCH_DROP.md). 0 = the
        /// drop happens inside the next piece read, as before.</summary>
        public static bool ScratchDropOwnFrame => Int("scratch_drop_own_frame", 0) != 0;
        /// <summary>Pieces read into one scratch scene before it is dropped (20 = as before). The drop's wait is an engine job queue's
        /// backlog, not the scene's size, so fewer drops mean fewer waits; but each Read walks every entity already in the scratch scene.</summary>
        public static int ScratchBatch => Math.Max(1, Math.Min(400, Int("scratch_batch", 20)));
        /// <summary>1 (with scratch_drop_own_frame) = scratch drops wait for a still camera (the camera moved under 2 cm and turned under
        /// 0.2 deg since the last frame, or a conversation is on): a full scratch scene keeps taking pieces while the camera moves, up
        /// to scratch_batch_cap, and is dropped at once when that is reached; while the camera is still, a scratch scene holding any
        /// piece is dropped early.</summary>
        public static bool ScratchDropWhenStill => Int("scratch_drop_when_still", 0) != 0;
        /// <summary>The most pieces a scratch scene takes while scratch_drop_when_still waits for a still camera (0 = 2 x scratch_batch).</summary>
        /// <summary>A settlement or tile of at most this many pieces does not drop the scratch scene when it is complete: the next unit's
        /// pieces go on top, and scratch_batch (or scratch_batch_cap) drops it. 224 of a ride's 400 drops were such units' (1-2 piece
        /// tiles and flora cells; perf scratch rides 2026-11-03). 0 = every unit drops it when complete, as before.</summary>
        public static int ScratchKeepSmall => Math.Max(0, Int("scratch_keep_small", 0));
        /// <summary>A far-shell chunk counts as this many pieces toward scratch_batch (default 1): the scratch scene, which every Read
        /// walks, is dropped after fewer chunks. G3 (121nb): town_V1's 16 chunks in one scratch scene, Scene.Read 47 -> 84 ms.</summary>
        public static int FarShellScratchWeight => Math.Max(1, Int("far_shell_scratch_weight", 4));
        public static int ScratchBatchCap => Int("scratch_batch_cap", 0) > 0 ? Math.Min(800, Int("scratch_batch_cap", 0)) : 2 * ScratchBatch;
        /// <summary>1 = at the world's end, by either route, the scene's entity-removed callback into the mission is switched off
        /// (Gameplay/World/WorldExit): on a quit with the world up its cost is entities x live agents, about 0.1 s a man. To the main menu
        /// run once (520 agents, a load after it: passed); the quit route not yet, so off.</summary>
        public static bool ExitSkipAgentNotify => Int("exit_skip_agent_notify", 1) != 0;
        /// <summary>1 = quitting to the desktop does not clear the world's scene (SceneLayer.ClearSceneOnFinalize off): the process is
        /// going, and that is the 11-15 s left with no agents at all. Never when going back to the main menu. Not run yet, so off.</summary>
        public static bool QuitSkipSceneClear => Int("quit_skip_scene_clear", 1) != 0;
        /// <summary>quit_scene_view_off (mods-open-world 12-07): 1 = with quit_skip_scene_clear, the world scene left up at a quit to the
        /// desktop has its view switched off, so the render thread stops drawing it while the engine deletes its render globals (the
        /// quit-time crash Native+0x25F8A6 with mod batches 1 and 2, runs 20261207_131522 and 20261207_185101). Not proven yet, so 0.</summary>
        public static bool QuitSceneViewOff => Int("quit_scene_view_off", 0) != 0;
        /// <summary>1 = on the way to the main menu, the world's scene clear (in Mission.FinalizeMission, 4.7 s) runs without the entity
        /// registry's two per-entity look-up-and-erase passes; the vectors are set empty after it (Gameplay/World/ExitRegistrySkip). Off until a pair.</summary>
        public static bool ExitRegistrySkip => Int("exit_registry_skip", 1) != 0;
        /// <summary>1 = when ProgramData has no compiled terrain shaders for the world, copy the release's pack
        /// (TerrainShaderPack\&lt;scene&gt;: the engine's .sacx files and mapping, with pack_id.txt) into place before the load, if
        /// it was compiled for these exact world files and this game build (TerrainShaderCache.SeedFromPack): a first start
        /// without the ~15 min compile. No pack, or any mismatch: the engine compiles as before. On since 1.5.7's proof (P1 20261114_200302: first start 2 min 47 s instead of 20 min 11 s).</summary>
        public static bool TerrainShaderPack => Int("terrain_shader_pack", 1) != 0;
        /// <summary>1 = the same skip for the campaign map's scene, cleared inside MapScreen.OnFinalize (1.0-1.2 s) once the world is
        /// leaving, by either route (Gameplay/World/ExitRegistrySkip). Code default 1, as the profile (pair FRZX_m2 / m3). Profile proof
        /// on 1.5.7 (no set: words, MiniHy): runs 20261114_152849 (menu: 310 ms), _154149 / _164159 (quit: 242 / 240 ms).</summary>
        public static bool ExitMapRegistrySkip => Int("exit_map_registry_skip", 0) != 0;
        /// <summary>1 = the same skip for the world's scene when a quit to the desktop leaves it to the engine's shutdown (armed at
        /// Module.FinalizeModule's end, never put back: the process is ending). Code default 1, as the profile (pair FRZX_q0 / q1).
        /// Profile proof on 1.5.7 (no set: words, MiniHy): run 20261114_154149 logs it acting during the process end.</summary>
        public static bool QuitRegistrySkip => Int("quit_registry_skip", 0) != 0;
        /// <summary>1 = a background thread JIT-compiles the map-bar screens' generated Gauntlet prefabs as the world starts, for a
        /// cheaper first open (Gameplay/Patches/ScreenPrejit). Not measured yet, so off.</summary>
        public static bool ScreenPrejit => Int("screen_prejit", 0) != 0;
        /// <summary>Seconds a streamed root takes to fade in (GameEntity.SetAlpha 0 to 1), and a settlement's far stand-in
        /// to fade out once its pieces are in and back in when they go (Gameplay/World/StreamFade); 0 = off (pop). Default 1 s
        /// (fade check 2026-10-20, run 20261020_231849: stand-ins and pieces honour the entity alpha).</summary>
        public static float FadeSeconds => Math.Max(0f, Float("fade_seconds", 1f));
        /// <summary>Alpha steps of a fade (4 = 0, 0.25, 0.5, 0.75, 1: one native call per root per step); 0 = every frame.</summary>
        public static int FadeSteps => Math.Max(0, Int("fade_steps", 4));
        /// <summary>pop_gate_log (a test switch, 0 in play): each spawn or despawn that is visible (in the camera's view, not
        /// occluded, at least 4 px tall at 1080 lines) and unfaded is logged as a pop (Gameplay/PopIn; look_qa POPIN.md section 3).
        /// Not a feature: the pop-in gate's runs turn it on. Owner: look-qa lane. Proof: offline PopInRulesTests; no game run yet.</summary>
        public static bool PopGateLog => Int("pop_gate_log", 0) != 0;
        /// <summary>What fades, of pieces,standins,water,roads (comma list).</summary>
        public static string FadeWhat => Str("fade_what", "water,roads");   // pieces and stand-ins no longer fade: a root at alpha < 1 renders its opaque meshes through the sorted pass for a second, which reads as flicker (the user, 2026-10-24); a stand-in fading over its own town's pieces (a far shell: the same meshes) z-fights them
        /// <summary>Chunk size of render prep's per-view entity pass (ParallelGrainPatch, in place at 0x1B8C13); 0 = native 64.</summary>
        public static int RenderPrepGrain => Math.Max(0, Int("render_prep_grain", 0));
        /// <summary>The campaign's three ticks (RealTick, Tick, LateAITick: ~1.5 ms a frame) run every Nth frame with the
        /// frames' summed time; 1 = every frame (native). Default 2 (2026-10-20: 1.2-1.7 ms a frame saved; the integration
        /// lane's same-tip A/B -- six play checks and siegecampaign -- matched tick 1).</summary>
        public static int CampaignTickEvery => Math.Max(1, Math.Min(4, Int("campaign_tick_every", 2)));
        /// <summary>1 = with campaign_tick_every 2 or more, RealTick on one frame and Tick + LateAITick on the next (their order
        /// kept, a frame apart): the ~2.9 ms every other frame becomes ~1.1 and ~1.8 ms on alternate frames.</summary>
        public static bool CampaignTickSplit => Int("campaign_tick_split", 1) != 0;
        /// <summary>1 = a town's prison interior loads only near its door (like the arena, houses and port), not with the town.</summary>
        public static bool InteriorsPrisonOnDemand => Int("interiors_prison_on_demand", 1) != 0;
        /// <summary>1 = the wanted interiors load nearest door first (else in their fixed order).</summary>
        public static bool InteriorsNearestFirst => Int("interiors_nearest_first", 1) != 0;
        /// <summary>The walk-in interiors (pockets above the settlements, their doors and lighting); 0 = none loaded -- a
        /// diagnostic (do the pockets shade the town below? the sun split on 54).</summary>
        public static bool InteriorsOn => Int("interiors", 1) != 0;
        /// <summary>Closed doors (the user, 2026-11-03: "Close the doors"; the goal leaves out inn, hall and jail interiors): the
        /// tavern, lord's hall and dungeon get no pocket (the loader skips them; no portal door, pocket tavern or room life
        /// there) and their doors stay shut (a "shut" line on use); their native cast stands outside its door instead
        /// (SettlementPeople), so native's conversations still open. Arena, port and house pockets stay as they are.
        /// 0 = every room a pocket as before.</summary>
        public static bool InteriorsClosed => Int("interiors_closed", 1) != 0;
        /// <summary>Interiors inside their real buildings (Gameplay/Interiors/InBuildings, INTERIORS_IN_BUILDINGS.md): the rooms listed in
        /// interiors_in_buildings_&lt;world&gt;.tsv stand in their buildings, entered by the door's step (sound, fade), open whatever
        /// interiors_closed says. 0: every room a pocket as before.</summary>
        public static bool InteriorsInBuildings => Int("interiors_in_buildings", 1) != 0;
        /// <summary>With interiors_in_buildings: a town's arena listed with a ring= column stands in the town's own grandstand ring
        /// (InBuildings.Ring; INTERIORS_IN_BUILDINGS.md, Arenas), its working pieces moved in, no pocket. 0: the arena a pocket.</summary>
        public static bool ArenaInRing => Int("arena_in_ring", 1) != 0;
        /// <summary>With interiors_in_buildings: a second rooms table, interiors_in_buildings_extra_&lt;world&gt;.tsv (same columns), whose rows apply only to rooms the world's own table
        /// does not list: Sargot's tavern, taken out of built worlds by D021 because its first row crossed the house's walls, re-admitted with the row the v3 fit computed (door
        /// on door, 1.5 m inward: every offline check passes; tools/world/rooms_extra/, INTERIORS_IN_BUILDINGS.md). The world's own row always wins. Off until a pair tour
        /// at Sargot shows no wall through the roof or the street (the hybrid lane reads the shots) and things_tavern passes through the door.</summary>
        public static bool InteriorsExtraRows => Int("interiors_extra_rows", 1) != 0;
        /// <summary>With alive_tavern_yard: the drinkers' table of a shut tavern's yard is read first from the world's own data, yard_tables_&lt;world&gt;.tsv (settlement, location, door x y,
        /// table x y; tools/world/yard_table_plan.py plans it from the navmesh faces that exist before the door), instead of searched for at run time. The row is used only where the
        /// ground at its table still reads as ground (the navmesh within 2 m of the door's height, or a floor by ray); otherwise the search tries run as before. Sargot's tavern
        /// forecourt: four searched tries found no table in run 20261124_201538. 0 until a run shows the table stand with its drinkers (things_tavern).</summary>
        public static bool YardPlannedTable => Int("yard_planned_table", 1) != 0;
        /// <summary>The people's standing places before a shut room's door (SettlementPeople.Yard: 2.5-11 m out, +-69 degrees, on the navmesh at the door's height) read the face at four
        /// heights over the door's (0.3, -0.3, 1.0, 1.5 m) instead of only 1.5 m up. Sargot's tavern door gave 5 places for the tavern's 25 people (run 20261124_201538) where S5's read of
        /// its navmesh has faces under most of the forecourt; other callers ask 0.3-0.5 m over the ground. The log line "places before the shut ... door" names the count either way,
        /// and what the other way would give. Proved by run 20261125_020713 (the same navmesh: asked at +0.3, -0.3, +1.0 yes, +1.5 no; 13 places against 5 for the 1.5 m query); with it the
        /// candidates are also closer (8 distances, +-72 degrees in 11 rays, run 20261125_020713 left 12 of the 25 without a place). 0 until a run shows 25 people out before the shut door
        /// and none off the navmesh (the yard's own 0.1 behaviour is the 1.5 m query on the old grid; HOTFIX_0_1_1.md row 62).</summary>
        public static bool YardPlaceHeights => Int("yard_place_heights", 1) != 0;
        /// <summary>Fist fights (tavern brawls, the festival wrestling's bouts, duels fought through FistFights): the fighters are immortal, and an immortal agent takes NO health off
        /// from a blow (Agent.RegisterBlow), so no fight ever reached its "a quarter of his health" and each ran out its clock with nobody hurt (run 20261124_213543: 58 swings,
        /// health 400 -> 400 and 100 -> 100). With this the blow's own damage is taken off the fighters' health, never below 1, on the main thread; the fight's out-at-a-quarter
        /// rule then works as written. 0 until a run shows a brawl won and lost by blows (things_tavern) and the wrestling's bouts end by themselves.</summary>
        public static bool FistFightsDamage => Int("fist_fights_damage", 1) != 0;
        /// <summary>Leaving an arena practice mid-fight is a forfeit: the pocket hidden behind the player (Ctrl+E, the doorway) or Sargot's
        /// ring walked out of (45 m from its spawn points' centre, or 20 m past the farthest) ends it at once, the world body back where the arena body stood. Without it the
        /// opponents and the stashed world body fell 400 m into the town, or chased the player through the streets (NPC audit item 13).
        /// Off until things_arena's leave step passes.</summary>
        public static bool ArenaLeaveForfeit => Int("arena_leave_forfeit", 1) != 0;
        /// <summary>Tournaments held in place in the town's arena (PocketTournament.TryBegin; joining and watching). Read live.
        /// 0: none is held -- native's mission isn't opened over the world either, the master's "can't hold it" line shows
        /// (the tournament_off / arenawatch_off twins, region one 2026-11-07).</summary>
        public static bool WorldTournaments => Int("world_tournaments", 1) != 0;
        /// <summary>1 = an interior pocket shown for its doorway while the player is outside casts no sun shadow (parked above
        /// the settlement it shaded the whole town: the sun split and interiors=0 on 54); inside, it casts as before.</summary>
        public static bool InteriorsNoOutsideShadow => Int("interiors_no_outside_shadow", 1) != 0;
        /// <summary>Half-size in metres of the square around the camera where grass is placed (FloraStream); 0 = the
        /// world scene's own (native_flora_stream_*.txt, 300 m). Native grass thins out to 320 m at foliage quality 4.</summary>
        /// <summary>1 = removed and despawned agents are dropped from the combat, ambush, hideout and townsfolk bookkeeping
        /// (CombatDirections, CombatTier3, Ambush.Shock, HideoutPresence sentries, SettlementPeople) instead of kept for the
        /// session.</summary>
        public static bool LeakSweepAgents => Int("leak_sweep_agents", 1) != 0;
        /// <summary>1 = doors of unloaded rooms give up their doorway quads, leaf and pair (PortalDoors).</summary>
        public static bool PortalPairsRelease => Int("portal_pairs_release", 1) != 0;
        /// <summary>The whole map's stock trees and shrubs (FloraStream's "far trees", native view 5,000 m) seen only this far;
        /// 0 = native's.</summary>
        public static float FarTreesViewM => Math.Max(0f, Float("far_trees_view_m", 0f));
        /// <summary>1 = the builder's city cells ("city_*" units in the stream manifest, CITIES_1200) stream as units of
        /// their own with city_cell_in_m / city_cell_out_m and bodies within city_cell_physics_m; 0 = ignored.</summary>
        public static bool CityDistricts => Int("city_districts", 1) != 0;
        /// <summary>A city cell loads within this many metres of the player (the "full" ring).</summary>
        public static float CityCellInM => Math.Max(50f, Float("city_cell_in_m", 300f));
        /// <summary>... and is removed beyond this many (at least city_cell_in_m + 50).</summary>
        public static float CityCellOutM => Math.Max(100f, Float("city_cell_out_m", 400f));
        /// <summary>A city cell's pieces get their bodies only within this many metres.</summary>
        public static float CityCellPhysicsM => Math.Max(0f, Float("city_cell_physics_m", 150f));
        /// <summary>Clutter the builder tagged cwe_clutter is hidden beyond this many metres of the player (0 = never).</summary>
        public static float CityClutterM => Math.Max(0f, Float("city_clutter_m", 100f));
        /// <summary>Battle tiles (tile_*) stream in within this many metres (0 = as settlements, 2,500 m).</summary>
        public static float StreamInTilesM => Math.Max(0f, Float("stream_in_tiles_m", 0f));
        /// <summary>1 = the people in interior rooms the player is not in sleep (no controller, physics force-closed) and wake
        /// as he comes near (Gameplay/Interiors/RoomsDormant); 0 = rooms always awake.</summary>
        public static bool RoomsDormant => Int("rooms_dormant", 0) != 0;
        /// <summary>1 = GCSettings.LatencyMode SustainedLowLatency while the open world runs (no blocking full collections:
        /// the 2026-10-25 freezes each followed one); 0 = the runtime's default.</summary>
        public static bool GcLowLatency => Int("gc_low_latency", 1) != 0;
        /// <summary>Frames a terrain swap's freed engine blocks wait before they are freed (and at least 2 s); was 30.</summary>
        public static int TerrainRingDeferFrames => Math.Max(30, Int("terrain_ring_defer_frames", 120));
        /// <summary>A fine node's new height texture is marked always valid (never streamed out), so the commit's upload
        /// happens: without it most fine nodes drew empty heights, the ground sunk under the water (TerrainLod.KeepResident).</summary>
        public static bool TerrainRingTextureValid => Int("terrain_ring_texture_valid", 1) != 0;
        /// <summary>Milliseconds after a terrain ring swap at which the node's heights are committed to its GPU texture once more,
        /// the floats kept till then (0 = off: released at once when the texture read resident). The see-through ground of
        /// 2026-10-26: physics true, the drawn surface missing -- the GPU texture empty after a swap.</summary>
        public static int TerrainRingRecommitMs => Math.Max(0, Int("terrain_ring_recommit_ms", 3000));
        /// <summary>A ring height commit uploads only its own node (the other waiting nodes' floats hidden around the call).</summary>
        public static bool TerrainRingCommitOne => Int("terrain_ring_commit_one", 1) != 0;
        /// <summary>Height commits on the render thread, whose context they use: without it, the driver crash at nvwgf2umx+0x17378F (TerrainLod.CommitHeights).</summary>
        public static bool TerrainRingCommitOnRender => Int("terrain_ring_commit_on_render", 1) != 0;
        /// <summary>A ring swap's physics heightfield is built in a copy of the node's physics record and put into the live one
        /// in one go, the old heightfields freed terrain_ring_defer_frames later; 0 = in place (agents' ground queries on
        /// workers could read a half-built record: the heightfield crash of 2026-10-27, TerrainLod.BuildPhysics).</summary>
        public static bool TerrainRingDeferHeightfield => Int("terrain_ring_defer_heightfield", 1) != 0;
        /// <summary>Seconds after a teleport (a jump over 50 m) in which ring swaps start at most every 2 s; 0 = off.</summary>
        public static float TerrainRingTeleportCalm => Math.Max(0f, Float("terrain_ring_teleport_calm", 5f));
        public static float FloraRadius => Math.Max(0f, Float("flora_radius", 300f));
        /// <summary>FloraStream: half-size in metres of the square the near trees and shrubs (the cwe_near_ clones, native density)
        /// are built over; 0 = the grass square's (flora_radius). Larger: native-density stands farther out, for a longer rebuild.</summary>
        public static float FloraTreeRadius => Math.Max(0f, Float("flora_tree_radius", 400f));
        /// <summary>FloraStream, the grass far band (the user 2026-11-10: sparser, shorter grass from 150 to 300 m that fades in):
        /// metres the builder's cwe_far_ grass clones (--grass-far-band M,...: kinds seen to M m, fading out) are built out to,
        /// over the grass square grown to it, while the dense grass keeps flora_radius. 0 = off (the clones, if any, stay in
        /// the grass square). Only worlds built with --grass-far-band have the clones.</summary>
        public static float GrassFarBandM => Math.Max(0f, Float("grass_far_band_m", 0f));
        /// <summary>FloraStream: the most near trees (native-density cwe_near_ clones) a grown tree square (flora_tree_radius) may
        /// hold, from the builder's per-node estimate; over it the square shrinks towards the grass square's (a 400 m square in
        /// 93 % woods crashed the game, build 51). 0 = no budget.</summary>
        public static int FloraTreeBudget => Math.Max(0, Int("flora_tree_budget", 16000));
        /// <summary>FloraStream: the grass square placed ahead of the camera by up to a re-centring step along its travel
        /// (10 s of it), so the edge ahead stays a whole half-size away: no grass popping in ahead.</summary>
        public static bool FloraLookahead => Int("flora_lookahead", 1) != 0;
        /// <summary>FloraStream: the square's kinds seen farther than it reaches (the near tree clones, 5 km grass-layer
        /// rocks and leaves) seen only to its reach, so they fade with distance instead of stopping at its edge.</summary>
        public static bool FloraEdgeFade => Int("flora_edge_fade", 1) != 0;
        /// <summary>FloraStream (D072, the grass edge at ~120-150 m): the square re-centred often enough that the ground its grass is
        /// built on always reaches past where the grass fades out (its kinds' view): step, look-ahead and a camera-offset trigger of
        /// radius - view/2 - pad (75 m at the shipping 150 / 130 / 10). 0 = today's step 100, whose edge came to 117 m, inside the
        /// 130 m fade, on 5-13 % of frames (cwe_s5/popin/grass_square_sim.py).</summary>
        public static bool FloraEdgeGuard => Int("flora_edge_guard", 1) != 0;
        /// <summary>flora_edge_guard's slack past the fade, metres: a rebuild's records arrive over a few frames while the camera moves.</summary>
        public static float FloraEdgeGuardPadM => Math.Max(0f, Float("flora_edge_guard_pad_m", 10f));
        /// <summary>FloraStream: the engine's flora cell test measures the cell's box, not only its min corner, so the cells round the
        /// camera are not skipped (FloraStream.CellTestCave; read when the world scene loads). 0 = the engine's test, today's bare patches.</summary>
        public static bool FloraCellOverlap => Int("flora_cell_overlap", 1) != 0;
        /// <summary>The world's load registers every season's flora records, not only the load season's, so a live season change has grass and trees to build (read when the world scene loads). 0 = native: after a change there is nothing to build until back in the load season.</summary>
        public static bool FloraAllSeasons => Int("flora_all_seasons", 0) != 0;
        /// <summary>No flora body added or removed while the loader works on a settlement or city cell or has their deferred bodies queued, but for a body within flora_bodies_urgent_m; flora cells and tiles don't hold them (FloraBodies.BodyWork).</summary>
        public static bool FloraBodiesHold => Int("flora_bodies_hold", 0) != 0;
        /// <summary>A body this close (m) is added even while flora_bodies_hold waits, and any pending one this close lets the
        /// frame's work run (perf's hold ride 2026-11-02: 34 % coverage, often none with trees at 41-45 m).</summary>
        public static float FloraBodiesUrgentM => Math.Max(10f, Float("flora_bodies_urgent_m", 40f));
        /// <summary>FloraBodies: the map-wide flora cells' trunks and big rocks collide, only round the player (read when the world scene loads). 0 = they have no bodies.</summary>
        public static bool FloraBodies => Int("flora_bodies", 1) != 0;
        /// <summary>flora_bodies_trees (0; R-137 route A part R4a, r137-route-a lane): the cell trees drawn by our flora managers
        /// (flora_cells_trees_native) take trunk bodies near the player in the same nearest-first budget as the cells' own trunks.
        /// Off: they have none (vc12 run 20261130_071909's fell_tree risk 6: a ray at the trunk from 8 m hit nothing).</summary>
        public static bool FloraBodiesTrees => Int("flora_bodies_trees", 1) != 0;
        /// <summary>How far round the player they have bodies (m); they go again 15 % further out.</summary>
        public static float FloraBodiesRadiusM => Math.Max(30f, Float("flora_bodies_radius_m", 80f));
        /// <summary>The nearest this many are wanted: a thick wood shortens the radius.</summary>
        public static int FloraBodiesBudget => Math.Max(50, Int("flora_bodies_budget", 400));
        /// <summary>Bodies added or removed a frame, and the time they may take (ms).</summary>
        public static int FloraBodiesPerFrame => Math.Max(1, Int("flora_bodies_per_frame", 6));
        public static double FloraBodiesBudgetMs => Math.Max(0.2, Float("flora_bodies_budget_ms", 1f));
        /// <summary>FloraBodies: additions before removals, and on heavy (streaming) frames too; only removals wait for a light frame.
        /// 0 = removals first and one operation on a heavy frame (perf's rides 2026-11-02: half the 23 % uncovered was this backlog).</summary>
        public static bool FloraBodiesAddsFirst => Int("flora_bodies_adds_first", 1) != 0;
        /// <summary>FloraPalettes: a world built with --flora-palettes grows each native battle scene's own grass layers per node (extra season
        /// entries, the gather skip at 0x3E8850, the mask caves' slot branch). Off: those files are ignored and the flora roles alone grow.</summary>
        public static bool FloraPalettes => Int("flora_palettes", 1) != 0;
        /// <summary>A flora rock takes a body from this bounding radius (m, its mesh's times its scale).</summary>
        public static float FloraBodiesRockMinM => Math.Max(0.3f, Float("flora_bodies_rock_min_m", 1f));
        /// <summary>FloraStream: when the camera jumps out of the square still being built (a teleport, a fast-travel), that
        /// rebuild is dropped and the square re-planned round the camera at once, instead of finishing for the place it left.</summary>
        public static bool FloraJumpReplan => Int("flora_jump_replan", 1) != 0;
        /// <summary>1 = the sun's shadow cascades keep native's radius at every sun height; 0 = 1.3x wider at a low sun
        /// (AtmosphereDirector; more shadow casters most of the day).</summary>
        public static bool PerfNativeShadowCascades => Int("perf_native_shadow_cascades", 1) != 0;
        /// <summary>The engine's per-frame entity tick only near the camera (Gameplay/World/TickGate): static roots whose box
        /// lies beyond this many metres stop ticking their children (EntityFlags.DontTickChildren); 0 = native (all tick).</summary>
        public static float TickGateRadius => Math.Max(0f, Float("tick_gate_radius", 400f));
        /// <summary>The tick gate's gated roots are never occlusion-culled while gated (the flicker candidate; 0 until
        /// dn:flickocc's "gated_exempt" state proves it).</summary>
        public static bool TickGateNoOcclusion => Int("tick_gate_no_occlusion", 0) != 0;
        /// <summary>One owner for the streaming time (Gameplay/World/FrameGovernor): 1 = the systems share the frame's headroom
        /// in a fixed order; 0 = each keeps its old fixed budget.</summary>
        public static bool FrameGovernor => Int("frame_governor", 1) != 0;
        /// <summary>1 = every world system's tick is timed for the 10 s "world systems" log line (Gameplay/World/PerfAll), not
        /// only those that time themselves; 0 = only those.</summary>
        public static bool PerfAllSystems => Int("perf_all_systems", 1) != 0;
        /// <summary>1 = the crash probe (CrashProbe) is installed in every session: a native crash's address, registers and
        /// stack go to cwe_crash.txt before the engine's dialog; it never handles the exception.</summary>
        public static bool CrashProbe => Int("crash_probe", 1) != 0;
        /// <summary>world_statics_clear (default 0; the port lane, claude/world-statics-clear; HOTFIX_0_1_1 rows 35 and 36): the
        /// static fields that hold agents, entities, formations, teams or missions are cleared as a world ends and again as
        /// the next one is about to open (WorldStatics: each field registers its clear beside its declaration; 41 so far).
        /// Without it a static keeps the last world's objects through a load, and the first call that reaches native
        /// memory through one reads freed memory (row 36: the game died as a town's cast was set out). Read at those two
        /// moments only. Proven for row 36 by run 20261115_054145 (the row 36 line with this switch at 1 and no narrow
        /// guard in the tree: three loads, "AlivePeople.Extras 134" let go as the first world ended, the town visit's
        /// crowd budget and the arena word pass; its off arm is 20261115_042559, which died there), and on main's eleven
        /// words by the pair 20261115_061953 (on) / 20261115_065918 (off), one build: no exception line in either, the
        /// town fight's one failing check fails in both arms, the courier check that differs is a race (WORLD_STATICS.md).
        /// Row 35 is not shown by any of these runs: MountLimit.ByAgent held nothing at any clear, and the off arms have
        /// no row 35 line either. Off line: world_statics_clear=0.</summary>
        public static bool WorldStaticsClear => Int("world_statics_clear", 1) != 0;
        /// <summary>crash_trail (default 0; a diagnostic for HOTFIX_0_1_1 row 36, the port lane, claude/diag-row36-visit-trail):
        /// breadcrumbs that survive the game dying (CrashTrail: cwe_trail_0.bin / _1.bin, read with tools/trail_read.py) -- every
        /// world system's tick, the steps of a town visit's start, every agent spawn -- and a crash probe that also logs
        /// C++ throws and other non-routine exception codes, the C runtime's abort / invalid-parameter / pure-call paths,
        /// and a stack overflow on the main thread (a stack guarantee lets its handler run). Read at start-up and at the
        /// first open-world mission: set it in battle_settings.txt or by set: on the mode line. With it on, a C runtime
        /// invalid-parameter is logged and returns to its caller instead of ending the game. Not proven: no run yet.</summary>
        public static bool CrashTrail => Int("crash_trail", 0) != 0;
        /// <summary>The frame time the governor aims at (ms): 16.7 = 60 fps.</summary>
        public static double FrameTargetMs => Math.Max(5f, Float("frame_target_ms", 16.7f));
        /// <summary>The least streaming time a frame gets even when it is over the target (ms), and the most.</summary>
        public static double FrameStreamMinMs => Math.Max(0f, Float("frame_stream_min_ms", 1f));
        public static double FrameStreamMaxMs => Math.Max(FrameStreamMinMs, Float("frame_stream_max_ms", 8f));
        /// <summary>0 = the settlements' pieces are never occlusion-culled (Gameplay/World/FlickerAb; Ctrl+Shift+O toggles it
        /// in game) -- the A/B for buildings flickering in and out in towns (playtest 2026-10-21).</summary>
        public static bool OcclusionCulling => Int("occlusion_culling", 0) != 0;   // 0 since 2026-10-26: the engine culls our streamed pieces wrongly while the camera pans (the building flicker, flickocc); exempt costs 0-2 ms at the market, nothing elsewhere
        /// <summary>Each settlement piece's entity tree has its bounding boxes recomputed once as it enters the world
        /// (BoundsAudit; the occlusion flicker's stale-box suspect).</summary>
        public static bool PieceBoundsRefresh => Int("piece_bounds_refresh", 1) != 0;
        /// <summary>Men walking in the world at most (parties nearest the player first).</summary>
        public static int WorldWalkers => Math.Max(0, Int("world_walkers", 1500));
        /// <summary>R-125 (army-movement-roads; Gameplay/Party/ShownCap, xUnit ShownCapTests): the men shown in the full tier (within
        /// party_full_radius) at most, nearest party first; a party past it shows only its representatives (3 to 10). The player's
        /// own men and a party in a fight are not counted. 0 = no cap (as before). Why: run 20261123_182144 (Sim rm89v5b, roads_move
        /// on), three lords' hosts at Sargot's gate, 328 men within 300 m, the 360-720 m window mean 25.5 / p95 44.2 ms.
        /// Sim pair on rm89v5b, DLL 61f29606 (cap 200, before the nearest-whole rule), gc 99, 140 W, back to back, least free 6.9 GB:
        /// roads_move 0 / 1: 20261123_192610 / 20261123_200526, most men within 300 m 205 / 198, every 360 m window mean under 22 ms
        /// (p95 at most 34.3 / 29.9, the first window each), over 100 ms 1 / 2 (NativeSettlementLoader). The gate bunching of 182144
        /// did not recur, so the cap was not tested against it. 200 since 2026-11-23.</summary>
        public static int PartyNearWalkers => Math.Max(0, Int("party_near_walkers", 200));
        /// <summary>town_crowd: the share of a visited town's generic standing spots (npc_common...) its native cast may
        /// fill (1 = every one: the whole town's crowd in its market area).</summary>
        /// <summary>Native settlement behaviours: the visit's usable points rebuilt from the world's prop rows, so native
        /// walking, sitting, leaning, browsing and guard posts run (People.UsablePoints).</summary>
        public static bool NativeBehaviours => Int("native_behaviours", 1) != 0;
        /// <summary>Tests: a castle's gate bribe is paid without asking (SettlementPresence.GateRequest).</summary>
        public static bool CastleBribeAuto => Int("castle_bribe_auto", Testing ? 1 : 0) != 0;
        /// <summary>Native's access rules for a settlement's rooms and guards at the doors closed to the player
        /// (Interiors.InteriorAccess).</summary>
        public static bool InteriorAccess => Int("interior_access", 1) != 0;
        /// <summary>people_extras_mission_guard (default 0; the fix for HOTFIX_0_1_1 row 36, the port lane,
        /// claude/diag-row36-visit-trail): the crowd budget drops the life systems' people of a mission that has ended before
        /// it asks anything of them (People.SettlementPeople.CrowdBudget). The list (Alive.AlivePeople.Extras) is static and
        /// outlives a load; Agent.IsActive on a dead mission's agent reads freed native memory, and once that is unmapped the
        /// game dies with an AccessViolationException as a town's cast is set out (runs 20261115_011531, 20261115_014325,
        /// 20261115_042559: the crash trail's last step). Read every 2 s of a visit.
        /// Proof, on v1.5.7: run 20261115_045823, the same ten words with the switch on: "122 extras of an ended mission
        /// dropped" at the visit after tollledger's two loads, the crowd budget's own line 3 ms later, things_arena PASS and the
        /// run to its end with no EXCEPTION line. The three runs above are its off arms (same words, died at that visit).
        /// Off line for a player: people_extras_mission_guard=0.</summary>
        public static bool PeopleExtrasMissionGuard => Int("people_extras_mission_guard", 1) != 0;
        /// <summary>An automated test is running (not free play): the tests' character is a nobody, and pays the guards.</summary>
        private static readonly bool Testing = AutoTest.Enabled && !AutoTest.Mode.StartsWith("play") && AutoTest.Mode != "livingplay";
        /// <summary>Our own strolling Townsfolk in the visited settlement, as a share, while its cast walks natively (0: none --
        /// native has no such crowd, and theirs packed the market: playtest 2, 017).</summary>
        public static float TownsfolkWithCast => Math.Max(0f, Math.Min(1f, Float("townsfolk_with_cast", 1f)));
        public static float TownCrowd => Math.Max(0f, Math.Min(1f, Float("town_crowd", 1.0f)));
        public static bool Hideouts => Int("hideouts", 1) != 0;
        /// <summary>By day a camp's smoke shows this many metres over its fires: the spotting line may reach the column, not only
        /// the fire (a forest camp's trees hid every fire). 0 = the fire alone, as before 2026-11-07.</summary>
        public static float HideoutSmokeHeight => Int("hideout_smoke_height", 20);
        public static string HideoutSpotting => Text("hideout_spotting", "rumour");
        public static float HideoutFleeRatio => Math.Max(1f, Float("hideout_flee_ratio", 3f));
        public static float HideoutRecallKm => Math.Max(0f, Float("hideout_recall_km", 2f));
        public static bool HideoutStealth => Int("hideout_stealth", 1) != 0;
        /// <summary>Milliseconds a frame spent bringing parties' men into the world.</summary>
        /// <summary>Riders sent ahead by the scout command (Y, Gameplay/Party/Scouts).</summary>
        public static int Scouts => Math.Max(1, Int("scouts", 4));
        /// <summary>R-92 realistic line of sight (tools/design/LINE_OF_SIGHT.md; fieldcraft lane): the player's knowledge follows
        /// what the player and the scouts can really see or hear over the sight map (sight_&lt;scene&gt;.bin): the world map's party
        /// marks and last-known marks, the danger warning, the scouts' reports, far sighting lines, lookouts, witnesses, hideout
        /// spotting. Native's own "visible" flag is untouched (decision D1 a). Shipped on 2026-11-16: play:sight PASSED in run
        /// 20261116_035035 (range, the walk-in, 0.0075 ms a frame); the R1 frame pair, on 20261116_061840 against off 20261116_074021
        /// (MiniHy, same DLL, gc 99, enforced GPU limit 113.4 and 114.1 W mean), shows mean 20.3 against 20.5 ms, p95 32.0 / 31.5,
        /// p99 43.8 / 42.0, frames over 100 ms 7 / 7. It does nothing without the sight map in the world's data folder. The off line
        /// is line_of_sight=0.</summary>
        public static bool LineOfSight => Int("line_of_sight", 1) != 0;
        /// <summary>R-92 D2 b: AI parties act only on the enemies they see or hear (a transpiler on native's threat search,
        /// put in at load when on or in a test run; read when used, so in a test run set: works). Off until proven.</summary>
        public static bool LineOfSightAi => Int("line_of_sight_ai", 1) != 0;
        /// <summary>R-92 D8 a: with line_of_sight, scouts ride to the best crest near their place (36 crest places in play:sight's
        /// 45 s, run 20261116_035035). Shipped on 2026-11-16 with line_of_sight; the off line is line_of_sight_crest=0.</summary>
        public static bool LineOfSightCrest => Int("line_of_sight_crest", 1) != 0;
        public static float PartySpawnMs => Math.Max(0.5f, Int("party_spawn_ms", 3));
        /// <summary>At most this many men of the player's side in their formations in a fight (the rest fight on their own,
        /// out of the order system); -1: all of them.</summary>
        public static int FightFormationLimit => Int("fight_formation_limit", -1);
        /// <summary>The enemy as an army in the player's field fights: class formations, native's general and tactics
        /// (Gameplay/Battle/FieldTeamAI). 0 = they fight as individuals, as before; off until a perf run has passed.</summary>
        public static bool EnemyFormations => Int("enemy_formations", 1) != 0;
        /// <summary>D165 (battle lane, 12-02): native's BattlePowerCalculationLogic answers a team on side None, or one added
        /// after its count, with the team's own power instead of throwing IndexOutOfRange inside the formation AI's tick
        /// (Gameplay/Battle/TeamPowerGuard; crash run 20261202_170227, custom battle with CustomSpawns, CalradiaAtWar and
        /// AIInfluence). 0 until a repro pair proves it.</summary>
        public static bool BattlePowerSideGuard => Int("battle_power_side_guard", 1) != 0;
        /// <summary>The player's team gets a general too, as in native: dormant while the player commands, taking over when he falls.</summary>
        public static bool EnemyFormationsPlayerGeneral => Int("enemy_formations_player_general", 1) != 0;
        /// <summary>With this many men standing on the field, only the nearest enemy_formations_full_ai formations keep the full
        /// AI and the rest charge (their per-man position work saved); 0 = never.</summary>
        public static int EnemyFormationsReliefMen => Math.Max(0, Int("enemy_formations_relief_men", 1500));
        public static int EnemyFormationsFullAI => Math.Max(0, Int("enemy_formations_full_ai", 3));
        /// <summary>The navmesh A* cap while the field AI runs (AStarCapPatch.Scope), as a siege: a formation sent where it
        /// cannot go must not flood the whole-map navmesh; 0 = none.</summary>
        public static int EnemyFormationsPathCap => Math.Max(0, Int("enemy_formations_path_cap", 16384));
        /// <summary>Seconds without a blow before KeepFightGoing walks men in, and that long again before the weaker side
        /// leaves, while the field AI runs (40 s without it: formations walk up in order).</summary>
        public static float EnemyFormationsStallSeconds => Math.Max(40f, Float("enemy_formations_stall_s", 150f));
        /// <summary>Tests: at least this Tactics skill for the enemy's choice of tactics (native gives leaderless bands, and
        /// lords under 20, TacticCharge alone); 0 = the leaders' own.</summary>
        public static int EnemyFormationsMinTactics => Math.Max(0, Int("enemy_formations_min_tactics", 0));
        // ---- Field battles, phase 3 of the parity audit (tools/design/parity_audit/battles.md). Each off until its test word has run (not run in game, 2026-11-01).
        /// <summary>The hosts form up before a field fight: a lord's stand-off, or a window of its own, is the time to deploy from column (Gameplay/Battle/FieldDeployment). play:fielddeploy.</summary>
        public static bool BattleDeployment => Int("battle_deployment", 1) != 0;
        /// <summary>Seconds of the window where there is no stand-off.</summary>
        public static float BattleDeploymentSeconds => Math.Max(5f, Float("battle_deployment_s", 45f));
        /// <summary>Metres between the hosts' lines.</summary>
        public static float BattleDeploymentGap => Math.Max(40f, Float("battle_deployment_gap", 140f));
        /// <summary>A window only with this many men walking with the player (native: order of battle from 20).</summary>
        public static int BattleDeploymentMinMen => Math.Max(0, Int("battle_deployment_min_men", 20));
        /// <summary>Native's scoreboard on the world: the power bar, Tab's table, the end panel; native's kill feed and formation markers (Gameplay/Battle/BattleHudView). play:fieldhud.</summary>
        public static bool BattleHud => Int("battle_hud", 1) != 0;
        /// <summary>Seconds the end panel waits for Done before it closes by itself.</summary>
        public static float BattleEndPanelSeconds => Math.Max(5f, Float("battle_end_panel_s", 90f));
        /// <summary>The order bar finished: enemy formations can be targeted, men ordered to retreat run and leave at a distance rather than vanish where they stand, the side's general retreat (PartyOrders, OpenWorldBattles.Morale). play:fieldorders.</summary>
        public static bool BattleOrders => Int("battle_orders", 1) != 0;
        /// <summary>Falls near a man shake him, men whose nerve goes run, and an army that has lost enough breaks, on both sides (OpenWorldBattles.Morale). play:fieldmorale.</summary>
        public static bool BattleMorale => Int("battle_morale", 1) != 0;
        /// <summary>An army this share down, facing more than it has left, breaks (a share of 1).</summary>
        public static float BattleMoraleBreakLoss => Math.Max(0.1f, Float("battle_morale_break_loss", 0.6f));
        /// <summary>An army whose men's mean morale has fallen under this, with a fifth of it down, breaks.</summary>
        public static float BattleMoraleBreakMean => Math.Max(0f, Float("battle_morale_break_mean", 25f));
        /// <summary>A breaking army's men lose their nerve by the frame (240 a second, the fraction carried, never more than the half-second update's 120
        /// from one list) instead of 120 in the update's own frame: the same men in the same order at the same rate, each up to half a second later
        /// (OpenWorldBattles.Morale RoutStep). 0 = the update's frame, as it was.</summary>
        public static bool BattleRoutByFrame => Int("battle_rout_by_frame", 1) != 0;
        /// <summary>battle_diag (default 0, G3 11-11): OpenWorldBattles' "battles diag" dump of a fight's first 30 s (adopted
        /// walkers and fresh spawns side by side). It ran in every player battle; now only for runs that ask for it.</summary>
        public static bool BattleDiag => Int("battle_diag", 0) != 0;
        /// <summary>Log only (no play changes): the player's fight says so, loud ("battles: STALL"), when nobody has fallen or fled for 30 s while both sides have men, or a side's
        /// reserve has not moved for 30 s while it has room to stand a man, with each side's centre, spread, targets and movement (Engagement), and why a reserve waits
        /// (no ground, the agent cap, a panel). vc8 run 20261126_205141: a raid ran 300 s with nobody fallen and no line said so. Logic/StallClock. Owner: things-todo-wild. A diagnostic, on.</summary>
        public static bool BattleStallWatch => Int("battle_stall_watch", 1) != 0;
        /// <summary>A bandit camp waits for the player's column before it turns on him (Logic/CampTurn, Hideouts/HideoutPresence.Hold; shared notes
        /// roadmap/CAMP_FIGHT_PLAN.md, approved by the relay 11-27 after the audit: at the shipping settings 7 of 8 raids in batches 3-5 began with his men
        /// 135-524 m behind). The camp's own causes (its middle, the sentries, the alarm running out) hold until three in four of his men are within 60 m of him
        /// or not yet in the world (they come in at his side as the raid's reserves, only where he cannot see them); meanwhile the nearest of its men shout at
        /// him, and he is told the gap every 15 s (a weak party: the odds, and that he can still ride out). His own blow, missile or signal starts it at once; a
        /// party of nobody is never turned on. Inside the camp's ring his men drop the march's pace. Replaces column_hurries_to_fight and column_rallies_to_player
        /// (removed 11-27, neither ever shipped on). Owner: army-movement-roads. Off until play:things_camp_hold (40 men, mortal) wins twice and
        /// things_camp_hold_start (the new game's party, mortal) passes twice, against their _off arms, on one named camp.</summary>
        public static bool CampWaitsForColumn => Int("camp_waits_for_column", 1) != 0;
        /// <summary>The stall rule's close-in reads blows between the fight's men only (OpenWorldBattles.KeepFightGoing, Logic/StallRule): blows on the player no longer
        /// keep it off, so men of his who never reach the enemy are walked to it after the stall time (40 s; 150 s with the field AI) even while he is struck. The end
        /// (the enemy flees, or his side breaks off) still counts every blow, his too. vc8 run 20261126_205141: camp men struck the immortal player 122 times in 300 s, his
        /// 42 men never fought, and no close-in came. Owner: things-todo-wild. Off until play:things_camp_stall passes with it (things_camp_ride_off is its off arm).</summary>
        public static bool FightStallMenClock => Int("fight_stall_men_clock", 1) != 0;
        /// <summary>battle_open_parts (diagnostic, default 0, G3 11-11): the battle's opening frames timed by part (OpenWorldBattles'
        /// tick and StartPlayerFight), each tick of 30 ms or more logged for 10 s after a player fight starts.</summary>
        public static bool BattleOpenParts => Int("battle_open_parts", 0) != 0;
        /// <summary>battle_open_spread (default 0, G3 11-11): the player fight's start in stages, one a tick, instead of one tick (diag pair
        /// 20261111_212012 / _213054: 179-182 ms of OpenWorldBattles in the start's tick, then 90-95 ms in the next one's reinforce). The
        /// battle, its men and its order of setting up are the same; each part comes up to a few frames (~0.1-0.2 s) later.</summary>
        public static bool BattleOpenSpread => Int("battle_open_spread", 1) != 0;
        /// <summary>battle_jit_warm (default 0, G3 11-11): the first player fight's cold code JIT-compiled in the world's load
        /// (Gameplay/Battle/JitWarm, OpenWorldBattles.AfterStart), not in its first frames.</summary>
        public static bool BattleJitWarm => Int("battle_jit_warm", 2) != 0;
        /// <summary>battle_jit_warm=2 (G3 11-12): also the menus shown over the world (their Gauntlet generated prefab classes, the game
        /// menu view models and views): the encounter menu's first showing at a fight's end cost 170-180 ms (two movies built 95-98 ms,
        /// the overlay's init 122-126), ~1 ms the second time, with no sprite or prefab-type loads in it.</summary>
        public static bool BattleJitWarmMenus => Int("battle_jit_warm", 2) >= 2;
        /// <summary>battle_jit_warm=3 (G3 11-12): also the game menus' own callbacks (each option's condition and consequence, the menus'
        /// inits): the campaign's game-menu behaviours (EncounterGameMenuBehavior and the rest), TaleWorlds.CampaignSystem.GameMenus, SandBox's
        /// menu behaviours and ours. The shipped end's frame had GauntletMenuBaseView.OnActivate 19.5 ms (the options' conditions run there).</summary>
        public static bool BattleJitWarmMenuCallbacks => Int("battle_jit_warm", 2) >= 3;
        /// <summary>screen_jit_warm (default 0, D120's rest, S2 12-02, 0 until its pair): the character, clan, quests and encyclopedia
        /// screens' cold code (their generated movie classes, view models, widgets, screens) JIT-compiled in the world's load
        /// (Gameplay/Battle/JitWarm.RunScreens). vc15 20261202_090545: the character screen's first open 253 ms, its second 55.
        /// Test: play:screenframes, pass 1 against pass 2. Proven by the MiniHy pair 20261202_094210 (off) / 20261202_095728 (on, 28,355 methods in
        /// 5.3 s of the load): first opens inventory 416 -> 74 ms, party 403 -> 25, character 256 -> 84, encyclopedia 118 -> 80, clan 163 -> 124.</summary>
        public static bool ScreenJitWarm => Int("screen_jit_warm", 1) != 0;
        /// <summary>battle_end_patch_early (default 0, G3 11-12, lever (C) on the end's 115 ms frame): with battle_end_batch=3, the end's two
        /// patches go in when the results panel opens (the end decided, ~90 s before it), and come out the tick after the end -- not both in
        /// the end's frame (6.2 + 3.5 ms in endcheck). Out also when the world closes.</summary>
        public static bool BattleEndPatchEarly => Int("battle_end_patch_early", 1) != 0;
        /// <summary>battle_end_menu_next_frame (default 0, G3 11-12, lever (A)): the encounter's result applied (the menu activated, 10.4 ms)
        /// and the menu shown (44 ms) the tick after the fight's end, not in the end's frame; campaign time held in between, as a menu
        /// holds it.</summary>
        public static bool BattleEndMenuNextFrame => Int("battle_end_menu_next_frame", 1) != 0;
        /// <summary>battle_end_gc_before (default 0, G3 11-12): a gen0 collection one or two frames before the update that applies a player
        /// fight's end, so the end's frame starts with an empty gen0. The end's frame (107-112 ms) had a gen0 in it in nearly every run,
        /// mostly in the encounter menu's build (endtailc: the menu 43.6 ms against ~33 without). The end waits for the results panel,
        /// and once the panel is closed it comes with the next half-second battle update, so that update can be seen coming. Only the
        /// collection's time moves; nothing of the game's.</summary>
        public static bool BattleEndGcBefore => Int("battle_end_gc_before", 1) != 0;
        /// <summary>A won fight whose remaining enemies all ran from it (none in reserve, none still to be supplied) hands the encounter native's "the enemy retreated" result (OpenWorldBattles.EndPlayerFight), so the encounter ends in the victory instead of offering the fight again (HOTFIX_0_1_1 row 4, read in native's code by G3). Off until play:routend / routend_off pass on 1.5.7; G3's ground, added by the things-to-do lane.</summary>
        public static bool BattleRoutEndsEncounter => Int("battle_rout_ends_encounter", 1) != 0;
        /// <summary>world_civilians_team (default 0, G3 11-13, HOTFIX_0_1_1 row 25): the world's people (townsfolk, the alive systems,
        /// hunters, ports, ferries, ...) on one team at peace with every team, not on Mission.PlayerTeam, so no fight's men take them
        /// for targets (Gameplay/Battle/CiviliansTeam; each spawner asks CiviliansTeam.Or(the team it used)). 0 = as in 0.1.</summary>
        public static bool WorldCiviliansTeam => Int("world_civilians_team", 1) != 0;
        /// <summary>battle_end_fade_spread (default 0 = off, G3 11-12; the coordinator's limits): at the player fight's end the men out of
        /// the player's view fade N a tick instead of all in the end's frame. Each is made inert first, in the end's frame (his controller
        /// none, so he can't act), and his fade comes a few ticks later, so the removals ~0.6 s on spread too. Split pair 20261112_041429 /
        /// _042516: ~990 FadeOuts 85-96 ms in the end's frame, then all ~990 removed in ONE tick (161-189 ms, native's teardown ~100-120).
        /// Men in view fade exactly as before.</summary>
        public static int BattleEndFadeSpread => Int("battle_end_fade_spread", 100);
        /// <summary>battle_end_batch (default 0, G3 11-12): the player fight's end takes the enemy's men out of their formations in
        /// native's own batch (Formation.OnBatchUnitRemovalStart / End: the line's gaps filled, the form order applied and the query
        /// systems expired once for the formation, not once for every man). lone2 (20261112_005716): the end's frame 1418 ms with
        /// 985 men leaving, OpenWorldBattles 1201 ms of it. The formations end empty and are reset either way. End pair 1
        /// (20261112_014910 / _015954): 983-989 men out of the formation 470 ms in the batch against 1159 without, the campaign's
        /// take the same at every step. 2 = also FormationRecache inside that batch (the three cache passes for the first, the
        /// second-to-last and the last man only, as formation_recache_once does for a rout).</summary>
        public static int BattleEndBatchLevel => Int("battle_end_batch", 3);
        public static bool BattleEndBatch => BattleEndBatchLevel >= 1;
        public static bool BattleEndRecache => BattleEndBatchLevel >= 2;
        /// <summary>battle_end_batch=3 (G3 11-12, the coordinator's mechanism hunt): =2 with FormationRecache's patches put in at the fight's
        /// end and taken out after it, none in during the fight (5 of 5 =2 arms had more 50 ms frames after the break than every off arm).</summary>
        public static bool BattleEndRecacheLazy => BattleEndBatchLevel >= 3;
        /// <summary>A panic batch's formations work their caches out for the first, the second-to-last and the last man who leaves, not for every
        /// man (native runs three whole-formation passes a man: 120 men off a formation of 800 = +75 ms in the frame). What the batch leaves in the
        /// caches is native's, value for value (Gameplay/Battle/FormationRecache). 0 = native's pass for every man.</summary>
        public static bool FormationRecacheOnce => Int("formation_recache_once", 1) != 0;
        /// <summary>charge_line_fast (default 0, G3 11-12): native's line widening (LineFormation.WidenFormation) with the same result for less
        /// work (Gameplay/Battle/ChargeLineFast): 1 = the unit list rebuilt once after the shift and the trailing empty ranks dropped in one
        /// ground look-up; 2 = the levers with read-only checks (unit-list reads while postponed counted; native's look-up into scratch copies
        /// compared with the live arrays). chargediag2 (20261112_033926): the charge from the march column, 744 men, 130 ms, WidenFormation 116 of it.</summary>
        public static int ChargeLineFastLevel => Int("charge_line_fast", 1);
        /// <summary>widen_search_fast (default 0, G3 11-12): the widening shift's search (LineFormation.GetUnitPositionForFillInFromNearby
        /// with ShiftUnitForwardsPredicate) asks a table of the gaps filled so far instead of scanning their list for every slot it
        /// passes (Gameplay/Battle/WidenSearchFast): the same answers, so the same slots in the same order. 1 = the table; 2 = the table
        /// with native's scan run beside it and compared on every call (no time saved). chfasttwod: the search 78.8 ms of the charge.</summary>
        public static int WidenSearchFastLevel => Int("widen_search_fast", 1);
        /// <summary>frame_change_fast (default 0, G3 11-12): native's line re-fit (LineFormation.OnFormationFrameChanged: an odd widening, a
        /// narrowing, a moved order position) with the same result for less work (Gameplay/Battle/FrameChangeFast): 1 = the unit list rebuilt
        /// at the readding and after the middle ranks, not after every relocation, and the file pass's trailing empty ranks dropped in one
        /// ground look-up; 2 = the levers with the same read-only checks as charge_line_fast=2. chfasttwod: the charge's odd path 79 ms, 49 of it
        /// 60 look-ups.</summary>
        public static int FrameChangeFastLevel => Int("frame_change_fast", 1);
        /// <summary>Lords and companions lead formations as their captains, with their perks; the enemy's lord is its general (OpenWorldBattles.Captains). play:fieldcaptains.</summary>
        public static bool BattleCaptains => Int("battle_captains", 1) != 0;
        /// <summary>A key for the battle's choices: native's Send troops, surrender, demand theirs (Gameplay/Battle/BattleChoices). play:fieldchoices.</summary>
        public static bool BattleChoices => Int("battle_choices", 1) != 0;
        /// <summary>The player's siege layer loads ahead while their siege camp stands (Gameplay/Sieges/CampaignAssault); 0 = at the assault.</summary>
        public static bool SiegePreload => Int("siege_preload", 1) != 0;
        /// <summary>The navmesh A* cap while a siege assault runs (AStarCapPatch.Scope): the siege AI's searches for targets
        /// it cannot reach flood the whole-map navmesh without it (1.8 s frames); 0 = none.</summary>
        public static int SiegePathSearchCap => Math.Max(0, Int("siege_path_search_cap", 16384));
        // ---- Sieges round 3 (not yet run, tools/design/SIEGES_ROUND3.md) ----
        /// <summary>Seconds into an assault after which ladders still held back are released for raising (LadderFaceGate);
        /// 0 = native timing (the tower holds them).</summary>
        public static float SiegeLadderRaiseAfter => Math.Max(0f, Float("siege_ladder_raise_after", 45f));
        /// <summary>Ladder queue overrides, "field=value,..." on LadderQueueManager (names as LadderFaceGate logs them);
        /// empty = native.</summary>
        public static string SiegeLadderQueue => Str("siege_ladder_queue", "");
        /// <summary>Seconds the attackers must hold a foothold (walls, or the keep after the gate) to take the walls.</summary>
        public static float SiegeHoldSeconds => Math.Max(5f, Float("siege_hold_seconds", 30f));
        /// <summary>Seconds without progress after which the attackers fall back (0 = never).</summary>
        public static float SiegeStallSeconds => Math.Max(0f, Float("siege_stall_seconds", 420f));
        /// <summary>Longest assault in seconds; then it is judged on the foothold (0 = none).</summary>
        public static float SiegeTimeLimit => Math.Max(0f, Float("siege_time_limit", 1500f));
        // ---- Breach points and destructible walls (Gameplay/Sieges/Breach; tools/design/SIEGE_WISHLIST_PLAN.md 2-3) ----
        /// <summary>B1-B4: ladders at wall stretches the player marks in the siege camp (Ctrl+K), built from the layer's own
        /// native pieces with a generated climb.</summary>
        public static bool SiegeBreachPoints => Int("siege_breach_points", 1) != 0;
        /// <summary>The layer's native ladders climb on generated faces joined to the world (Breach/NativeClimbs); 0 = the
        /// layer's imported faces, which no longer join the rebuilt world.</summary>
        public static bool SiegeGeneratedClimbs => Int("siege_generated_climbs", 1) != 0;
        /// <summary>Attackers crowding a closed gate (outer while it holds, then inner) with no enemy in reach strike it, as
        /// native's attack-entity detachment sets them (Gameplay/Sieges/GateBreaker); 0 = only native's gate-lane order does.</summary>
        public static bool SiegeGateBreaker => Int("siege_gate_breaker", 1) != 0;
        /// <summary>Sally-outs and relief attacks on a siege camp fought in place, outside the gate (Gameplay/Sieges/SallyInPlace);
        /// 0 = native's separate siege mission.</summary>
        public static bool SiegeSallyInPlace => Int("siege_sally_in_place", 1) != 0;
        /// <summary>An enemy storming a friendly town the player is in or by: asked to join the defence, its layer loaded
        /// ahead (Gameplay/Sieges/DefendFromInside).</summary>
        public static bool SiegeDefendFromInside => Int("siege_defend_from_inside", 1) != 0;
        /// <summary>The besiegers' camp in the world: tents, fires, stores, sick lines and works staged with the preparations
        /// (Gameplay/Sieges/SiegeCampVisible).</summary>
        public static bool SiegeCampVisible => Int("siege_camp_visible", 1) != 0;
        /// <summary>1 = an in-place siege's defenders refill arrows through SiegeAmmoSupply, which walks only the siege's
        /// own defender team. Native AmmoSupplyLogic walks every Defender-side team, which includes a world battle shown
        /// next to the siege: its men were refilled too, and on the frame such a battle spawned 134 men its check threw
        /// and quit the game (run 20261109_064519). 0 = native AmmoSupplyLogic as before.</summary>
        public static bool SiegeAmmoScoped => Int("siege_ammo_scoped", 1) != 0;
        /// <summary>The camp's works: barricades and trench earth staged with the preparations, an engine yard with scaffolds by
        /// each engine's construction, men digging and cutting timber by day (SiegeCampVisible; G2 S-8c).</summary>
        public static bool SiegeCampWorks => Int("siege_camp_works", 1) != 0;
        /// <summary>R-136 part 1 (siege works lane; BRIEF_SIEGE_WORKS): each engine in the yard is raised in its own shape
        /// (Logic/SiegeWorksPlan: a ram's long low frames, a tower's or trebuchet's tall one), side by side by their widths, and
        /// the men work at it on native work spots: hammering at its side and overhead, sawing at the bench, lifting timber off
        /// the pile; the rest dig the works or cut timber. Workers come and go only out of the player's view (AlivePeople.Hidden).
        /// 0 = the yard as before (a generic scaffold by stage, diggers and woodcutters). Offline: SiegeWorksPlanTests; not yet
        /// run in a game.</summary>
        public static bool SiegeWorksEngines => Int("siege_works_engines", 1) != 0;
        /// <summary>R-136 part 1, with siege_works_engines: from the last building stage an engine is the native engine prefab
        /// itself (batteringram_a, siege_tower_9m/12m, trebuchet_a, mangonel_a, ballista_a and their fire kinds), placed bare as
        /// SetSiege's spawners are (no script callbacks: an inert prop), its editor markers hidden and its broken parts' bodies
        /// off; it stays when built. 0 = native's last scaffold, and the wood heap when built. Its own switch because the bare
        /// engines' rest pose is unproven (a bind pose would be a defect). Not yet run in a game.</summary>
        public static bool SiegeWorksFinishedEngines => Int("siege_works_finished_engines", 1) != 0;
        /// <summary>R-136 part 3 (siege works lane): the front raised over the preparations with the works: a row of stakes before
        /// each barricade (sturgia_arena_stakes_a), from 75 % the palisade on the flanks (Battania's keep stakes), and men
        /// driving stakes at the quarter being raised (native repair spot, mallet). 0 = the barricades and earth as before.
        /// Offline: SiegeWorksPlanTests; not yet run in a game.</summary>
        public static bool SiegeWorksBarricades => Int("siege_works_barricades", 1) != 0;
        /// <summary>R-136, Persistent Bannerlord's pieces (the team's permission, 2026-11-29; Prefabs/pb_siege_works.xml, native
        /// meshes only), with siege_works_barricades: the 6 m holes between native's 3 m barricades closed by PB's earth baskets
        /// and sacks (SiegeWorksPlan.FrontPieces), placed bare. 0 = the native-only front. Owner: siege works lane. Offline:
        /// SiegeWorksPlanTests, check_data; not yet run in a game.</summary>
        public static bool SiegeWorksPbFront => Int("siege_works_pb_front", 0) != 0;
        /// <summary>R-136, Persistent Bannerlord's pieces, with siege_works_engines: a tower raised in PB's watchtower frame at
        /// stages 1-2 (native's scaffold is 1.1 m tall), PB's builder's kit by each engine being raised, two PB pavises before each
        /// engine that shoots from stage 3 (SiegeWorksPlan.EnginePieces), all placed bare. 0 = the native-only yard. Owner: siege
        /// works lane. Offline: SiegeWorksPlanTests, check_data; not yet run in a game.</summary>
        public static bool SiegeWorksPbYard => Int("siege_works_pb_yard", 0) != 0;
        /// <summary>R-136 part 5 (siege works lane): every man at work has his work's native foley loop at him (sawing, hammering,
        /// shovelling, digging: 20 m events, started within 35 m of the player), and a foreman shouts now and then (VoiceType.Yell)
        /// while the player is within 90 m. 0 = silent work, as before. Not yet run in a game (the test words ask whether the
        /// work animations already sound: if they do, this doubles them).</summary>
        public static bool SiegeWorksSound => Int("siege_works_sound", 1) != 0;
        /// <summary>R-136 part 6 (siege works lane): no camp or works prop on a road (RoadNetwork tier) or in water deeper than
        /// 0.2 m (WorldWater), as the R-132 inspector judges placed props. 0 = slope and settlement checks only, as before.</summary>
        public static bool SiegeCampGroundGuard => Int("siege_camp_ground_guard", 1) != 0;
        /// <summary>R-136 part 4: the most men at work in one camp (one per 40 besiegers). 8 is the frame guard the camp shipped
        /// with; the per-worker cost test words (R-136 test words, the relay's batch) measure what a higher cap costs.</summary>
        public static int SiegeWorksMaxWorkers => Math.Max(0, Math.Min(64, Int("siege_works_max_workers", 8)));
        /// <summary>A garrison the player starves offers its keys for its men's lives (Gameplay/Sieges/SiegeSurrender).</summary>
        public static bool SiegeSurrenderTerms => Int("siege_surrender_terms", 1) != 0;
        /// <summary>Days of starving before the garrison offers terms.</summary>
        public static float SiegeSurrenderDays => Math.Max(0f, Float("siege_surrender_days", 5f));
        /// <summary>The siege menu's "Offer the garrison terms" once its food runs short (SiegeSurrender; G2 S-8a).</summary>
        public static bool SiegeTermsOffer => Int("siege_terms_offer", 1) != 0;
        /// <summary>A night infiltration's effects (an open gate at the next assault, sabotaged engines) carry into the siege
        /// (Gameplay/Sieges/SiegeStealthEffects).</summary>
        public static bool SiegeStealthEffects => Int("siege_stealth_effects", 1) != 0;
        /// <summary>Stealth sieges: at night in the player's own siege, a rope over the walls, the garrison's sentries with
        /// native's alarm AI, and the gate, an engine or the granary to sabotage (Gameplay/Sieges/SiegeInfiltration).</summary>
        public static bool SiegeInfiltration => Int("siege_infiltration", 1) != 0;
        /// <summary>R-146 Phase 1, the alarm (Gameplay/Sieges/SiegeAlarm, rules SiegeAlarmRules; owner siege-works): a town or
        /// castle that sees a hostile host rings its bell and shuts its gates (doors only) behind its field hands; it stands
        /// down two game hours after. Built 12-01, not yet proven in a run (0 while built).</summary>
        public static bool SiegeAlarm => Int("siege_alarm", 1) != 0;
        /// <summary>R-146 Phase 1: on the alarm the field hands near the settlement drop their work and run for its gate
        /// (WorkLife). Needs siege_alarm.</summary>
        public static bool SiegeAlarmHands => Int("siege_alarm_hands", 1) != 0;
        /// <summary>R-146 Phase 1: on the alarm or the watch, garrison men on the wall walks (from the siege layer's climb
        /// tops), only near the player. Needs siege_alarm.</summary>
        public static bool SiegeAlarmWalls => Int("siege_alarm_walls", 1) != 0;
        /// <summary>R-146 Phase 2 (Gameplay/Sieges/SiegeByWord, rules SiegeWordRules; owner siege-works): the player's siege menus
        /// run unseen and the captain's talk gives every order (besiege, build, assault, lift, sally, parley) through native's own
        /// menu options; the engines are ordered by word (fixes D151). Off: native's siege menus over the world as before.
        /// Built 12-01, not yet run (0 while built).</summary>
        public static bool SiegeByDialogue => Int("siege_by_dialogue", 1) != 0;
        /// <summary>R-146, no battle summary (siege-works, 12-02; the user: "I don't want the battle menu summary"): after an
        /// open-world fight no results panel and no encounter menu; native's prisoner and loot screens answered as "take
        /// all"; the captain reports and the prisoners are chained or freed by word (Gameplay/Battle/BattleSummary). 0 until
        /// play:battlesummary passes.</summary>
        public static bool BattleSummaryInWorld => Int("battle_summary_in_world", 0) != 0;
        /// <summary>loot_screens_take_all (default 1 in 0.2.1, a crash fix for shipped code: the relay 12-05; coordinator-3): in the
        /// open world, native's loot screens after a fight (the party screen on the prisoners and freed men, the item screen) are
        /// answered as "take all" (what fits; the rest go free, as when the screen is closed); lords are taken prisoner and the
        /// player's freed heroes rejoin, so no screen opens; the player reads one line of what was taken (and the lords' names,
        /// with how to let them go), without battle_summary_in_world's captain. 0.2 froze after every big win (runs 20261203_165746, 20261205_151804): the encounter
        /// opened native's party screen over the world (PlayerEncounter.DoLootMembersAndPrisonersOfParty), the main thread sat
        /// in rglThumbnail_creator_view and never ticked again. Proof: the user's whole-world playtest (12-05: no test runs); rules:
        /// xUnit BattleReportRulesTests. Off line for players: loot_screens_take_all=0.</summary>
        public static bool LootScreensTakeAll => Int("loot_screens_take_all", 1) != 0;
        /// <summary>siege_proximity_managed (default 1 in 0.2.1, a crash fix for shipped code; coordinator-3 12-05): in the open-world
        /// mission, the siege objects' agent searches (native's AgentProximityMap) take its managed "loop all agents" path, not
        /// native's proximity map, which crashed every in-world assault at Native+0x543D2A (runs 20261203_163017, 20261205_153440):
        /// Gameplay/Sieges/ProximityGuard. Not proven in game (12-05: no test runs; the user's playtest). Off line: siege_proximity_managed=0.</summary>
        public static bool SiegeProximityManaged => Int("siege_proximity_managed", 1) != 0;
        /// <summary>siege_fades_safe (default 1 in 0.2.1, a crash fix for shipped code; coordinator-3 12-05): men our sieges send off
        /// the field (the assault's end, the walkers standing down, the pull-back, the rout, the lord's hall) leave through
        /// Gameplay/SafeFade.Leave: a rider goes with his horse at once when unseen, or fades with it kept under him in view, never
        /// native's FadeOut(false, true), which drops the horse under the fading rider; native's parallel cached-values tick then read
        /// it: Native+0x6E6D4D (MBAPI 133), run 20261203_172627. Rule: Logic/LeaveRule, xUnit LeaveRuleTests. Not proven in game
        /// (12-05: no test runs; the user's playtest). Off line: siege_fades_safe=0.</summary>
        public static bool SiegeFadesSafe => Int("siege_fades_safe", 1) != 0;
        /// <summary>Mod compatibility, workstream 5 (siege-works-2, 12-06): the mission behaviours of battle mods (RBM's AI and
        /// stance logic, RTS Camera, battle shouts, reinforcement systems...) run in our open world only while one of our
        /// battles is on; the list is by type name (Gameplay/Compat/BattleModGate, rules BattleModGateRules + xUnit, the list in
        /// tools/design/BATTLE_MODS.md). Off: every mod behaviour ticks all day, as the mods' own missions do.</summary>
        public static bool BattleModGate => Int("battle_mod_gate", 1) != 0;
        /// <summary>Entries added to the gate's list (battle_mod_gate), comma separated: a type's full name, "Ns.*" for a
        /// namespace, "Name+events" to gate its per-agent hooks too; a leading "-" drops a default entry. "none" adds nothing.</summary>
        public static string BattleModGateExtra => Text("battle_mod_gate_extra", "none");
        /// <summary>Serve as Soldier's common soldier (enlisted, below officer tier) is held in the line in our in-place
        /// battles as our own Enlist's recruit is: no command, no general's orders over the lord's army (Gameplay/Compat/SasRole).
        /// Inert without Serve as Soldier.</summary>
        public static bool BattleModSasRole => Int("battle_mod_sas_role", 1) != 0;
        /// <summary>Mod compatibility, workstream 8 (siege-works-2, 12-06; tools/design/COMPAT_TOURNAMENTS.md): Tournaments XPanded's observer
        /// attached to our pocket tournament, Arena Overhaul's and More Arena Events' practice numbers and party training in our arena
        /// practice, a team tournament run single, and the heralds crying a new tournament. Each part acts only while its mod is loaded
        /// (Gameplay/Compat/Tournaments). Off: the pocket and the practice as before.</summary>
        public static bool CompatTournaments => Int("compat_tournaments", 1) != 0;
        /// <summary>R-163 brief B5 (owner r138-variety, tools/design/MOD_SCENES_IN_PLACE.md; rules Gameplay/Logic/ModSceneRules, xUnit
        /// ModSceneRulesTests): a mod's own MissionState.OpenNew over the world (Molochs Duels, Enhanced Battle Test: the one scene opener no
        /// in-place version covers) is named in the log and in ModScenes.SeenLog before it goes through, so no second scene opens unseen.
        /// Every CampaignMission.Open* a mod calls already lands on its in-place version through quest_scenes, arena_in_ring and the siege
        /// patches. Proof: offline rules only so far; no game run. Off: nothing patched. Read once at load.</summary>
        public static bool ModScenesInPlace => Int("mod_scenes_in_place", 1) != 0;
        /// <summary>R-146 (Gameplay/Sieges/SiegeNews, rules SiegeNewsRules; owner siege-works): with siege_alarm, a town hears of
        /// a host beyond its walls' sight only when word reaches it -- a rider from its realm's parties, or refugees from its
        /// villages, at their pace (a Sighting fact in the Knowledge layer); a host faster than the news arrives first. Off: the
        /// realm's parties report at once (Phase 1). Built 12-01, not yet run (0 while built).</summary>
        public static bool SiegeAlarmNews => Int("siege_alarm_news", 0) != 0;
        /// <summary>B5: siege towers at marked spots too (Ctrl+Shift+K), standing in for towers the camp built.</summary>
        public static bool SiegeBreachTowers => Int("siege_breach_towers", 1) != 0;
        /// <summary>Most breach points a siege.</summary>
        public static int SiegeBreachMax => Math.Max(1, Int("siege_breach_max", 6));
        /// <summary>W1: the campaign's wall hit points break any number of the layer's native breachable sections.</summary>
        public static bool SiegeBreachableWalls => Int("siege_breachable_walls", 1) != 0;
        /// <summary>W3/W4: stones breach walls mid-battle (native sections, and any wall piece at runtime); attacker
        /// engines aim at walls.</summary>
        public static bool SiegeWallDamage => Int("siege_wall_damage", 1) != 0;
        /// <summary>W2: a wall breaks from the builder's per-piece plan (its broken variant, its rubble ramp off the native
        /// navmesh: the layer's 'breach' lines) instead of a probe at the moment of the breach; pieces without a line are probed.</summary>
        public static bool SiegeWallBakedBreaches => Int("siege_wall_baked_breaches", 1) != 0;
        /// <summary>A wall stretch's hit points, and a stone's damage to it.</summary>
        public static float SiegeWallHitPoints => Math.Max(1f, Float("siege_wall_hit_points", 600f));
        public static float SiegeWallStoneDamage => Math.Max(1f, Float("siege_wall_stone_damage", 100f));
        /// <summary>Rubble ramps imported ahead (switched off) at the assault's start for the wall pieces by the lanes' walls:
        /// a breach there only switches its faces on; elsewhere a breach imports its ramp then (a connected attach, a hitch).</summary>
        public static int SiegeWallPrebuilt => Math.Max(0, Int("siege_wall_prebuilt", 8));
        /// <summary>1 = while a siege layer is in, navmesh face toggles and connected attaches flood with the world's island id
        /// instead of re-flooding the whole map's islands (NavIslandPatch); 0 = native.</summary>
        public static bool NavIslandPatch => Int("nav_island_patch", 1) != 0;
        /// <summary>1 = a siege layer takes the world's baked siege navmesh (BakedSiegeNav) when it maps every authored id;
        /// 0 (default) = it imports its own. Build 24's bake carried 40 of town_EN1's 121 layer faces: the siege's paths
        /// failed the long way, ~540 ms frames for the whole assault (integration run 20261021_011726).</summary>
        public static bool SiegeUseBakedNav => Int("siege_use_baked_nav", 0) != 0;
        /// <summary>1 = time the navmesh / path APIs during the assault set-up and its first seconds (SiegeCallProfile).</summary>
        public static bool SiegeCallProfile => Int("siege_call_profile", 0) != 0;
        /// <summary>1 = log navmesh toggles, attaches and imports over 50 ms outside a siege too.</summary>
        public static bool NavIslandTimes => Int("nav_island_times", 0) != 0;
        /// <summary>1 = native: a blocking GC.Collect on every game state push/pop and screen clean-up; 0 = skipped while the
        /// open world runs (ForcedGcPatch).</summary>
        public static bool ForcedGc => Int("forced_gc", 0) != 0;
        /// <summary>1 = the world's return from a screen skips native's whole-scene Scene.PreloadForRendering (MissionScreen
        /// .ActivateLoadingScreen) once the world has rendered: D120's ~340 ms on every screen closed (ScreenReturnPreload; S2,
        /// 12-01). 0 = native, timed in the log. Proven on pass 2 against pass 3 of 20261202_094210 and _095728 (worst close 87-507 ms with
        /// the preload, 63-131 without), and on vc15 20261202_090545 (on in all passes: closes 58-108 ms).</summary>
        public static bool ScreenReturnNoPreload => Int("screen_return_no_preload", 1) != 0;
        /// <summary>1 = the nodes around the player get the world lane's fine heights (Gameplay/World/TerrainRing); 0 = off.
        /// On from 11-15 (S2, the user's "Yeah queue the Terrain run fix"): the driver crash (nvwgf2umx+0x17378F) is fixed by
        /// terrain_ring_commit_on_render; see the profile's comment for the runs.</summary>
        public static int TerrainRing => Int("terrain_ring", 1);
        /// <summary>The PhysX heightfield's level for a fine node: 10 (the shipping profile) = the drawn level, so people and
        /// horses stand on the ground they are drawn on (ground check max 0.03-0.28 m, run 20261021_175404); its 21-32 ms
        /// physics stage is split into the fill and the heightfield build on separate frames. 9 = one coarser: the stage
        /// ~6 ms, but feet up to 2.4 m off the drawn ground on steps and terraces (runs of 2026-10-24; the playtest's
        /// "town floating above the ground").</summary>
        public static int TerrainRingPhysicsLevel => Int("terrain_ring_physics_level", 10);
        /// <summary>A fine node goes back to the coarse grid once the player is this many nodes away; 0 = never (the
        /// default until 12-08, for the demotion crash of the 2026-10-24 playtest). Promotions stop at
        /// terrain_ring_max_fine fine nodes (~20 MB each). 3 since 12-08 (whole map, memory flat; runs in the shipping profile).</summary>
        public static int TerrainRingDemoteAt => Int("terrain_ring_demote_at", 3);
        /// <summary>Town nodes: the nodes with data at this level (terrain_fine_&lt;scene&gt;_L&lt;level&gt;) are promoted to it
        /// instead of 10 -- 12 = the scenes' own 0.79 m (run 20261024_191031: one node ~0.3 GB, a 0.5 s swap spread over
        /// frames, the steady frame unchanged); 0 = off (the default: 2026-10-24 23:22 the user found Epicrotea's floor
        /// see-through two seconds after node 7,7 went to level 12 -- the terrain renderer apparently does not draw a node
        /// that fine; the 19:08 test measured frames, not the picture).</summary>
        public static int TerrainRingTownLevel => Int("terrain_ring_town_level", 0);
        /// <summary>1 = the ring's swap stages are paced by the frame governor (a stage only when its cost fits, else after
        /// a few refused frames); 0 (the default) = one stage a frame on consecutive frames, as before the governor.</summary>
        public static bool TerrainRingPaced => Int("terrain_ring_paced", 0) != 0;
        /// <summary>The physics heightfield's level under a town node (11 = 1.59 m; 12 would cost a ~0.4 s build).</summary>
        public static int TerrainRingTownPhysicsLevel => Int("terrain_ring_town_physics_level", 11);
        public static int TerrainRingMaxFine => Math.Max(9, Int("terrain_ring_max_fine", 30));
        /// <summary>terrain_ring_settlement_nodes (route A step 3, S5 11-30; 0 = off): 1 = every node within 200 m of a native
        /// settlement (native_settlements_&lt;scene&gt;.tsv) is promoted to the fine heights after the player's ring, nearest
        /// first, and outside terrain_ring_max_fine (vc13 run 2: the cap of 30 left town_B1's node coarse). Never demoted.</summary>
        public static bool TerrainRingSettlementNodes => Int("terrain_ring_settlement_nodes", 1) != 0;
        /// <summary>terrain_ring_settlement_reach_m (mods-open-world 12-07, memory flat over a session): over 0 = a settlement node goes
        /// fine only within this many metres of the player (its centre), and with terrain_ring_demote_at on goes back to coarse a
        /// node past it. 0 = every settlement node of the map goes fine and stays (as before): on the whole map 367 nodes, about
        /// 11 MB each, filled over the first five minutes of play (26.1 -> 30.2 GB, run 20261207_222742). 4000 since 12-08 (runs in
        /// the shipping profile).</summary>
        public static float TerrainRingSettlementReachM => Math.Max(0f, Float("terrain_ring_settlement_reach_m", 4000f));
        /// <summary>1 = within a NavIslandPatch scope, navmesh imports label only their new faces (exact, incremental)
        /// instead of recomputing every island of the map.</summary>
        public static bool NavImportPatch => Int("nav_import_patch", 1) != 0;
        /// <summary>Real-time pacing (Gameplay/Pacing): the campaign clock runs so parties move at walking speed, and
        /// waiting or resting is the only time skip.</summary>
        /// <summary>Visible work and life (Gameplay/Alive/WorkLife, ALIVE_WORLD 2): the native work spots near the player
        /// in use by season and hour, children, carriers, a shepherd and flock. On by default (user, 2026-10-19).</summary>
        public static bool AliveWork => Int("alive_work", 1) != 0;
        /// <summary>R-121 week 5 (Gameplay/Alive/FieldRules, WorkSites kind "field"; tools/design/SARGOT_PEOPLE.md P1): the countryside's furlongs (rows of kind field in native_worksites, with a crop) are staffed with their village's
        /// labourers by season and hour: out at dawn, resting at noon, home at dusk, at most 6 a furlong and the nearest 4 at once. No file rows, nothing changes. Owner things-todo-town; built, not run (default 0).</summary>
        public static bool FieldWork => Int("field_work", 1) != 0;
        /// <summary>R-122 / R-125 (Gameplay/Alive/LandWorkPlan; S5, tools/design/VALLEY_PEOPLE.md): with field_work, a furlong is worked when S5's land plan (land_work_&lt;scene&gt;.tsv, land_growth_labour.py) has a gang
        /// on it at that day of the year and hour: the nearest 4 furlongs WITH work now are staffed, by the plan's people (at most 6 a furlong), at the plan's operation (the digging spots or the scythe, pitchfork and cart),
        /// instead of every furlong by the calendar and FieldRules' crop table. No plan file: field_work as before. Owner S5. Run on rm89v3 (11-23): the function matches the table 6 of 6
        /// lines in 20261123_105539, 20261123_111306 and 20261123_161015; frames PAIRED 11-23 back to back on rm89v3, tree 7ed217e9: off 20261123_155548
        /// 17.4 / 21.7 ms, on 20261123_161015 17.5 / 21.8 (+0.1 / +0.1; its two frames over 100 ms the sea-raider camp, D053). On in the valley builds (daily), 0 in shipping.</summary>
        public static bool FieldWorkPlan => Int("field_work_plan", 1) != 0;
        /// <summary>S5 11-26 (Gameplay/Alive/VineRowSpots; the D-row from shots run 20261126_194555, valley_vineyard_gang): with field_work, a vine furlong's work spots stand between the rows of
        /// its land-growth plot (lg_flora_footprints_&lt;scene&gt;.tsv, lg_vine_ pieces within the furlong's radius + 10 m), each facing its piece, instead of on WorkSites.Layout's ring at 0.6-1 of the
        /// furlong's radius (25-42 m out for 20_19; its plot is ~10 m across at the middle, so the gang knelt in open field). No pieces near: the ring as before. Built, not run (default 0).</summary>
        public static bool FieldWorkVineRows => Int("field_work_vine_rows", 1) != 0;

        /// <summary>field_work_villagers (S5 11-27): a town's countryside work sites and furlongs are worked by its culture's villagers,
        /// not its townsmen (Sargot's vine gang knelt in monk robes and long tunics, a stiff block of cloth at the waist; vc9 shots).</summary>
        public static bool FieldWorkVillagers => Int("field_work_villagers", 1) != 0;
        /// <summary>R-121 week 5, P2 (Gameplay/Alive/PastureRules, WorkSites pasture rows; tools/design/SARGOT_PEOPLE.md): a village's shepherd takes his flock to one of the nearest pasture furlongs R-122 laid for the village (a different one by day, within
        /// 900 m of the fold; none near: the old direction by hash), and no more than 3 flocks are out round the player. No pasture rows, nothing changes. Owner things-todo-town; built, not run (default 0).</summary>
        public static bool PastureFlocks => Int("pasture_flocks", 1) != 0;
        /// <summary>R-145 (Gameplay/Wildlife/WildlifeLogic.Farms.cs + LivestockRules; tools/design/LIVESTOCK.md): each farm's beasts from the world's
        /// native_livestock_&lt;world&gt;.tsv (builder --livestock): hens in the yard, geese at the water, cows on the grazing, pigs at the wood's edge,
        /// out of their coop, byre and sty at dawn and in at dusk, housed in winter (cows, pigs); within 200 m of the player, out of view, at most
        /// 6 farms and 30 beasts, asleep when far and unseen. With it on and a table, WildlifeLogic's random village hens, geese and herds stand
        /// down. No table, nothing changes. Owner r145; built offline, not run (default 0).</summary>
        public static bool FarmLivestock => Int("farm_livestock", 1) != 0;
        /// <summary>R-145: the farm beasts' native calls (hens, geese, pigs as the boar's grunt, the flock's sheep) within 45 m by day, and
        /// the village and herd dogs' bark (native dog idle calls). Cows have no native call. Owner r145; built offline, not run (default 0).</summary>
        public static bool FarmLivestockSounds => Int("farm_livestock_sounds", 1) != 0;
        /// <summary>R-145 (with pasture_flocks): the village flock keeps the seasons (LivestockRules.Day "sheep"): summer's long days on the
        /// farthest pasture of its rotation, winter's short ones on the nearest, spring and autumn as before. Owner r145; built offline, not run (default 0).</summary>
        public static bool PastureFlocksSeasons => Int("pasture_flocks_seasons", 1) != 0;
        /// <summary>R-145 (with farm_livestock): a farm cow standing at its grazing now and then plays one of native's cattle-farm clips
        /// (act_cwe_cow_idle_2/_3 -> cattle_farm_cow_anim_02/_03, unmapped in native; R-144 found them). Within 60 m, awake groups only.
        /// Owner r145; built offline, not run (default 0): the first run logs the action read back (index and name).</summary>
        public static bool LivestockCowIdles => Int("livestock_cow_idles", 1) != 0;
        /// <summary>R-119 and R-121 week 5, P6a (Gameplay/Alive/CastleWatch + CastleRules; tools/design/SARGOT_PEOPLE.md, CASTLE_POPULATION.md): a castle the player rides up to (within 450 m) has its garrison on its guard posts, men of its garrison party on Team.Invalid, each
        /// coming on from a spot out of view; none while it is visited or besieged. Owner things-todo-town; built, not run (default 0).</summary>
        public static bool CastleGarrisonOutside => Int("castle_garrison_outside", 1) != 0;
        /// <summary>With castle_garrison_outside: the watch changes at dawn and at evening (the post's man walks off out of view, his relief walks on). Built, not run (default 0).</summary>
        public static bool CastleWatch => Int("castle_watch", 1) != 0;
        /// <summary>With castle_garrison_outside: by night about half the posts keep a man (never under two sentries) and two sentries carry torches at night and in the evening (Night.Torches). Built, not run (default 0).</summary>
        public static bool CastleNight => Int("castle_night", 1) != 0;
        /// <summary>Something to do at the countryside work sites (WorkSiteTasks): a rider told of a site at work within 70 m;
        /// on foot, "Lend a hand" with its villagers for a coin, skill XP and a share, or "Buy" what it makes. Off by default.</summary>
        public static bool AliveWorkTasks => Int("alive_work_tasks", 1) != 0;
        /// <summary>Real seconds a "Lend a hand" takes (alive_work_tasks).</summary>
        public static float AliveWorkTaskSeconds => Math.Max(10f, Float("alive_work_task_seconds", 45f));
        /// <summary>Life events in towns (Gameplay/Alive/Crier, ALIVE_WORLD 9): the town crier reads the realm's news and a
        /// captured lord's execution is held over to the square. On for the full playtest (user, 2026-10-24).</summary>
        public static bool AliveEvents => Int("alive_events", 1) != 0;
        /// <summary>With alive_events: weddings and funerals the campaign makes, held in the family's seat town
        /// (Gameplay/Alive/TownEvents).</summary>
        public static bool TownLifeEvents => Int("town_events", 1) != 0;
        /// <summary>Town events' extras: a gift laid at the grave or for the couple, wedding invitations to friends of the families,
        /// births celebrated in the square, the wedding party coming from the keep, and (default off, decision 9: it moves campaign
        /// lords) lords riding to a wedding.</summary>
        public static bool TownEventsGifts => Int("town_events_gifts", 1) != 0;
        public static bool TownEventsInvites => Int("town_events_invites", 1) != 0;
        public static bool TownEventsBirths => Int("town_events_births", 1) != 0;
        public static bool TownEventsProcession => Int("town_events_procession", 1) != 0;
        public static bool TownEventsGuests => Int("town_events_guests", 1) != 0;
        /// <summary>The visited town's square decked with banners on a feast day or a tournament (Gameplay/Alive/TownDecor).</summary>
        public static bool TownDecor => Int("town_decor", 1) != 0;
        /// <summary>The wedding feast in the lord's hall after a wedding held in the town (Alive/RoomLife).</summary>
        public static bool TownEventsFeast => Int("town_events_feast", 1) != 0;
        /// <summary>The tavern fuller by night, from 19 h to 2 h (Alive/RoomLife).</summary>
        public static bool TavernNight => Int("tavern_night", 1) != 0;
        /// <summary>The lord's hall empty but for guards and heroes at night (People/SettlementPeople).</summary>
        public static bool HallNight => Int("hall_night", 1) != 0;
        /// <summary>A procession to the shrine on a town's feast day morning (Alive/HolyDayLife).</summary>
        public static bool HolyProcession => Int("holy_procession", 1) != 0;
        /// <summary>The shopkeepers' stalls shut on a feast day till noon (People/SettlementPeople).</summary>
        public static bool HolyShops => Int("holy_shops", 1) != 0;
        /// <summary>Villager parties of a market town's villages set out the evening before market day (Alive/MarketSteer).</summary>
        public static bool MarketSteer => Int("market_steer", 1) != 0;
        /// <summary>At curfew two guards of the visited town walk to the gate as it shuts (Routines/CurfewGates).</summary>
        public static bool CurfewGuardWalk => Int("curfew_guard_walk", 1) != 0;
        /// <summary>With alive_events: a captured lord's execution in a town held over to its square the next morning
        /// (a prefix on KillCharacterAction.ApplyByExecution; native's execution then runs at the blow).</summary>
        /// <summary>Native incidents made physical (Gameplay/Alive/PhysicalIncidents, ALIVE_WORLD 1.5): staged ahead on the
        /// road, or shown over the world. Off until play:incidents passes.</summary>
        public static bool AliveIncidents => Int("alive_incidents", 1) != 0;
        /// <summary>R-147 addendum, D153 (owner things-todo-wild; tools/design/INCIDENTS_IN_WORLD.md): native's picked incident is
        /// offered first to the lanes that stage incidents in the world (PhysicalIncidents.Route: R-151 camp_incidents, R-146
        /// siege, R-147 road), through a prefix on IncidentManager.InvokeIncident; one a lane takes never reaches the map screen
        /// or the popup. Native's roll, cooldowns and effects stand. Off while built; not yet run in a game.</summary>
        public static bool IncidentsInWorld => Int("incidents_in_world", 1) != 0;
        /// <summary>incidents_dialogue (D153; owner things-todo-wild; tools/design/INCIDENTS_IN_WORLD.md "The dialogue bridge"): the
        /// user, 12-01: no menus but dialogue. A native incident PhysicalIncidents would show as a popup is spoken by a person: a
        /// staged one's own people, else one of your men (camp, food, sickness, the march, after a battle) or a local who comes
        /// after you out of view (waiting ahead if you ride). Native's description after a hail, its choices as your lines with
        /// their hints, its result as the last line (Logic/IncidentTalkRules, IncidentTalkRulesTests). Offline only so far.</summary>
        public static bool IncidentsDialogue => Int("incidents_dialogue", 0) != 0;
        /// <summary>The free camera may open in your own fight (an RTS view): your man fights on under the formation's AI while you command from above.</summary>
        public static bool FreeCameraInFights => Int("free_camera_in_fights", 1) != 0;
        /// <summary>RTS orders from the free camera: select your formations with the mouse or keys, right-click the ground to move them, right-click an enemy to attack it, with markers in the world.</summary>
        public static bool FreeCameraOrders => Int("free_camera_orders", 1) != 0;
        /// <summary>The free camera carries the streaming: settlements, terrain, flora, water, roads and the parties' real men are loaded round the camera, not the player, so it may fly far (free_camera_far_range).</summary>
        public static bool FreeCameraStreaming => Int("free_camera_streaming", 1) != 0;
        /// <summary>Repair crews (war_marks): workers hammering at the wall scaffolds and at the repair spots of a sacked town or a village being rebuilt, by day.</summary>
        public static bool WarRepairCrews => Int("war_repair_crews", 1) != 0;
        /// <summary>Wall scaffolds after a siege (war_marks): the wall pieces of a town or castle whose campaign wall sections are below full health stand in castle scaffolds, with timber, until native's daily repair has finished them.</summary>
        public static bool WarWallScaffolds => Int("war_wall_scaffolds", 1) != 0;
        /// <summary>Burned house swaps (war_marks): where native has a _burned mesh (the Battanian pict houses), a ruined village's and a sacked town's houses are swapped for it.</summary>
        public static bool WarBurnedSwaps => Int("war_burned_swaps", 1) != 0;
        /// <summary>Battle graves grass over (war_marks): after six days the stone piles are moss-green mounds with grass, the log markers rotted; the mounds outlast the native wreckage for ninety days (a saved ledger).</summary>
        public static bool WarMounds => Int("war_mounds", 1) != 0;
        /// <summary>The player's camera can roll and wander while a system asks for it (drunkenness, fever): Cameras.CameraSway.Set(who, yaw, pitch, roll, hz) / Clear(who); one writer after native's camera and the portal doors'.</summary>
        public static bool CameraSway => Int("camera_sway", 1) != 0;
        /// <summary>A miller carries a sack between each country mill near the player and the way to its village, by day (needs wilderness; ALIVE_WORLD 2.5f).</summary>
        public static bool AliveMillers => Int("alive_millers", 1) != 0;
        /// <summary>A town with a building in hand shows a building site on open ground: a scaffold in the stage the work has reached, timber, sacks and three men at work (first cut; ALIVE_WORLD 8.4a).</summary>
        public static bool TownConstruction => Int("town_construction", 1) != 0;
        /// <summary>Near the player a lord's party on a journey halts at nightfall and camps (tents, a fire, a pot) until dawn; saved, never left frozen (WISHLIST_WORLD 6f).</summary>
        public static bool CampAi => Int("camp_ai", 1) != 0;
        /// <summary>R-111 step 1 (the user's yes, 11-15): with camp_ai, a host's night camp follows R-89's march day: pitched an hour before dark by
        /// the sun, struck when the sun is up, kept all day on a rest day (march_rest_days); a midday halt is no camp. The window is MarchDay.InCamp,
        /// the one the campaign halts a host in. Owner: army-movement-build. Not yet run in a game (Camp/AiCamps.Hourly; xUnit MarchDayTests).</summary>
        public static bool CampMarchDay => Int("camp_march_day", 1) != 0;
        /// <summary>A suspicion meter in towns where the player is wanted or an enemy: the guards' glances add up while they have a clear line to the player (ray cast) and it cools out of sight; told at 35 % and 70 %, at 100 % the guard acts (needs society_recognition; WISHLIST_SOCIETY_WAR 3c, 3d).</summary>
        public static bool Suspicion => Int("suspicion", 1) != 0;
        /// <summary>A realm the player is Moderate or Severe outlaw with, and not at war with, sends its nearest patrol after them: the meeting is a talk (pay the fine, come quietly, or resist, which is war with the realm; needs society_law; WISHLIST_SOCIETY_WAR 4d).</summary>
        public static bool OutlawPatrols => Int("outlaw_patrols", 1) != 0;
        /// <summary>After an unanswered topic the player can press for the better answer with native's persuasion: a bribe, a threat or a plea (needs dialogue_ask; WISHLIST_SOCIETY_WAR D.3c).</summary>
        public static bool AskPersuade => Int("ask_persuade", 1) != 0;
        /// <summary>A realm at war with the player's sends a rider with its orders when it raises a host; waylay and beat the rider and the letter is read: the player knows the order (needs messengers; WISHLIST_SOCIETY_WAR 2d).</summary>
        public static bool CourierIntercept => Int("courier_intercept", 1) != 0;
        /// <summary>A lord who has not met the player, of a realm not at war with them, greets a player of clan renown 150 or more by name and goes straight to his own introduction (WISHLIST_SOCIETY_WAR 3e).</summary>
        public static bool GreetNames => Int("greet_names", 1) != 0;
        /// <summary>Out of doors a few looping 3D events of the game's own country ambience (surf, rivers, birds, crickets, wind) sit near the player by what the ground is (WISHLIST_SOCIETY_WAR 11e).</summary>
        public static bool AmbientEmitters => Int("ambient_emitters", 1) != 0;
        /// <summary>R-94 (the valley's "no silence" pillar; tools/design/VALLEY_SOUND_TALK.md; owner ambient-talk): the sound of the land's own places from
        /// the land places table -- a windmill's sails, a watermill's water, an inn's and an alehouse's yard, a farm's chickens and dog, bees, a crow over a
        /// deserted holding -- native events only (Gameplay/Audio/PlaceSounds, PlaceSoundRules). Proof: not yet (offline tests PlaceSoundRulesTests).</summary>
        public static bool PlaceSounds => Int("place_sounds", 1) != 0;
        /// <summary>R-149 (life you hear from far off; tools/design/FAR_SOUNDS.md; owner ambient-talk): bells at matins, noon and vespers from towns,
        /// castles and village chapels; a forge's hammer by day; woodcutting from timber villages; dogs as you near a village; a castle's call at the
        /// gate's opening and closing. Native events, heard from 300-800 m through a stand-in point towards the source, muffled by a rise
        /// (Gameplay/Audio/FarSounds, FarSoundRules). Proof: offline FarSoundRulesTests; game word play:far_sounds, not yet run.</summary>
        public static bool FarSounds => Int("far_sounds", 0) != 0;
        /// <summary>R-94 voice variety (the user's playtest 12-01: "the voices are kinda odd - maybe we create more there"; tools/design/VOICE_VARIETY.md;
        /// owner ambient-talk): a person first heard near others gets a voice of their role's pool that none of those within 25 m already has
        /// (Conversation/VoicePick, xUnit VoicePickTests). Needs a pool wider than one voice: the widened Vlandian cast. Proof: not yet run.</summary>
        public static bool VoiceNeighbours => Int("voice_neighbours", 0) != 0;
        /// <summary>R-94 casting (the user, 12-01: "every line should sound like the character they're supposed to be"; tools/design/VOICE_VARIETY.md
        /// "Casting rules"; owner ambient-talk): a person's voice is cast from their accent, sex, age band and class against the pack's cast table
        /// (VoicedLines/cwe_cast.tsv); no fitting voice leaves them on screen only, never in a wrong voice (Conversation/VoiceCasting, xUnit
        /// VoiceCastingTests). Off: the old role pools with their fallbacks. Proof: not yet run.</summary>
        public static bool VoiceCasting => Int("voice_casting", 0) != 0;
        /// <summary>R-94 lines fit the speaker (audit 12-01 ALI-5: a musician on the mill; tools/design/VOICE_VARIETY.md "Lines fit the speaker"; owner
        /// ambient-talk): ambient talk picks only sets the person's trade may say (Alive/AmbientTalkRules SpeakerTrades: the land's talk is a
        /// peasant's, a town's work a townsman's, caravan men and soldiers keep to the road and the news); musicians and game hosts at work don't
        /// gossip. xUnit SpeakerTradesTests. Proof: not yet run.</summary>
        public static bool LineFit => Int("line_fit", 0) != 0;
        /// <summary>R-148 the lines (tools/design/PASS_REACTIONS.md "The lines"; owner ambient-talk): as someone reacts to the player passing
        /// (pass_reactions: steps aside, greets, bows, stares, snubs, flees) they may say a line of that reaction's set in their own voice
        /// ("Mind the horse!", "My lord."), and they always answer the player's greeting key (Alive/AmbientTalk.React.cs, AmbientTalkRules
        /// PlanReaction; xUnit PassBarkTests). Needs pass_reactions and ambient_talk. Proof: not yet run.</summary>
        public static bool PassBarks => Int("pass_barks", 0) != 0;
        /// <summary>D162 (look_qa/DEFECTS.md; owner ambient-talk): a native crash at Native+0x6CF67E (run 20261202_113053, "Null sound event
        /// for lip sync"): native's lip sync looks its sound up every update, and a clip that ended inside a long frame was released before
        /// ambient talk let the lips go. On: a line ends at its words' length (the pack's talk="..."; voice_pack.py now adds a 3 s silent
        /// tail, so the sound is still alive then), the lips are let go every frame the words end and always before the sound is stopped
        /// (Alive/AmbientTalk ClipOver, GuardLips; xUnit LipSyncGuardTests). Off: lines end when their sound stops (with a new pack, 3 s
        /// late). Proof: not yet run.</summary>
        public static bool LipSyncGuard => Int("lip_sync_guard", 1) != 0;
        /// <summary>D162's test lever (a test switch, not a feature; owner ambient-talk): when a playing ambient line's words end within the
        /// next quarter second, the main thread sleeps this many ms (at most once every 20 s), so the words end inside a long frame, the
        /// case that crashed run 20261202_113053. people:ambient reports the stalls. 0: never.</summary>
        public static int TestLipStallMs => Int("test_lip_stall_ms", 0);
        /// <summary>The captain's report voiced (the user 12-02: "Can there be voice lines for when your captain reports"; R-146
        /// battle_summary_in_world; tools/design/CAPTAIN_REPORT_VOICE.md; owner ambient-talk): after a fight the captain says his report
        /// aloud, sentence by sentence in one voice of his culture (Conversation/CaptainVoice, CaptainReportRules; tools/voice
        /// captain_lines.tsv, casts/captain_*.json), and answers the player's order. Off: the report is text only. Needs voice_lines and
        /// the captain pack. Proof: not yet run (xUnit CaptainReportTests).</summary>
        public static bool CaptainVoice => Int("captain_voice", 0) != 0;
        /// <summary>D162 fallback (the relay 12-02: "a lip-sync-off path ... so the user gets the talking back with zero crash risk"; owner
        /// ambient-talk): ambient talk and passing lines (Alive/AmbientTalk, its told parts and R-148 barks) play their voices but never
        /// start native's lip sync, so native never looks up an ambient sound by id (the crash Native+0x6CF67E). Mouths stay still while
        /// they speak. Conversations keep native's own lip sync. Proof: run 20261203_013102 (people:ambient, test_lip_stall_ms=1500: 3 stalls
        /// at lines' ends, 0 crashes, 0 lip-sync calls). ON for 0.2 (relay 12-03) with ambient_talk, until lip_sync_guard is proven.</summary>
        public static bool AmbientNoLips => Int("ambient_no_lips", 1) != 0;
        /// <summary>R-94 "What news?" always has something true and local (audit 12-01 THI-6: every ask in the user's session answered "Nothing worth the
        /// telling"; tools/design/NEWS_ASK.md "Fed"; owner ambient-talk): what the speaker's own place holds is told even when it is local (a deed, a
        /// job's word, bandits seen); when the store has nothing new, the place's own life now: a notable who wants help (native's issue, with whom
        /// to ask), bandits near, short bread, the harvest (Knowledge/LocalNews, xUnit LocalNewsTests). Each answer becomes a fact of the place, so
        /// it travels. Both "What news?" lines (news_ask) and "I have some questions..." (dialogue_ask). Proof: not yet run.</summary>
        public static bool NewsFeed => Int("news_feed", 0) != 0;
        /// <summary>R-94: a pasture flock's bleating (the native sheep idle) near the player, at the flocks WorkLife's shepherds have out. Native sheep may already sound
        /// by their own animations: this is a switch of its own so the ear can say.</summary>
        public static bool PlaceSoundsFlocks => Int("place_sounds_flocks", 1) != 0;
        /// <summary>R-94 (relay 11-26, "never dead air"): the open country keeps a second quiet native loop beside its birds or crickets: the mission ambience "vegetation" (leaves and grass in the wind) on plain, steppe and forest ground, not in rain (AmbientEmitters). Off until the ear has judged it; proof: not yet.</summary>
        public static bool AmbientBaseLayer => Int("ambient_base_layer", 1) != 0;
        /// <summary>The Delete key opens the player's journal as a list to read: the newest 30 things they know, with when and from whom (WISHLIST_SOCIETY_WAR 1c).</summary>
        public static bool NewsPage => Int("news_page", 1) != 0;
        /// <summary>Native's quick-information banners are also entered in the player's journal as 'a notice' (listened to through the engine's event; none is swallowed; WISHLIST_SOCIETY_WAR 1b).</summary>
        public static bool QuickInfoNews => Int("quickinfo_news", 1) != 0;
        /// <summary>Wells and fountains slake the party's thirst on the use key, troughs give the player's horse its wind back (needs fatigue; WISHLIST_WORLD 7g).</summary>
        public static bool WaterWells => Int("water_wells", 1) != 0;
        /// <summary>A beaten caravan's goods (or a village party's) lie where it fell for three days: native's scattered-goods prop, set when the player comes near and out of view (ALIVE_WORLD 8.2c).</summary>
        public static bool CaravanSpill => Int("caravan_spill", 1) != 0;
        /// <summary>Keyframed camera paths on the free camera: . saves a keyframe, / plays them eased, , clears (F5-F9 and Backspace are native's order keys) (WISHLIST_SOCIETY_WAR 12).</summary>
        public static bool CameraPaths => Int("camera_paths", 1) != 0;
        /// <summary>Rivers flood in the spring thaw and on heavy-rain days (needs the world's river_flood table): the water rises over a game hour, the covered fords and low road stretches close to the player (a wade) and slow parties (WISHLIST_WORLD 3).</summary>
        public static bool Floods => Int("floods", 1) != 0;
        /// <summary>A mountain pass on the road graph (a segment flagged pass) is slowed while it snows (needs weather_effects and roads_speed): -40 % for parties and for the player's stride in snow, -60 % in a blizzard (WISHLIST_WORLD 3i).</summary>
        public static bool PassSnow => Int("pass_snow", 1) != 0;
        /// <summary>A lord's host shown at full size has the pack animals of his stores behind it, up to four (needs party_presence; WISHLIST_WORLD 9e).</summary>
        public static bool BaggageAiTrains => Int("baggage_ai_trains", 1) != 0;
        /// <summary>A village party taking goods to market has a loaded mule behind it (the game has no donkey; needs party_presence; ALIVE_WORLD 8.2).</summary>
        public static bool VillageDonkeys => Int("village_donkeys", 1) != 0;
        /// <summary>Caravans shown at full size are followed by their pack animals (mules, camels for the Aserai and Khuzait) loaded as the cargo's weight asks, up to ten (needs party_presence; ALIVE_WORLD 8.2).</summary>
        public static bool CaravanLoads => Int("caravan_loads", 1) != 0;
        /// <summary>The towns' torches, braziers and lanterns follow the sun (WISHLIST_WORLD F2): native strips their fire when a town streams in by day; they are kept, lit at dusk within 450 m of the player (the nearest 48 give light) and out at dawn.</summary>
        public static bool TownLights => Int("town_lights", 1) != 0;
        /// <summary>The fodder rides in the baggage train (needs fatigue and baggage_train): with the train cut off the horses get no grain, only cut hay (WISHLIST_WORLD 7i).</summary>
        public static bool BaggageFodder => Int("baggage_fodder", 1) != 0;
        /// <summary>StealthA music while disguised or hidden in an ambush (SOCIETY_WAR 11g).</summary>
        public static bool MusicStealth => Int("music_stealth", 1) != 0;
        /// <summary>War Sails sea-battle themes for naval fights (SOCIETY_WAR 11f).</summary>
        public static bool MusicNaval => Int("music_naval", 1) != 0;
        /// <summary>At night a signpost can be read only by torchlight (WISHLIST_WORLD 8f).</summary>
        public static bool Bearings => Int("bearings", 1) != 0;
        /// <summary>Props at the work (needs alive_work; ALIVE_WORLD 2.5h, 2.5j): washing hung on a line beside the laundry, a plough in the ploughed field, a hay cart at the harvest, shown with the worker.</summary>
        public static bool WorkProps => Int("work_props", 1) != 0;
        /// <summary>Countryside work spots (WorkSites.Layout) and their props on the terrain, not 0.35 m above it (R-140,
        /// WorkSiteGround; owner r140; 0 until a referee run shows the props seated).</summary>
        public static bool WorksiteGround => Int("worksite_ground", 1) != 0;
        /// <summary>With worksite_ground: a work spot's props (barrel, baskets) settled one by one onto sloping ground, and a spot
        /// on ground too steep for them (a prop more than 0.25 m off the spot's level) refused (R-140, D137, WorkSiteGround.
        /// SettleChildren; owner r140; 0 until a referee run shows the quarry and vine props seated).</summary>
        public static bool WorksiteSlope => Int("worksite_slope", 1) != 0;
        /// <summary>Work spots (WorkSites.Layout, WorkLife.SettleOnSlope) and land marks (LandMarks.Put: kilns, mine faces, spoil
        /// heaps, whose rocks are settled one by one) stand on the fine ground the player sees once near (FineGround over
        /// terrain_fine_&lt;scene&gt;), not on GetTerrainHeight, which answers the coarse heights while a node is far (R-140, D137/D150;
        /// owner r140; 0 until the vc14 plan gate shows the floats gone and a referee run seats them).</summary>
        public static bool SpotFineGround => Int("spot_fine_ground", 0) != 0;
        /// <summary>D158 (R-140, owner r140): a lived farmstead's yard work. native_worksites rows of kind woodpile, yard, kitchen_garden
        /// and well (r138-variety's builder) are staffed, and a row with a home (columns 10-12, the house door) sends its at most 2
        /// workers out of that door when the working day starts and back in at dusk (FarmYardRules; shared notes
        /// roadmap/D158_FARM_WORK.md). 0 until the builder's rows are in a world and a run shows the farm's people at work.</summary>
        public static bool FarmYardWork => Int("farm_yard_work", 0) != 0;
        /// <summary>A road toll by what is carried (needs wilderness; WISHLIST_SOCIETY_WAR S-4f): 2 denars for every pack animal in the party and 1 for every 400 denars of trade goods (to 40), on top of the toll by men.</summary>
        public static bool TollTariff => Int("toll_tariff", 1) != 0;
        /// <summary>Hire a guide (needs dialogue_ask): ask a villager, headman, notable or innkeeper to show the way to a town or village; a local walks ahead along the real road graph for a few denars, waits for the player, and says so at the gate (WISHLIST_SOCIETY_WAR D.3b).</summary>
        public static bool AskGuide => Int("ask_guide", 1) != 0;
        /// <summary>A companion reports on the company when asked (needs dialogue_ask): men and wounded, how tired they are, food and fodder, morale, wages, prisoners.</summary>
        public static bool AskReport => Int("ask_report", 1) != 0;
        /// <summary>Ask a village to hide the party from pursuers (needs dialogue_ask): the villagers may cover for the player and the hostile parties near are called off for hours, or refuse (WISHLIST_SOCIETY_WAR D.3e).</summary>
        public static bool AskHide => Int("ask_hide", 1) != 0;
        /// <summary>Stallkeepers call out to a passer-by when their goods are scarce (dear, not for long) or plentiful (cheap), once in two minutes (needs a visited town; ALIVE_WORLD 8.3b).</summary>
        public static bool EconomyShortage => Int("economy_shortage", 1) != 0;
        /// <summary>A market that shows its stocks (ALIVE_WORLD 8.3): in a town the player has entered, the stalls' goods props are shown or hidden by the town's own supply over demand for what they stand for (a shortage thins them to bare boards), only while out of view.</summary>
        public static bool MarketLook => Int("market_look", 1) != 0;
        /// <summary>Relay posts and wayside inns send riders (needs dialogue_ask and messengers): the keeper takes a letter to one of the player's companions or clan parties for the usual price, and answers the player's questions (WISHLIST_SOCIETY_WAR S-2c).</summary>
        public static bool CourierPosts => Int("courier_posts", 1) != 0;
        /// <summary>A new topic to ask (needs dialogue_ask and weather_effects): the weather and the roads here (rain or snow lately, fog, the mud), told as the speaker would (WISHLIST_SOCIETY_WAR D.1).</summary>
        public static bool AskWeather => Int("ask_weather", 1) != 0;
        /// <summary>Long sieges tell on the men (WISHLIST_SOCIETY_WAR 8b/8d): after six days fever spreads in the besiegers' camp and in a starving garrison (a share of the healthy fall sick each day, less with a good surgeon), and a besieging host with broken morale loses men in the night.</summary>
        public static bool SiegeAttrition => Int("siege_attrition", 1) != 0;
        /// <summary>Calculating enemy lords lie in wait too (needs ambushes): a lord of a realm at war with the player, with the trait Calculating and a host not much weaker than the player's, may take cover at a road site and spring on the player (WISHLIST_SOCIETY_WAR 7d).</summary>
        public static bool AmbushLords => Int("ambush_lords", 1) != 0;
        /// <summary>More terms at a parley (needs society_parley; WISHLIST_SOCIETY_WAR 6c): 'leave this land' to a host the player clearly outweighs; the lord may withdraw.</summary>
        public static bool ParleyMore => Int("parley_more", 1) != 0;
        /// <summary>Scouts report a lord's host the player has not met by its colours ('a host in red and white'), not by the lord's name (needs society_heraldry; WISHLIST_SOCIETY_WAR 10d).</summary>
        public static bool ScoutsBanner => Int("scouts_banner", 1) != 0;
        /// <summary>The traveller's map marks with a flame the villages the player knows were raided in the last five days, or sees burning (needs news_physical for what is heard of; WISHLIST_WORLD 2l).</summary>
        public static bool RaidFlameMarker => Int("raid_flame_marker", 1) != 0;
        /// <summary>The goods an enemy takes from an unguarded baggage train are the battle's spoils (needs baggage_train): win the fight and they are yours again; lose it and they are gone (WISHLIST_WORLD 9f).</summary>
        public static bool BaggageLoot => Int("baggage_loot", 1) != 0;
        /// <summary>Tired men in battle (needs fatigue): the player's men who take the field fatigued run and strike slower in proportion (to -15 % run, -12 % blows at full fatigue); a rested party fights at full strength (WISHLIST_WORLD 7f).</summary>
        public static bool FatigueBattle => Int("fatigue_battle", 1) != 0;
        /// <summary>Torches on the watch (needs torches): after dark a town's guards near the player carry torches (up to eight), and the camp's sentries do (WISHLIST_WORLD 1g, 6d, 8d).</summary>
        public static bool NightTorchesAi => Int("night_torches_ai", 1) != 0;
        /// <summary>The camp's men live in it (needs camp_pitch): at their places the men by the fires sit on the ground (the warrior set has no eating or sleeping clip); sentries keep their watch (WISHLIST_WORLD 6c).</summary>
        public static bool CampLife => Int("camp_life", 1) != 0;
        /// <summary>R-151 the evening at camp (owner army-movement-build; tools/design/CAMP_EVENING.md; unproven, no run yet): [T] in open country from 17:00 to 03:00 makes camp without the wait menu, the men go to the fires and one event plays at the nearest (a song, a story, a quarrel, a deserter caught or the surgeon's night, chosen from morale, food, pay and wounds: CampEveningRules); [T] again sleeps (the wait menu); fish at dawn when food is short and water near.</summary>
        public static bool CampLifeFire => Int("camp_life_fire", 1) != 0;
        /// <summary>R-151 a companion comes to talk (owner army-movement-build; tools/design/CAMP_EVENING.md; unproven, no run yet): on the evening at camp at most one companion a night (each at most once in 5 days) walks to the player and opens a conversation about pay, food, a deed he disliked, his home near by or thanks, by his traits and the party's state (CompanionRequestRules); dialogue only.</summary>
        public static bool CompanionRequests => Int("companion_requests", 1) != 0;
        /// <summary>R-151 native incidents at the fire (owner army-movement-build; tools/design/CAMP_EVENING.md section 4; needs camp_life_fire and incidents_in_world; unproven, no run yet): the 30 incidents of R-151's share of the incidents table (by id) are held from native's roll until the next evening at camp, where their men stand up at the fire and the speaker brings it to the player; the player answers with native's own option texts (native's effects and cooldowns run); one not heard within 2 days is resolved unseen. Dialogue only.</summary>
        public static bool CampIncidents => Int("camp_incidents", 1) != 0;
        /// <summary>Rivers, lakes and the sea's edge are water for the men (needs fatigue): passing within 35 m of open water on foot or horse slakes the party's thirst, not only a settlement or a camp near one (WISHLIST_WORLD 7g).</summary>
        public static bool WaterSources => Int("water_sources", 1) != 0;
        /// <summary>Foraging on foot (needs fatigue): patches of wild greens, berries, mushrooms and healing herbs lie about the country (use key to gather: food for the stores, herbs for the wounded), and the camp can cut hay for the horses in autumn and winter.</summary>
        public static bool AliveForaging => Int("alive_foraging", 1) != 0;
        /// <summary>More for the companions to remark on (WISHLIST_SOCIETY_WAR 5.4): a burnt village, a battlefield of the last days, fog, deep mud.</summary>
        public static bool BanterMore => Int("banter_more", 1) != 0;
        /// <summary>A traveller with Scouting may notice a warning of an ambush ahead (crows lifting, the night birds gone quiet, many fresh tracks) before they see the men (WISHLIST_SOCIETY_WAR 7.5/7f).</summary>
        public static bool AmbushWarnings => Int("ambush_warnings", 1) != 0;
        /// <summary>More ambushes in the dark and the fog (WISHLIST_WORLD 8g, 3h): bandits are lured from twice as far, hold till the player is close (40 m), and are harder to spot.</summary>
        public static bool NightAmbush => Int("night_ambush", 1) != 0;
        /// <summary>Mud in the world (needs weather_effects): after rain the player's own stride (mount or on foot) is slowed by the same share as the party on the map (-10 % light, -20 % deep; half on roads, in forest and steppe).</summary>
        public static bool MudWorld => Int("mud_world", 1) != 0;
        /// <summary>The party's burden on the player's own stride (Gameplay/World/PartyBurden): the native party speed model's base speed (wounded, prisoners, cargo, the
        /// herd, men over the size limit, morale) against a healthy 100-man foot party, never above 1 -- a small or light party is untouched, a laden or
        /// large one walks at the pace it would on the map. Only the player's agent (mount or man); the AI parties are not touched.</summary>
        public static bool PartyBurden => Int("party_burden", 1) != 0;
        /// <summary>With party_burden: the slowest the party's burden makes the player's stride, as a share of his own speed.</summary>
        public static float PartyBurdenFloor => Math.Max(0.2f, Math.Min(1f, Float("party_burden_floor", 0.5f)));
        /// <summary>Visible work follows the day (ALIVE_WORLD 2.4): a holy day is no field or forge day, rain keeps the field and the washing in, a storm or blizzard keeps everyone in.</summary>
        public static bool WorkRules => Int("work_rules", 1) != 0;
        /// <summary>The town crier's reading is the news the player has now heard (their journal, from 'the crier at X'; no second telling by a rider), and the criers also cry new realms, clans swearing to a realm, towns and castles changing hands.</summary>
        public static bool CrierNews => Int("crier_news", 1) != 0;
        /// <summary>A4: what the player does (fights won and lost, raids, executions, quests done, a crime seen) is also a saved Knowledge fact held by those who saw it; the next town has heard (named from renown 150, else 'a stranger').</summary>
        public static bool AliveDeeds => Int("alive_deeds", 1) != 0;
        /// <summary>R-150 (0; owner medieval-research lane; tools/design/DEEDS_SPOKEN.md): deeds people talk about. A deed fact carries its kind,
        /// whether it was told with the player's name and whose side lost (save-safe JSON fields), and is held by its nearest settlement only
        /// within the witness range (a deed nobody saw spreads nothing). What a town has heard gives it a standing (Companions/DeedStandingRules,
        /// xUnit DeedStandingRulesTests) that keepers and merchants open with, shifts the player's prices by up to 5 % and makes a gate guard
        /// question a bad name; R-148 reads it (DeedsSpoken.Standing / .Spoken). Offline only so far.</summary>
        public static bool DeedsSpoken => AliveDeeds && Int("deeds_spoken", 1) != 0;
        public static bool AliveExecutionsStaged => Int("alive_executions_staged", 1) != 0;
        public static bool Pacing => Int("pacing", 1) != 0;   // on by default (user, 2026-10-16: real-time immersive travel); tests run at their own scales
        /// <summary>Metres a second of a 100-man party on foot by day under pacing (1.4 = a walk).</summary>
        public static float PacingWalkSpeed => Math.Max(0.2f, Float("pacing_walk_speed", 1.4f));
        /// <summary>The user, 11-16: "Keep realistic pace". In a campaign started with Swift Travel (v1.5.7: +25 % on every party, land and
        /// sea) the pacing clock is divided by 1.25, so parties still walk at pacing_walk_speed and ships sail at their real pace in the world;
        /// the option shows as more ground covered in a campaign day. 0: the clock as before (parties 25 % faster in the world under the
        /// option). No other global factor was found in v1.5.7 build 125802 (Pacing/PacingRules; xUnit PacingRulesTests). Owner: the r-89
        /// build lane. Not yet run in a game.</summary>
        public static bool PacingSwiftTravel => Int("pacing_swift_travel", 1) != 0;
        /// <summary>The time scale while waiting or resting under pacing (1 = the campaign map's wait: a day in 20 s).</summary>
        /// <summary>Big-battle A/B of the campaign views and logics in the player's battles (Gameplay/Battle/BattleViewGate):
        /// 0 off, 1 gated, 2 alternate open/gated every battle_view_gate_period seconds, 3 timed only.</summary>
        /// <summary>Story pop-ups such as War Sails' "Call of the Oceans" intro: 0 (default) = taken as Continue without
        /// showing (Gameplay/Patches/StoryPopups); 1 = shown as native.</summary>
        public static bool StoryPopups => Int("story_popups", 0) != 0;
        /// <summary>VC1 naval battles: 1 = a hostile encounter at sea is fought in place on War Sails' ship logic
        /// (Gameplay/Naval/NavalFight, in battle mode, crews boarding over War Sails' bridges); 0 = as before VC1
        /// (OpenWorldBattles fights it on foot). On by default from 2026-10-24 (build everything, one playtest).</summary>
        public static bool NavalBattles => Int("naval_battles", 1) != 0;
        public static bool RiverShips => Int("river_ships", 1) != 0;
        public static bool EmbarkAnywhere => Int("embark_anywhere", 1) != 0;
        /// <summary>NavalShore.NavalAt on a river lane (S5, 2026-11-05): when the campaign map has land at the ship's
        /// spot (our channel is wider than the campaign's river faces), its map position is looked for in 20 m steps
        /// toward the lane's centreline, up to half its width; the ship stays where it is. 0 = the 15 m ring only
        /// (build 70's riverships run 1: embarking failed on "deep water here, but the campaign map has land there").</summary>
        public static bool NavalShoreLaneStep => Int("naval_shore_lane_step", 1) != 0;
        /// <summary>"[F] Board": order your ship to board the enemy alongside in a sea fight, or board your own moored /
        /// parked ship on foot (Gameplay/Naval/ShipBoardPrompt).</summary>
        public static bool NavalBoardPrompt => Int("naval_board_prompt", 1) != 0;
        /// <summary>War Sails' ferries in the world: the ferryman at a ferry village's landing, the crossing on deck
        /// (Gameplay/Naval/Ferry).</summary>
        public static bool NavalFerry => Int("naval_ferry", 0) != 0;
        /// <summary>D102 (naval lane, 12-01): a port moors its ships (a bought ship too) at the berth the world build wrote in
        /// port_berths_&lt;scene&gt;.tsv (tools/world/port_berths.py: water joined to the open sea at a ship's depth), before its
        /// own nearest-6-m-water search, which can pick a shut-in lake (vc13: Lageta, 600 m off, 11.6 m of land out).
        /// 0 = the search only. A port with no row keeps the search.</summary>
        public static bool NavalBerthTable => Int("naval_berth_table", 1) != 0;
        /// <summary>A besieged port's blockade: the besiegers' ships off it (Gameplay/Naval/NavalBlockade).</summary>
        public static bool NavalBlockade => Int("naval_blockade", 1) != 0;
        /// <summary>At sea on the map = aboard: the port menu's "Set sail" or a save made at sea boards the player onto
        /// the flagship (Gameplay/Naval/NavalAtSea).</summary>
        public static bool NavalAtSeaBoard => Int("naval_at_sea_board", 1) != 0;
        /// <summary>naval_player_ship_guard (on since the 1.5.7 release; 0 = 0.1's behaviour): a ship that is
        /// removed stops being War Sails' player ship (NavalShipsLogic.PlayerControlledShip set to null as RemoveShipAux
        /// starts). Without it a ship removed in the frame the hero leaves its deck (going ashore to haul it, or ashore at
        /// a port) stays the player's ship; the ship control HUD copies it every tick and reads its team, which the removal
        /// took: NullReferenceException in MissionGauntletShipControlView.RefreshControlKeys, and the game crashed
        /// (play:portage on 1.5.7: runs 20261114_201811, 20261114_195159). Gameplay/Naval/NavalViewPatches: the prefix is
        /// always patched and reads this switch at each removal, so a set: word works inside a run; nothing runs per frame.
        /// Owner: the port lane (claude/fix-portage-hud). Proof: run 20261114_211038 on v1.5.7, the switch on: play:portage
        /// PASS from the helm ("the player's ship is being removed" at 21:09:04, the HUD back on the relaunched ship), and a
        /// dock at Pravend's port; the same dock with the switch turned off in that load crashed (cwe_crash.txt). Both docks
        /// were forced (the landing reach widened): an unforced port dock is not proven.</summary>
        public static bool NavalPlayerShipGuard => Int("naval_player_ship_guard", 1) != 0;
        /// <summary>helm_first_person (default 1: proven by play:helmfp 20261116_073028 and 20261121_152347; R-108 (a), the user 11-15: "Yes build first person with a
        /// toggle in game"): taking a ship's helm no longer forces third person; the player's first / third person is kept
        /// when he takes and lets go of the helm, and the camera key flips it at the helm. While he aims the ship's ballista
        /// he is in War Sails' third-person aim view, back in first person after. Gameplay/Naval/HelmFirstPerson: read once,
        /// at the first naval world's start (off: nothing patched). Owner: the faster-builds lane (for the relay). The ballista
        /// step is not proven (no ship in the test carries one); a frame pair is still owed (per-tick prefix).</summary>
        public static bool HelmFirstPerson => Int("helm_first_person", 1) != 0;
        /// <summary>naval_world (1, the user's "Ships on", 2026-11-15; owner: the port lane, claude/r-ships-on): War Sails ships
        /// in the open world (Gameplay/Naval/NavalWorld; the rule is NavalGateRules, held by NavalGateRulesTests). With War
        /// Sails loaded and a War Sails world, 1 opens the gate; 0 is the players' off line (ships stay out, as 0.1 shipped
        /// without naval_world.txt). Until 11-15 the gate was an empty naval_world.txt in the module folder, which is no
        /// longer read, and the tests opened it themselves, so players ran a path no test did. Read once, when the first
        /// world opens. Proof: run 20261115_231339 (v1.5.7, MiniHy, `play:harmony,ports`: no naval test word, no set:; this DLL
        /// reads no naval_world.txt): "naval world: open (the profile (naval_world=1))", the port menu's Set sail brought the
        /// player aboard a live ship at all 29 port towns, no crash, rgl_log_errors header only, the game quit by itself.</summary>
        public static bool NavalWorldOn => Int("naval_world", 1) != 0;
        /// <summary>naval_helm_seat (code default 0; the shipped profile turns it on, 11-10): the hero who takes the helm
        /// on boarding is seated the DLC's own way (ShipControllerMachine.OnPilotAssignedDuringSpawn: on the pilot point,
        /// scripted movement off, the helm pose). Without it the use action leaves him a scripted target in world space
        /// (the pilot point locks its user's frame), and a ship that makes way slides out from under a hero who holds that
        /// spot (navalplay 11-10: left 13-35 m behind, NavalAtSea re-boarding him).</summary>
        public static bool NavalHelmSeat => Int("naval_helm_seat", 1) != 0;
        /// <summary>naval_board_clear (code default 0; the shipped profile turns it on, 11-10): the live hull a boarding spawns
        /// goes abeam of its berth until its footprint is clear of the quay (NavalBoarding.ClearOfShore). At Lageta a hull spawned
        /// on the berth was shoved out and heeled 15-74 degrees in its first seconds, throwing a hero on deck over the side.</summary>
        public static bool NavalBoardClear => Int("naval_board_clear", 1) != 0;
        /// <summary>With naval play off, nothing asks the player to sail: native's Set sail disabled, saying why (it strands the
        /// party), no sea work offered (Gameplay/Naval/NavalGateOff, NavalContracts). No effect with the gate open.</summary>
        public static bool NavalGateOffGuard => Int("naval_gate_off_guard", 1) != 0;
        /// <summary>The fleet screen at sea on the native fleet key, as on the map (Gameplay/Naval/NavalAtSea).</summary>
        public static bool NavalFleetScreen => Int("naval_fleet_screen", 1) != 0;
        /// <summary>The last ship lost at sea: War Sails' raft menus, and the party washes ashore (Gameplay/Naval/NavalAtSea).</summary>
        public static bool NavalRaft => Int("naval_raft", 1) != 0;
        /// <summary>Wave sounds near the camera, as the DLC's own missions (Gameplay/Naval/NavalWorldLogic).</summary>
        public static bool NavalWaveSounds => Int("naval_wave_sounds", 1) != 0;
        /// <summary>Going ashore by a port docks the fleet there, as a native arrival by sea (Gameplay/Naval/ShoreLaunch).</summary>
        public static bool NavalDockAtPort => Int("naval_dock_at_port", 1) != 0;
        /// <summary>"[F] Engage" a hostile fleet shown at sea (Gameplay/Naval/ShipBoardPrompt).</summary>
        public static bool NavalEngagePrompt => Int("naval_engage_prompt", 1) != 0;
        /// <summary>A port town's shipwright and yard workers on its quay (Gameplay/Naval/PortLife).</summary>
        public static bool NavalPortWorkers => Int("naval_port_workers", 1) != 0;
        /// <summary>Ships on the local water: berths, moored and launched hulls on a river's or harbour's water plane, not
        /// the sea level under it (Gameplay/Naval/WorldWater); 0 = the sea level everywhere.</summary>
        public static bool NavalLocalWater => Int("naval_local_water", 1) != 0;
        /// <summary>Fleets at sea with crews: the shown ship of a passing party sails on the world's neutral team with a
        /// deck crew from its roster (Gameplay/Naval/NavalPartyMirror); 0 = crewless on the player's team (before).</summary>
        public static bool NavalFleetCrews => Int("naval_fleet_crews", 1) != 0;
        /// <summary>The roads' ferry landings: a ferryman at each, his boat across to the other side (Gameplay/Naval/RoadFerry).</summary>
        public static bool NavalRoadFerry => Int("naval_road_ferry", 1) != 0;
        /// <summary>The harbourmaster on a port town's quay: War Sails' port menu over the world -- manage the fleet, browse
        /// the shipyard, repair, trade, call the fleet, set sail (Gameplay/Naval/Harbour); its location walk hidden.</summary>
        public static bool NavalHarbour => Int("naval_harbour", 1) != 0;
        /// <summary>Port towns' merchants offer sea work: hunt a named pirate crew, escort a merchant fleet, carry cargo to a far
        /// port by a date (Gameplay/Naval/NavalContracts).</summary>
        public static bool NavalContracts => Int("naval_contracts", 1) != 0;
        /// <summary>Port towns' gang leaders offer smuggling: contraband into another realm's port past its harbour watch.</summary>
        public static bool NavalSmuggling => Int("naval_smuggling", 1) != 0;
        /// <summary>Wrecks driven up the coast to salvage, and flotsam where ships go down (Gameplay/Naval/CoastWrecks).</summary>
        public static bool NavalShipwrecks => Int("naval_shipwrecks", 1) != 0;
        /// <summary>Fishing villages' boats out on the water by day; "Cast the nets" from your own ship (Gameplay/Naval/FishingFleets).</summary>
        public static bool NavalFishingBoats => Int("naval_fishing_boats", 1) != 0;
        /// <summary>War Sails' campaign storms felt at sea: the swell and the wind rise inside one (Gameplay/Naval/SeaWeather).</summary>
        public static bool NavalSeaWeather => Int("naval_sea_weather", 1) != 0;
        /// <summary>From your own ship near a hostile coastal village: run in and land a raiding party (Gameplay/Naval/CoastalRaids).</summary>
        public static bool NavalCoastalRaids => Int("naval_coastal_raids", 1) != 0;
        /// <summary>A port town's quay alive: sailors by the moored ships, dockers with torches carrying after dark
        /// (Gameplay/Naval/PortLife; the taverns are the towns lane's).</summary>
        public static bool NavalPortLife => Int("naval_port_life", 1) != 0;
        /// <summary>Sailors (a port's shipwrights and caravan guards) among the patrons of port towns' taverns, added to the
        /// tavern's native cast (Gameplay/Naval/TavernSailors).</summary>
        public static bool NavalTavernSailors => Int("naval_tavern_sailors", 1) != 0;
        /// <summary>One system throwing does not take the others down: every system's start-up, ticks and game-called
        /// methods guarded, a system that throws logged and off for the session (Gameplay/SystemGuard).</summary>
        public static bool SystemGuard => Int("system_guard", 1) != 0;
        /// <summary>A ship's deck navmesh block (Naval/ShipNavmeshFaces' record of its faces) released when the ship is
        /// removed, not kept to the mission's end.</summary>
        public static bool NavalReleaseShipNavmesh => Int("naval_release_ship_navmesh", 1) != 0;
        /// <summary>A streamed gate no longer makes the engine walk every navmesh face for an id no face has, as a castle or
        /// town comes in (GateFaceRules; R-121 D039, light-4). Named by run 20261122_214857
        /// (frames of 187, 124 and 102 ms). Proven by the R1 pair 20261123_152456 (0: 18 walks, 929 ms, worst 109) / _154647 (1: no walk);
        /// the ride's frame figures show no gain or cost (over 100 ms: 2 / 1; the 1 is a castle piece copy). Shipped on 2026-11-23
        /// (coordinator merge on the relay's word); off line in PLAYER_README.</summary>
        public static bool GateNoFaceScan => Int("gate_no_face_scan", 1) != 0;
        /// <summary>Every patch of ours logs once when it runs off the main thread (name, thread, short stack), and the
        /// list at world close (Gameplay/WorkerTripwire): the worker-thread allocation lead for the GC freeze.</summary>
        public static bool WorkerTripwire => Int("worker_tripwire", 1) != 0;
        /// <summary>Our handlers of native's agent callbacks (OnAgentRemoved, mounts, item drops ...) that native raises on
        /// its worker threads: queued and replayed on the main thread at the next tick (Gameplay/WorkerMarshal; needs
        /// system_guard).</summary>
        public static bool WorkerMarshal => Int("worker_marshal", 1) != 0;
        /// <summary>Agent's AI / movement / team / controller / equipment mutators refuse, from our code on the main thread,
        /// an agent the mission let go (Gameplay/DeadAgentGuard): nothing of ours re-arms a removed agent.</summary>
        public static bool DeadAgentGuard => Int("dead_agent_guard", 1) != 0;

        /// <summary>wield_index_guard (default 1): native's CheckToDropFlaggedItem and our stat refresh skip a man whose wielded slot
        /// reads past the five weapon slots, and he is logged (Gameplay/WieldIndexGuard; runs 20261106_144043, 182954).</summary>
        public static bool WieldIndexGuard => Int("wield_index_guard", 1) != 0;
        /// <summary>battle_stale_origin_guard (default 1; 0 = as before): a man removed after his troop left its map event (the event
        /// finalized, or his party or troops taken out of it) skips native's PartyGroupAgentOrigin.OnAgentRemoved, which threw
        /// NullReferenceException and ended the game (O5 run 20261116_060815); OpenWorldBattles does not report his fall to the event
        /// and gives him a plain origin (Gameplay/Battle/StaleOriginGuard). Read at each removal. Its proof word play:staleorigin forces
        /// the state (PlayerEncounter.Finish mid-fight): it proves the guard survives that state, not that play reaches it.</summary>
        public static bool BattleStaleOriginGuard => Int("battle_stale_origin_guard", 1) != 0;
        /// <summary>battle_opener_running_fight (default 1; 0 = as before): a native battle opener (CampaignMission.OpenBattleMission and
        /// the other openers QuestScenes guards) called while the player's map event is already fought in place returns the world's
        /// mission instead of being let through. Let through, native's battle mission opened over the world and died in
        /// DeploymentMissionController.SetupTeams (run 20261116_161537: a sally-out fought in place, its closed encounter menu's
        /// "Attack!" invoked by the siege test; the same death in combined run 2026-10-20 03:10).</summary>
        public static bool BattleOpenerRunningFight => Int("battle_opener_running_fight", 1) != 0;
        /// <summary>siege_assault_walls_guard (default 1; 0 = as before): native's BehaviorAssaultWalls.ResetOrderPositions on a side with
        /// no usable siege weapon, breach or gate threw (MaxBy of nothing); in a new formation's first unit that left the formation
        /// without its siege behaviours, and the tactic's weight call then threw in the team tick and ended the game (ladcamp7 run
        /// 20261116_191412, a second assault after a repulse). The behaviour is aimed at the gate lane instead
        /// (Gameplay/Sieges/AssaultWallsGuard). Read at each call. Owner R-136 (D091). Proven by the forcing pair in run 20261117_031230
        /// (on: no exception, the formation keeps its behaviours; off: the D091 crash).</summary>
        public static bool SiegeAssaultWallsGuard => Int("siege_assault_walls_guard", 1) != 0;
        /// <summary>Raids from the sea near the player: the raider's ship anchored off the village, sailing off after
        /// (Gameplay/Naval/SeaRaids).</summary>
        public static bool NavalSeaRaids => Int("naval_sea_raids", 1) != 0;
        /// <summary>Real ships moored at occupied sea-raider camps, sailing off with their parties (Gameplay/Naval/SeaRaiderCamps).</summary>
        public static bool NavalRaiderCamps => Int("naval_raider_camps", 1) != 0;
        /// <summary>A camp ship is prepared over frames first (ShipPrewarm: prefab, upgrades, deck navmesh, one a frame) and spawned 2 s
        /// later from that: a raider camp ship spawned in one call took 100-182 ms (14 spawns, 11-06/07; R1 run 20261107_173024: 155 ms).
        /// 0 = one call, as before.</summary>
        public static bool NavalRaiderCampsStaged => Int("naval_raider_camps_staged", 1) != 0;   // on since its R1 pair (R1_fx1 vs R1_ra0, 11-07)
        /// <summary>naval_ship_pool (relay 11-27, army-movement-roads; claude/naval-ship-pool): this many of the raider camps' ownerless
        /// light ships (northern_light_ship) are spawned under the loading screen and parked in War Sails' own removed-ship pool
        /// (disabled, invisible, no physics, no tick: NavalShipsLogic's deployment-mode path); a camp takes one from there (the DLC's
        /// reuse path: enable and teleport to the mooring) instead of spawning it in play, and gives it back out of sight. With it on, a
        /// camp ship appears and goes only out of view. Why: R1 20261126_224359, 22:40, one ownerless hull moored in play cost a 104 ms
        /// frame (its prefab, 73 ms) and a 124 ms frame (SpawnShip, 90 ms). 0 = off (spawned in play, as before); at most 4.
        /// Unproven: offline only (xUnit ShipPoolRulesTests); its on/off R1 pair is batch 4's.</summary>
        public static int NavalShipPool => Math.Max(0, Math.Min(4, Int("naval_ship_pool", 2)));   // (ShipPoolRules.MaxSize 4: ShipPoolRulesTests checks they agree)
        /// <summary>naval_pop_unseen (D076, look_qa POPIN.md row 23; relay 11-27, army-movement-roads; claude/naval-ship-pool): no
        /// visible pop-in for ships (the user, 11-27). NavalPartyMirror's ships (shown at 1,200 m, removed at 1,600 m, caught up past
        /// 500 m, with no view test) and the raider camps' ships (moored, sailed off, removed) appear, go and are moved only where
        /// Gameplay/Naval/ShipSight.Seen is false: out of the camera's view cone (screen diagonal + 10 degrees), or behind land, or
        /// under 4 px tall at 1080p (a 30 m ship: past about 6 km). In view they wait; nothing is faded. naval_ship_pool on turns
        /// this on for the camps too. 0 = as before. Unproven: offline only (xUnit ShipSightTests, ShipPoolRulesTests); its
        /// on/off pair is batch 4's, with naval_ship_pool.</summary>
        public static bool NavalPopUnseen => Int("naval_pop_unseen", 1) != 0;
        /// <summary>naval_mirror_pool (D117, look_qa DEFECTS; coordinator-3 12-01, army-movement-roads; claude/d117-naval-mirror-pool):
        /// NavalPartyMirror's passing fleets without the 160-200 ms frame. Before, each fleet coming into reach had its flagship spawned
        /// in play in one frame and its deck crew in the same frame (vc9 run 20261127_074415: an armed convoy shown in 124 ms, a 197.9 ms
        /// frame; vc10 run 20261127_155651: 112 and 117 ms, a 186.0 ms frame). With it, this many ownerless ships of the nearest fleets'
        /// hulls (one of each size class first; MirrorPoolRules.PickHulls) are spawned under the loading screen and parked in War Sails'
        /// own removed-ship pool; a fleet takes one of its hull, else of its class (named after its flagship; plain hull, no upgrades),
        /// and gives it back when it goes. A fleet with neither has its own ship prepared over frames (ShipPrewarm) and spawned at the
        /// next tick, and kept in an empty slot when it goes. The crew boards 3 men a frame. 0 = off (as before); at most 6.
        /// Proven: xUnit MirrorPoolRulesTests and the vc13 on/off pair: on 20261202_173221 (ships shown in play in 0-5 ms; the pool
        /// built under the loading screen, 26-60 ms a ship) and 20261201_172000 vs off 20261202_092713 (32 and 42 ms). Shipped 4
        /// (coordinator-3 12-02, vc17).</summary>
        public static int NavalMirrorPool => Math.Max(0, Math.Min(6, Int("naval_mirror_pool", 4)));   // (MirrorPoolRules.MaxSize 6: MirrorPoolRulesTests checks they agree)
        /// <summary>A visit's cast spawns until this frame's spawns took this many ms (at least one a frame; SettlementPeople);
        /// 0 = three a frame whatever they cost (R1 run 20261107_173024: a village's cast, 187 ms in one frame).</summary>
        /// <summary>A diagnostic (no behaviour change): a SettlementPeople frame over this many ms logs its split by phase (visit change,
        /// points, populate, 1 s scan, spawns with their sub-steps, leavers, the rest); 0 = off.</summary>
        /// <summary>1 = a visit's opening steps take a frame each: the usable points' last step, populating the cast, its first 1 s
        /// scan, then the spawns (none in a frame that ran the 1 s scan). R1_slt: Calioc's opening was one 156 ms frame (points 31,
        /// populate 40, scan 26, first spawn 53). The cast comes a few frames later; nothing else changes.</summary>
        public static bool PeopleSpreadSteps => Int("people_spread_steps", 1) != 0;
        /// <summary>A frame's removals of a left visit's usable points stop after this many ms (at least one a frame); the rest on the next
        /// frames, same order. 0 (default) = every due point at once (R2_pt1: one 313 ms frame 3 s after leaving Sargot).</summary>
        public static float PeopleDoomedBudgetMs => Math.Max(0f, Float("people_doomed_budget_ms", 8f));
        public static float PeopleTraceMs => Math.Max(0f, Float("people_trace_ms", 0f));
        public static float PeopleSpawnBudgetMs => Math.Max(0f, Float("people_spawn_budget_ms", 8f));   // 8 since its R1 pair (R1_fx1 vs R1_ra0, 11-07)
        /// <summary>Every custom asset built at load (CustomAssets), not the first time one comes into reach in play (R1 run
        /// 20261107_173024: 174 and 356 ms frames). 0 = built on first need.</summary>
        public static bool AssetsBuildAtLoad => Int("assets_build_at_load", 1) != 0;   // on since its R1 pair (R1_fx1 vs R1_ra0, 11-07)
        /// <summary>Other parties' sea battles near the player fought in place, ship to ship (Gameplay/Naval/SeaBattlesShown).</summary>
        public static bool NavalAiBattles => Int("naval_ai_battles", 1) != 0;
        /// <summary>A hauling party moves at the portage pace on the campaign map too (Gameplay/Naval/PortageCampaign).</summary>
        public static bool NavalPortageSpeed => Int("naval_portage_speed", 1) != 0;
        /// <summary>A hauling party launches its ships at any shore in an hour (Gameplay/Naval/PortageCampaign).</summary>
        public static bool NavalPortageLaunch => Int("naval_portage_launch", 1) != 0;
        /// <summary>Hauled ships are damaged when their party loses a land battle (Gameplay/Naval/PortageCampaign).</summary>
        public static bool NavalPortageDamage => Int("naval_portage_damage", 1) != 0;
        /// <summary>Hauled ships leave drag marks on the map: longer-lived, larger tracks (Gameplay/Naval/PortageCampaign).</summary>
        public static bool NavalPortageTracks => Int("naval_portage_tracks", 1) != 0;
        /// <summary>AI parties of light ships haul them overland to the water instead of waiting for their fleet
        /// (Gameplay/Naval/PortageCampaign).</summary>
        public static bool NavalAiPortage => Int("naval_ai_portage", 1) != 0;
        /// <summary>Most men on a shown fleet ship's deck (each is an agent; the rest are below deck).</summary>
        public static int NavalFleetCrewMax => Math.Max(0, Int("naval_fleet_crew_max", 10));
        public static float EmbarkFleetHoursMax => Float("embark_fleet_hours_max", 48f);
        public static bool Portage => Int("portage", 1) != 0;
        public static float PortageSpeed => Float("portage_speed", 0.35f);
        public static float PortageMenPerTonne => Float("portage_men_per_tonne", 3f);
        /// <summary>portage_spawn_once (HOTFIX_0_1_1 row 22; on by default; 0 = 0.1 exactly): while hauling with no hull shown (a save loaded
        /// mid-haul, no flagship, no prefab, the visual threw), the hull is tried again every 10 s instead of every frame, and
        /// the haulers are spawned only while there are none -- 0.1 spawned 12 every frame.</summary>
        public static bool PortageSpawnOnce => Int("portage_spawn_once", 1) != 0;
        /// <summary>portage_haulers_ashore (on since the 1.5.7 release; 0 = 0.1's behaviour): a hauler whose
        /// place beside the hull has no ground yet starts on the shore by the hero and walks to his place as the hull
        /// comes up (Gameplay/Naval/Portage.SpawnHaulers; read when the haulers are spawned, nothing per tick). Without it
        /// he is skipped and never spawned: going ashore from the sea the hull starts in the water, every place beside it
        /// is off the navmesh, and nobody hauls (play:portage run 20261114_204631: "the hull shown (20 m), 0 haulers").
        /// Owner: the port lane (claude/fix-portage-hud). Proof: run 20261114_211038 on v1.5.7, the switch on: 7 of 12 haulers
        /// started on the shore, all 7 within 12 m of the hull after a 42 m haul; play:portage PASS. (The other 5 found no
        /// ground on the ring round the hero.) Off, run 20261114_204631: 0 haulers.
        /// A level (claude/portage-haulers-fan): 1 = the ring round the hero, as shipped in the 1.5.7 release; 2 = a fan on
        /// the inland side of the hero first (the ring's seaward half is over water), then the ring. Level 2, run
        /// 20261115_085926 (set:portage_haulers_ashore=2, v1.5.7, MiniHy): "12 of 12 haulers start on the shore by the
        /// hero", 12 of 12 within 25 m of the hull's middle after a 48 m haul (10 within 12 m), play:portage PASS; level 1
        /// in the same word gave 7 of 12 (runs 20261114_211038, 20261114_222022). Off lines: portage_haulers_ashore=1
        /// (the ring), =0 (0.1's behaviour).</summary>
        public static int PortageHaulersAshore => Math.Max(0, Int("portage_haulers_ashore", 2));
        public static string QuestStyle
        {
            get
            {
                Load();
                return _values.TryGetValue("quest_style", out string v) && v.Trim().Length > 0 ? v.Trim().ToLowerInvariant() : "scroll";
            }
        }
        public static bool Wilderness => Int("wilderness", 1) != 0;
        /// <summary>The wilderness forts held by real parties (Gameplay/Wilderness/Frontier.cs, WILDERNESS_DESIGN 5.5): a garrison
        /// party from the owner castle's garrison at each fort, fighting as any party; burnt for a week when beaten.</summary>
        public static bool FrontierForts => Int("frontier_forts", 1) != 0;
        /// <summary>A patrol party walking out from each held fort (needs frontier_forts).</summary>
        public static bool FrontierPatrols => Int("frontier_patrols", 1) != 0;
        /// <summary>AI caravans pay toll at the toll points and road forts, to the owner town's tariff (Frontier.cs).</summary>
        public static bool CaravanTolls => Int("caravan_tolls", 1) != 0;
        /// <summary>The beacon chain (Gameplay/Wilderness/BeaconChain.cs, WILDERNESS_DESIGN 5.6): beacons, towers and forts
        /// pass an enemy army's warning fire by fire to their castle.</summary>
        public static bool BeaconChain => Int("beacon_chain", 1) != 0;
        /// <summary>R-156 4c (owner R-134, built 12-02, not yet run): BeaconChain links stations by the builder's lines of
        /// sight (watch_chain_&lt;scene&gt;.tsv from watch_sight.py, --watch-sight): a station passes its warning only to
        /// a station or castle it sees; a blind one lights but goes no further. No table: the old nearest-station rule.
        /// With siege_alarm_news the fire reaching the castle is word to it (SiegeNews.Hear, Bearer.Beacon).</summary>
        public static bool BeaconChainSight => Int("beacon_chain_sight", 0) != 0;
        /// <summary>R-156 4c (owner R-134, built 12-02, not yet run): a horn sounds from a station as it lights, heard
        /// within <c>BeaconChain.HornHear</c> m of it.</summary>
        public static bool BeaconChainHorn => Int("beacon_chain_horn", 0) != 0;
        /// <summary>R-156 4c (owner R-134, built 12-02, not yet run): the road posts' work in talk (WildDialogue, rules
        /// RoadPostRules): at a toll a man of the owner's realm passes in its service, anyone may try to talk past once a day
        /// (Charm); a relay post's ostler sells remounts for the spare mounts the march cost and changes blown horses.</summary>
        public static bool RoadPostTalk => Int("road_post_talk", 0) != 0;
        /// <summary>R-156 own_economy (owner R-134, built 12-02, not yet run; Gameplay/World/OwnEconomy.cs, rules
        /// OwnEconomyRules): our standalone buildings feed their root's native economy from the ledger's hooks.tsv: mills a
        /// village's grain and hearths, inns a town's prosperity, tax and volunteers, abbeys and baths its loyalty, granges
        /// wool or olives; one named tooltip line each, off while the root is raided. Proof: the batch's on/off pair.</summary>
        public static bool OwnEconomy => Int("own_economy", 0) != 0;
        /// <summary>Valley fog at dawn in hollows and along rivers (Weather/WeatherEffects.ValleyFog, PLAN_LOOKS 4.7).</summary>
        public static bool ValleyFog => Int("valley_fog", 1) != 0;
        /// <summary>The crop calendar (World/CropCalendar.cs): the crop strips green in spring, growing then ripe in summer,
        /// harvested stubble in autumn and winter. 0: stubble all year.</summary>
        public static bool CropCalendar => Int("crop_calendar", 1) != 0;
        public static bool NewsPhysical => Int("news_physical", 1) != 0;
        /// <summary>vc16 news_travels (0; owner medieval-research lane for the R-94 word): a village raid (native VillageStateChanged,
        /// BeingRaided or Looted, with a raider) becomes a Raid fact held where it happened, so it travels like other news. Native's
        /// raid log entry is no chat notification, so no raid ever became news (run 20261202_143732). Read at event time. Rules
        /// Knowledge/RaidNewsRules (xUnit RaidNewsRulesTests). Offline only so far.</summary>
        public static bool NewsRaids => Int("news_raids", 1) != 0;
        /// <summary>vc17 news_travels (0; owner medieval-research lane): news spreads from place to place earliest first, so a place
        /// reached today passes it on today (Knowledge/DiffusionRules). Off: the old one-pass day, where a chain of short hops lost
        /// hours each hop and died after three or four (run 20261203_093208: Themys' raid reached 20 places, never Sargot 20 km off).
        /// Read each day. xUnit DiffusionRulesTests. Offline only so far.</summary>
        public static bool NewsSpreadChain => Int("news_spread_chain", 1) != 0;
        public static bool Messengers => Int("messengers", 1) != 0;
        /// <summary>R-160 living letters (tools/design/LIVING_LETTERS.md; owner r160-living-letters; concept: Nuntius: Living Letters by
        /// FrannCC, used with permission): a companion carries the player's letter herself, leading a courier party seen riding
        /// (Knowledge/Bearers, Couriers.Bearer), to any met lord, and brings the answer back as a conversation (LetterDialogue); she can be
        /// taken on the road (native captivity). Needs messengers. Only giving a new letter reads the switch: an errand under way ends
        /// by its own rules. Built; unproven in the game (run word play:things_letters).</summary>
        public static bool LivingLetters => Int("living_letters", 1) != 0;
        /// <summary>R-160 delta 12-06 (tools/design/LIVING_LETTERS.md, "anyone can carry it"; owner g2-world-systems): the user, 12-06, "I
        /// want to be able to send anyone as a nuntius". Besides a companion: a soldier and a comrade (a companion picks the man), a
        /// lord's or notable's man (a favour), a runner (the innkeeper, or a townsman himself), a village boy, a pilgrim met on the road.
        /// Each has his cost, pace, risk and way of being lost (LetterRules.Bearers); all are seen on the roads (Couriers.Hired). Needs
        /// living_letters. Offline tests (LetterBearerRulesTests); unproven in the game (12-05: no test runs).</summary>
        public static bool LivingLettersAnyBearer => Int("living_letters_any_bearer", 1) != 0;
        /// <summary>R-160 AI Influence's letters carried (tools/design/LIVING_LETTERS.md; owner g2-world-systems; the user 12-06: "I've
        /// already had approval"): with AI Influence loaded, our bearer hands the letter to its own delivery (the recipient's AI
        /// writes back) and carries the reply home; its letters to the player are held for a rider (Compat.AiiLetterHooks,
        /// Couriers.Aii). Hooks found at run time; each falls back. Offline tests only.</summary>
        public static bool LivingLettersAii => Int("living_letters_aii", 1) != 0;
        /// <summary>A marriage, peace or ransom offer a rider carries is kept in the save (its heroes or realm, tribute and text with the
        /// rider's errand) and rebuilt after a load; without it a save and load drops it and the rider brings nothing (HOTFIX row 18).
        /// Off until its pair (things_offer_save, as shipped and with this set) passes.</summary>
        public static bool CouriersOffersSaved => Int("couriers_offers_saved", 1) != 0;
        public static bool DialogueAsk => Int("dialogue_ask", 1) != 0;
        /// <summary>Mod compatibility workstream 2 (the user 12-05: no menus but dialogue; relay 12-06; tools/design/MOD_MENUS_AS_TALK.md; owner
        /// ambient-talk): options other mods add to the town, castle and village menus the world skips are offered in talk by the right person
        /// (merchant, notable, innkeeper, lord, door guard), "I have other business with you.", from ModuleData/ModMenuTalk/mod_menu_talk.tsv;
        /// the option's own condition is asked and its own code runs when the talk ends (Menus/ModMenuTalk, ModMenuTalkRules). Inert without
        /// the table's mods. Off: those options stay unreachable in a visit. ON by the relay's order (12-06). Proof: xUnit ModMenuTalkRulesTests;
        /// no game run yet.</summary>
        public static bool ModMenusAsTalk => Int("mod_menus_as_talk", 1) != 0;
        /// <summary>R-163 B4 (the relay 12-06; tools/design/MOD_MENUS_AS_TALK.md "The mods' own menus"; owner ambient-talk): the options a mod puts in
        /// its own menus (waits, camps, events' follow-ups, its own hubs: Serve as Soldier's party menu, Faiths of Calradia's temple, Simple Bank,
        /// Tournaments XPanded, Hideout Plus...) are offered in talk too, by a fitting person (quartermaster, priest, banker, companion, family...),
        /// from ModuleData/ModMenuTalk/mod_own_menus_talk.tsv; an option that only led to a wait sends the player to "pass time" (needs R-163 B1's
        /// verb, ModMenuTalk.PassTime). Needs mod_menus_as_talk. Off: those options stay in their menus, shown over the world. ON by the plan
        /// (relay 12-06). Proof: xUnit ModMenuTalkRulesTests (table and rules); no game run yet.</summary>
        public static bool ModOwnMenusAsTalk => Int("mod_own_menus_as_talk", 1) != 0;
        /// <summary>Mod compatibility workstream 2, popups (relay 12-06: "build it next, as you designed it"; tools/design/MOD_MENUS_AS_TALK.md
        /// "Popups"; owner ambient-talk): a popup a gameplay mod shows while the player walks the world (an inquiry with buttons, a list with
        /// one pick) is said by a companion or a friendly local near the player, its buttons the player's lines, its own callback run when the
        /// talk ends; left without an answer it is shown as a popup after all. Popups with a timer, many picks, more than 8 choices, or
        /// nobody near stay popups, as do the game's own and ours (Menus/PopupTalk, PopupTalkRules). Every gameplay mod's popup also goes to
        /// ModPlacesBehavior.NoteText (news at a settlement it names). ON by the relay's order (12-06). Proof: xUnit PopupTalkRulesTests; no
        /// game run yet.</summary>
        public static bool ModPopupsAsTalk => Int("mod_popups_as_talk", 1) != 0;
        /// <summary>"What news?" (R-94 lane, for the relay 12-01: "Do we have a realistic information flow system?"; tools/design/NEWS_ASK.md):
        /// one player line on the tavern keeper's, townsfolk's, villagers', a caravan's and the road travellers' hubs. The person tells what
        /// their own place or party has heard (the knowledge layer: news moves only physically), gravest, newest and nearest first
        /// (Knowledge/NewsTellRules, xUnit NewsTellRulesTests), aloud in their voice where their culture's table has a tell frame (Vlandia's
        /// first; its clips need a voice-pack slot), else on screen; knowing nothing, "Nothing that I've heard." Read per line (Pin-able).
        /// Owner: R-94. Proof: play:news_travels (a raid ~20 km off reaches Sargot late, and its keeper tells it). Not yet run.</summary>
        public static bool NewsAsk => Int("news_ask", 0) != 0;
        public static bool Wildlife => Int("wildlife", 1) != 0;
        /// <summary>wildlife_strike_guard (default 0, off; Gameplay/Wildlife/StrikeDeathGuard): a beast dying during its strike
        /// (act_horse_strike_* / act_mount_strike_*, WildlifeLogic.Bite) has the strike ended first, and at 1 its death waits a
        /// frame; 2 lets the death straight through after the clear. Read at every death. Off: run 20261107_153352's crash was
        /// the test's missile blow without a missile, not the strike, and play:strikekill (run 20261107_204720) killed 20 boars,
        /// 12 within a tenth of a second of the bite, with no crash.</summary>
        public static int WildlifeStrikeGuard => Int("wildlife_strike_guard", 0);
        /// <summary>wildlife_run_never_slow (default 1; WildlifeLogic.Script): a beast running away (a herd fleeing, a hit wolf, a
        /// pack retreating) is driven as native's horse race drives a horse, a scripted position that never slows down. 0: the
        /// plain scripted position, under which the deer fled about 3 m/s (runs 20261107_153352, 20261108_063900). Read at each order.</summary>
        public static bool WildlifeRunNeverSlow => Int("wildlife_run_never_slow", 1) != 0;
        /// <summary>wildlife_strike_clip (default 1; WildlifeLogic.PlayStrike): a beast's bite plays native's horse strike clip
        /// only on the action sets proven through real kills (as_hog, the boar). 2: on every set, wolves (as_dog) too, whose
        /// dog_strike_front crashed native's horse animation in run 20261108_082847 (Native+0x5EDE99). 0: no clip, as before
        /// run 20261108_081425 (the clips then read index -1). Read at each bite.</summary>
        public static int WildlifeStrikeClip => Int("wildlife_strike_clip", 1);
        public static int WildlifeMax => Math.Max(0, Int("wildlife_max", 36));
        /// <summary>Wolf packs at night in the wild and round the player's camp, kept off by fire (with wildlife on).</summary>
        public static bool WildlifeWolves => Int("wildlife_wolves", 1) != 0;
        /// <summary>A pack spawns only where a walk over the navmesh reaches the player (or his camp) from (Wildlife/Wolves). 0: any spot on
        /// the navmesh, as before 2026-11-08 (run 20261108_140846: a pack of five never came in from 139 m).</summary>
        public static bool WildlifePackReach => Int("wildlife_pack_reach", 1) != 0;
        /// <summary>Deer and boar in a lord's forest are his: poaching as a crime when seen, a gamekeeper (with wildlife on).</summary>
        public static bool WildlifePoaching => Int("wildlife_poaching", 1) != 0;
        /// <summary>R-125 (the valley RPG brief, 2026-11-24): the world's woods table (land_woods_&lt;scene&gt;.tsv, S5's land use) makes a cell of closed woodland forest to the
        /// wildlife planner where the map says plain land: deer and boar in the valley's woods, not deer on its meadows. Nothing in a world without the table. 0 until a valley run shows it.</summary>
        public static bool WildlifeValleyWoods => Int("wildlife_valley_woods", 1) != 0;
        /// <summary>R-125: wolves may come for a rider from 19 h, where the trees close in (the woods table), not only from 21 h. 0 until a valley run shows it.</summary>
        public static bool WildlifeWolvesDusk => Int("wildlife_wolves_dusk", 1) != 0;
        /// <summary>R-125 (run 20261124_194505): wolf packs come by themselves. Since 0.1 every wild animal had to come in 200 m off, out of view, but a pack's spot is
        /// 130-180 m off, so every natural pack's spot, and each wolf of it, was refused as "in view" (play:things_wolves: 12 tries, all "in view"). At 1 a wolf may
        /// come in 120 m off (out of view, as a hare), and a pack closes on the player when half its living wolves are within 85 m, not only its middle (two wolves
        /// that never moved held one at 107 m for a minute: "no fire", 0 bites). Logic/PackRules. Owner things-todo-wild. 0 until play:things_wolves and play:hunting pass with it.</summary>
        public static bool WildlifePacksCome => Int("wildlife_packs_come", 1) != 0;
        /// <summary>R-125 crash (run 20261124_163320, EXCEPTION Native+0x5EDEC9 on a deleted AI agent with a horse's animation system, ticked by the parallel
        /// agent tick): native's CommonAIComponent.OnTickParallel fades a riderless mount that may rout (Mission.CanAgentRout; ours: Scouts.CanRout, "out of sight")
        /// from inside Mission.AgentTickMT, which walks Mission.AllAgents by index on the engine's workers, and an unseen agent goes at once (SafeFade). At 1 native is
        /// always told no for a riderless mount, and Scouts' main tick fades the same mounts by native's own test (Logic/LooseMountRule) between ticks. Owner
        /// things-todo-wild. 0 until a pair shows it (the valley activity run).</summary>
        public static bool RoutMountsOnMain => Int("rout_mounts_on_main", 1) != 0;
        /// <summary>Diagnostic (R-125 crash 20261124_163320): the crash file also gets the faulting thread's managed frames for an access violation inside a
        /// module (a P/Invoke on a deleted agent names no caller otherwise). Only the first fatal exception is written. 0: as before.</summary>
        public static bool CrashManagedFrames => Int("crash_managed_frames", 0) != 0;
        /// <summary>Hares (off): our cwe_hare, on clips of our own (tools/assets/animals/hare), none in the game yet, so on
        /// changes nothing but a log line: deer and boar keep the hare's rolls whenever no hare can be shown (Logic.HareRules,
        /// vc14 11-30; before, on with no cwe_hare left those rolls empty). The 2026-10-24 playtest's hare (action_set="hare", commented out in 1.5.5) was an
        /// agent with no action set and died natively the frame after it spawned; AnimalAssets.NotSpawnable now refuses any
        /// such animal. Switch on with the clips, after the one run tools/assets/animals/hare/README.md lists.</summary>
        public static bool WildlifeHares = Int("wildlife_hares", 0) != 0;
        /// <summary>R-127 (the asset lane): birds in the valley sky (Gameplay/Wildlife/SkyBirds.cs, tools/design/VALLEY_BIRDS.md):
        /// native crows on the native bird rig wheeling in flocks over village fields by day, and a native hawk circling
        /// 40-65 m up on held wings as a buzzard. Plain entities, no agents; the tick is timed (target under 0.2 ms). Run
        /// 20261125_095515 (vc7): every shot saw its bird, tick 0.015 ms mean, 0.05 worst; the buzzard then flew 70-110 m up
        /// and read as a few pixels, so it was lowered. 0 until the lowered buzzard's shots and the R1 ride pass.
        /// (sky_birds_swallows was removed 11-25 with the swallows: a crow stand-in read as a crow.)</summary>
        public static bool SkyBirds => Int("sky_birds", 1) != 0;
        /// <summary>R-127 (the asset lane): deer, boar and wolf from Artem's animals (ArtemsHunts v1.2.0, used with permission). It uses
        /// our companion module CalradiaWorldEngineAnimals' cwe_artem_* items, else his own when ArtemsHunts is loaded, else
        /// today's stand-ins; nothing changes without either module.
        /// Proven on Sim rm89vc5 with the companion:
        /// - picked and the hunting word PASS: 20261124_211900, _212906, _221121;
        /// - his animals beside the stand-ins: huntshots 20261124_223643;
        /// - the look pair for the five native resources his pack overrides (hog walk and trot, stand_non_combat,
        ///   anim_command_bow, fur_skin): 20261124_225652 off / _230009 on, no visible change.
        /// The relay passed both picture sets. Shipped ON 2026-11-24; the release carries the companion
        /// (tools/package/package.py --companion); README off line: wildlife_artem_animals=0.</summary>
        public static bool WildlifeArtemAnimals => Int("wildlife_artem_animals", 1) != 0;

        /// <summary>Vines without the native shine (off; D063, R-127, owner the asset lane; tools/design/VALLEY_VINES.md).
        /// Native vineyard_a draws each vine bay past LOD0 with use_specular_from_diffuse, so the leaves shine like wet
        /// plastic. On: a copy of the material without that flag goes to our cwe_vineyard_* bays only
        /// (Gameplay/World/VineLook): the baked ones under cwe_lg_farms, walked from the first tick at most 1 ms a frame,
        /// and those in each world piece as it is copied in. The native material and native villages' vineyards are
        /// untouched (the relay, 2026-11-25). The dusty-green tint is the bays' own data (Prefabs/cwe_vines.xml) and
        /// needs no switch. vc7 (20261125_084829) proved the copy only (its build laid no vine plot). Unproven: the
        /// "vine look: baked bays" count and cost, and the "vine look: native check" line must say "native untouched".</summary>
        public static bool VineLeafMatte => Int("vine_leaf_matte", 1) != 0;
        /// <summary>R-139, owner the relay: the master gate for Persistent Bannerlord 1.8.0 pieces (the PB team's permission,
        /// 2026-11-29) from the companion module CalradiaWorldEnginePB (companion/CalradiaWorldEnginePB, tools/assets/pb).
        /// Code that spawns a pb_ prefab or turns on a PB data file checks this and its own switch. 0 until a piece is
        /// placed by rule and proven; nothing reads it yet (no run id).</summary>
        public static bool PbAssets => Int("pb_assets", 0) != 0;

        /// <summary>R-141, owner the R-141 lane (relay local_03663e14): fourteen Persistent Bannerlord tunes (rendered from PB's
        /// MIDI with PB's soundfonts, tools/assets/pb/pb_music.py) join native music: as groups inside native's travel themes
        /// (merged at the PSAI load, Gameplay/Pb/PbMusic.cs) and as tavern and hall tracks for native musicians (at most two
        /// per culture and place). Battles and sieges keep native's music. Needs pb_assets=1 and the companion module staged
        /// with stage_pb.ps1 -Music. Not proven: offline only (check_pb_music.py, PbRulesTests); no run id.</summary>
        public static bool PbMusic => PbAssets && Int("pb_music", 0) != 0;
        /// <summary>R-141: the Sulphur Company, a rare foreign company of handgonners and arquebusiers (PB's guns and
        /// Landsknecht armour) hired in a big town's tavern (about one big town in twelve), and every shot's bang, smoke and
        /// fright (Gameplay/Pb/PbArms.cs). Needs pb_assets=1 and stage_pb.ps1 -Sounds. Not proven: no run id.</summary>
        public static bool PbGunCompany => PbAssets && Int("pb_gun_company", 0) != 0;
        /// <summary>R-141: the "late era" start: guns common. Crossbowmen of tier 3 and up carry handgonnes and arquebuses,
        /// and towns sell guns and balls. For players who want gunpowder; out of the 1100-1300 setting, so never on by
        /// default. Needs pb_assets=1. Not proven: no run id.</summary>
        public static bool PbLateEra => PbAssets && Int("pb_late_era", 0) != 0;
        /// <summary>R-141: a rich realm's long siege brings a bombard (PB's cannon and limber) in place of the camp's onager,
        /// with PB's cannon shot and smoke when it fires. The rule and the shot are here (PbRules.Bombard, PbArms.FireBombard);
        /// the placing is the siege works' (R-136, SiegeWorksPlan.FinishedPrefab). Needs pb_assets=1. Not proven: no run id.</summary>
        public static bool PbBombard => PbAssets && Int("pb_bombard", 0) != 0;
        /// <summary>R-143 (tools/design/AFTERMATH.md), owner the R-143 lane: loot sacks (pb_loot) by the weapon heaps of a battle
        /// site's dead, one to ten dead (at most 8), and a purse (pb_money_bag) where 20 or more fell; gone with the dead when the
        /// graves come. Needs war_marks and pb_assets. 0 until play:warmarks passes with it on (no run id yet).</summary>
        public static bool AftermathLootSacks => Int("aftermath_loot_sacks", 1) != 0;
        /// <summary>R-143: a looted village in ruins (hit points under 0.2) shows the beasts the raiders killed (PB's carcass
        /// meshes, CalradiaWorldEngine/Prefabs/cwe_aftermath.xml): up to 10 just after the raid, fewer as it heals; its herd by
        /// village type (cattle, sheep, swine farms), else hens and geese. Needs war_marks and pb_assets. 0, no run id yet.</summary>
        public static bool AftermathLivestock => Int("aftermath_livestock", 1) != 0;
        /// <summary>R-143: the battle sites' dead, horses, heaps and crows, and the R-143 pieces, refuse roads, water over 0.2 m,
        /// settlements, slopes over 12 degrees and uneven ground (the R-132 inspector's R2, W8, S5 and S1 rules, at placement).
        /// Off: BattleSites scatters as in 0.1 (settlements only). Needs war_marks. 0, no run id yet.</summary>
        public static bool AftermathClearGround => Int("aftermath_clear_ground", 1) != 0;
        /// <summary>R-143: a held host's camp (party_camp) with 5 wounded or more pitches a surgeon's tent (pb_medic_tent) at
        /// the street's foot, its wounded lying before it (one for four, at most 6; posed visuals, no agents). Needs pb_assets.
        /// 0, no run id yet.</summary>
        public static bool CampMedicTent => Int("camp_medic_tent", 1) != 0;
        /// <summary>R-143: a lord's party with 10 prisoners or more, or a lord among them, has a prison wagon (pb_prisoner_wagon)
        /// drawn by a mule behind its chained file and train (Aftermath/PrisonWagons.cs); at most 4 in the world, the nearest
        /// first; they come and go unseen. Needs pb_assets. 0, no run id yet.</summary>
        public static bool PartyPrisonWagon => Int("party_prison_wagon", 1) != 0;
        /// <summary>With hares off, their rolls in open country and the mountains go to small groups of deer and boar (WildlifeLogic.Plan). Off until play:things_hunt passes.</summary>
        public static bool WildlifeOpenGame => Int("wildlife_open_game", 1) != 0;
        /// <summary>Wayside finds: something beside the road to see and stop for, at least every 3 minutes at a canter, from the road graph with no world build (Alive/Wayside). Off until its run passes.</summary>
        public static bool AliveWayside => Int("alive_wayside", 1) != 0;
        /// <summary>alive_wayside_told_cover (default 1; Alive/Wayside.Plan): on the town roads only what a rider is told of covers a
        /// stretch (a find, a builder's shrine he passes), a find every 700 m with nothing told and at the edge of a settlement's ground, none on it.
        /// 0: villages, castles, towns and inns cover their 400 / 150 m, as route_density.py's bar (run 20261107_220948: 1 find
        /// passed in 11 min of Sargot's roads). Read when the finds are planned; a change plans them again.</summary>
        public static bool AliveWaysideToldCover => Int("alive_wayside_told_cover", 1) != 0;
        /// <summary>Wayside tales: a share of the finds lead to small human stories, written as data in ModuleData/cwe_wayside_tales.xml (Alive/Tales; needs alive_wayside). Off until play:things_tales passes.</summary>
        public static bool AliveWaysideTales => Int("alive_wayside_tales", 1) != 0;
        /// <summary>Roadside scenes hold the 200 m rule: the point ahead is walked over the road's junctions, and the scene waits if that is still too near (Happenings.Look). Off until play:things_road passes.</summary>
        public static bool AliveRoadsideHold => Int("alive_roadside_hold", 1) != 0;
        /// <summary>Real seconds between roadside scenes at alive_encounters=1. Tuned on a measured ride (play:things_road).</summary>
        public static float AliveEncountersCooldown => Math.Max(30f, Float("alive_encounters_cooldown", 360f));
        /// <summary>Herb and food patches are laid for a rider too, as a clump he can see, and he is told of one he nears (Gathering). Off until play:things_gather passes.</summary>
        public static bool AliveForagingSaddle => Int("alive_foraging_saddle", 1) != 0;
        /// <summary>A rider is told of a forage patch from 40 m, not 14: the one within 75 degrees of where he looks and in clear sight, with which side and how far ("Wild greens off to your
        /// left, some 30 paces away"). A patch is laid 80-125 m off anywhere round him, so at 14 m a straight ride met one about once in nine (vc7 run 20261125_091805: 17 laid, none told).
        /// Logic/ForageSight. Owner: things-todo-wild. On since play:things_gather told a rider of herbs from 39 m (vc8 run 20261126_211845); one-line off switch alive_foraging_sight=0.</summary>
        public static bool AliveForagingSight => Int("alive_foraging_sight", 1) != 0;
        /// <summary>A fisher's pitch (native's drying rack and net) shows on the bank ahead of a rider, who is told he can fish there (Fishing). Off until play:things_gather passes.</summary>
        public static bool AliveFishingSaddle => Int("alive_fishing_saddle", 1) != 0;
        /// <summary>Runtime assets' moving parts: the post mill's sails turn (CustomAssets, the asset's "moving" list).</summary>
        public static bool AssetsMovingParts => Int("assets_moving_parts", 1) != 0;
        /// <summary>Runtime assets' effect anchors (fx_smoke, fx_smoulder, fx_bees, fx_well): native smoke and sound prefabs.</summary>
        public static bool AssetsEffects => Int("assets_effects", 1) != 0;
        /// <summary>Runtime assets from the editor import when our pack has them: the meta mesh &lt;name&gt; (its LODs
        /// compiled by the editor) and its physics body bo_&lt;name&gt; instead of the meshes and hull built from
        /// RuntimeAssets/&lt;name&gt;.json, whose footprint, anchors, moving parts and effects stay (CustomAssets.Load).</summary>
        public static bool AssetsEditorMeshes => Int("assets_editor_meshes", 1) != 0;
        /// <summary>Dogs: village dogs by the houses, shepherds' dogs, the hunting parties' hounds (Gameplay/Wildlife/Dogs).</summary>
        public static bool AliveDogs => Int("alive_dogs", 1) != 0;
        /// <summary>Hunting contracts from village headmen: wolves, a boar cull, meat for a feast (Gameplay/Wildlife/HuntingJobs).</summary>
        public static bool JobsHunting => Int("jobs_hunting", 1) != 0;
        /// <summary>AI hunting parties: a lord's hunt in his forest, village hunters elsewhere (Gameplay/Wildlife/Hunters).</summary>
        public static bool AliveHunters => Int("alive_hunters", 1) != 0;
        /// <summary>The hunters pick game only within the drive's own 160 m (Hunters.Quarry 150 m), so a herd farther off is no longer picked and dropped every half second with the party frozen (0.1: picked at 300, dropped beyond 160; HOTFIX_0_1_1 row 24). Off until play:hunters_range passes on 1.5.7.</summary>
        public static bool AliveHuntersRange => Int("alive_hunters_range", 1) != 0;
        /// <summary>Asking to join a hunt (at a hunter) or ride with a patrol (its talk) (Gameplay/Wildlife/Hunters, RideAlong).</summary>
        public static bool AskHunt => Int("ask_hunt", 1) != 0;
        /// <summary>Audit 1201 item 13, THI-5 (0; owner medieval-research lane; tools/design/NO_MENU_SWEEP.md 3.2): asking to join a
        /// hunt is a talk with the hunter (Wildlife/HuntTalk), not a popup; joined after a kill, the share of the beast down; a joined
        /// hunt leads towards game within 600 m, and one that finds none in 180 s says so and goes home. Rules Party/HuntJoinRules
        /// (xUnit NoMenuRulesTests). Offline only so far.</summary>
        public static bool HuntTalk => Int("hunt_talk", 0) != 0;
        public static bool BaggageTrain => Int("baggage_train", 1) != 0;
        public static bool BaggageWagons => Int("baggage_wagons", 1) != 0;
        /// <summary>A new sandbox campaign opens the open world as soon as native character creation is over (0: the
        /// campaign map, Ctrl+O to enter).</summary>
        public static bool OpenWorldOnNewCampaign => Int("open_world_on_new_campaign", 1) != 0;
        /// <summary>window_guard (things-todo-wild, 2026-11-27; the audit's gap1_beyond_the_valley and gap4_first_launch, sev 1): the hero is never put beyond the
        /// land a window world holds (its scene's terrain, 250 m in from the edge). A new campaign whose culture starts beyond it (Empire, the screen's default, starts
        /// 17.6 km east of the valley's edge) starts at <see cref="WindowStartSettlement"/>'s gate; a load, a save from another world or Ctrl+O with the party beyond it
        /// says so in one line and moves the party there; a captor beyond it holds the prisoner where he stands; an army marching out of it lets the player go with no
        /// desertion. Gameplay/Start/WindowStart, Logic/WindowRules (WindowRulesTests). Off until play:chargen_window passes for Empire and Vlandia.</summary>
        public static bool WindowGuard => Int("window_guard", 1) != 0;
        /// <summary>window_start: the settlement whose gate a window world's start is (window_guard): Sargot (town_V1) for the rm89 valley, as the test words and
        /// FIRST_EVENING assume. One the world doesn't hold in its land: the town nearest the land's middle.</summary>
        public static string WindowStartSettlement => Str("window_start", "town_V1");
        /// <summary>The player's own mount runs this many times its native speed and acceleration (Gameplay/World/FastHorse;
        /// above 1 the hero also gets the fastest native horse if they have none). A launch's "horse=N" (explore.ps1
        /// -FastHorse) overrides the file for that launch. Capped at <see cref="MaxHorseSpeed"/>.</summary>
        public static float PlayerHorseSpeed => Math.Max(1f, Math.Min(MaxHorseSpeed, LaunchHorseSpeed ?? Float("player_horse_speed", 1f)));
        public static float? LaunchHorseSpeed;
        /// <summary>4x (~48 m/s on a fast courser): settlements stream in from 2,500 m, a town in ~35 s of wall time, so
        /// faster still would reach settlements half built. ~3x is fully seamless.</summary>
        public const float MaxHorseSpeed = 4f;
        public static int BattleViewGate => Int("battle_view_gate", 0);
        public static int BattleViewGatePeriod => Int("battle_view_gate_period", 20);
        public static float PacingWaitScale => Math.Max(0.05f, Float("pacing_wait_scale", 1f));
        /// <summary>pass_time (R-163 B1, the time adapter; owner army-movement-build; tools/design/MOD_TIME.md): days pass in the world so other
        /// mods' "come back in N days" can be met. A room at a town's inn asked of the innkeeper (one night, three, a week; paid by the night),
        /// the camp's "Rest three nights" / "Rest a week", and the roadside inn's bed waking at dawn; each rest is a native wait (a day in
        /// 20 s) that ends itself at its dawn, on [T], on a threat or a town's interrupt. Off: only native's open waits and the camp's
        /// "until dawn". Proof: xUnit ModTimeRulesTests; no game run yet.</summary>
        public static bool PassTime => Int("pass_time", 1) != 0;
        /// <summary>pass_time_fade (R-163 B1): eyes closing and opening -- a short fade out and in (ScreenFadeController, as a building's
        /// door) when a rest of pass_time starts and ends. Never a held black screen. Proof: none yet (offline only).</summary>
        public static bool PassTimeFade => Int("pass_time_fade", 1) != 0;
        /// <summary>mod_time_speedup_cap (R-163 B1): during a wait, a mod that raised Campaign.SpeedUpMultiplier (native 4) above this is held
        /// to it (the wait's time scale cut by cap / multiplier), so a mod's fast-forward never races the world. 0: no cap.
        /// Proof: xUnit ModTimeRulesTests; no game run yet.</summary>
        public static float ModTimeSpeedUpCap => Math.Max(0f, Float("mod_time_speedup_cap", 8f));
        /// <summary>xml_pool_mb (relay 12-07): the engine's per-document xml pool, in MB (XmlPoolPatch). 0 = sized from the module's
        /// largest scene.xscene (4x its size, 512 MB at least, 1792 MB at most: past that the pool's 32-bit checks could overflow).
        /// Why: the whole-map world's 438 MB scene (7.5 M elements) overflowed the fixed 512 MB pool and crashed every load at
        /// Native+0x415D3C / 0x415DB6 (runs 20261207_093740, 20261207_093945). Read once at start (Fixed).</summary>
        public static int XmlPoolMb => Math.Max(0, Math.Min(1792, Int("xml_pool_mb", 0)));
        /// <summary>physics_arena_mb (relay 12-07, PhysicsArenaPatch): the scene physics set-up's bump arena, MB. 0 = auto: the engine's
        /// 4 MB below a 10 MB scene.xscene, else 4 MB a MB of scene (16..1024; the streamed whole map, 12 MB, overflowed 4 MB too: run 20261207_134603). The whole-map world overflowed 4 MB at every load (Native+0xE0688, run 20261207_101223).</summary>
        /// <summary>flora_masks_mapped (mods-open-world 12-07, the whole world's memory): 1 = terrain_flora_masks_*.bin and terrain_flora_palette_*.bin are
        /// mapped read-only from the file (MappedFile) instead of copied into private memory: on the whole map (cwe_naval_w1) the copy is 2.6 GB + 165 MB
        /// of commit for masks placement reads a node at a time. 0 = the copy, as before. Read when the world's terrain is met.</summary>
        /// <summary>flora_free_weights (mods-open-world 12-07, the whole world's memory): 1 = on a grass-streaming world whose placement reads the terrain
        /// flora masks, the load's end frees the terrain nodes' layer weight images (the engine's own behaviour for every other scene) and keeps
        /// only the height images the streaming samples: 2.9 GB on the whole map. 0 = all the node images stay, as before. FAILED its ride (20261207_163012: the
        /// rider drew as an exploded mesh, memory corruption with no crash): stays 0 until each node image's owner is known.</summary>
        public static bool FloraFreeWeights => Int("flora_free_weights", 0) != 0;
        /// <summary>far_tree_bodies_near (mods-open-world 12-07, the whole world's memory; roadmap/WHOLE_MAP_STREAMING_1207.md): 1 = while our
        /// streamed world loads, the engine makes no static body for the map-wide flora trees (FarTreeGate: the load's two boundary tests
        /// answer no), and FloraBodies gives the far tier's trunks within flora_bodies_radius_m of the player theirs (FarTreeBodies.cs).
        /// The whole map held 2.35 M static actors a PhysX scene for them, 5.5 GB (run 20261207_153054). 0 = every tree has its body
        /// from the load, as before. Needs flora_bodies and the world's flora cells; otherwise it stays off for that world. Read as the
        /// world opens. On since 12-07, proven on the whole map: load pair with flora_masks_mapped 20261207_223232 -> 20261207_223639
        /// (34.55 -> 25.55 GB at the loading screen's end, peak 35.43 -> 26.09); far trunks keep their bodies through a snow rebuild's
        /// hold and stop the horse (20261207_221256); save/load 20261207_221737; R1 ride 20261207_222742 (sheets looked at).</summary>
        public static bool FarTreeBodiesNear => Int("far_tree_bodies_near", 1) != 0;
        /// <summary>physx_uncached_sets (mods-open-world 12-08, memory flat over a session; roadmap/WHOLE_MAP_STREAMING_1207.md "The
        /// triangle-mesh leak: the owner"; PhysxShapeSets.cs): the engine cooks the collision meshes of a per-entity body copy (a mesh-bent
        /// wall or fence, a barrier) anew each time such an entity gets its bodies, and keeps them until the world ends; a streamed world
        /// makes them again at every settlement reload. 1 = those shape sets are tracked, and one that no actor has used for 30 s has its
        /// shapes released. 2 = tracked and counted only (a diagnostic: nothing is released). 3 = as 1 for the un-cached kind only (a test
        /// level: mode 1 broke the rider's mesh, run 20261208_112734). 0 = no patch, as before. Read at start-up.</summary>
        /// <summary>quiet_gc (mods-open-world 12-08; QuietGc.cs, QuietGcRules.cs): one full compacting .NET GC at a moment the player
        /// already pauses (a loading screen, the Esc menu, a full-screen panel, a conversation, a door's or rest's fade black, a T rest with
        /// the player still; never a walked-in visit menu, a battle or riding), at most every 5 minutes and only after the managed heap
        /// grew 150 MB: the heap otherwise keeps about half of a ride's memory climb (run 20261208_162649). Proof: six laps flat
        /// 20261208_181254 (26.9 -> 26.8 GB), saveload 20261208_182446. ON (relay, 12-08). 0 = off.</summary>
        public static bool QuietGc => Int("quiet_gc", 1) != 0;
        public static int PhysxUncachedSets => Math.Max(0, Math.Min(3, Int("physx_uncached_sets", 0)));
        /// <summary>far_tree_bodies_radius_m (300) and far_tree_bodies_budget (6000): on a world loaded with far_tree_bodies_near, the ring and the
        /// cap for every trunk's body, the cells' own trees included (in place of flora_bodies_radius_m 80 and flora_bodies_budget 400). The
        /// user, 12-07: "you could visibly see other parties walking through trees - surely there's a good middle ground": wide enough that
        /// the ring's edge is not seen. About 1.3 KB of PhysX a body.</summary>
        public static float FarTreeBodiesRadiusM => Math.Max(80f, Math.Min(1000f, Float("far_tree_bodies_radius_m", 300f)));
        public static int FarTreeBodiesBudget => Math.Max(400, Math.Min(50000, Int("far_tree_bodies_budget", 6000)));
        public static bool FloraMasksMapped => Int("flora_masks_mapped", 1) != 0;   // 1 again 12-07 night: the second-open crash was TerrainLod.Pending (fd6f4b8b); with 1, save/load passes 3/3 on MiniHy (20261207_211150, _211746, _212349) and on the whole map (20261207_212921), ride 20261207_214040 looked at
        public static int PhysicsArenaMb => Math.Max(0, Math.Min(1792, Int("physics_arena_mb", 0)));
        /// <summary>scene_list_pool_mb (relay 12-07, PhysicsArenaPatch): a scene pass's 4 MB int-list pool, MB. 0 = auto: 4 below a 10 MB
        /// scene, else 1 MB a MB of scene (16..256). The whole-map world overflowed it after the tree thinning (Native+0x1C8087, run 20261207_120256).</summary>
        public static int SceneListPoolMb => Math.Max(0, Math.Min(1792, Int("scene_list_pool_mb", 0)));
        /// <summary>The sky's light-level hour eases toward the clock's with this time constant (seconds; 0 = off) ...</summary>
        public static float SkyEaseSeconds => Math.Max(0f, Float("sky_ease_seconds", 2f));
        /// <summary>With a culture atmosphere up, its curves are evaluated at the hour its own sun stands at our sun's height
        /// (CultureAtmospheres.HourForSun) instead of the campaign map's light-level hour (Sargot pairs, 2026-10-26).</summary>
        public static bool AtmoHourBySun => Int("atmo_hour_by_sun", 1) != 0;
        /// <summary>... at most this many curve hours a real second, more the further it lags (x (1 + lag / 2 h)): a wait's
        /// day in 20 s (1.2 curve h/s) is followed two hours behind.</summary>
        public static float SkyMaxRate => Math.Max(0.05f, Float("sky_max_rate", 0.6f));
        public static bool Vc2Raids => Int("vc2_raids", 1) != 0;
        public static bool RaidPhysical => Int("raid_physical", 1) != 0;
        /// <summary>Phase 4 kingdom and clan fixes (Gameplay/KingdomClan, a draft): 0 = off.</summary>
        public static bool Phase4Fixes => Int("phase4_fixes", 1) != 0;
        /// <summary>VC6 realm bridges (Gameplay/Realm): approach an enemy fortification's gates (the native outside menu:
        /// besiege) and the keep door's garrison, prisoners and stash. 0 (default) until play:realm passes.</summary>
        public static bool Vc6Realm => Int("vc6_realm", 1) != 0;
        /// <summary>Phase 4 builds on top of the fixes (Gameplay/KingdomClan/KingdomBuild, a draft, UNCOMPILED when written):
        /// the notice panel and couriers, court lines (council, armies, governors, clan parties), town management, army
        /// management, army columns. Needs phase4_fixes=1 too. 0 = off (default).</summary>
        public static bool Phase4Build => Int("phase4_build", 1) != 0;
        /// <summary>With phase4_build: offers (mercenary, vassal, marriage, peace, army) are brought by a messenger who walks
        /// up to the player, besides the notice panel. 0 = panel only.</summary>
        public static bool Phase4Couriers => Int("phase4_couriers", 1) != 0;
        /// <summary>The settlement-menu key (Delete; pad: hold LT, D-pad up) shows the unseen town, castle, village or camp menu over the
        /// world, native's own buttons, for any step with no place in the world to walk to (Gameplay/Menus/SettlementMenuKey).</summary>
        public static bool SettlementMenuKey => Int("settlement_menu_key", 1) != 0;
        /// <summary>With phase4_fixes: a marriage offer for your clan and the choice of an heir when the leader dies are inquiries, not the
        /// map-screen pop-ups that were invisible under the world and froze the campaign's clock (Gameplay/KingdomClan/FamilyPopups).</summary>
        public static bool FamilyPopups => Int("family_popups", 1) != 0;
        /// <summary>The clan's leader dying in the world, the bugs in the hand-over (Gameplay/KingdomClan/DeathHandover): a dying hero's party is not walked into a
        /// settlement again, no state menu opens over the heir's list, no save, an interior left before the heir stands there, no encounter left over the heir,
        /// the execution's scene not stuck in the notification queue. Acts only from a main hero's death on.</summary>
        public static bool DeathFixes => Int("death_fixes", 1) != 0;
        /// <summary>With phase4_couriers: offers and votes reach the player where they stand (Gameplay/KingdomClan/Couriers): a vote gets a messenger too; he comes
        /// into a settlement's streets, calls indoors at the door after a minute, keeps up with a rider out of sight, speaks up if he can't catch them, and comes
        /// again if put off.</summary>
        public static bool RealmTidings => Int("realm_tidings", 1) != 0;
        /// <summary>Mod compat workstream 2 (tools/design/MOD_MENUS.md): the offers and tidings other mods post to the map's notice strip (a betrothal,
        /// a petition, a title given, a limit reached ...) come by the sender's messenger like native offers (ModNoticeRules; AI Influence's own are
        /// left alone). Needs phase4_couriers. Off line: courier_mod_notices=0. Offline-proven only.</summary>
        public static bool CourierModNotices => Int("courier_mod_notices", 1) != 0;
        /// <summary>Your workshop shows at its place (Gameplay/Properties/WorkshopWorkers): by day workers at work in its quarter of the town and the foreman there,
        /// native's owner talk with him.</summary>
        public static bool WorkshopWorkers => Int("workshop_workers", 1) != 0;
        /// <summary>Entering settlements while in an army (Gameplay/KingdomClan/ArmyVisits): the army's leader walks in as anyone, a member into the settlement
        /// the army has halted in, native's "Enter the Town" and "Return to Army".</summary>
        public static bool ArmyVisits => Int("army_visits", 1) != 0;
        /// <summary>Retirement (Gameplay/Realm/RetirementPlace): the hermit at The Retreat on Mount Erithrys, native's talk, the heir or the end of the game.</summary>
        public static bool RetirementPlace => Int("retirement_place", 1) != 0;
        /// <summary>Tracking (Gameplay/Realm/PartyTracks): the tracks native's Scouting detected lie on the ground as marks; stand over them to read them.</summary>
        public static bool PartyTracks => Int("party_tracks", 1) != 0;
        /// <summary>PartyTracks (D074): no mark appears or vanishes at once: faded by distance (whole to 120 m, none at the 160 m show
        /// distance), in over 2 s when made and out over 2 s when its track expires or is no longer detected (TrackFadeRules).
        /// 0 = today's: full alpha from 160 m, gone at 220 m or the moment its track goes.</summary>
        public static bool PartyTracksFade => Int("party_tracks_fade", 1) != 0;
        /// <summary>Campaign difficulty options in the Esc menu (Gameplay/Realm/CampaignOptionsView): native's own panel over the world.</summary>
        public static bool CampaignOptionsMenu => Int("campaign_options_menu", 1) != 0;
        /// <summary>With phase4_build: the army_wait_at_settlement menu (the army parked in a settlement) stays unseen while the
        /// player is a member of the army, as army_wait does on the march (Gameplay/KingdomClan/ArmyMembership). 0 = shown.</summary>
        public static bool ArmyTownWaitHidden => Int("army_town_wait_hidden", 1) != 0;
        /// <summary>With phase4_build: the key that toggles the notice panel's cursor (click a notice), and the army
        /// management key. InputKey names; check them against the native mission keys in game.</summary>
        public static string NoticesKey => Str("notices_key", "U");
        public static string ArmyKey => Str("army_key", "G");
        /// <summary>Phase 1 parity fix (tools/design/VANILLA_PARITY_AUDIT.md): Save, Save As and Load in the Esc menu (a load
        /// ends the world and starts the loaded game from the main menu) and the quicksave key (<see cref="QuickSaveKey"/>). Saves
        /// go over the campaign's active slot or one the player names; a slot made on the campaign map is replaced only when
        /// the player says so (Gameplay/Save/SaveMenu).</summary>
        public static bool ManualSave => Int("manual_save", 1) != 0;
        /// <summary>HOTFIX row 12 (the user, 11-14: "Use another key"): the open world's quicksave key, a key name (CloseBraces, the ] key, by default; F12 is Steam's screenshot key. Both free in
        /// every key table of native, War Sails and ours by the key census, run 20261114_223703), rebindable in Options > Keys (Open world)
        /// once the world has loaded; "native" = the campaign map's own QuickSave binding (F5, also native's order key 5: 0.1.2's key).
        /// Owner G3.</summary>
        public static string QuickSaveKey => Str("quicksave_key", "CloseBraces");
        /// <summary>R-153 (0; owner medieval-research lane; tools/design/HORSE_CALL.md): a whistle key calls the player's horse. It answers
        /// (a native neigh) and comes by the navmesh, cantering, trotting, then walking to the player's side; out of range, with no way or
        /// stuck it comes in from a spot the player cannot see (a missing horse is the equipped one, brought). Never a jump in view.
        /// Rules Party/HorseCallRules (xUnit HorseCallRulesTests). Offline only so far.</summary>
        public static bool HorseCall => Int("horse_call", 0) != 0;
        /// <summary>The whistle key (an InputKey name); listed in Options > Keys when horse_call is on at start.</summary>
        public static string HorseCallKey => Str("horse_call_key", "Q");
        /// <summary>How far (m) the horse hears the whistle and comes on its own feet.</summary>
        public static float HorseCallRange => Math.Max(30f, Math.Min(600f, Float("horse_call_range", 300f)));
        /// <summary>1 = while the Esc menu's Save As / Load screen is open over the world, the world is held as the Esc menu holds it
        /// (MBCommon.PauseGameEngine + an active-state disable request), released when the screen goes (Gameplay/Save/SaveMenu).
        /// Hotfix row 20 (release audit 11-12: the screen opened over a running world; a fight or a hail could begin under it and
        /// the native screen saves without asking SaveService.Blocker again). Test word play:saveas_pause. Off until its pair.</summary>
        public static bool SaveScreenPause => Int("save_screen_pause", 1) != 0;
        /// <summary>The campaign's heartbeat: logs clearly when hourly or daily ticks stop while the date moves on (a throwing tick
        /// handler does that silently), and when the clock stands still with nothing holding it. Nothing per frame: it runs in the 10 s
        /// log block (Gameplay/Pacing/CampaignHeartbeat).</summary>
        public static bool CampaignHeartbeat => Int("campaign_heartbeat", 1) != 0;
        /// <summary>Phase 1 parity fix: the player's fights (field battles, assaults, hideout raids, sea fights) give heroes skill XP
        /// as a native battle mission's BattleAgentLogic does, and a hero's fall to a hero dispatches CharacterDefeated
        /// (Gameplay/Combat/HeroCombatXp).</summary>
        public static bool HeroCombatXp => Int("hero_combat_xp", 1) != 0;
        /// <summary>Phase 1 parity fix: the main party's MobileParty.IsMoving is true while the player's agent moves (the world gives
        /// the party no move order, so it was "waiting" always): hourly travel XP, movement perks, healing and stealth rates
        /// read it. Never inside Campaign.RealTick, so the campaign does not walk the party itself (Gameplay/Party/MainPartyMoving).</summary>
        public static bool MainPartyMoving => Int("main_party_moving", 1) != 0;
        /// <summary>Phase 1 parity fix: a small line at the top centre with the date and hour, denars, influence, food in days, morale
        /// and the daily balance, hidden in talks, menus, fights and screens (Gameplay/StatusStrip). The world showed none of them.</summary>
        public static bool StatusStrip => Int("status_strip", 1) != 0;
        /// <summary>Phase 1 parity fix, quests the player can find: the quests he is on (title and open task, three at most) under the
        /// status strip (the native quest bar is a progress meter for a quest's own mission, not a tracker).</summary>
        public static bool QuestTracker => Int("quest_tracker", 1) != 0;
        /// <summary>Phase 1 parity fix: on the default (traveller) map, a pencilled ring about each tracked quest target and each rumoured
        /// camp (the precise map_style=1 drew them already).</summary>
        public static bool QuestMapRings => Int("quest_map_rings", 1) != 0;
        /// <summary>Phase 1 parity fix: "(has a task)" beside the name, in the interaction prompt, of a hero who has an issue for the player
        /// (stands in for vanilla's "!" marker over a quest giver; Gameplay/Interaction/QuestGiverTag).</summary>
        public static bool QuestGiverTag => Int("quest_giver_tag", 1) != 0;
        /// <summary>The mod's keys (T rest, M map, H where, Y scouts, U notices, G army, O ambush) as HotKeys that also take a
        /// pad button, listed and rebindable in Options > Keys (Gameplay/WorldMap/CweMapKeys): D-pad right / up / left alone
        /// for T / M / H, hold LB for U / Y / G, hold LT for O. 0 = keyboard only, not in Options.</summary>
        public static bool PadKeys => Int("pad_keys", 1) != 0;
        public static bool Ambushes => Int("ambushes", 1) != 0;
        public static string AmbushKey => Str("ambush_key", "O");
        public static bool PhysicalLoot => Int("physical_loot", 1) != 0;
        /// <summary>The player's share of the gold plundered from the defeated (native MapEventParty.PlunderedGold) is held back at the battle's end and laid as purses on the enemy fallen (Gameplay/Looting/LootField.cs); the total is the native one. Needs physical_loot.</summary>
        public static bool LootPurses => Int("loot_purses", 1) != 0;
        /// <summary>After a win, some of the player's own fallen men carry a piece of their kit that can be gathered from the body (native's per-casualty item rule, Gameplay/Looting/LootField.cs). Needs physical_loot.</summary>
        public static bool LootOwnFallen => Int("loot_own_fallen", 1) != 0;
        /// <summary>Of the player's own men killed in a won fight, the percentage whose body carries a piece of kit to gather (the native casualty item roll decides which).</summary>
        public static int LootOwnFallenPercent => Math.Max(0, Math.Min(100, Int("loot_own_fallen_pct", 35)));
        public static bool WeatherLive => Int("weather_live", 1) != 0;
        public static bool WeatherEffects => Int("weather_effects", 1) != 0;
        public static bool CampPitch => Int("camp_pitch", 1) != 0;
        public static bool Fatigue => Int("fatigue", 1) != 0;
        public static bool WarMarks => Int("war_marks", 1) != 0;
        /// <summary>The world map on M (Gameplay/WorldMap): 0 = the traveller's sheet (no player marker), 1 = precise.</summary>
        public static int MapStyle => Int("map_style", 0);
        /// <summary>R-8 (MAP_UI_DESIGN 9.5/9.8 T2): reading a signpost is a fix on the traveller map: the breadcrumbs since the last fix become a pencilled leg and dead reckoning starts again (Roads/Signposts.Read -> TravelFamiliarityBehavior.Fix). ON since 2026-11-15: play:roads PASS in run 20261115_092233.</summary>
        public static bool MapSignpostFix => Int("map_signpost_fix", 1) != 0;
        /// <summary>map_sheet_window_origin (D084; owner things-todo-wild, 2026-11-30): on a window world (the valley, rm89vc*: scene =
        /// map x 50 - (11396, 16280)) the whole map's traveller and precise sheets are drawn with the world's origin added, so the tick
        /// at Sargot, the pencilled route, the "about here" ring, quest rings and rumoured hideouts land where they are, not 11.4 km
        /// west and 16.3 km south (Gameplay/Logic/MapSheetFrame, WorldMap/WorldMapSheet.SceneOffset). A world with its own bake, or the
        /// whole-map worlds (origin 0), do not change. 0 until play:map on a valley world (the tick within one icon of Sargot);
        /// xUnit MapSheetFrameTests.</summary>
        public static bool MapSheetWindowOrigin => Int("map_sheet_window_origin", 1) != 0;
        /// <summary>R-95 (tools/design/COMPASS.md; Gameplay/Compass): the HUD compass, a parchment bearing strip at the top centre. ON since 2026-11-15: play:compass PASS in run 20261115_092233. The status strip moves down 36 px while it is on.</summary>
        public static bool CompassHud => Int("compass_hud", 1) != 0;
        /// <summary>R-95 (D12): the compass wavers under a hidden sky, at night and in forest, and a fix or a road steadies it; it never moves the player (Logic/CompassRules).</summary>
        public static bool CompassUnsure => Int("compass_unsure", 1) != 0;
        /// <summary>R-95: marks on the strip for what the player has seen or been told (scout sightings, read signposts), under R-92's rule. Not built yet.</summary>
        public static bool CompassMarks => Int("compass_marks", 0) != 0;
        /// <summary>R-95: a needle in a bowl (bought from a trader at a Nord, Aserai or Sturgian trading post for 900 denars: Gameplay/Compass/CompassKit, one saved flag) steadies the compass in any weather. Built overnight 11-14, unrun.</summary>
        public static bool CompassItem => Int("compass_item", 1) != 0;
        /// <summary>VC4: quests whose step opened a mission scene run in place (Gameplay/Quests): 0 = off until its smoke test.</summary>
        public static bool QuestScenes => Int("quest_scenes", 1) != 0;
        /// <summary>With quest_scenes: a visit replays CampaignEvents.AfterMissionStarted for The Spy Party (its four suspects are added to
        /// the town centre there, so they never spawned in the world) (Gameplay/Quests/VisitMissionEvents). 0 = no suspects.</summary>
        public static bool SpyPartySuspects => Int("spy_party_suspects", 1) != 0;
        /// <summary>With quest_scenes: the last steps of Revenue Farming, Lord Needs Garrison Troops and Offload Stolen Goods -- buttons on
        /// menus the world keeps unseen -- at a place: the village headman, the keep door, a man of the camp
        /// (Gameplay/Quests/QuestMenuBridges), and the boss's lines read the world's map state. 0 = the settlement-menu key only.</summary>
        public static bool QuestMenuBridges => Int("quest_menu_bridges", 1) != 0;
        /// <summary>With vc6_realm and phase4_build: the keep door's list has native's "Manage town" / "Manage castle" for the owner (projects, daily
        /// defaults, governor, taxes), not only the governor's talk line (Gameplay/Realm/RealmBridges, KingdomClan/TownManagement).</summary>
        public static bool KeepManageTown => Int("keep_manage_town", 1) != 0;
        /// <summary>The "lord solution" of an issue (pay influence, a lord settles it) completes in the world: IssueBase.BeforeGameMenuOpened
        /// takes the map state under the open world for its MapState gate (Gameplay/Patches/GameplayPatches). 0 = never completes.</summary>
        public static bool DecreeQuests => Int("decree_quests", 1) != 0;
        // New combat mechanics (Gameplay/Combat, tools/design/COMBAT.md): off until their play tests pass.
        public static bool CombatStamina => Int("combat_stamina", 0) != 0;
        public static bool CombatInjuries => Int("combat_injuries", 1) != 0;
        public static bool CombatMoraleShock => Int("combat_morale_shock", 1) != 0;
        public static bool CombatDisarms => Int("combat_disarms", 1) != 0;
        /// <summary>Disarmed AI men walk to their dropped weapon and take it up: the ground entity removed and the weapon
        /// equipped with a new entity (CombatTier2.TakeUp; native's way of handing AI men a weapon mid-battle). 0: the drop
        /// only, until its own big battle. Moving the ground entity onto him crashed 2,000-man battles both ways (our
        /// OnItemPickup, run 20261025_133832; native's use, run 20261025_140653).</summary>
        public static bool CombatDisarmPickup => Int("combat_disarm_pickup", 0) != 0;
        public static bool CombatShoves => Int("combat_shoves", 1) != 0;
        public static bool CombatWalls => Int("combat_walls", 1) != 0;
        public static bool CombatMercy => Int("combat_mercy", 1) != 0;
        public static bool CombatWater => Int("combat_water", 1) != 0;
        /// <summary>Deck footing (Gameplay/Combat/CombatDeck): a man on a heaving deck (a storm's roll) is slower on his feet
        /// and spends his wind faster; a calm deck is like land.</summary>
        public static bool CombatDeckFooting => Int("combat_deck_footing", 1) != 0;
        public static bool CombatLastingWounds => Int("combat_lasting_wounds", 1) != 0;
        /// <summary>Lasting wounds, COMBAT.md 7.5's designed rows (with combat_lasting_wounds): a lost arm (from the elbow)
        /// or leg (below the knee: bone scales), lost fingers, a bad knee, a lasting concussion (learning x0.9, dazes), a
        /// wounded lung, a bad back, a bad shoulder, broken ribs (heal in ~30 days).</summary>
        public static bool CombatLastingWoundsMore => Int("combat_lasting_wounds_more", 1) != 0;
        public static bool CombatFeints => Int("combat_feints", 1) != 0;
        /// <summary>Combat tier 4 (Gameplay/Combat/CombatTier4): the AI reads the player's feints -- after a windup let
        /// go into a guard, a fighter facing the player gets a skill roll to guard the new swing at once.</summary>
        public static bool CombatFeintReads => Int("combat_feint_reads", 1) != 0;
        /// <summary>Mercy or execution after a duel (Gameplay/Combat/DuelMercy): the player who beats a lord in a parley's
        /// bout spares him (honour, relation, renown), lets him go, or (a binding bout) executes him.</summary>
        public static bool CombatDuelMercy => Int("combat_duel_mercy", 1) != 0;
        /// <summary>Rank rotation (Gameplay/Combat/CombatRotation; with combat_stamina): a winded front-rank man of a line or
        /// shield wall changes places with the freshest man behind him in his file.</summary>
        public static bool CombatRankRotation => Int("combat_rank_rotation", 0) != 0;
        /// <summary>Combat's stat and action-set refreshes skip a man fading out, built under a second ago or mid-mount (he
        /// waits a frame): the big-battle crash hardening (2026-10-25).</summary>
        public static bool CombatRefreshGuard => Int("combat_refresh_guard", 1) != 0;
        /// <summary>Lasting wounds: a town's physician (ask the tavern keeper) mends a crippled leg, a bad knee or a bad back
        /// for 800 and two weeks' rest in that town.</summary>
        public static bool CombatPhysician => Int("combat_physician", 1) != 0;
        /// <summary>Combat tier 4: a chambered attacker staggers and loses wind; the player is told.</summary>
        public static bool CombatChamberFeedback => Int("combat_chamber_feedback", 1) != 0;
        /// <summary>Combat tier 4: a party attacking out of forest catches a party on the march unready.</summary>
        public static bool CombatAmbushCover => Int("combat_ambush_cover", 1) != 0;
        public static bool CombatAmbush => Int("combat_ambush", 1) != 0;
        public static bool CombatDirections => Int("combat_directions", 0) != 0;
        /// <summary>Directional strikes: a diagonal is blocked only by the guard on its side (hard), not by either adjacent guard.</summary>
        /// <summary>Directional strikes: a line for the player at the end of each swing, what played and why (our clip and its
        /// blend, or native's and the reason), and the same in the log.</summary>
        public static bool CombatDirectionsDebug => Int("combat_directions_debug", 0) != 0;
        public static bool CombatDirectionsExact => Int("combat_directions_exact", 0) != 0;
        /// <summary>Directional strikes: the engine patch P1 (a second usage record per native direction, COMBAT.md 9.5).</summary>
        public static bool CombatDirectionsNative => Int("combat_directions_native", 1) != 0;
        /// <summary>Directional strikes: the engine patch P2 (blocks by the swing and guard angles, COMBAT.md 9.5).</summary>
        public static bool CombatDirectionsBlock => Int("combat_directions_block", 1) != 0;
        /// <summary>Lasting wounds' bone-scale visuals (a lost hand, arm or leg scaled away). OFF: they use
        /// MBAgentVisuals.ApplySkeletonScale, which native calls only for horses (Mission.ApplySkeletonScaleToAllEquippedItems:
        /// a horse item's mount sit-bone scale). On living human agents mid-battle it is the prime suspect in the 2,000-man
        /// heap corruption (perf bisect, 2026-10-25). The wounds' gameplay is unchanged.</summary>
        public static bool CombatWoundHandVisual => Int("combat_wound_hand_visual", 1) != 0;
        /// <summary>Lasting wounds' rare rows (COMBAT.md 7.5): blindness (both eyes lost; never the player: his second eye
        /// wound scars the brow instead), deafness (a formation led by a deaf captain hears orders late), burns (from fire;
        /// a burned hand handles x0.9).</summary>
        public static bool CombatLastingWoundsRare => Int("combat_lasting_wounds_rare", 1) != 0;
        /// <summary>Rigid stand-ins for lasting wounds (Gameplay/Combat/CombatWoundProps): native prefabs on a bone -- an eye
        /// patch, a blindfold, and a hook and a peg where combat_wound_hand_visual hides the part.</summary>
        public static bool CombatWoundProps => Int("combat_wound_props", 1) != 0;
        /// <summary>Open-world fighters get native's HumanAIComponent as they join a fight (native battles give it to every AI
        /// human): pick-ups, usable objects. 0 = as before.</summary>
        public static bool FighterAIComponent => Int("fighter_ai_component", 1) != 0;
        /// <summary>Our own combat clips (Gameplay/Combat/CombatAnims, tools/anim): hurt men walk with the limp cycle. Needs the
        /// editor import of the clips (tools/assets/EDITOR_IMPORT_GUIDE.md, "Animations"); without it nothing changes.</summary>
        public static bool CombatNewAnims => Int("combat_anims", 1) != 0;
        // Movement on foot (Gameplay/Movement/MovementFeel): off until play:movement passes.
        /// <summary>Everyone's foot speed (a multiplier on the stat model's own; 1 = native).</summary>
        public static float MoveSpeed => Float("move_speed", 1f);
        /// <summary>Time to top speed and back (a multiplier on TopSpeedReachDuration; under 1 = snappier).</summary>
        public static float MoveAccel => Float("move_accel", 1f);
        /// <summary>The player sprints (Left Shift / the left stick clicked while moving).</summary>
        public static bool MoveSprint => Int("move_sprint", 1) != 0;
        /// <summary>AI men sprint when fleeing, charging or closing on shooters.</summary>
        public static bool MoveSprintAi => Int("move_sprint_ai", 1) != 0;
        /// <summary>The sprint's speed over the run (light kit; armour takes up to two thirds of the gain).</summary>
        public static float MoveSprintSpeed => Float("move_sprint_speed", 1.3f);
        /// <summary>A sprinter's forward run clip played faster by his sprint factor.</summary>
        public static bool MoveAnimRate => Int("move_anim_rate", 0) != 0;
        /// <summary>Our movement clips (jog, sprint, strafes, turns) after the editor import.</summary>
        public static bool MoveAnims => Int("move_anims", 0) != 0;
        /// <summary>With move_anims: the player's start-to-run and run-to-stop clips, played from code (no native slot).</summary>
        public static bool MoveTransitions => Int("move_transitions", 0) != 0;
        /// <summary>With move_anims: men lean into turns at a run (the lean sets switched in while they turn hard).</summary>
        public static bool MoveLean => Int("move_lean", 0) != 0;
        /// <summary>The page shift of the engine's per-frame render-object allocators (RenderAllocPatch): 15 by default
        /// (2,097,152 objects a frame against vanilla's 262,144, whose overflow froze the first world frames), 13-14 for
        /// less; 12 = vanilla (the patch off).</summary>
        public static int RenderAllocShift => Int("render_alloc_shift", 15);
        /// <summary>D056 (light-4, R-121): the point-light shadow pass's per-worker scratch block in KB (ShadowScratchPatch;
        /// ShadowScratchRules). Vanilla's 512 KB overflows when a shadowed light has a lot of geometry inside its radius,
        /// and every worker then faults in memset: the game dies at load (run 20261123_221253, crash_trail; rm89v4x with
        /// ~2,874 scene prefab instances). 0 = off (vanilla); 1024-16384 = the size (4096 suggested, ~80 MB of commit for
        /// ~20 workers). Proven: rm89v4x crashed at load without it (20261123_221253) and rode the whole R1 route with 4096
        /// (20261123_223540: no fault in the trail, rgl errors header only). Shipped at 4096 on 2026-11-23 (coordinator merge
        /// on the relay's word); off line in PLAYER_README.</summary>
        public static int ShadowScratchKb => Int("shadow_scratch_kb", 4096);
        /// <summary>D055 b (light-4, R-121): 1 = the loader's prewarm also queues the physics shapes of every prefab the world's
        /// pieces place (PrewarmBodiesRules: the loaded modules' Prefabs xml and the world's packs), under the loading screen. The
        /// prewarm scene only holds entities carrying a resource themselves, so a placed prefab's body (logs, rocks, fences,
        /// young beeches of the battle tiles) loaded on the main thread the first time a piece switched its bodies on: 678 and
        /// 690 ms (20261123_201455, tile_c10_5; 1 ms on its second load), 1,705 ms (20261123_120818, tile_c12_15). rm89nw1: 1,541
        /// shapes missing. Cost: the xml and pack reads off the main thread (~1 s of load), the shapes' memory (logged).
        /// 0 = off (as before). Not proven in a game yet (26 Nov big test).</summary>
        public static bool PrewarmPrefabBodies => Int("prewarm_prefab_bodies", 1) != 0;
        /// <summary>D055 c (light-4, R-121; test harness, not a feature): 1 = the living tests and TestResults write
        /// autotest_result.txt on a pool thread (Gameplay.Tests.ResultFileWriter; the DONE line on the caller's thread), so a
        /// stalled write no longer lands in the ride's frame figures (4,615 ms in 20261123_120818). 0 = on the main thread, as
        /// before. Offline: ResultFileWriterTests.</summary>
        public static bool AutotestResultWriter => Int("autotest_result_writer", 1) != 0;
        /// <summary>With the render-alloc patch: 1 = the engine never trims the pools' pages (made once, kept; memory at the
        /// session's peak), 0 = native's trim.</summary>
        public static bool RenderAllocKeepPages => Int("render_alloc_keep_pages", 0) != 0;
        /// <summary>The emergent story's spine (tools/design/WORLD_STORY.md, Gameplay/WorldStory): a chronicle of what the campaign does, read as
        /// a book and spread as news; quests that arise from it; town moods and armies seen on the road. Reads native campaign events, and Bellum
        /// Civile's by reflection when that mod is loaded. Its saved state survives this being off. 0 until story:soak and story:quests pass.</summary>
        public static bool WorldStory => Int("world_story", 1) != 0;
        /// <summary>The key that opens the chronicle in the world (the camp menu also has it, for a pad).</summary>
        public static string WorldStoryBookKey => Str("world_story_book_key", "Insert");
        /// <summary>At most this many arising quests stand open at once, taken or not.</summary>
        public static int WorldStoryQuestCap => Math.Max(0, Int("world_story_quest_cap", 4));
        /// <summary>Campaign days between two arising quests (a campaign day is 47 real minutes at the player's pace).</summary>
        public static float WorldStoryQuestGapDays => Math.Max(0f, Float("world_story_quest_gap_days", 1.5f));
        /// <summary>R-126 phase 1 (QUESTS_FROM_THE_WORLD.md; medieval-research): arising quests built from parts (Sim/QuestParts): a robbery, a
        /// battle of the war or a raid within world_quests_km of the player becomes a job (get it back, hunt the band, warn the next village,
        /// bring grain), offered hourly half a day apart; the old causes may come as another want (a host to warn of, not only to count). 0 until
        /// an arm of a combined valley test shows "world quest:" lines from real causes. Offline: WorldQuestsTests, WorldQuestsReplayTests.</summary>
        public static bool WorldQuests => Int("world_quests", 1) != 0;
        /// <summary>R-126: the campaign's own saved id (Campaign.UniqueGameId) salts the draws that pick among true things: the director's order,
        /// who gives a job and where to, the parts' choice, the wayside tales' picks and names. Same campaign, same answers through saves; a new
        /// campaign, new ones. 0 = every draw exactly as before. Offline: WorldQuestsTests (an empty salt changes nothing).</summary>
        public static bool WorldQuestsSalt => Int("world_quests_salt", 1) != 0;
        /// <summary>R-126: how near the player (km) a robbery, a war battle or a raid must be to become a job (the census: 1.9 causes a week
        /// within 3 km of Sargot, about 20 within 8 km).</summary>
        public static float WorldQuestsKm => Math.Max(0.5f, Float("world_quests_km", 8f));
        /// <summary>R-126: campaign days between two jobs from causes near the player (the old causes keep world_story_quest_gap_days).</summary>
        public static float WorldQuestsLocalGapDays => Math.Max(0f, Float("world_quests_local_gap_days", 0.5f));
        /// <summary>R-126 phase 2 (QUESTS_FROM_THE_WORLD.md 5b; medieval-research): causes near the player that are true now, each campaign hour:
        /// a real bandit band in sight of a village or a town with a free notable (hunt it, or warn the next village), a looted village (grain),
        /// a robbed caravan's own merchant as the giver, a band at one of S5's lonely stretches (Wayside.Planned lurk finds) pencilled; robberies,
        /// war losses and raids within world_quests_near_km are near, the rest out to world_quests_km far; the word of a near job reaches the
        /// player (a rumour heard, the giver's place pencilled). Needs world_quests. Offers proven in vc7 (b2a5f406) fresh-campaign arms
        /// 20261125_091805 (hunt 1739 m at 1.8 min, warn 504 m at 7.6) and 20261125_094441 (hunt 1066 m at 1.7, warn 1035 m at 7.6, recover
        /// 1902 m at 20.3), no crash; 0 until a job is taken and finished in a run (no one took these). Offline: WorldQuestsPacingTests, WorldQuestsVc6ReplayTests (vc6 arms 20261125_005648 / _014037).</summary>
        public static bool WorldQuestsNear => WorldQuests && Int("world_quests_near", 1) != 0;
        /// <summary>R-126 phase 2: how near the player (km) a cause is "near".</summary>
        public static float WorldQuestsNearKm => Math.Max(0.5f, Float("world_quests_near_km", 3f));
        /// <summary>R-126 phase 2: one offer at a time, for both passes: after any offer the next waits world_quests_space_minutes of play AND
        /// world_quests_space_hours campaign hours (a rest that skips days gives one, not four); a session's first waits for nothing; near
        /// before far; far or realm causes only into the cap's first two slots; one cause kind at most two standing; the last shell to the
        /// back. Needs world_quests. Proven in vc7 20261125_091805 / _094441: gaps 5.8 min or more, one offer across L2's camp rest. 0 until
        /// world_quests_near ships with it.</summary>
        public static bool WorldQuestsPacing => WorldQuests && Int("world_quests_pacing", 1) != 0;
        public static float WorldQuestsSpaceMinutes => Math.Max(0f, Float("world_quests_space_minutes", 5f));
        public static float WorldQuestsSpaceHours => Math.Max(0f, Float("world_quests_space_hours", 3f));
        /// <summary>R-126 phase 2: "report it": bands the player has been within sight of (the last three days) can be told to a notable near
        /// them; a free notable with a slot gives the job at once (hunt or warn, the player as the one who saw them), otherwise thanks (+1
        /// relation, once a band and place) and the place knows. Needs world_quests. Loaded in vc7 20261125_091805 / _094441 with no error; the
        /// line was never spoken there. 0 until a talk in a run.</summary>
        public static bool WorldQuestsReport => WorldQuests && Int("world_quests_report", 1) != 0;
        /// <summary>R-126 (owner R-126 lane): the first offer's cold code compiled before it is needed (Gameplay/WorldStory/WorldQuestsWarm,
        /// Sim/QuestWarmRules): vc13 R1 20261130_230642 had a 109 ms frame on the session's first offer (70 ms of first-call cost; later offers
        /// no long frame). Methods of the offer's types are JIT-compiled a little a frame (the load hold's budget under the loading screen,
        /// world_quests_warm_ms after), then Compose runs once a cause kind; the hour's offer waits until it is done. Needs world_quests.
        /// Offline: QuestWarmRulesTests. Not yet in a run: 0 until a pair shows the first offer under 100 ms.</summary>
        public static bool WorldQuestsWarm => WorldQuests && Int("world_quests_warm", 0) != 0;
        public static double WorldQuestsWarmMs => Float("world_quests_warm_ms", 2f);
        /// <summary>The claim layer (WORLD_STORY.md section 3, needs world_story): claims, pretenders, civil wars, new realms, a rival lord, by native actions. 0 until story:claims and two story:soak runs pass.</summary>
        public static bool WorldStoryClaims => Int("world_story_claims", 1) != 0;
        /// <summary>What an hour of play is in campaign days (walking pace: 47 real minutes a day is 1.28; rests add), for all the targets below.</summary>
        public static float WorldStoryDaysPerPlayHour => Math.Max(0.1f, Float("world_story_days_per_play_hour", 1.3f));
        /// <summary>No crisis before this hour of play: the world gets to be seen as it is first.</summary>
        public static float WorldStoryEarliestCrisisHours => Math.Max(0f, Float("world_story_earliest_crisis_hours", 4f));
        /// <summary>The first pretender, contested throne or new realm should have come by this hour of play.</summary>
        public static float WorldStoryFirstCrisisHours => Math.Max(1f, Float("world_story_first_crisis_hours", 12f));
        /// <summary>Then one about this many hours of play apart.</summary>
        public static float WorldStoryCrisisGapHours => Math.Max(1f, Float("world_story_crisis_gap_hours", 8f));
        /// <summary>Rulers fallen by wounds, plot or illness, on the whole map, per 100 hours of play; old age and battle are extra.</summary>
        public static float WorldStoryRulerFallsPer100Hours => Math.Max(0f, Float("world_story_ruler_falls_per_100h", 3f));
        /// <summary>How fast a claim ripens a day in a realm under moderate pressure, before the drama clock.</summary>
        public static float WorldStoryRipenPerDay => Math.Max(0f, Float("world_story_ripen_per_day", 4f));
        /// <summary>At most this many claims in open war at once.</summary>
        public static int WorldStoryPretendersMax => Math.Max(0, Int("world_story_pretenders_max", 2));
        /// <summary>With this few realms left, nothing folds them together and a beaten realm isn't merged away.</summary>
        public static int WorldStoryRealmsFloor => Math.Max(1, Int("world_story_realms_floor", 5));
        /// <summary>At most this many realms above the number the campaign started with: at the ceiling no new one is proclaimed, and small ones fold faster.</summary>
        public static int WorldStoryRealmsExtra => Math.Max(0, Int("world_story_realms_extra", 3));
        /// <summary>How far a lord must lean to a claimant to side with them (ClaimSides.Lean).</summary>
        public static float WorldStorySideThreshold => Float("world_story_side_threshold", 12f);
        /// <summary>After this many campaign days a civil war neither side can finish ends in a peace, and the split stands.</summary>
        public static float WorldStoryWarMaxDays => Math.Max(5f, Float("world_story_war_max_days", 42f));
        /// <summary>The rival: a named lord whose rise is told (needs world_story_claims).</summary>
        public static bool WorldStoryRival => Int("world_story_rival", 1) != 0;
        /// <summary>With the render-alloc patch: 1 = the upload's GPU buffers come back down to the frame's need (native
        /// only grows them: after a start-up spike every frame paid for the spike's size), 0 = native's.</summary>
        public static bool RenderAllocShrink => Int("render_alloc_shrink", 1) != 0;
        /// <summary>1 = opening the map pauses the world (default: it keeps running).</summary>
        public static bool MapPause => Int("map_pause", 0) != 0;
        /// <summary>The precise arrow's rotation sign on screen (+1 or -1; the in-game spike settles it).</summary>
        public static int MapArrowSign => Int("map_arrow_sign", 1) < 0 ? -1 : 1;
        /// <summary>Music and ambience in the world (Gameplay/Audio/WorldMusicDirector; WISHLIST_SOCIETY_WAR §11): 0 = off.</summary>
        public static bool WorldMusic => Int("world_music", 1) != 0;
        /// <summary>The smallest fight (men of both sides near the player) with battle music (decision 11.2).</summary>
        public static int MusicBattleMin => Math.Max(0, Int("music_battle_min", 15));
        /// <summary>1 = road music three times sparser than native (decision 11.1: native by default).</summary>
        public static bool MusicSparse => Int("music_sparse", 1) != 0;
        /// <summary>music_end_by_result (D100; owner things-todo-wild, 2026-11-30): a fight's end theme follows its result (the winner
        /// OpenWorldBattles gives the encounter, when the fight ended within 30 s), else no enemy standing near the player (the fleeing
        /// do not count) -- not "nobody within 150 m", which played the defeat sting on 5 of 14 valley wins (survivors running) and the
        /// fanfare on a raid left with 12 bandits standing past 150 m (Gameplay/Logic/MusicEndRules). 0 until a camp raid word logs
        /// "music: the fight is over (victory)" on a win with runners; xUnit MusicEndRulesTests.</summary>
        public static bool MusicEndByResult => Int("music_end_by_result", 1) != 0;
        /// <summary>1 = the native 2D settlement ambient beds by where the player is (towns may keep their own emitters).</summary>
        public static bool AmbientBeds => Int("ambient_beds", 1) != 0;
        /// <summary>The world's free camera and first-person start (Gameplay/Cameras/WorldCameraView; §12): 0 = off.</summary>
        public static bool WorldCamera => Int("world_camera", 1) != 0;
        /// <summary>Native photo mode in the world's escape menu (§12): 0 = off.</summary>
        public static bool PhotoMode => Int("photo_mode", 1) != 0;
        /// <summary>1 = the world starts in first person (decision 12.1: third person by default).</summary>
        public static bool FirstPersonStart => Int("first_person_start", 0) != 0;
        /// <summary>How far the free camera may go from the player, m (decision 12.2).</summary>
        /// <summary>The free camera on or off (Page Up: the torch keeps Home); slow motion while it is free (Page Down).</summary>
        /// <summary>The journal as a list to read (Delete: no native mission, map or panel key uses it).</summary>
        public static string NewsKey => Str("news_key", "Delete");
        public static string FreeCameraKey => Str("free_camera_key", "PageUp");
        public static string FreeCameraSlowKey => Str("free_camera_slow_key", "PageDown");
        public static float FreeCameraRange => Math.Max(20f, Float("free_camera_range", 1500f));
        /// <summary>How far the free camera may fly from the player when it carries the streaming (free_camera_streaming), metres.</summary>
        public static float FreeCameraFarRange => Math.Max(FreeCameraRange, Float("free_camera_far_range", 6000f));
        /// <summary>Alive world (tools/design/ALIVE_WORLD.md, Gameplay/Alive). Roadside encounters (pilgrims, refugees, a
        /// broken wagon, a wounded soldier): 1 = a rider meets something every ~5-8 minutes on a busy road (decision 1's
        /// default), 2 = busy (tests), 0 = off.</summary>
        public static int AliveEncounters => Int("alive_encounters", 1);
        /// <summary>Tavern music (native MusicianGroup) and native board games in the tavern pockets.</summary>
        public static bool AliveTavern => Int("alive_tavern", 1) != 0;
        /// <summary>Fishing at banks and docks, and "Send men fishing" in camp.</summary>
        public static bool AliveFishing => Int("alive_fishing", 1) != 0;
        /// <summary>Odd jobs as native issues (courier, bandit clearing, gate duty, caravan escort) and notice boards.</summary>
        public static bool AliveJobs => Int("alive_jobs", 1) != 0;
        /// <summary>Discoverable places: ruins with lore and caches, shrines, lookouts; marks on the traveller's map.</summary>
        public static bool AlivePlaces => Int("alive_places", 1) != 0;
        /// <summary>Festival contests (archery, a horse race, wrestling bouts) while a town holds a tournament.</summary>
        public static bool AliveContests => Int("alive_contests", 1) != 0;
        /// <summary>Hideout raids: the camp's archers go to its raised spots and its melee men hold the passes until the attackers are close.</summary>
        public static bool HideoutPosts => Int("hideout_posts", 1) != 0;
        /// <summary>With hideout_posts: the posts actually hold. They are handed out from the men taken into the raid's fight (Logic/PostRoll), not from the camp's
        /// list that HideoutPresence.TakeMen empties as the battle starts (every raid in vc7 and vc8 logged "0 melee men hold the passes and 0 archers the raised
        /// spots"); a posted man is not walked off his post by the close-in or the stall rule; and the player himself coming within 15 m releases him, as one
        /// of the attackers does. Owner: things-todo-wild. Proven vc9: on, play:things_camp_posts 20261127_074415 (25 men posted, the raid won in 238 s);
        /// off, play:things_camp 20261127_080808 (0 posted). On since 11-27.</summary>
        public static bool HideoutPostsRoll => Int("hideout_posts_roll", 1) != 0;
        /// <summary>Hideout raids: the camp's own bandit parties near it are recalled and join the defenders when they arrive.</summary>
        public static bool HideoutRecall => Int("hideout_recall", 1) != 0;
        /// <summary>A camp's bandit parties walk in and out of its camp as people, not as fades (Gameplay/Hideouts/HideoutPresence.Handoff.cs): a party coming in hands its walking men to the camp's people, one going out takes its camp people with it as its column.</summary>
        public static bool HideoutHandoffs => Int("hideout_handoffs", 1) != 0;
        /// <summary>Hideout stealth: with the camp half down, loose the signal at its middle to call your men in.</summary>
        public static bool HideoutSignal => Int("hideout_signal", 1) != 0;
        /// <summary>Hideout stealth: a camp cleared by takedowns with no alarm and no hurt is a ghost clear: gold, renown, Roguery XP.</summary>
        public static bool HideoutGhost => Int("hideout_ghost", 1) != 0;
        /// <summary>Hideout stealth: a sentry's alarm starts a 15 s counter (a horn at 5 s) instead of the raid at once; silence the alarmed men in time, or the camp slips away or the fight begins.</summary>
        public static bool HideoutAlarm => Int("hideout_alarm", 1) != 0;
        /// <summary>Contests: wagers pay by odds from the locals' skill against yours, and the horse race wins a horse from the town's horse merchant.</summary>
        public static bool AliveContestsOdds => Int("alive_contests_odds", 1) != 0;
        /// <summary>Written quest lines: three per culture as native issues (search an old ruin, say the words at a shrine, carry goods to a headman), told in the voice of each land.</summary>
        public static bool AliveQuestLines => Int("alive_quest_lines", 1) != 0;
        /// <summary>Quest scroll: a lord's quest carries the red wax seal, a notable's a smaller brown one.</summary>
        public static bool QuestSeals => Int("quest_seals", 1) != 0;
        /// <summary>Quest scroll: quest entries written as notes, with places told by the way and times by the moon (deliver 20 grain to the headman of Ryibelet before the new moon).</summary>
        public static bool QuestScribe => Int("quest_scribe", 1) != 0;
        /// <summary>Tavern: arm-wrestle a patron seated face to face at the board-game table, a strength bar by holding and releasing the attack key in rhythm, a wager, the crowd gathers and the result is news.</summary>
        public static bool AliveTavernArmwrestle => Int("alive_tavern_armwrestle", 1) != 0;
        /// <summary>Contests: a joust on an 80 m lane outside the gate against a local knight, three hits win.</summary>
        public static bool AliveContestsJoust => Int("alive_contests_joust", 1) != 0;
        /// <summary>Horse race: the AI riders' horses get winded like the player's (a long gallop slows them), so pacing matters.</summary>
        public static bool AliveContestsWind => Int("alive_contests_wind", 1) != 0;
        /// <summary>Inns: musicians and a native board game set up outdoors beside an inn when you come near it.</summary>
        public static bool AliveTavernInns => Int("alive_tavern_inns", 1) != 0;
        /// <summary>Gate duty: when the curfew falls during a shift a late traveller begs to be let in; keeping the gate shut counts as a duty done.</summary>
        public static bool AliveJobsGateCurfew => Int("alive_jobs_gate_curfew", 1) != 0;
        /// <summary>Roadside deserters: draw steel on them, a real deserter party at the player and the in-place battle.</summary>
        public static bool AliveRoadsideDesertersFight => Int("alive_roadside_deserters_fight", 1) != 0;
        /// <summary>Native incidents about hunting and a rumour (hunters' paradise, the deer departed, boar in a thicket, mad dog) are staged on the road with the wildlife's deer and boar.</summary>
        public static bool AliveIncidentsMore => Int("alive_incidents_more", 1) != 0;
        /// <summary>Fishing villages: smoking racks, nets, a hut and barrels dress the shore by the water when you come near.</summary>
        public static bool AliveFishingShore => Int("alive_fishing_shore", 1) != 0;
        /// <summary>Contests: winners (the player or a local) become deeds the region hears of.</summary>
        public static bool AliveContestsDeeds => Int("alive_contests_deeds", 1) != 0;
        /// <summary>Contests: held at fixed hours (archery at noon, the race at three, wrestling at six), announced by the town crier and the notice board.</summary>
        public static bool AliveContestsAnnounce => Int("alive_contests_announce", 1) != 0;
        /// <summary>Contests: a wager on yourself (20, 50 or 100) paid double on a win, and a crowd that cheers at start and finish.</summary>
        public static bool AliveContestsBets => Int("alive_contests_bets", 1) != 0;
        /// <summary>Places: ask anyone 'Any old places hereabouts?'</summary>
        public static bool AlivePlacesAsk => Int("alive_places_ask", 1) != 0;
        /// <summary>Places reads the world's own wilderness table by the world's name (LivingWorld.Scene), and an empty list read before the world exists is not kept. 0.1 asked the mission, absent when the quest lines first ask during campaign creation, and cached an empty list for the session: no ruin, shrine or lookout in any new campaign (HOTFIX_0_1_1 row 23). Read at first use: set it on the mode line (set:alive_places_load_fix=1) in a test. Off until play:places_load passes on 1.5.7.</summary>
        public static bool AlivePlacesLoadFix => Int("alive_places_load_fix", 1) != 0;
        /// <summary>Places: lore trails of three to five places ending in a fine weapon.</summary>
        public static bool AlivePlacesTrails => Int("alive_places_trails", 1) != 0;
        /// <summary>Places: caches are richer where bandits roam, and one in five has a map scrap.</summary>
        public static bool AlivePlacesCacheScaling => Int("alive_places_cache_scaling", 1) != 0;
        /// <summary>Places: from a lookout the lords and armies in sight become sightings, and the view raises regional familiarity.</summary>
        public static bool AlivePlacesLookoutFacts => Int("alive_places_lookout_facts", 1) != 0;
        /// <summary>Places: praying at every shrine of one culture is a pilgrimage (renown, Mercy).</summary>
        public static bool AlivePlacesPilgrimage => Int("alive_places_pilgrimage", 1) != 0;
        /// <summary>Places: lore lines read from ModuleData/cwe_lore_strings.xml when a place is found.</summary>
        public static bool AlivePlacesLore => Int("alive_places_lore", 1) != 0;
        /// <summary>Notice boards also at villages; they carry proclamations, wanted notices and contest lists, and reading them tells you the realm's news.</summary>
        public static bool AliveJobsBoardsMore => Int("alive_jobs_boards_more", 1) != 0;
        /// <summary>Audit 1201 item 13, THI-4 (0; owner medieval-research lane; tools/design/NO_MENU_SWEEP.md 3.3): the notice board is
        /// read to the player by someone standing by it (the town's people first, then the gate's guards, within 25 m) as a talk, one
        /// line per sheet, asking takes it down; nobody near, the sheets go to the message log. No popup. Rules Party/BoardTalkRules
        /// (xUnit NoMenuRulesTests). Offline only so far.</summary>
        public static bool BoardTalk => Int("board_talk", 1) != 0;
        /// <summary>The notice board's quest of the week (Alive/QuestLines.cs Weekly): each region's board names one quest line a notable there will give this week, paid a quarter more.</summary>
        public static bool AliveNoticeWeekly => Int("alive_notice_weekly", 1) != 0;
        /// <summary>Bounties: a named outlaw band to break; the leader taken alive pays double.</summary>
        public static bool AliveJobsBounty => Int("alive_jobs_bounty", 1) != 0;
        /// <summary>Gate duty: travellers arrive during the shift to be passed, searched or bribed; leniency is checked at the end.</summary>
        public static bool AliveJobsGateTraffic => Int("alive_jobs_gate_traffic", 1) != 0;
        /// <summary>Bandit-clearing jobs: breaking a hideout near the town completes the job with 200 denars extra.</summary>
        public static bool AliveJobsHideout => Int("alive_jobs_hideout", 1) != 0;
        /// <summary>Escort jobs: bandits are drawn to an escorted caravan, and a saved caravan that was attacked pays half again.</summary>
        public static bool AliveJobsEscortAmbush => Int("alive_jobs_escort_ambush", 1) != 0;
        /// <summary>Courier jobs: some are urgent (double pay, short time); read the letter on the road and the receiver may notice the seal; a lost fight loses the letter.</summary>
        public static bool AliveJobsCourierSeal => Int("alive_jobs_courier_seal", 1) != 0;
        /// <summary>Tavern: the bard sings your deeds as the town has heard them; pay him to spread them.</summary>
        public static bool AliveTavernBard => Int("alive_tavern_bard", 1) != 0;
        /// <summary>R-70 tavern fixes (11-13 audit; HOTFIX row 10's reach): what the tavern itself sets out can be spoken to -- a board game's host we spawned (an inn's, a yard's stand-in) and the
        /// musicians on a room's music points (the bard's "Sing of my deeds" is a musician's line; in Sargot's room the playing ones were ours, with no Talk, so as shipped nobody could reach the bard).
        /// ON (11-15): proven the player's own way by run 20261115_092233 (the combined run O1, word bardsong, PASS): as shipped 0 of the room's 2 musicians offered Talk; with the switch the use key Talks,
        /// "Sing of my deeds" was taken and the bard sang. Players' off line: alive_tavern_fixes=0. Owner things-todo-town.</summary>
        public static bool AliveTavernFixes => Int("alive_tavern_fixes", 1) != 0;
        /// <summary>Tavern: dice with a patron for a stake; cheating may start a brawl.</summary>
        public static bool AliveTavernDice => Int("alive_tavern_dice", 1) != 0;
        /// <summary>Tavern: patrons dance to the musicians with an audience.</summary>
        public static bool AliveTavernDancing => Int("alive_tavern_dancing", 1) != 0;
        /// <summary>Music and board games in lords' halls as well as taverns.</summary>
        public static bool AliveTavernHalls => Int("alive_tavern_halls", 1) != 0;
        /// <summary>Pocket musicians can't take the game down (build 65 crash 2026-11-03): AnimationPoint.SetAgentItemVisibility
        /// skips an agent without an AgentNavigator (TavernLife's are spawned bare; native's own CanAgentUseItem test) and a
        /// null inside it is swallowed; TavernLife fades its agents out even when stopping their point throws, and again
        /// before their pocket is hidden (a hidden pocket's floor has no collision: they fell 590 m and died).</summary>
        public static bool PocketPointGuard => Int("pocket_point_guard", 1) != 0;
        /// <summary>Tavern: patrons crowd round a board game and cheer when it ends.</summary>
        public static bool AliveTavernAudience => Int("alive_tavern_audience", 1) != 0;
        /// <summary>Tavern brawls draw in the patrons' friends and the room clears a ring.</summary>
        public static bool AliveTavernGroupBrawl => Int("alive_tavern_group_brawl", 1) != 0;
        /// <summary>Tavern: a round for the house (the barmaid serves the room, patrons cheer), getting drunk slows you and loosens tongues.</summary>
        public static bool AliveTavernDrink => Int("alive_tavern_drink", 1) != 0;
        /// <summary>Wounded soldier: finish him; a lord's man goes home and his clan leader thinks well of you.</summary>
        public static bool AliveRoadsideWoundedMore => Int("alive_roadside_wounded_more", 1) != 0;
        /// <summary>Escort roadside refugees to their town: they reach it, or you leave them.</summary>
        public static bool AliveRoadsideEscort => Int("alive_roadside_escort", 1) != 0;
        /// <summary>Small deserter bands (4-12) split off a marching army of low morale as campaign parties of the deserters clan.</summary>
        public static bool AliveRoadsideBands => Int("alive_roadside_bands", 1) != 0;
        /// <summary>Roadside funeral procession for a lord or notable who died a day or two ago: stand aside, walk with them, condole.</summary>
        public static bool AliveRoadsideFuneral => Int("alive_roadside_funeral", 1) != 0;
        /// <summary>Roadside duel of two lords at enmity with a ring of onlookers: watch, stop it, second one, challenge the winner.</summary>
        public static bool AliveRoadsideDuel => Int("alive_roadside_duel", 1) != 0;
        /// <summary>Roadside lost child near a village: take it home and a parent runs out to meet you.</summary>
        public static bool AliveRoadsideChild => Int("alive_roadside_child", 1) != 0;
        /// <summary>Roadside deserters: men of a beaten side by the road; hire them, hand them over, ask what they fled.</summary>
        public static bool AliveRoadsideDeserters => Int("alive_roadside_deserters", 1) != 0;
        /// <summary>Companions remark on what you chose at a roadside scene (tending the wounded, buying cheap, robbing).</summary>
        public static bool AliveRoadsideBanter => Int("alive_roadside_banter", 1) != 0;
        /// <summary>Roadside choices become Knowledge facts the people carry on (a stranger helped a carter), and the wounded man's battle is told first-hand.</summary>
        public static bool AliveRoadsideFacts => Int("alive_roadside_facts", 1) != 0;
        /// <summary>Roadside director weights: roads by tier (T1-T2 0.35, T3 0.25), feast days draw pilgrims, a marching army or a big column meets less.</summary>
        public static bool AliveRoadsideWeights => Int("alive_roadside_weights", 1) != 0;

        /// <summary>The engine agent cap this battle size needs: men, their horses (assume up to a quarter mounted) and
        /// room for the player, townsfolk and the parties shown around him.</summary>
        public static int AgentCapNeeded => BattleSize + BattleSize / 4 + 400;

        /// <summary>How an integer or decimal setting's number is kept between reads (per key, until the next
        /// <see cref="Override"/>). 0 = not kept: every read looks the text up and parses it again. 1 = parsed once and
        /// kept in a dictionary under the key's own string object. 2 = parsed once and kept in a flat table under the same
        /// object: the same look-up in a third of the time (one read timed outside the game on the mod's runtime,
        /// 11-10: 73 ns at 0, 20 ns at 1, 6 ns at 2). 3 = as 2, and every read is also checked against the text and
        /// counted per key -- a test mode; the log gets "settings census" lines. Any other value is 1. The value read is
        /// the same in every mode. With 1 the reads still held 1.2 + 0.3 ms of the main thread a frame at 2 x 1000 and
        /// 0.65 ms on open water (battlebody 11-10).</summary>
        public static int SettingsParsedCache => Int("settings_parsed_cache", 1);

        /// <summary>1 = the private-bytes figure in the settlement loader's and the interiors' log lines is read with one
        /// call on our own process (GetProcessMemoryInfo, ~0.001 ms); 0 = by System.Diagnostics.Process as before, which
        /// snapshots every process and thread on the machine first (11.5-16 ms a read, ~300 reads in a ring ride, on the
        /// main thread). The number logged is the same counter: ProcessMem.</summary>
        public static bool ProcessMemFast => Int("process_mem_fast", 1) != 0;
        /// <summary>1 = a streamed unit's arrival line reads private bytes and working set with one GetProcessMemoryInfo call
        /// (ProcessMem.Read), and ReadPoolReuse.Report drops its duplicate pair: the line took two System.Diagnostics.Process
        /// snapshots (~5-6 ms each on the user's PC, 11-16 ms on the test laptop) on the main thread at every arrival (S2;
        /// relay audit 11-12 item 11). On from 11-14 (pair fcA / fcB, runs 20261114_231032 / _232108).</summary>
        public static bool ArrivalMemOneCall => Int("arrival_mem_one_call", 1) != 0;
        /// <summary>1 = ConstructionSites remembers a town and project whose site search failed and does not search again this
        /// mission, and searches with a plain loop (same answer): the failed O(n^2) search cost 11-14 ms every 30 s in Sargot
        /// (S2; relay audit 11-12 item 8). On from 11-14 (pair fcA / fcB, runs 20261114_231032 / _232108).</summary>
        public static bool ConstructionSiteOnce => Int("construction_site_once", 1) != 0;
        /// <summary>1 = the grass stream asks the frame governor with each record's own cost (by its flora manager) instead of
        /// one mean: the one 5-20 ms record of every rebuild then waits for a forced start with the frame to itself (S2; relay
        /// audit 11-12 item 3). On from 11-14 (pair fcA / fcB, runs 20261114_231032 / _232108).</summary>
        public static bool FloraRecordEstimateByLayer => Int("flora_record_estimate_by_layer", 1) != 0;
        /// <summary>1 = Townsfolk's strollers come within 400 m of a settlement and go beyond 600 m, and the opening crowd
        /// fills 3 a tick: a town's whole crowd in one tick at 900 m was a 23-80 ms frame, again at each crossing (S2; relay
        /// audit 11-12 item 6). On from 11-14 (pair fcA / fcB, runs 20261114_231032 / _232108).</summary>
        public static bool TownsfolkNear => Int("townsfolk_near", 1) != 0;
        /// <summary>1 = the alley table (native_alleys_&lt;scene&gt;.tsv, Quests/WorldAlleys) is read and parsed on a worker as the
        /// world starts, not inside the session's first town or village visit frame (run 20261114_220815: Calioc's entry, one
        /// 124 ms frame, "quests: 570 alley areas" logged in it) (S2, R-71). Same table, same answers. On from 11-14 (pair fcA / fcB, runs 20261114_231032 / _232108).</summary>
        public static bool AlleysPreload => Int("alleys_preload", 1) != 0;
        // ---- properties of the things-todo-wild / town branches that main does not have yet (merged 11-15) ----
        /// <summary>The closing-time drunks come out only while the tavern door's step is out of the player's sight (else from a hidden
        /// spot near it, round the corner) and fade only out of sight (at most 10 min): before, they were spawned 1.4 m before a shut door
        /// in view, among the cast, and hidden in view after 400 s (the NPC audit's item 44). Off until a night run passes.</summary>
        public static bool ClosingDrunksUnseen => Int("closing_drunks_unseen", 1) != 0;
        /// <summary>The town's idles (R-94, ambient-talk lane; Gameplay/Alive/TownIdles.cs, rules TownIdleRules.cs, TOWN_IDLES.md): the
        /// visit's people standing about with nothing to do play an idle for who they are, where and the hour -- hands behind the
        /// back, two talking, a joke and a laugh at dusk, a beggar sat on the ground, a guard's arms crossed, a cheer and a Norse
        /// dance in the tavern. Native clips only (Persistent Bannerlord's menu mapping, with their permission). Off until a run
        /// passes play:town_idles; proven offline only (xUnit TownIdleRulesTests).</summary>
        public static bool TownIdles => Int("town_idles", 0) != 0;
        /// <summary>R-144 (animation lane): with town_idles and pb_assets, the town idles also draw Persistent Bannerlord's own
        /// clips (their animations_2.tpac in the companion CalradiaWorldEnginePB, with their permission): guards stand on their
        /// nine guard idles two times in three, beggars sit on the beggar's sitting idle, and an evening rest on the ground may
        /// take their floor sits. A person whose set lacks one plays the native plan instead (TownIdles.PbFellBack). Off until
        /// play:town_idles_pb passes (no run id yet); proven offline only (xUnit TownIdleRulesTests).</summary>
        public static bool TownIdlesPb => Int("town_idles_pb", 0) != 0;
        /// <summary>carry_loads (R-144, animation lane): carriers carry native's own mix of loads with native's walk for each (CarryLoads.cs):
        /// street carriers baskets, hides, cloth, rolled beds and a pumpkin; women carriers too (pots, a pitcher on the head); a workshop's
        /// carrier his trade's goods; the miller keeps his sack. Off: every carrier is a man with the same rolled bed. Spawn time only (no
        /// per-tick cost). A load whose prefab or walk is missing keeps the rolled bed (CarryLoads.FellBack). Off until play:carry_loads
        /// passes (no run id yet); proven offline only (xUnit CarryLoadsTests).</summary>
        public static bool CarryLoads => Int("carry_loads", 0) != 0;
        /// <summary>pass_reactions (R-148, the movement half; animation lane, PassReactions.cs, PASS_REACTIONS.md): people within 15 m react
        /// as the player passes, once a pass: a greeting by the side he passes on, a bow to a noble, stepping out of a rider's lane, a
        /// stare at a drawn blade or fresh blood, flight from an enemy of the realm or a wanted man, a snub, a child running along.
        /// Native clips; their walk is given back after. At most 4 at once; nothing near a fight or past 600 agents. Off until
        /// play:pass_reactions passes (no run id yet); proven offline only (xUnit PassReactionRulesTests).</summary>
        public static bool PassReactions => Int("pass_reactions", 1) != 0;
        /// <summary>player_greet (R-148): a key (player_greet_key, default N; rebindable in Options > Keys) greets the nearest person in
        /// front: a tap kindly (native's greeting gesture), a hold of 0.6 s roughly (a threatening point); they answer by the pass
        /// rules, and ambient-talk says the line (PassReactions.PlayerGreeted). Off until play:player_greet passes.</summary>
        public static bool PlayerGreet => Int("player_greet", 1) != 0;
        public static string PlayerGreetKey => Str("player_greet_key", "N");
        /// <summary>evening_life (D161, animation lane; Alive/EveningLife.cs, EveningRules.cs, tools/design/EVENING_LIFE.md): from 17 h until
        /// dark the visited town goes home a few at a time (75% of the common townsfolk by 20 h): out of sight at once, in sight one every
        /// 4 s through a house door; one in three first walks to a neighbour and the two talk (native act_talk_to / act_listen, AliveBusy)
        /// before both go; one in three workers off the fields (WorkLife.KnockedOff, R-140) walks home. Before it 87% of the people seen at
        /// 19 h stood idle (run 20261202_101623). Off until play:evening passes (no run id yet; xUnit EveningRulesTests).</summary>
        public static bool EveningLife => Int("evening_life", 1) != 0;
        /// <summary>action_sounds (D108, R-94 ambient-talk lane): the key actions make a sound, all native events. An ambush
        /// springs with the bandits' shout; a tavern brawl starts with the room's cheer and the keeper's yell, and the crowd
        /// roars while it lasts; searching a body rustles (and clinks for a purse); reading the notice board turns a page, and
        /// taking a notice down sounds the quest chime. Gameplay/Audio/ActionSounds.cs. Off until a run passes play:action_sounds.</summary>
        public static bool ActionSounds => Int("action_sounds", 1) != 0;
        /// <summary>A house bought or rented has its servant (and so its chest, bed and letters, which are her lines) at once: without it
        /// she is added only when the house's location is next filled, so the player walks into an empty house. Off by default.</summary>
        public static bool HouseServantAtOnce => Int("house_servant_at_once", 1) != 0;
        /// <summary>VALLEY_RPG_PLAN.md item 2 (things-todo-town, 11-24; Gameplay/Alive/ValleyLeads, Logic/PlaceRumours): a patron's "Heard anything worth hearing?" in a
        /// tavern also names real places of S5's land table (the inn by Wayhyll, Usanc's windmill, a lonely stretch, an empty holding), the way there in a
        /// countryman's words from the town, and the place pencilled on the map. Without it a patron tells only the town's news. Off until things_tavern's rumour
        /// step passes with it on in the valley.</summary>
        public static bool TavernPlaceRumours => Int("tavern_place_rumours", 1) != 0;
        /// <summary>VALLEY_RPG_PLAN.md item 1 (things-todo-town, 11-24): the notice board names how far and which way each notice's giver lives, and carries up to three
        /// sheets about places of the land (somewhere to stay, a mill, a smith, a cross, a lonely stretch): choosing a sheet pencils its place on the map, as
        /// choosing a notice does its giver's. Without it the board says only whom to ask for. Off until things_jobs reads a board with it on in the valley.</summary>
        public static bool BoardPlaces => Int("board_places", 1) != 0;
        /// <summary>board_valley_jobs (D085; owner things-todo-wild, 2026-11-30): on a window world a notice board posts only the native
        /// jobs whose every named place (the settlements, heroes and parties their issue holds, Alive/IssuePlaces) lies on the world's
        /// land (Logic/JobReachRules), and says how many it holds back ("... ask for work beyond the valley's roads"). Native jobs
        /// offered in a notable's talk are unchanged. Whole-map worlds post all. 0 until play:things_board on the valley shows no
        /// posted job naming a place off the land; xUnit JobReachRulesTests.</summary>
        public static bool BoardValleyJobs => Int("board_valley_jobs", 1) != 0;
        /// <summary>The valley's playable window, "x0,y0,x1,y1" in the land table's metres (Sargot's valley on rm89: 1046,2115,5283,7467): tavern_place_rumours and board_places
        /// name only places inside it. S5's table covers the whole map, a window build only its valley; "" = the table's own header comment "# window=...", else the whole table.</summary>
        public static string ValleyWindow => Str("valley_window", "");
        /// <summary>rumour_pins_once (D088; owner things-todo-wild, 2026-11-30): what the patrons have told is read from the pins on the
        /// player's map (saved with the campaign, Logic/PinRules), not from this session's memory, so after a relaunch they tell new
        /// places first and after loading an earlier save they skip only what that save heard; and no second pin is pencilled within
        /// 25 m of one ("Already on your map: ..."). 0 until play:things_town's rumour step shows no second pin; xUnit PinRulesTests.</summary>
        public static bool RumourPinsOnce => Int("rumour_pins_once", 1) != 0;
        /// <summary>The triumph's ranks not yet on the avenue stand back along its first leg, the carts too, so it forms as a column; before,
        /// every slot behind the head clamped onto one 5 m line at the gate and the carts were stacked in one place (the NPC audit's item
        /// 67). Off until a triumph run passes.</summary>
        public static bool TriumphFormBehind => Int("triumph_form_behind", 1) != 0;
        /// <summary>Market-day carts come from a hidden spot within 110 m (else as before), get a walk-in time-out from the distance, and
        /// are placed every frame on a smoothed heading, trailing through turns (the NPC audit's item 45). Off until a market-day run
        /// passes.</summary>
        public static bool MarketCartsSteady => Int("market_carts_steady", 1) != 0;
        /// <summary>A pocket arena's crowd stand-ins ('audience' meshes, crowd_*) are hidden, as a ring arena's are: native dresses them as
        /// agents, we don't, so they stood as rows of plain white figures (586 in arena_vlandia_a; the NPC audit's item 34). Off until
        /// an arena run at a pocket town shows the stands.</summary>
        public static bool ArenaHideStandins => Int("arena_hide_standins", 1) != 0;
        /// <summary>Bands lie in wait ahead of the player (Ambushes.FindLurkAhead): a site within 3.5 km ahead (2.2 before O4) of him, a band that can walk to cover with 25 s to spare before he gets there at a canter. 0: as in 0.1 (lured at 900 m, a band up to 400 m off: at 1.6 m/s it is still walking when a rider passes). Off until play:things_ambush passes.</summary>
        public static bool AmbushLureAhead => Int("ambush_lure_ahead", 1) != 0;
        /// <summary>R-125 / R-59: AmbushSites takes the window's origin off the road graph's map metres, as RoadNetwork does (without it a window
        /// build's sites lie 11-16 km off, run 20261122_175255). Nothing in the shipped world, whose origin is (0, 0). Off until a window ride
        /// shows its sites by the roads.</summary>
        public static bool AmbushSitesFrame => Int("ambush_sites_frame", 1) != 0;
        /// <summary>The fishing strike reads the use action by its binding (game key 13, keyboard or pad), as Gathering does; 0.1 read the keyboard's F only, so a pad player could not land a fish. Off until play:things_gather's pad strike passes.</summary>
        public static bool AliveFishingStrikeKey => Int("alive_fishing_strike_key", 1) != 0;
        /// <summary>R-137 (things-todo-wild, 2026-11-29): the chopping block. Native's lumberjack work spot (sp_npc_villager_lumberjack: the
        /// act_npc_villager_lumberjack loop, lumberjack_axe in hand) with native's log bd_log_and_axe and a wood heap, placed unseen by village
        /// yards (within 300 m) and beside the player's camp; "[F] Split firewood" there: a blow sound and wood chips each blow, ten blows a
        /// bundle, a village pays 2-5 denars a bundle (four a day), in camp +1 morale a bundle (three a day); six bundles and the arms are spent
        /// for two hours. Gameplay/Alive/WoodChop.cs, rules WoodChopRules (WoodChopRulesTests). Built, not run: off. Proof: play:things_woodchop.</summary>
        public static bool AliveWoodchop => Int("alive_woodchop", 0) != 0;
        /// <summary>R-137: the point of the native lumberjack clip (0-1) counted as the axe meeting the wood, one blow a loop. Tuned from the
        /// first run's shots.</summary>
        public static float AliveWoodchopHitAt => Math.Max(0.02f, Math.Min(0.98f, Float("alive_woodchop_hit_at", 0.55f)));
        /// <summary>R-137 (vc14 item 16; owner: the R-137 lane): woodchop's and felling's blows counted from the axe hand's downswings
        /// (skeleton bone, WoodChopRules.SwingTracker, unit-tested), not one blow a pass of the clip. With R-144's player clip the pass
        /// is ~80 s (vc13 run 20261130_223601: 6 blows in 480 s, 1 in 120 s). A hand that does not move in 4 s falls back to the clip
        /// rule. Proof: play:things_woodchop,fell_tree (both pin it on) in vc14.</summary>
        public static bool AliveChopHandBlows => Int("alive_chop_hand_blows", 0) != 0;
        /// <summary>R-137 (things-todo-wild, 2026-11-29; TREE_FELLING_STUDY.md): felling the mod's own cell trees (FloraTrees, with
        /// flora_cells_trees_native). On foot facing one within 2.6 m: "[F] Fell the tree" at native's lumberjack spot, 8-24 blows of its
        /// axe loop by the tree's height, then a scripted fall of a copy of the tree's mesh (no body) to the ground's pitch, native crack,
        /// thud and dust, a beech stump left. The record leaves its flora manager (FellCellTree) and the felled set keeps it out as the
        /// cell streams back; saved (cwe_felled, 300 at most), grown back after 84 days. Painter trees are never offered. Gameplay/Alive/
        /// Felling.cs, FloraTreesFelling.cs; rules FellingRules (FellingRulesTests). Built, not run: off. Proof: play:fell_tree.</summary>
        public static bool TreeFelling => Int("tree_felling", 1) != 0;
        /// <summary>R-142 (2026-11-29; tools/design/LASTING_MARKS.md): the lasting-marks layer. A saved ledger of events (cwe_land_marks:
        /// raids, and the day the layer began) and the land plan's furlongs; the pieces below read it. Alone it only keeps the ledger.
        /// Gameplay/Alive/LandMarks.cs; rules LandMarksRules (LandMarksRulesTests). Built offline, not run: off. Proof: play:land_marks.</summary>
        public static bool LandMarks => Int("land_marks", 1) != 0;
        /// <summary>R-142 with land_marks: each corn furlong's strips follow S5's land plan (land_work_&lt;scene&gt;.tsv) instead of the
        /// season: green after its sowing, ripe before its reapers come, cut strip by strip while they reap, stubble after (CropCalendar).
        /// Needs crop_calendar. Off: the season's stage for every strip, as before.</summary>
        public static bool LandMarksFields => Int("land_marks_fields", 1) != 0;
        /// <summary>R-142 with land_marks(_fields): a raid on a village while its corn stands leaves its furlongs burned (bare strips,
        /// charred) until each is next ploughed or sown. Off: raids leave the fields as the plan has them.</summary>
        public static bool LandMarksBurned => Int("land_marks_burned", 1) != 0;
        /// <summary>R-142 with land_marks: PB's charcoal kiln at each charcoal burners' camp, stacked, burning and opened in a 12-day
        /// round (cold in winter and while the village is looted). Needs the CalradiaWorldEnginePB companion (pb_charcoal_kiln).</summary>
        public static bool LandMarksKilns => Int("land_marks_kilns", 1) != 0;
        /// <summary>R-142 with land_marks: PB's mine face at each mine (full, then spent for a week while a new face is driven) and
        /// spoil heaps at mines and quarries, one more every 12 worked days, six at most. The iron, coal, gold and silver faces need
        /// the CalradiaWorldEnginePB companion and its pack0; without it only the spoil grows.</summary>
        public static bool LandMarksMines => Int("land_marks_mines", 1) != 0;
        /// <summary>R-142 with tree_felling: a felled tree's stump stands alone for 21 days, then a native sprout grows beside it (0.35
        /// to full size) until the tree is back at 84 days. Placed and grown only out of sight.</summary>
        public static bool FellingSaplings => Int("felling_saplings", 1) != 0;
        /// <summary>R-144 (animation lane): the player gets native's lumberjack swing at WoodChop's and Felling's spots. Native maps the
        /// clip only in as_human_hideout_bandit, so the player's set had no swing and both features stopped at "You can't get a swing
        /// going here". Our act_cwe_player_lumberjack (ModuleData: native's anim_npc_villager_lumberjack in as_human_warrior,
        /// which native's as_human_female_warrior is based on) is put on the spot's loop while the player uses it (Gameplay/Animation/PlayerAxe.cs); native's
        /// action otherwise. Off until play:woodchop / play:fell_tree log "the native loop on the player: yes" with it (no run id yet).</summary>
        public static bool AnimPlayerAxe => Int("anim_player_axe", 1) != 0;
        /// <summary>R-144: a felled tree falls as a trunk hinged at its stump: a held lean, then gravity's pull growing with the angle
        /// (FellingFall.cs, the rod-on-a-hinge equation, tested offline), instead of the even u-squared sweep. Taller trees take longer;
        /// the crack plays at the hinge, the crash at the ground as before. Off until play:fell_tree passes with it (no run id yet).</summary>
        public static bool AnimFellPhysics => Int("anim_fell_physics", 1) != 0;
        /// <summary>Roadside walkers with a town to reach (refugees) go on over junctions towards it (Happenings.GoOnToward), and an escort stuck at a road's end with no way on ends after 20 s. 0.1 clamped them to their first road piece: an escort never arrived and blocked every other roadside scene while it lasted. Off until play:roadside's escort step passes.</summary>
        public static bool AliveRoadsideEscortWalk => Int("alive_roadside_escort_walk", 1) != 0;
        /// <summary>The hunters stalk their game (Hunters.StalkTick): the party waits beyond the game's senses with the hounds at heel, one man goes in low and shoots from just outside the game's sight of a crouching man. 0: as shipped in 0.1 (all run at the game; 15 beasts in 466 hunts). 2: the shot is a native arrow in the air. With it the player is also told of a hunt that comes within 110 m (who they are, that they can be asked). Off until play:things_joinhunt passes.</summary>
        public static int AliveHuntersStalk => Int("alive_hunters_stalk", 2);
        /// <summary>Terrain ambushes between parties (tools/design/LOOT_AND_AMBUSH.md 2; Gameplay/Ambush/PartyAmbushes.cs): 1 = bandit bands lie
        /// in wait at road banks, defiles and blind bends for caravans and villagers they outmatch, and spring when the quarry passes;
        /// 2 also lets calculating lords at war lie in wait for enemy lords' hosts (two at once at most; Logic/AmbushRules; built, unrun). Needs ambushes. Off until play:things_watchambush passes (and _off fails).</summary>
        public static int AmbushParties => Int("ambush_parties", 1);
        /// <summary>Each piece of the field's native loot on a man who wore it (tools/design/LOOT_AND_AMBUSH.md level 1): the sword on
        /// the swordsman, the mail on the man in mail; native's amount and money unchanged. 0 = as in 0.1 (round-robin by value).
        /// 2 = the KCD2 way: each dead man carries all he wore, mostly worn; native's pieces stand only for the knocked-out (several times 0.1's loot).
        /// Needs physical_loot. Level 1 ON since 2026-11-16 (play:things_loot PASS in run 20261116_155849); level 2 by play:things_loot2 (not yet proven).</summary>
        public static int LootBodies => Int("loot_bodies", 1);
        /// <summary>A playtest-snapshot key the chronicle book uses (Insert) is left to the book while the world story is on; End still
        /// takes the snapshot. Off by default.</summary>
        public static bool SnapKeysFree => Int("snap_keys_free", 0) != 0;
        /// <summary>The playtest snapshot's request file (tools/snap.ps1) is looked for on a pool thread, not by the main thread every
        /// half second (FilePoll; R-121 D054, light-4). Run 20261123_103533 had a 697 ms frame, 673 of it that File.Exists, with no
        /// snapshot taken. 0 while it is being proven: offline tests only.</summary>
        public static bool SnapPollWorker => Int("snap_poll_worker", 1) != 0;
        /// <summary>Quest lines: a "search the ruin" stage counts a search made while the ruin's cache is still empty (searched within the
        /// ten days before, the stage could not be finished), and a searched ruin says so on screen. Off by default.</summary>
        public static bool AliveQuestLinesFetchAgain => Int("alive_quest_lines_fetch_again", 1) != 0;
        /// <summary>A quest line's "clear" stage counts the bandit bands near home as the fight with them begins, as well as those its
        /// end still lists (the larger): run 20261113_064420 beat three Sea Raiders bands outside Charas and counted none. Off until a
        /// questlines run passes with it.</summary>
        public static bool AliveQuestLinesClearAtStart => Int("alive_quest_lines_clear_at_start", 1) != 0;
        /// <summary>The joust's player and knight on two of ArenaPocket's hostile teams (as FistFights): the knight had no team, so
        /// native AI had no foe to strike at, and the player's lance hits went through Law.Crime as an assault seen by the crowd (the
        /// relay's audit, things_to_do row 54). Off until a things_joust run passes.</summary>
        public static bool AliveContestsJoustTeams => Int("alive_contests_joust_teams", 1) != 0;
        /// <summary>The horse race tells the rider each flag he passes, his place, and where the next lies; and there is no race on foot
        /// (the stake back, as the joust). Before, a passed flag went to the log only (the relay's audit, things_to_do row 52). Off until a
        /// race run passes.</summary>
        public static bool AliveContestsRaceFlags => Int("alive_contests_race_flags", 1) != 0;
        /// <summary>R-125 (tools/design/LIVING_LAND.md section 4): the tellers of things to do (finds, herbs, fishing, work sites, places, inns) ask
        /// Alive/MeetingDirector first: a gap between two tellings, never a kind straight after itself, a quieter night. 0 = as before. Off until a
        /// ride run counts a meeting every 60-90 s with it (ride_meetings.py).</summary>
        public static bool MeetingsDirector => Int("meetings_director", 1) != 0;
        /// <summary>R-147 roadside moments (tools/design/ROADSIDE_MOMENTS.md; owner things-todo-wild): the roadside director (Happenings) keeps one
        /// moment staged on the road ahead, a moment every 60-120 s of riding by day (Logic/MomentRules: a riding clock, no scene twice in an hour,
        /// no kind within 8 minutes, least recent first), built only out of sight, and adds the new kinds. 0 = the director as before (its 360 s
        /// cooldown and 0.35 a kilometre). Off while built; proof: things:moments (an unforced R1 ride) and its pair at 0.</summary>
        public static bool RoadsideMoments => Int("roadside_moments", 0) != 0;
        /// <summary>R-125 (tools/design/LIVING_LAND.md section 11): events at the places the land simulation says exist (land_places_&lt;scene&gt;.tsv,
        /// ModuleData/cwe_land_events.xml): a lonely stretch, a cross where somebody died, a wayside house with custom. 0 = the places are only
        /// what the builder made of them. Nothing in a world without the table but a real robbery's own place. Proven on rm89e1 with S5's run 7: runs 20261123_001141,
        /// 20261123_010957, 20261123_020632 (things_land PASS, eleven events unforced). ON in the valley build (the relay, 2026-11-23); 0 in shipping.</summary>
        public static bool LandMeetings => Int("land_meetings", 1) != 0;
        /// <summary>R-125: where the world has the land simulation's places, the wayside's own finds (put by the road to fill a gap) are not laid: the user,
        /// 2026-11-22, nothing by a quota. 0 = both. ON in the valley build on the relay's word (2026-11-23); no run with it yet (the road ride is its first). 0 in shipping.</summary>
        public static bool LandFindsFromState => Int("land_finds_from_state", 1) != 0;
        /// <summary>R-125: bands lie in wait at the lonely stretches the land simulation says robbing pays on (AmbushSites), not at any bank or bend.
        /// Nothing in a world without the table. With it, native's own battles at a stretch are ambushes there (StretchAmbushes). Runs 20261123_001141, _010957, _020632
        /// (the sites), pair 20261123_022522 / _023004 / _023444. ON in the valley build (the relay, 2026-11-23); 0 in shipping.</summary>
        public static bool AmbushLurks => Int("ambush_lurks", 1) != 0;
        /// <summary>R-125: with ambush_lurks, a band patrols a lonely stretch within native's patrol radius of its hideout for a cause (its traffic; Logic/LandPatrol),
        /// never every band. 0 = native's own patrol round the hideout. Pair PASSED: 20261123_022522 off, _023004 on, _023444 off (whole map 102 / 92 / 81 battles, at
        /// stretches 3 / 5 / 2). ON in the valley build (the relay, 2026-11-23); 0 in shipping.</summary>
        public static bool AmbushLurksPatrol => Int("ambush_lurks_patrol", 1) != 0;
        /// <summary>R-88 (tools/design/ROADSIDE_INNS.md): a rider is told of an inn, relay post or trading post up to 250 m ahead, on his look, with a clear line (Gameplay/Wilderness/InnTelling.cs). ON since 2026-11-16 (play:things_inn_on PASS in run 20261116_155849).</summary>
        public static bool AliveInnTold => Int("alive_inn_told", 1) != 0;
        /// <summary>R-88: an inn's yard: tables and chairs, a hitching rail and trough, torches at night, three more patrons (WildernessLife.Show). ON since 2026-11-16 (run 20261116_155849).</summary>
        public static bool AliveInnYard => Int("alive_inn_yard", 1) != 0;
        /// <summary>D061 (2026-11-25): a relay post's and an inn yard's hitching rail is native's fence_a, not horse_barrier_a (a street-end stone block that
        /// stands as a pale ~2 m boulder by every roadside alehouse; WildernessLife.Hitch). Off, unproven: the alehouse camera in the next build.</summary>
        public static bool WildHitchFence => Int("wild_hitch_fence", 1) != 0;
        /// <summary>R-88 (the user, 2026-11-14): a hot meal at the innkeeper, +1 morale and the day's rest bonus (WildDialogue). ON since 2026-11-16 (run 20261116_155849).</summary>
        public static bool AliveInnMeal => Int("alive_inn_meal", 1) != 0;
        /// <summary>R-88: caravans and lords' hosts that pass an inn stop in its yard, by day for an hour, at night to sleep over (Gameplay/Wilderness/InnTravellers; rules in Logic/InnRules). Off, unproven: no run yet.</summary>
        public static bool AliveInnTravellers => Int("alive_inn_travellers", 1) != 0;
        /// <summary>Contests are also held on a town's feast day (one day a season by its culture), not only while it holds a native
        /// tournament: the herald on the field, the board's and the arrival message's word of it. Off by default.</summary>
        public static bool AliveContestsFeast => Int("alive_contests_feast", 1) != 0;
        /// <summary>VALLEY_RPG_PLAN.md (things-todo-town, 11-24): contests are also held on a town's weekly market day (Festivals.IsMarketDay: each town keeps one weekday),
        /// not only while it holds a native tournament or on a feast day: Sargot has the archery, the horse race and the wrestling one day in seven, whatever native's
        /// tournament calendar says. The herald, the board's word of it and the arrival message follow HeldAt as they do for a feast. Off until things_feast passes with it.</summary>
        public static bool AliveContestsMarket => Int("alive_contests_market", 1) != 0;
        /// <summary>The festival archery is shot at native's tournament targets (pots on stands, each a DestructableComponent), scored
        /// as they break: the boards set out without it take no hit (run 20261112_234423), so the player always scores 0. Off by default.</summary>
        public static bool AliveContestsPots => Int("alive_contests_pots", 1) != 0;
        /// <summary>The pots are aimed at and scored from the middle of their physics box, not their origin (most likely the pot's foot, where it stands on its post): ten arrows aimed at the
        /// foot flew the aimed line through it and on 7 m past without touching a pot (runs 20261125_020713 and 20261125_021319: "0 hits, 0 pots broken", the arrows' own heights
        /// within 4 cm of a drag-free arc). Also puts the pots' body, flags and a ray from the archer's eye to the foot and to the middle in the log. Needs alive_contests_pots.
        /// 0 until things_feast scores hits with it (vc7).</summary>
        public static bool AliveContestsPotCentre => Int("alive_contests_pot_centre", 1) != 0;
        /// <summary>A room inside our own inn assets (R-88, tools/design/ROADSIDE_INNS.md "Rooms inside the valley's inns"; owner things-todo-town): within
        /// 150 m of an inn whose model has a design in ModuleData/cwe_inn_rooms.tsv (the coaching inn; the alehouse lp_alehouse_4), its room is set out
        /// inside the house (lining, plank floor over the highest ground, native furniture, the navmesh of a shipped prefab imported at the mission's start),
        /// the door is entered with the step through (sound, fade), and the inn's keeper, maid, musician and patrons stand and sit inside; the
        /// tavern's board, music and contest chairs go in with them. 0 until play:things_innroom passes (not run yet).</summary>
        public static bool InnRooms => Int("inn_rooms", 1) != 0;
        /// <summary>An arrow of the player's whose path passes through a contest pot's physics box breaks it (native DestructableComponent.TriggerOnHit) and is
        /// scored as before: the engine's own collision never reached the runtime-made pots (vc7 run 20261125_095515: a ray from the eye through a pot's middle met
        /// nothing; ten arrows flew through the pots with no hit, aimed at the foot in vc6 and at the middle in vc7). Each tick while the archery runs: one step
        /// per arrow against each pot's box (Logic/PotAimRules.SegmentHitsBox). Needs alive_contests_pots. 0 until things_feast scores with it (owner things-todo-town).</summary>
        public static bool AliveContestsPathHits => Int("alive_contests_path_hits", 1) != 0;
        /// <summary>The contest pots made at run time are set Stationary, as native sets every destruction state it instantiates at run time
        /// (DestructableComponent: Instantiate then SetMobility(Stationary)); the pot prefab's own child keeps mobility="1" (Dynamic) from its prefab, and the engine's
        /// missiles and rays never met it (vc7 run 20261125_095515). With it the arrow should meet the pot the native way: the pot breaks, the arrow stops or passes
        /// as its material says, and the impact event scores it; alive_contests_path_hits stays the fallback. 0 until things_feast shows native hits (owner things-todo-town).</summary>
        public static bool AliveContestsPotStationary => Int("alive_contests_pot_stationary", 1) != 0;
        /// <summary>An unarmed fist fight's AI fighters set on it as native's MissionFightHandler.ForceAgentForFight does (the navigator's AlarmedBehaviorGroup with
        /// FightBehavior scripted, no calming down), and taken off again when it ends: alarmed on a hostile team they never threw a punch (vc8 run 20261126_212939:
        /// 0 blows on the player in 60 s). Batch 3 (L3 20261127_081859, Sargot's tavern room) still had none: native's FightBehavior ran, but three of the four
        /// on the patron's side never came near (indoors only the yard's drinkers were stood up) and the one in reach only blocked. So with it the AI fighters also
        /// get up from their chairs or points, only men on the ring's floor join (TavernExtras.GatherSides), and each fighter's seat, nearest approach, swings
        /// and guards are logged at the end. Batch 4 (vc10 20261127_164407): two got up and fought (47 guards, 8 swings) but none of the 8 reached the player:
        /// up from a bench they stood off the room's navmesh, where the engine's AI cannot step in, and the crowd's watchdog put one at her spot 18 m off.
        /// So with it a fighter off the navmesh also steps onto the nearest of it on his floor (within 2.4 m), the crowd's watchdogs leave fighters alone,
        /// and the log names each one's navmesh and the blows of his that reached. 0 until things_tavern's "they hit back" passes with it (owner things-todo-town).</summary>
        public static bool FistFightsAiFight => Int("fist_fights_ai_fight", 0) != 0;
        /// <summary>The release's cut lever for the indoor brawl: inside a tavern no brawl starts (the insult line is not offered; a cheat caught at
        /// dice loses his stake and no fight follows) while fist_fights_ai_fight is 0, because there the townsfolk never landed a blow (batches 1-4,
        /// Sargot's tavern room, last vc10 20261127_164407). The yard's brawl is not touched. A test or diagnostic lever for 0.2, not a feature: set
        /// to 1 only if 0.2 ships inn rooms before things_tavern passes (owner things-todo-town).</summary>
        public static bool TavernBrawlRoomCut => Int("tavern_brawl_room_cut", 0) != 0;
        /// <summary>A town's notice board that has no contests of its own names the nearest town that holds them (within 20 km), with
        /// the way there. Off by default.</summary>
        public static bool AliveContestsFarNotice => Int("alive_contests_far_notice", 1) != 0;
        /// <summary>The contest field keeps hours (07-20 h) and is pitched and struck out of the player's sight; the crowd's cheer ends
        /// after 6 s; race riders come 25 m off (not on the herald's spot), wrestlers outside the crowd's ring and out of sight where
        /// possible; at the end both walk off and fade once out of sight, the crowd staying (the NPC audit's item 43). Off until
        /// things_contest passes with it.</summary>
        public static bool AliveContestsFieldHours => Int("alive_contests_field_hours", 1) != 0;
        /// <summary>Places seen from the road (Places.Sight): a ruin or lookout within 170 m, a shrine within 110 m, that stands in this world, the way the player looks and with a clear line, is pointed out and pencilled on the map. On since play:things_places passed in the valley (vc7 run 20261125_091805: a shrine told at 102 m, a lookout at 169 m, both found and used); things_places_off is the off arm.</summary>
        public static bool AlivePlacesSaddle => Int("alive_places_saddle", 1) != 0;
        /// <summary>The land's lookouts (R-125, the valley RPG brief 2026-11-24): the summits a road passes, read from land_lookouts_&lt;scene&gt;.tsv (tools/design/things_to_do/lookouts_table.py, from the world's own heights, nothing placed by hand)
        /// become lookout places, pointed out to a rider who passes and found at the top, where the country round is sketched on his map; a cairn of native stones is raised on each while the player is within 320 m. Read when Places first loads, so set it at launch. Without the file nothing changes.
        /// Owner: things-todo-wild. On since play:things_places found one in a valley run (vc7 run 20261125_091805: 9 read, 0 problems, a cairn of 4 heaps raised, told at 169 m, found, 2 places sketched; the vc6 run 20261125_005648 had found none because the table held no lookout).</summary>
        public static bool AlivePlacesLandLookouts => Int("alive_places_land_lookouts", 1) != 0;
        /// <summary>At a lookout's top, the land's own places he can see are sketched on his map too (R-125, Logic/LookoutView). These are the inns,
        /// alehouses, hamlets, mills and windmills within 1.5 km whose roofs or sails the sight map's ray reaches from the summit: the nearest of each
        /// kind, then the nearest others, at most six. They are told in one line ("an inn to the east, two hamlets to the north...") and drawn
        /// pencilled on the map. Before, only the wilderness table's shrines, ruins and lookouts were, and the valley has 24, so a summit's 1.5 km held
        /// two at most, already known (batch 4 vc10 run 20261127_155651: "from the lookout: 0 more places sketched", lk_2). Owner: things-todo-wild.
        /// Off until play:things_places passes with it (offline: 3 to 12 seen from each of vc10's nine lookouts).</summary>
        public static bool AlivePlacesLookoutLand => Int("alive_places_lookout_land", 1) != 0;
        /// <summary>A courier job, once taken, tracks the receiver's town, so the map's quest ring shows where the letter goes (the relay's
        /// audit, things_to_do row 11). Off until a things_jobs run shows the ring.</summary>
        public static bool AliveJobsCourierRing => Int("alive_jobs_courier_ring", 1) != 0;
        /// <summary>Native's kneel_down_1 (a 17 s cutscene clip that walks the man 4.4 m in from behind his place) is started at 0.355,
        /// his foot at his place, by every caller (executions, prayer, incidents, the evening service, town events, the triumph, a
        /// yielding man, the household); the execution's loop chained once he is down (0.50). The NPC audit's item 42. Off until an
        /// execution or prayer run shows the kneeler at his place.</summary>
        public static bool AnimKneelFrom => Int("anim_kneel_from", 1) != 0;
        /// <summary>Gate duty's travellers come up from out of the player's sight, the turned-back and shut-out ones walk off up the
        /// road (not into the town), each fades only once out of sight (at most 2 min), and at the shift's end they walk off rather than
        /// vanish (the NPC audit's item 41). Off until things_gate passes with it.</summary>
        public static bool AliveJobsGateTrafficUnseen => Int("alive_jobs_gate_traffic_unseen", 1) != 0;
        /// <summary>Gate duty's post, a town's notice board and the contest field go by the world's own gate (native_settlements),
        /// not the campaign's GatePosition (112 m outside Sargot's real gate in the shipped world). Off by default.</summary>
        public static bool AliveRealGate => Int("alive_real_gate", 1) != 0;
        /// <summary>Your hall's household (steward, captain, chaplain, scribe) stands before its shut door (interiors_closed), as the
        /// hall's heroes do; without it their lines can't be had where the hall is shut. Off by default.</summary>
        public static bool HallHouseholdOutside => Int("hall_household_outside", 1) != 0;
        /// <summary>Gate duty on offer: a town's artisan offers the shift whether or not bandits roam near (without it only when no
        /// band is within 5 km, which is next to never, so the shift and its travellers were not met). Off by default.</summary>
        public static bool AliveJobsGateShare => Int("alive_jobs_gate_share", 1) != 0;
        /// <summary>The tavern's yard (TavernLife.SetupDrinkers): with the tavern door shut (interiors_closed) a drinkers' table stands
        /// before it, and what a patron offers in the room (a drink, a rumour, dice, arm-wrestling, the insult and its fist fight),
        /// the barmaid's round and the bard work out there. Without it none of those can be reached in a town whose tavern is
        /// shut. Off by default.</summary>
        public static bool AliveTavernYard => Int("alive_tavern_yard", 1) != 0;
        /// <summary>A roadside inn's yard (TavernLife.SetupInn) is open to the tavern's features -- drink, dice, rumour, bard, arm-wrestling, the
        /// brawl -- through the same seam as a shut tavern's yard: PlayerAtTavern within the yard, TavernTown the inn's town, the two tagged chairs
        /// the contest seats, the patrons handed in with TavernLife.AdoptInnPatrons (R-88, the wild lane). Off until an inn run passes.</summary>
        public static bool AliveTavernInnExtras => Int("alive_tavern_inn_extras", 1) != 0;
        /// <summary>A fist fighter gone while still standing (faded with a room the player left, or walked off) breaks the fight up
        /// instead of counting as beaten: run 20261113_071417's tavern brawl was "won" (+1 renown) by crossing the door. Off until a
        /// brawl run passes with it.</summary>
        public static bool FistFightsGoneBreakUp => Int("fist_fights_gone_break_up", 1) != 0;
        /// <summary>TESTS ONLY, never in a profile: the bard's 0.1 throw (KeyNotFoundException for a deed with no verses) back, for the
        /// hotfix's repro arm. Off by default.</summary>
        public static bool AliveTavernBardRepro => Int("alive_tavern_bard_repro", 0) != 0;

        /// <summary>Numbers already parsed, by the key's own string object: every caller passes a literal, and the literals
        /// of one assembly are one object each, so the look-up needs no text hash. Another string with the same text
        /// only costs its own parse. Replaced whole (never edited) whenever the texts change; readers on any thread.</summary>
        private sealed class Parsed
        {
            public const int Most = 8192;
            public readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool Ok, int N)> Ints =
                new System.Collections.Concurrent.ConcurrentDictionary<string, (bool Ok, int N)>(SameString.Instance);
            public readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool Ok, float F)> Floats =
                new System.Collections.Concurrent.ConcurrentDictionary<string, (bool Ok, float F)>(SameString.Instance);
        }

        private sealed class SameString : IEqualityComparer<string>
        {
            public static readonly SameString Instance = new SameString();
            public bool Equals(string a, string b) => ReferenceEquals(a, b);
            public int GetHashCode(string s) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s);
        }

        private static volatile Parsed _parsed;

        /// <summary>The same numbers in a flat table (settings_parsed_cache=2): the slot comes from the key object's own
        /// hash, the next slots are tried in turn, and a slot's key is written last, so a reader that finds the key finds
        /// its number. Slots are only ever filled (under the table's lock), never changed or emptied; the table is
        /// replaced whole whenever the texts change. 626 integer and 147 decimal keys are read in the code (11-10), so a
        /// table is at most a sixth full; a key that finds no slot is simply parsed at each read.</summary>
        private sealed class Flat<T> where T : struct
        {
            public struct Slot
            {
                public string Key;
                public T V;
                public bool Ok;
            }

            public const int Size = 4096, Mask = Size - 1, Most = 2048, Probes = 16;
            public readonly Slot[] Slots = new Slot[Size];
            public int Count;

            // settings_parsed_cache=3 only: reads per slot since the last census line, and the totals.
            public readonly int[] Reads;
            public readonly string What;
            public long Total, Differ, Unkept, SinceTicks;

            public Flat(string what, bool census)
            {
                What = what;
                if (census) Reads = new int[Size];
                SinceTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            }

            /// <summary>The number for this key goes into the first free slot of its run, unless another thread put it
            /// there first. False = no room (the table's limit, or sixteen taken slots in a row).</summary>
            public bool Keep(string key, T v, bool ok)
            {
                lock (this)
                {
                    if (Count >= Most) return false;
                    int i = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key) & Mask;
                    for (int probes = 0; probes < Probes; probes++)
                    {
                        string k = Slots[i].Key;
                        if (ReferenceEquals(k, key)) return true;
                        if (k == null)
                        {
                            Slots[i].V = v;
                            Slots[i].Ok = ok;
                            System.Threading.Volatile.Write(ref Slots[i].Key, key);
                            Count++;
                            return true;
                        }
                        i = (i + 1) & Mask;
                    }
                    return false;
                }
            }

            /// <summary>Census (mode 3): one read counted -- in its slot, or as not kept (slot -1) -- and a log line
            /// every 2^24 reads.</summary>
            public void Tally(int slot, bool differs, string key)
            {
                if (slot >= 0) System.Threading.Interlocked.Increment(ref Reads[slot]);
                else System.Threading.Interlocked.Increment(ref Unkept);
                if (differs && System.Threading.Interlocked.Increment(ref Differ) <= 20)
                    Log.Info($"settings census: the kept {What} for {key} is NOT what its text gives");
                if ((System.Threading.Interlocked.Increment(ref Total) & ((1L << 24) - 1)) == 0) Report("");
            }

            /// <summary>Census (mode 3): the reads since the last line, the keys read most, and the running totals.</summary>
            public void Report(string why)
            {
                if (Reads == null) return;
                var read = new List<KeyValuePair<string, int>>();
                long sum = 0;
                for (int i = 0; i < Size; i++)
                {
                    int n = System.Threading.Interlocked.Exchange(ref Reads[i], 0);
                    string k = Slots[i].Key;
                    if (n <= 0 || k == null) continue;
                    sum += n;
                    read.Add(new KeyValuePair<string, int>(k, n));
                }
                if (sum == 0) return;
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                double seconds = (now - System.Threading.Interlocked.Exchange(ref SinceTicks, now)) / (double)System.Diagnostics.Stopwatch.Frequency;
                read.Sort((a, b) => b.Value.CompareTo(a.Value));
                var top = new List<string>();
                for (int i = 0; i < read.Count && i < 24; i++) top.Add($"{read[i].Key} x{read[i].Value}");
                Log.Info($"settings census ({What} settings{why}): {sum} reads of {read.Count} keys in {seconds:F1} s; so far " +
                         $"{System.Threading.Interlocked.Read(ref Total)} reads, {System.Threading.Interlocked.Read(ref Differ)} not what the text gives, " +
                         $"{System.Threading.Interlocked.Read(ref Unkept)} of keys not kept, {Count} keys kept; most read: {string.Join(", ", top)}");
            }
        }

        private static volatile Flat<int> _flatInts;
        private static volatile Flat<float> _flatFloats;
        private static int _keptMode = int.MinValue;

        /// <summary>After the texts changed (the load, an override): the kept numbers go, and the switch is read afresh
        /// from the text itself.</summary>
        private static void ResetParsed()
        {
            Flat<int> wasInts = _flatInts;
            Flat<float> wasFloats = _flatFloats;
            _parsed = null;
            _flatInts = null;
            _flatFloats = null;
            int mode = SettingsParsedCache;
            if (mode == 2 || mode >= 3)
            {
                _flatFloats = new Flat<float>("decimal", mode >= 3);
                _flatInts = new Flat<int>("integer", mode >= 3);
            }
            else if (mode != 0) _parsed = new Parsed();
            wasInts?.Report(", table replaced");
            wasFloats?.Report(", table replaced");
            if (mode == _keptMode) return;
            _keptMode = mode;
            Log.Info("battle settings: numbers " + (mode == 0 ? "parsed from the text at every read"
                : mode == 2 ? "kept in the flat table"
                : mode >= 3 ? "kept in the flat table, every read checked against the text and counted (test mode)"
                : "kept in the dictionary") + $" (settings_parsed_cache={mode})");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int IntFirst(Flat<int> f, string key, int fallback)
        {
            int m = 0;
            bool ok = _values.TryGetValue(key, out string s) && int.TryParse(s, out m);
            if (!f.Keep(key, m, ok) && f.Reads != null) f.Tally(-1, false, key);
            return ok ? m : fallback;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void IntChecked(Flat<int> f, int slot, string key, int kept, int fallback)
        {
            int text = _values.TryGetValue(key, out string v) && int.TryParse(v, out int n) ? n : fallback;
            f.Tally(slot, text != kept, key);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static float FloatFirst(Flat<float> f, string key, float fallback)
        {
            float g = 0f;
            bool ok = _values.TryGetValue(key, out string s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out g);
            if (!f.Keep(key, g, ok) && f.Reads != null) f.Tally(-1, false, key);
            return ok ? g : fallback;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void FloatChecked(Flat<float> f, int slot, string key, float kept, float fallback)
        {
            float text = _values.TryGetValue(key, out string v) && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float g) ? g : fallback;
            f.Tally(slot, !text.Equals(kept), key);
        }

        /// <summary>Tests: a value for this run only (the file is not touched).</summary>
        public static void Override(string key, string value)
        {
            Load();
            if (value == null) _values.Remove(key);
            else _values[key] = value;
            ResetParsed();
        }

        /// <summary>Tests: the value in force (null = unset), to put back after an <see cref="Override"/>.</summary>
        public static string Raw(string key)
        {
            Load();
            return _values.TryGetValue(key, out string v) ? v : null;
        }

        private static int Int(string key, int fallback)
        {
            Load();
            Flat<int> flat = _flatInts;
            if (flat != null)
            {
                Flat<int>.Slot[] slots = flat.Slots;
                int i = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key) & Flat<int>.Mask;
                for (int probes = 0; probes < Flat<int>.Probes; probes++)
                {
                    string k = System.Threading.Volatile.Read(ref slots[i].Key);
                    if (ReferenceEquals(k, key))
                    {
                        int have = slots[i].Ok ? slots[i].V : fallback;
                        if (flat.Reads != null) IntChecked(flat, i, key, have, fallback);
                        return have;
                    }
                    if (k == null) break;
                    i = (i + 1) & Flat<int>.Mask;
                }
                return IntFirst(flat, key, fallback);
            }
            Parsed p = _parsed;
            if (p != null)
            {
                if (!p.Ints.TryGetValue(key, out (bool Ok, int N) kept))
                {
                    kept = _values.TryGetValue(key, out string s) && int.TryParse(s, out int m) ? (true, m) : (false, 0);
                    if (p.Ints.Count < Parsed.Most) p.Ints[key] = kept;
                }
                return kept.Ok ? kept.N : fallback;
            }
            return _values.TryGetValue(key, out string v) && int.TryParse(v, out int n) ? n : fallback;
        }

        private static string Str(string key, string fallback)
        {
            Load();
            return _values.TryGetValue(key, out string v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;
        }

        private static string Text(string key, string fallback)
        {
            Load();
            return _values.TryGetValue(key, out string v) && v.Trim().Length > 0 ? v.Trim() : fallback;
        }

        private static float Float(string key, float fallback)
        {
            Load();
            Flat<float> flat = _flatFloats;
            if (flat != null)
            {
                Flat<float>.Slot[] slots = flat.Slots;
                int i = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key) & Flat<float>.Mask;
                for (int probes = 0; probes < Flat<float>.Probes; probes++)
                {
                    string k = System.Threading.Volatile.Read(ref slots[i].Key);
                    if (ReferenceEquals(k, key))
                    {
                        float have = slots[i].Ok ? slots[i].V : fallback;
                        if (flat.Reads != null) FloatChecked(flat, i, key, have, fallback);
                        return have;
                    }
                    if (k == null) break;
                    i = (i + 1) & Flat<float>.Mask;
                }
                return FloatFirst(flat, key, fallback);
            }
            Parsed p = _parsed;
            if (p != null)
            {
                if (!p.Floats.TryGetValue(key, out (bool Ok, float F) kept))
                {
                    kept = _values.TryGetValue(key, out string s) && float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float g) ? (true, g) : (false, 0f);
                    if (p.Floats.Count < Parsed.Most) p.Floats[key] = kept;
                }
                return kept.Ok ? kept.F : fallback;
            }
            return _values.TryGetValue(key, out string v) && float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : fallback;
        }

        /// <summary>The shipping profile (battle_settings.shipping.txt, built into the DLL): every key's decided value. It is
        /// the base layer -- battle_settings.txt overrides it key by key; a missing file gets <see cref="Template"/>, a note
        /// with no switches (never a copy of the profile: see Load). A key in
        /// neither falls back to the accessor's own default (the two agree; the profile check in tools/ keeps them so).</summary>
        public const string ProfileResource = "battle_settings.shipping.txt";

        /// <summary>The profile's text, or null when the DLL carries none.</summary>
        public static string ProfileText()
        {
            using (Stream s = typeof(BattleSettings).Assembly.GetManifestResourceStream(ProfileResource))
            {
                if (s == null) return null;
                using (var r = new StreamReader(s)) return r.ReadToEnd();
            }
        }

        /// <summary>What a missing battle_settings.txt is created as: comments only, so it overrides nothing.</summary>
        internal const string Template =
            "# Open World Bannerlord: your own switches go in this file, one per line, as  name=value\r\n" +
            "# (the README names them). Example:  voice_lines=0\r\n" +
            "# Lines that start with # are ignored. Restart the game after a change. Remove a line to get the built-in value back.\r\n";

        private static IEnumerable<KeyValuePair<string, string>> Pairs(IEnumerable<string> lines)
        {
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (line.StartsWith("#") || eq <= 0) continue;
                yield return new KeyValuePair<string, string>(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
            }
        }

        private static void Load()
        {
            if (_values != null) return;
            _values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var profile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string text = ProfileText();
                if (text != null)
                {
                    foreach (KeyValuePair<string, string> kv in Pairs(text.Split('\n'))) profile[kv.Key] = _values[kv.Key] = kv.Value;
                }
                string path = Path.Combine(ModulePaths.Own, "battle_settings.txt");
                // A missing file gets a note, never a copy of the profile (the 1.5.7 release, 11-14): a copy is read back as the
                // player's own choices at every later start, so after an update extracted over the old folder it would pin all
                // the switches at the old version's values. A failed write (a read-only folder) changes nothing.
                if (!File.Exists(path) && text != null)
                {
                    try { File.WriteAllText(path, Template); } catch (Exception) { }
                }
                var overrides = new List<string>();
                if (File.Exists(path))
                {
                    foreach (KeyValuePair<string, string> kv in Pairs(File.ReadAllLines(path)))
                    {
                        _values[kv.Key] = kv.Value;
                        if (!profile.TryGetValue(kv.Key, out string want)) overrides.Add($"{kv.Key}={kv.Value} (not in the profile)");
                        else if (!string.Equals(want, kv.Value, StringComparison.OrdinalIgnoreCase)) overrides.Add($"{kv.Key}={kv.Value} (profile {want})");
                    }
                }
                Log.Info(text == null ? "battle settings: NO shipping profile in the DLL -- the accessors' defaults and battle_settings.txt only"
                    : $"battle settings: shipping profile ({profile.Count} keys) with {overrides.Count} overrides from battle_settings.txt" +
                      (overrides.Count > 0 ? ": " + string.Join(", ", overrides) : ""));
            }
            catch (Exception ex)
            {
                Log.Info($"battle settings: {ex.GetType().Name}: {ex.Message}; defaults used");
            }
            ResetParsed();
        }
    }
}
