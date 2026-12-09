using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// Mod compatibility, workstream 5 (battle mods in an open world; switch battle_mod_gate). Our whole world is one mission, so a
    /// battle mod's MissionBehaviors (RBM's AI and stance logic, RTS Camera, battle shouts, reinforcement systems...) tick in it all
    /// day, over townsfolk and walking parties. The gate lets such a behaviour run only while one of our battles is on. This is its
    /// game-free part: the list of behaviour type names, how a name is matched, which hooks are gated, and when the gate is open.
    /// Tested by xUnit (BattleModGateRulesTests).
    /// </summary>
    public static class BattleModGateRules
    {
        /// <summary>What ships gated: every mission behaviour of the battle mods installed on the user's machine, read from their
        /// DLLs 12-06 (tools/design/BATTLE_MODS.md). A name ending in "*" matches by prefix, one starting with "*" by suffix; a
        /// nested type is written as Outer/Inner. The user adds or removes entries with <c>battle_mod_gate_extra</c>.</summary>
        public const string DefaultTypes =
            // RBM: AI, combat, stance, status bars, siege archers (its Harmony patches stay: they act only on fighting agents)
            "RBM.*,RBMAI.*,RBMCombat.*,RBMStance.*,RBMCampaign.*,SiegeArcherPoints," +
            // RTS Camera and Command (its shared library views stay: they only add menus and key hints)
            "RTSCamera.View.*,RTSCamera.Logic.*,RTSCamera.CommandSystem.*,RTSCameraAgentComponent.*," +
            // Battle AI, formations and orders
            "AutoBattleFormation.*,FormationFilter.*,CavalryChargeAI.*,CavalryCycleLogic.*,FlankingHorseArchers.*,TroopFormations.*," +
            "Malfoy_Collection.Mod02_NoAICircularTactics,Malfoy_Collection.BattleSpeedPlus,KnockedDownHeroesInfluencesTroops.*,BetterBandits.BanditBattleTacticsBehavior,ChaosBattle.*," +
            // Siege AI and morale
            "SiegeAIFix.*,EnhancedSiegeMorale.*,SiegeRangefinder.*," +
            // Battle HUD, mini map, shouts, sounds
            "BattleMiniMap.*,AllHeroesAreVisibleInBattle.*,gfrontsSoldiersAcknowledgeOrders.*,WarCryWarHornOrderHorns.*,AIInfBattleShout.*," +
            "RealisticCombatSounds.*,RealisticBattleSounds.*,YetAnotherCheerMod.*," +
            // Reinforcements
            "Reinforcement_System.*,DynamicReinforcements.*," +
            // Weapons and combat feel that tick every frame
            "BetterPikes.*,BreakablePolearms.*,Perfect_Fire_Arrows.*,ArtemsCinematicCharges.*,ArtemsCinematicCombat.*," +
            "ProvenSteel.PSBattleLogic,ProvenSteel.PSSwapBehavior," +
            // Battle tools of a mixed mod: its own list, not the whole mod
            "BannerlordPlus.BattleAccelerationMissionBehavior,BannerlordPlus.BattleValueMissionBehavior,BannerlordPlus.CatapultTrajectoryMissionBehavior," +
            "BannerlordPlus.PlayerArrowCleanupMissionBehavior,BannerlordPlus.PlayerGuardBattleMissionLogic," +
            // Squires and retinues that follow a fight
            "LipottyTroops.SquireBattleMissionBehavior,LipottyTroops.SquireReinforcementMissionBehavior,LipottyTroops.SquireSiegeReinforcementBehavior";

        /// <summary>The per-frame hooks: gated for every matched behaviour.</summary>
        public static readonly string[] TickHooks = { "OnMissionTick", "OnPreDisplayMissionTick", "OnMissionScreenTick" };

        /// <summary>The per-agent event hooks: gated only for an entry written with the "+events" suffix. A skipped build or
        /// removal leaves a mod's own bookkeeping short of an agent, so this is for a mod known to survive that.</summary>
        public static readonly string[] EventHooks = { "OnAgentBuild", "OnAgentCreated", "OnAgentHit", "OnScoreHit", "OnAgentDeleted", "OnAgentFleeing", "OnAgentRemoved" };

        /// <summary>One entry of the list.</summary>
        public readonly struct Entry
        {
            public readonly string Pattern;
            public readonly bool Events;
            public Entry(string pattern, bool events) { Pattern = pattern; Events = events; }
            public override string ToString() => Pattern + (Events ? "+events" : "");
        }

        private static string Norm(string s) => (s ?? "").Trim().Replace('+', '/');

        /// <summary>Entries of a comma, semicolon or space separated text. "none" and empty parts are nothing.</summary>
        public static List<Entry> Parse(string text)
        {
            var list = new List<Entry>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (string raw in text.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = raw.Trim();
                if (p.Length == 0 || p.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
                bool events = false;
                if (p.EndsWith("+events", StringComparison.OrdinalIgnoreCase)) { events = true; p = p.Substring(0, p.Length - 7); }
                p = Norm(p);
                if (p.Length > 0) list.Add(new Entry(p, events));
            }
            return list;
        }

        /// <summary>The list in force: the defaults, plus the user's extra entries, less any entry the user names with a leading
        /// "-" (matched by its pattern text, ignoring case). A "-" entry for a pattern that is not in the defaults is ignored.</summary>
        public static List<Entry> Effective(string defaults, string extra)
        {
            List<Entry> list = Parse(defaults);
            if (string.IsNullOrWhiteSpace(extra)) return list;
            foreach (string raw in extra.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = raw.Trim();
                if (p.StartsWith("-"))
                {
                    string drop = Norm(p.Substring(1));
                    list.RemoveAll(e => string.Equals(e.Pattern, drop, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    foreach (Entry e in Parse(p))
                    {
                        list.RemoveAll(x => string.Equals(x.Pattern, e.Pattern, StringComparison.OrdinalIgnoreCase));
                        list.Add(e);
                    }
                }
            }
            return list;
        }

        /// <summary>Whether a pattern matches a type's full name ("Ns.Type", nested "Ns.Outer/Inner" or "Ns.Outer+Inner"). A
        /// pattern is an exact name, or has "*" at its start, end or both (suffix, prefix, contains). Case is ignored.</summary>
        public static bool Matches(string pattern, string fullName)
        {
            if (string.IsNullOrEmpty(pattern) || string.IsNullOrEmpty(fullName)) return false;
            string n = Norm(fullName), p = Norm(pattern);
            bool pre = p.StartsWith("*"), post = p.EndsWith("*");
            string core = p.Trim('*');
            if (core.Length == 0) return false;   // a bare "*" would gate everything, our own behaviours included
            if (pre && post) return n.IndexOf(core, StringComparison.OrdinalIgnoreCase) >= 0;
            if (post) return n.StartsWith(core, StringComparison.OrdinalIgnoreCase);
            if (pre) return n.EndsWith(core, StringComparison.OrdinalIgnoreCase);
            return string.Equals(n, core, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Never gated, whatever the list says: the game's own behaviours and ours.</summary>
        public static bool Protected(string fullName)
        {
            string n = fullName ?? "";
            return n.StartsWith("TaleWorlds.", StringComparison.Ordinal) || n.StartsWith("SandBox", StringComparison.Ordinal) ||
                   n.StartsWith("StoryMode", StringComparison.Ordinal) || n.StartsWith("NavalDLC", StringComparison.Ordinal) ||
                   n.StartsWith("CalradiaWorldEngine", StringComparison.Ordinal);
        }

        /// <summary>The gating of a behaviour type: 0 none, 1 per-frame hooks, 2 per-frame and per-agent hooks. The first entry that
        /// matches decides; one written "+events" takes both.</summary>
        public static int Policy(IReadOnlyList<Entry> list, string fullName)
        {
            if (list == null || Protected(fullName)) return 0;
            int best = 0;
            for (int i = 0; i < list.Count; i++)
                if (Matches(list[i].Pattern, fullName)) best = Math.Max(best, list[i].Events ? 2 : 1);
            return best;
        }

        /// <summary>Whether a gated behaviour runs now. Off, or while a battle is on, or for a short while after it (its cleanup
        /// tick: a mod that tidies up when the fight ends).</summary>
        public static bool IsOpen(bool gateOn, bool inBattle, double now, double lastBattleAt, double lingerSeconds) =>
            !gateOn || inBattle || (lastBattleAt >= 0 && now - lastBattleAt < lingerSeconds);
    }
}
