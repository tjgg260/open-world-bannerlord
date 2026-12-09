using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-163 brief B5 (switch mod_scenes_in_place; design tools/design/MOD_SCENES_IN_PLACE.md): a mod's duel, tournament, prisoner scene
    /// or alley fight happens where the player is, not in a second scene behind a load screen. This is the game-free part: which
    /// opener goes to which in-place version, how a caller is told from the game's and ours, the triage of the 31 mods whose code opens
    /// or touches a scene (open_world_fit.tsv, "opens its own scene"), and the verdict on a scene a mod opens with MissionState.OpenNew
    /// (the one opener no in-place version covers). Tested by xUnit (ModSceneRulesTests).
    /// </summary>
    public static class ModSceneRules
    {
        /// <summary>Where a mod's scene ends up in our world.</summary>
        public enum Route
        {
            /// <summary>An existing patch holds the opener in place (the arena ring, the street, the hall, the settlement itself).</summary>
            InPlace,
            /// <summary>No mission is opened here: a native encounter or menu that our battle gate already runs in place.</summary>
            NativeEncounter,
            /// <summary>A tournament: the native tournament classes run in the arena (ring or pocket); the mod's patches on them act.</summary>
            Tournament,
            /// <summary>The mod only patches a sandbox logic our world mission does not run, or runs as the native game does: nothing to route.</summary>
            Inert,
            /// <summary>Nothing in place covers it: a second scene opens over the world (logged with the mod's name). A known gap.</summary>
            Gap,
        }

        /// <summary>The in-place version of each CampaignMission opener (the holder is the class that takes it). An opener not named
        /// is the guard's (QuestScenes.GuardPrefix): logged and let through.</summary>
        public static readonly Dictionary<string, KeyValuePair<Route, string>> Openers =
            new Dictionary<string, KeyValuePair<Route, string>>(StringComparer.Ordinal)
        {
            ["OpenArenaStartMission"] = Pair(Route.InPlace, "ArenaPatches -> ArenaPractice (the town's ring)"),
            ["OpenArenaDuelMission"] = Pair(Route.InPlace, "QuestScenes.DuelPrefix -> PocketDuel (the town's arena)"),
            ["OpenAlleyFightMission"] = Pair(Route.InPlace, "QuestScenes.AlleyFightPrefix -> WorldAlleys (the alley, on the spot)"),
            ["OpenIndoorMission"] = Pair(Route.InPlace, "QuestScenes.LocationOpenerPrefix (the interior is entered)"),
            ["OpenTownCenterMission"] = Pair(Route.InPlace, "QuestScenes.LocationOpenerPrefix (the player is in the town)"),
            ["OpenVillageMission"] = Pair(Route.InPlace, "QuestScenes.LocationOpenerPrefix (the player is in the village)"),
            ["OpenCastleCourtyardMission"] = Pair(Route.InPlace, "QuestScenes.LocationOpenerPrefix (the player is in the castle)"),
            ["OpenConversationMission"] = Pair(Route.InPlace, "GameplayPatches.OpenConversationMissionPrefix -> OpenWorldConversations (the talk where he stands)"),
            ["OpenBattleMission"] = Pair(Route.InPlace, "QuestScenes.BattleScenePrefix -> OpenWorldBattles.TakeFight"),
            ["OpenBattleMissionWhileEnteringSettlement"] = Pair(Route.InPlace, "QuestScenes.EnteringSettlementPrefix"),
            ["OpenCombatMissionWithDialogue"] = Pair(Route.InPlace, "QuestScenes.CombatWithDialoguePrefix"),
            ["OpenPrisonBreakMission"] = Pair(Route.InPlace, "QuestScenes.PrisonBreakPrefix -> WorldPrisonBreak (the dungeon pocket)"),
            ["OpenSiegeMissionWithDeployment"] = Pair(Route.InPlace, "SiegePatches -> CampaignAssault"),
            ["OpenSiegeLordsHallFightMission"] = Pair(Route.InPlace, "SiegePatches -> LordsHallFight"),
        };

        private static KeyValuePair<Route, string> Pair(Route r, string where) => new KeyValuePair<Route, string>(r, where);

        /// <summary>The route of a CampaignMission opener by name: its in-place version, or Gap for one nothing holds.</summary>
        public static Route ForOpener(string opener, out string where)
        {
            if (opener != null && Openers.TryGetValue(opener, out var p)) { where = p.Value; return p.Key; }
            where = "none: the guard logs it and the scene opens over the world";
            return Route.Gap;
        }

        /// <summary>Who an assembly belongs to: "game" (TaleWorlds, SandBox, StoryMode, NavalDLC, mscorlib...), "ours", or "mod".</summary>
        public static string CallerKind(string assemblyName)
        {
            string n = assemblyName ?? "";
            if (n.StartsWith("CalradiaWorldEngine", StringComparison.OrdinalIgnoreCase)) return "ours";
            if (n.StartsWith("TaleWorlds.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("SandBox", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("StoryMode", StringComparison.OrdinalIgnoreCase) || n.StartsWith("NavalDLC", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("System", StringComparison.OrdinalIgnoreCase) || n.StartsWith("mscorlib", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("Mono.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("0Harmony", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("MonoMod", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Bannerlord.Harmony", StringComparison.OrdinalIgnoreCase) ||
                n.StartsWith("Bannerlord.ButterLib", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Bannerlord.UIExtenderEx", StringComparison.OrdinalIgnoreCase)) return "game";
            return n.Length == 0 ? "game" : "mod";
        }

        /// <summary>What to do with a MissionState.OpenNew call. "Pass" (not ours to judge: off, outside the open world, the game's or our
        /// own call, or a second call while we stand in a scene we opened), "LetThrough" (a mod's own scene over the world: logged as a gap).</summary>
        public static string OpenNewVerdict(bool switchOn, bool inOpenWorld, string callerKind, bool insideOurOpen)
        {
            if (!switchOn || !inOpenWorld || insideOurOpen) return "Pass";
            return callerKind == "mod" ? "LetThrough" : "Pass";
        }

        /// <summary>One row of the triage: a mod, how its code reaches a scene, and where that goes.</summary>
        public readonly struct ModRow
        {
            public readonly string Id, Mechanism, Note;
            public readonly Route Route;
            public ModRow(string id, Route route, string mechanism, string note) { Id = id; Route = route; Mechanism = mechanism; Note = note; }
        }

        /// <summary>The 31 mods of open_world_fit.tsv whose why holds "opens its own scene" (read from their DLLs, 12-06 scan). Ids are the
        /// tsv's first column. Detail and the gaps: tools/design/MOD_SCENES_IN_PLACE.md.</summary>
        public static readonly ModRow[] Mods =
        {
            // 1. the mod calls a CampaignMission opener: the opener's in-place version takes it
            new ModRow("BellumCivile", Route.InPlace, "OpenConversationMission", "its scripted talk is held where the lord stands"),
            new ModRow("ProvenSteel", Route.InPlace, "OpenConversationMission", "its trainer's talk"),
            new ModRow("LipottyTroops", Route.InPlace, "OpenConversationMission", "squire and contract talks"),
            new ModRow("ServeAsSoldier", Route.InPlace, "OpenAlleyFightMission", "its camp brawl is fought on the spot; with no visit to fight in (no location) it opens over the world"),
            new ModRow("FaithsOfCalradia", Route.InPlace, "OpenAlleyFightMission", "a heresy brawl, as above"),
            new ModRow("BannerlordExpanded.SettlementInteractions", Route.InPlace, "OpenIndoorMission", "the player is in the settlement, the interior is entered"),
            new ModRow("TroopTrainingExpanded", Route.InPlace, "OpenArenaStartMission", "the ring's practice; its OnAgentRemoved patch on the native controller does not run (ArenaPractice does not call base): gap in XP"),
            new ModRow("MorePrisonerInteractions", Route.InPlace, "OpenBattleMission", "a prisoner fight on the spot (OpenWorldBattles.TakeFight)"),
            // 2. the mod starts a native encounter: no mission of its own, the battle gate runs the fight in place
            new ModRow("Bannerlord.Diplomacy", Route.NativeEncounter, "PlayerEncounter.Start", "an envoy's meeting: a menu, no scene"),
            new ModRow("SimpleBank", Route.NativeEncounter, "PlayerEncounter.Start", "a menu, no scene"),
            new ModRow("HideoutPlus", Route.NativeEncounter, "PlayerEncounter.StartBattle", "the hideout fight is held in place by the hideout patches"),
            new ModRow("JGUM", Route.NativeEncounter, "PlayerEncounter.StartBattle", "a surrender that becomes a fight: the in-place battle"),
            new ModRow("SurrenderTweaks", Route.NativeEncounter, "PlayerEncounter.StartBattle", "as JGUM"),
            // 3. the mod opens a MissionState of its own: nothing in place covers it
            new ModRow("MolochsDuels", Route.Gap, "MissionState.OpenNew", "its duel scene (a bespoke mission from a menu): the opponent and rules sit in its closure; target PocketDuel, needs a probe of its types"),
            new ModRow("EnhancedBattleTest", Route.Gap, "MissionState.OpenNew", "a test battle from the main menu; not a campaign scene, left as a battle test (own scene by design)"),
            // 4. tournaments: the native classes run in the ring (arena_in_ring) or the pocket; mod patches on them act
            new ModRow("EnhancedTournaments", Route.Tournament, "TournamentGame / ITournamentManager", "native manager and game: ring; its menu options go through the menu-as-talk adapter"),
            new ModRow("TournamentOfChampions", Route.Tournament, "FightTournamentGame", "a FightTournamentGame: redirected to the pocket by ArenaPatches"),
            new ModRow("BetterTournamentRewards", Route.Tournament, "TournamentBehavior.GetMaximumBet, FightTournamentGame.GetParticipantCharacters", "native behaviour added to the pocket mission: the prefixes act"),
            new ModRow("BalancedTournamentArmor", Route.Tournament, "TournamentGame", "armour sets by the model: act"),
            new ModRow("ChampionsRelics", Route.Tournament, "TournamentGame", "prizes: act"),
            new ModRow("ImprovedEconomyForAILords", Route.Tournament, "ITournamentManager.GetLeaderboard", "a read of the leaderboard: acts"),
            new ModRow("TraitsOfCalradia", Route.Tournament, "ITournamentManager.GetLeaderboard", "a read: acts"),
            new ModRow("HealthyRelationships", Route.Tournament, "ITournamentManager.GetTournamentGame", "a read: acts"),
            new ModRow("FamilyControl", Route.Tournament, "ITournamentManager.AddTournament", "a call on the manager: acts"),
            new ModRow("BellumCivileAIIBridge", Route.Tournament, "ITournamentManager.AddTournament", "a call on the manager: acts"),
            new ModRow("BluntArenaWeapons", Route.Gap, "TournamentFightMissionController.PrepareForMatch", "our PocketTournamentFight is a port of that class: the mod's patch never runs, so the blunt weapons are not handed out"),
            // 5. the mod only patches a sandbox logic: harmless or wanted here
            new ModRow("RBM", Route.Inert, "BattleAgentLogic.OnAgentHit; SandBoxBattleMissionSpawnHandler.AfterStart", "BattleAgentLogic runs in our in-place battles: wanted. The spawn handler is not in our mission: inert; the gate keeps RBM's behaviours to battles"),
            new ModRow("MoreRaiding", Route.Inert, "LeaveMissionLogic.OnMissionTick; MissionAgentHandler.OnMissionTick", "neither is in the world mission: inert"),
            new ModRow("ImmersiveRecruitCommoners", Route.Inert, "ChangeLocationBehavior.GetAvailability", "UsablePoints builds the native behaviour for passage points: the patch acts as in the native town"),
            new ModRow("Retinues", Route.Inert, "DisguiseMissionLogic.CanAgentSeeAgent; FightTournamentGame.CanBeAParticipant", "the disguise logic is not in our mission (the sneak-in is not in place); the tournament one acts"),
            new ModRow("MalfoyCollection", Route.Inert, "MissionAgentHandler.GetAgentSettlementColors", "the colours of settlement folk: acts where our people use the native handler's call, else inert"),
        };

        /// <summary>The mods by route, for a count.</summary>
        public static int Count(Route r)
        {
            int n = 0;
            foreach (ModRow m in Mods) if (m.Route == r) n++;
            return n;
        }

        /// <summary>The mod's row, or null.</summary>
        public static ModRow? Find(string id)
        {
            foreach (ModRow m in Mods) if (string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) return m;
            return null;
        }
    }
}
