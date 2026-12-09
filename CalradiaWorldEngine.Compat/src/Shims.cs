using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Compat
{
    /// <summary>Old-shaped stand-ins for game members 1.5.7 removed or changed. Each takes what the old call took (an
    /// instance call's receiver first) and does what the old member did, with the 1.5.7 API. Rewritten mod DLLs call these;
    /// the allowlist (<see cref="Allowlist"/>) names each one.</summary>
    public static class Shims
    {
        /// <summary>1.2's <c>PerkHelper.AddPerkBonusForTown(perk, town, ref bonuses)</c> added the perk's primary bonus;
        /// 1.5.7 takes <c>isPrimaryBonus</c> and returns whether it applied.</summary>
        public static void AddPerkBonusForTown(PerkObject perk, Town town, ref ExplainedNumber bonuses)
        {
            PerkHelper.AddPerkBonusForTown(perk, town, true, ref bonuses);
        }

        /// <summary>1.2's <c>InitializeHeroDeveloper()</c> set the level, points, focus and attributes; 1.5.7's takes
        /// <c>developCharacterStats</c>, which only adds DevelopCharacterStats on top (decompiled IL, 12-06).</summary>
        public static void InitializeHeroDeveloper(HeroDeveloper developer)
        {
            developer.InitializeHeroDeveloper(false);
        }
    }
}
