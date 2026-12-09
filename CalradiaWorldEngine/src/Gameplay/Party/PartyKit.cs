using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// party_kit_fallback (mod compatibility plan, workstream 3): a man of a mod's party whose troop has no battle clothes (a template with an
    /// empty equipment set) would spawn bare, or not at all. He is given his culture's basic troop's kit (else elite, militia, or his own civilian
    /// clothes), with no horse. Troops with a kit of their own are untouched. By ModPartyRules.KitFor.
    /// </summary>
    internal static class PartyKit
    {
        public static int Fixed;
        private static readonly HashSet<string> Told = new HashSet<string>();

        private static bool Dressed(Equipment e) => e != null && (!e[EquipmentIndex.Body].IsEmpty || !e[EquipmentIndex.Leg].IsEmpty);

        private static Equipment KitOf(BasicCharacterObject c)
        {
            if (c == null || c.BattleEquipments == null) return null;
            foreach (Equipment e in c.BattleEquipments) if (Dressed(e)) return e;
            return null;
        }

        public static void Ensure(AgentBuildData data, CharacterObject c, PartyBase party)
        {
            if (!BattleSettings.PartyKitFallback || data == null || c == null || c.IsHero) return;
            try
            {
                Equipment own = KitOf(c);
                if (own != null) return;
                CultureObject culture = party?.Culture ?? c.Culture;
                Equipment basic = KitOf(culture?.BasicTroop), elite = KitOf(culture?.EliteBasicTroop), militia = KitOf(culture?.MeleeMilitiaTroop);
                Equipment civilian = c.CivilianEquipments?.FirstOrDefault(Dressed);
                ModPartyRules.KitSource source = ModPartyRules.KitFor(false, basic != null, elite != null, militia != null, civilian != null);
                Equipment pick = source == ModPartyRules.KitSource.CultureBasic ? basic : source == ModPartyRules.KitSource.CultureElite ? elite
                               : source == ModPartyRules.KitSource.CultureMilitia ? militia : source == ModPartyRules.KitSource.Civilian ? civilian : null;
                if (pick == null) return;
                Equipment kit = pick.Clone();
                kit[EquipmentIndex.Horse] = EquipmentElement.Invalid;
                kit[EquipmentIndex.HorseHarness] = EquipmentElement.Invalid;
                data.Equipment(kit).NoHorses(true);
                Fixed++;
                if (Told.Count < 12 && Told.Add(c.StringId)) Log.Info($"parties: {c.StringId} ({c.Name}) has no battle clothes -- given {source} (party_kit_fallback)");
            }
            catch (Exception e)
            {
                if (Fixed == 0) Log.Info($"parties: kit fallback for {c.StringId} failed: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}
