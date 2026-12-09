using System;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_mod_data_repair (relay 12-07): just before a new campaign is created, clans and characters whose culture is
    /// missing or never defined in 1.5.7 get a real one (the clan's kingdom's, else neutral_culture), so mods written for
    /// older versions don't crash new-game. Found: InterestingClans v1.0.9 names "Culture.neutral" (1.5.7 has
    /// neutral_culture) for three clans; new-game then crashed in CharacterObject.StealthEquipments, child generation and
    /// NameGenerator (runs 20261207_092819, 20261207_110335, 20261207_110743, 20261207_111156).
    /// </summary>
    internal static class ModDataRepair
    {
        private static bool _applied;

        public static void Apply(Harmony h)
        {
            if (_applied) return;
            MethodInfo m = AccessTools.Method(typeof(Campaign), "OnNewGameCreated");
            if (m == null) { Log.Info("mod data repair: Campaign.OnNewGameCreated not found: off"); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(ModDataRepair), nameof(Prefix)));
            _applied = true;
            Log.Info("mod data repair: on (clans and characters without a defined culture get one before new-game)");
        }

        private static bool Bad(BasicCultureObject c) => c == null || !c.IsInitialized || string.IsNullOrEmpty(c.StringId);

        /// <summary>A real culture for a clan whose own is undefined: its kingdom's, its leader's, any member's, its home's.
        /// Not neutral_culture first: a new game makes noble clans' children from their culture's child templates, and
        /// neutral has none (run 20261207_121833: GetBirthAndDeathDay null in InitialChildGeneration).</summary>
        private static CultureObject CultureFor(Clan clan)
        {
            if (!Bad(clan.Kingdom?.Culture)) return clan.Kingdom.Culture;
            if (!Bad(clan.Leader?.Culture)) return clan.Leader.Culture;
            foreach (Hero h in Hero.AllAliveHeroes)
                if (h.Clan == clan && !Bad(h.CharacterObject?.Culture)) return h.CharacterObject.Culture;
            if (!Bad(clan.HomeSettlement?.Culture)) return clan.HomeSettlement.Culture;
            // A main culture named in the clan's id (InterestingClans: cs_clan_battania_forestsong): run 20261207_122316 found no
            // kingdom, leader, member or home culture for its three clans at this point.
            string id = clan.StringId ?? "";
            foreach (CultureObject c in MBObjectManager.Instance.GetObjectTypeList<CultureObject>())
                if (!Bad(c) && c.IsMainCulture && id.IndexOf(c.StringId, StringComparison.OrdinalIgnoreCase) >= 0) return c;
            return null;
        }

        private static void Prefix()
        {
            try
            {
                CultureObject neutral = MBObjectManager.Instance?.GetObject<CultureObject>("neutral_culture");
                if (neutral == null) { Log.Info("mod data repair: no neutral_culture: nothing done"); return; }
                int clans = 0, chars = 0;
                string names = "";
                foreach (Clan clan in Clan.All)
                {
                    if (!Bad(clan.Culture)) continue;
                    string was = clan.Culture?.StringId ?? "none";
                    clan.Culture = CultureFor(clan) ?? neutral;
                    clans++;
                    if (names.Length < 300) names += $" {clan.StringId}({was}->{clan.Culture.StringId})";
                }
                foreach (CharacterObject c in CharacterObject.All)
                {
                    if (!Bad(c.Culture)) continue;
                    BasicCultureObject to = c.HeroObject?.Clan?.Culture;
                    ((BasicCharacterObject)c).Culture = Bad(to) ? neutral : to;
                    chars++;
                    if (names.Length < 600) names += $" {c.StringId}";
                }
                if (clans + chars > 0) Log.Info($"mod data repair: {clans} clans, {chars} characters given a culture:{names}");
            }
            catch (Exception e)
            {
                Log.Info("mod data repair: failed: " + e.Message);
            }
        }
    }
}
