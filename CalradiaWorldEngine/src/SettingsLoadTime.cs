using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Settings read while the module loads (OnSubModuleLoad and what it calls: NativePatcher, the engine patches, the Harmony
    /// patches' Apply). A test's "set:key=value" lands later, on the first application tick (AutoTest.Tick), so for these keys it
    /// changes nothing, or only one way: an off arm "set:key=0" ran with the switch still on and said nothing (S5, 14-11 18:5x).
    /// AutoTest asks <see cref="VoidReason"/> for every set: word and writes the "VOID: ..." line to the log and the run's result.
    /// <para>Kept true by tools/tests (SettingsLoadTimeTests): every key read in code reached from the load roots must be here or in
    /// <see cref="SetWorksAtRunTime"/>, and a <see cref="Kind.Fixed"/> key must be read nowhere after load (reports excepted).</para>
    /// <para>No switch: test output only.</para>
    /// </summary>
    internal static class SettingsLoadTime
    {
        internal enum Kind
        {
            /// <summary>Read only at load (native bytes, a Harmony patch put in or not, a value copied once): set: changes nothing.</summary>
            Fixed,
            /// <summary>Put in at load when on; AutoTest puts it in late when set: turns it on. Turning it off by set: changes nothing.</summary>
            OnLate,
            /// <summary>Put in at load only when on; the patched code reads the key on each call. set: can turn it off, not on.</summary>
            OffPerCall,
            /// <summary>Fixed at load for players, switchable in a test run (the coordinator, 11-15): the patch is put in at load
            /// when the key is on OR AutoTest.Enabled (autotest.txt present at load), and the patched code reads the key on each
            /// call. In a test run set: (or a word's Pin) turns it on or off; in a player's game at 0 nothing is patched. Never VOID:
            /// a set: word only exists in a test run, where the patch went in at load.</summary>
            TestPrepared,
        }

        internal sealed class Entry
        {
            public readonly Kind Kind;
            public readonly string Where;
            public Entry(Kind kind, string where) { Kind = kind; Where = where; }
        }

        private static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;

        /// <summary>The load-time keys, with where they are read (SettingsLoadTimeTests checks the list against the source).</summary>
        internal static readonly Dictionary<string, Entry> List = new Dictionary<string, Entry>(Keys)
        {
            // native bytes and engine patches (SubModule.OnSubModuleLoad, NativePatcher.ApplyConfigured)
            ["battle_engine_patches"] = new Entry(Kind.Fixed, "the engine patches' Apply (AStarCap, NavmeshImport, terrain palettes / masks, flora palettes)"),
            ["battle_fidelity_trades"] = new Entry(Kind.Fixed, "XmlPoolPatch.Apply"),
            ["xml_pool_mb"] = new Entry(Kind.Fixed, "XmlPoolPatch.Apply (the pool size immediates, in native bytes)"),
            ["physics_arena_mb"] = new Entry(Kind.Fixed, "PhysicsArenaPatch.Apply from XmlPoolPatch.Apply (native bytes)"),
            ["scene_list_pool_mb"] = new Entry(Kind.Fixed, "PhysicsArenaPatch.Apply from XmlPoolPatch.Apply (native bytes)"),
            ["combat_directions_block"] = new Entry(Kind.Fixed, "NativePatcher.ApplyConfigured (native bytes)"),
            ["combat_directions_exact"] = new Entry(Kind.Fixed, "NativePatcher.ApplyConfigured (the block angle, in native bytes)"),
            ["combat_directions_native"] = new Entry(Kind.Fixed, "NativePatcher.ApplyConfigured (native bytes)"),
            ["crash_probe"] = new Entry(Kind.Fixed, "CrashProbe.Install"),
            ["envmap_far"] = new Entry(Kind.Fixed, "EnvmapPatch.Apply"),
            ["flora_palettes"] = new Entry(Kind.Fixed, "FloraPalettes.Apply, TerrainFloraMasks.Apply"),
            ["flora_wind_fixed"] = new Entry(Kind.Fixed, "WindRenderPatch.Apply"),
            ["grass_far_distance"] = new Entry(Kind.Fixed, "FloraPatch.Apply"),
            ["path_search_cap"] = new Entry(Kind.Fixed, "AStarCapPatch.Apply"),
            ["pb_gun_company"] = new Entry(Kind.OffPerCall, "PbArms.Apply (the tavern mercenary patch; its prefix reads the key per call)"),
            ["render_alloc_keep_pages"] = new Entry(Kind.Fixed, "RenderAllocPatch.Apply"),
            ["render_alloc_shift"] = new Entry(Kind.Fixed, "RenderAllocPatch.Apply"),
            ["render_alloc_shrink"] = new Entry(Kind.Fixed, "RenderAllocPatch.Apply"),
            ["shadow_scratch_kb"] = new Entry(Kind.Fixed, "ShadowScratchPatch.Apply"),
            ["terrain_lod_stride"] = new Entry(Kind.Fixed, "NodeCapPatch.Apply"),
            ["terrain_lod_fine_scale"] = new Entry(Kind.Fixed, "TerrainLodScalePatch.Apply"),
            ["battle_power_side_guard"] = new Entry(Kind.Fixed, "TeamPowerGuard.Apply"),   // D165: Harmony prefixes put on at load
            ["water_field_counters"] = new Entry(Kind.Fixed, "WaterFieldPatch.Apply (a native data word)"),
            ["water_field_surf_filter"] = new Entry(Kind.Fixed, "WaterFieldPatch.Apply (a native data word)"),
            ["water_field_ships_dry_sea"] = new Entry(Kind.Fixed, "WaterFieldPatch.Apply (a native data word)"),
            ["water_field_query"] = new Entry(Kind.OnLate, "NativePatcher.ApplyConfigured -> WaterFieldPatch.Apply (its caves stay in); AutoTest.Tick applies it late"),
            ["ship_level_patch"] = new Entry(Kind.OnLate, "NativePatcher.ApplyConfigured -> ShipLevelPatch.Apply; AutoTest.Tick applies it late"),
            ["physx_uncached_sets"] = new Entry(Kind.OnLate, "SubModule -> PhysxShapeSets.Apply; AutoTest.Tick applies it late (at the menu, before any world)"),
            ["dry_land_query"] = new Entry(Kind.OnLate, "NativePatcher.ApplyConfigured -> ShipLevelPatch.Apply; AutoTest.Tick applies it late"),
            ["terrain_season_shaders"] = new Entry(Kind.OnLate, "SubModule -> TerrainSeasonShaders.Apply (native bytes, the cave stays in); AutoTest.Tick applies it late (R-97)"),
            // Harmony patches put in or not at load (GameplayHost.ApplyPatches), and values copied once there
            ["dead_agent_guard"] = new Entry(Kind.Fixed, "DeadAgentGuard.Apply"),
            ["decree_quests"] = new Entry(Kind.Fixed, "GameplayPatches.Apply"),
            ["naval_portage_launch"] = new Entry(Kind.Fixed, "PortagePatches.Apply"),
            ["naval_portage_speed"] = new Entry(Kind.Fixed, "PortagePatches.Apply"),
            ["naval_portage_tracks"] = new Entry(Kind.Fixed, "PortagePatches.Apply"),
            ["phase4_build"] = new Entry(Kind.Fixed, "KingdomBuild.Apply (Enabled copied once)"),
            ["phase4_fixes"] = new Entry(Kind.Fixed, "KingdomLayer.Apply, KingdomBuild.Apply (Enabled copied once)"),
            ["quest_scenes"] = new Entry(Kind.Fixed, "QuestScenes.Apply"),
            ["mod_scenes_in_place"] = new Entry(Kind.Fixed, "ModScenes.Apply"),
            ["worker_marshal"] = new Entry(Kind.Fixed, "WorkerMarshal.Install"),
            ["defer_anim_patches"] = new Entry(Kind.Fixed, "DeferredPatches.AtLoad: the agent / animation patch groups at load or after the game's initialisation (HOTFIX row 51)"),
            ["worker_tripwire"] = new Entry(Kind.Fixed, "WorkerTripwire.Install"),
            ["pad_keys"] = new Entry(Kind.Fixed, "CweMapKeys (the key context, registered before the first tick)"),
            ["quicksave_key"] = new Entry(Kind.Fixed, "CweMapKeys (the quick save's key, registered with the key context before the first tick)"),
            ["march_pace_key"] = new Entry(Kind.Fixed, "CweMapKeys (the march pace key, registered with the key context before the first tick)"),
            ["player_greet_key"] = new Entry(Kind.Fixed, "CweMapKeys (the greeting key, registered with the key context before the first tick)"),
            ["minimap_key"] = new Entry(Kind.Fixed, "CweMapKeys (the minimap key, R-162, registered with the key context before the first tick)"),
            ["widen_search_fast"] = new Entry(Kind.OnLate, "WidenSearchFast.Apply (the prefix reads only level >= 2); AutoTest.Tick applies it late"),
            ["formation_recache_once"] = new Entry(Kind.OnLate, "FormationRecache.Apply (its tick patch stays in); AutoTest.Tick applies it late"),
            ["atmo_cultures"] = new Entry(Kind.OffPerCall, "CultureAtmospheres.Apply; AtmosphereDirector checks it per mission"),
            ["family_popups"] = new Entry(Kind.OffPerCall, "KingdomLayer.Apply; FamilyPopups.Enabled per call"),
            ["light_switcher"] = new Entry(Kind.OffPerCall, "LightSwitcher.Patch; per mission"),
            ["main_party_moving"] = new Entry(Kind.OffPerCall, "GameplayHost.ApplyPatches; MainPartyMoving.AfterStart"),
            ["manual_save"] = new Entry(Kind.OffPerCall, "SaveMenu.Apply; QuickSaveKey per tick"),
            ["quest_menu_bridges"] = new Entry(Kind.OffPerCall, "QuestScenes.Apply; QuestMenuBridges.Enabled per call"),
            ["system_guard"] = new Entry(Kind.OffPerCall, "SystemGuard.Apply / Start; the tick filters per call"),
            ["wield_index_guard"] = new Entry(Kind.OffPerCall, "WieldIndexGuard.Apply; CombatMechanics per tick"),
            ["line_of_sight_ai"] = new Entry(Kind.TestPrepared, "SightAi.Apply (when on or in a test run); SightAi.On per mission tick"),
            ["battle_power_side_guard"] = new Entry(Kind.TestPrepared, "TeamPowerGuard.Apply (when on or in a test run); both prefixes read it per call (D165)"),
        };

        /// <summary>Keys read at load whose set: still works both ways, each with why. Not VOID.</summary>
        internal static readonly Dictionary<string, string> SetWorksAtRunTime = new Dictionary<string, string>(Keys)
        {
            ["charge_line_fast"] = "put in late by AutoTest; its patches take native's path at level 0, read on each call",
            ["frame_change_fast"] = "put in late by AutoTest; FramePrefix takes native's path at level 0, read on each call",
            ["battle_choices"] = "BattleChoices reads it each mission tick (only its line in the keys list is fixed at load)",
            ["horse_call"] = "HorseCall reads it about once a second (only its line in the keys list is fixed at load: a set: to 1 calls with the raw horse_call_key, no Options entry)",
            ["horse_call_key"] = "HorseCall reads the raw key whenever the key context has no horse call entry (a set: of horse_call after registration); the Options entry is fixed at load",
            ["march_paces"] = "MarchPacesLogic and the speed postfix read it each tick (only the player's pace key, CweMapKeys, is fixed at load: a set: to 1 gives the AI its paces but no key)",
            ["player_greet"] = "PassReactions reads it each mission tick (only the greeting key, CweMapKeys, is fixed at load: a set: to 1 gives the answers to PassReactions.Greet but no key)",
            ["minimap"] = "MinimapView reads it each frame (only its key line in the keys list is fixed at load: a set: to 1 shows the minimap, toggled by the raw minimap_key only if registered)",
            ["terrain_ring"] = "TerrainPaletteTest only names it in a log line at load; TerrainRing reads it per mission",
            ["crash_trail"] = "CrashProbe.TrailExtras runs at start-up and again at the first open-world mission, when a set: word is in force; CrashTrail.Step reads it on each call",
        };

        /// <summary>The line to log for "set:key=asked" when the loaded value was <paramref name="loaded"/>, or null when set: works.</summary>
        internal static string VoidReason(string key, string loaded, string asked)
        {
            if (key == null || !List.TryGetValue(key, out Entry e) || !IsVoid(e.Kind, loaded, asked)) return null;
            string how = e.Kind == Kind.OnLate ? "; only turning it on is applied late" : e.Kind == Kind.OffPerCall ? "; only turning it off is read per call" : "";
            return $"VOID: {key} is applied at load; set: cannot change it (loaded {loaded ?? "(unset)"}, asked {asked ?? "(unset)"}{how}). " +
                   "Give the run a battle_settings.txt line instead (-RunFiles).";
        }

        /// <summary>Whether a set: from <paramref name="loaded"/> to <paramref name="asked"/> changes nothing for a key of this kind.</summary>
        internal static bool IsVoid(Kind kind, string loaded, string asked)
        {
            if (Same(loaded, asked)) return false;
            bool wasOn = On(loaded), wantOn = On(asked);
            switch (kind)
            {
                case Kind.Fixed: return true;
                case Kind.OnLate: return wasOn && !wantOn;      // on, or another level: applied late
                case Kind.OffPerCall: return !wasOn && wantOn;  // off, or another level: read per call
                default: return false;                          // TestPrepared: patched at load in every test run, read per call
            }
        }

        private static bool Same(string a, string b)
        {
            a = a?.Trim(); b = b?.Trim();
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) return x.Equals(y);
            return string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
        }

        private static bool On(string v)
        {
            v = v?.Trim();
            if (string.IsNullOrEmpty(v)) return false;
            return !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || d != 0;
        }
    }
}
