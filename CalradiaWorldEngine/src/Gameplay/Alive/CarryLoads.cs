using System;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// What a carrier carries (R-144, carry_loads; pure, no game types, so xUnit tests it). Before this every carrier, in town and
    /// at the mill, shouldered the same rolled bed (_to_carry_bed_convolute_g). Native's own town carriers draw from two lists
    /// (Helpers.SettlementHelper.StuffToCarryForMan / ForWoman) and native maps a carrying walk to each load
    /// (CommonTownsfolkCampaignBehavior.GetActionSetSuffixAndMonsterForItem), with a male and a female set for each
    /// (as_human[_female]_villager_carry_*, _with_backpack). We use the same prefabs and the same walks:
    /// <list type="bullet">
    /// <item>street carriers (WorkLife's carters, DistrictCrowd's one in twelve): native's man list without its spear and axe (they
    /// are items, wielded), plus the pumpkin native maps but never draws; women (one carrier in three, as for other townsfolk) take
    /// native's woman list plus the pitcher on the head;</item>
    /// <item>a workshop's carrier carries its trade: hides from the tannery, cloth from a weavery, a pitcher from a press or
    /// brewery, a pot from the potter; any other trade a street load;</item>
    /// <item>the miller keeps his sack stand-in (the rolled bed on the shoulder): native has no sack.</item>
    /// </list>
    /// Every load here is a prefab (no item), so it goes on the main-hand bone the native way and nothing is wielded.
    /// </summary>
    public static class CarryLoads
    {
        public const string Sack = "_to_carry_bed_convolute_g";

        /// <summary>Loads handed out since the game started, by prefab (the test word reads them; spawn time only, never per tick).</summary>
        public static readonly System.Collections.Generic.Dictionary<string, int> Given = new System.Collections.Generic.Dictionary<string, int>();
        /// <summary>Carriers that kept the rolled bed because their load's prefab or walk was missing.</summary>
        public static int FellBack;

        public static void Count(string load)
        {
            Given.TryGetValue(load, out int n);
            Given[load] = n + 1;
        }

        /// <summary>A man's street loads: native's StuffToCarryForMan without practice_spear_t1 and simple_sparth_axe_t2, plus the pumpkin.</summary>
        public static readonly string[] Man =
        {
            "_to_carry_foods_basket_apple", "_to_carry_merchandise_hides_b", "_to_carry_bed_convolute_g", "_to_carry_bed_convolute_a",
            "_to_carry_bd_fabric_c", "_to_carry_bd_basket_a", "_to_carry_foods_pumpkin_a",
        };

        /// <summary>A woman's street loads: native's StuffToCarryForWoman, plus the pitcher on the head.</summary>
        public static readonly string[] Woman =
        {
            "_to_carry_kitchen_pot_c", "_to_carry_arm_kitchen_pot_c", "_to_carry_foods_basket_apple", "_to_carry_bd_basket_a",
            "_to_carry_kitchen_pitcher_a",
        };

        /// <summary>Every load this class can hand out (the test word checks each prefab and walk exists).</summary>
        public static readonly string[] All =
        {
            "_to_carry_foods_basket_apple", "_to_carry_merchandise_hides_b", "_to_carry_bed_convolute_g", "_to_carry_bed_convolute_a",
            "_to_carry_bd_fabric_c", "_to_carry_bd_basket_a", "_to_carry_foods_pumpkin_a", "_to_carry_kitchen_pot_c",
            "_to_carry_arm_kitchen_pot_c", "_to_carry_kitchen_pitcher_a",
        };

        /// <summary>A street load for a man or woman; draw is any non-negative random int.</summary>
        public static string Street(bool female, int draw)
        {
            string[] list = female ? Woman : Man;
            return list[(draw & int.MaxValue) % list.Length];
        }

        /// <summary>The load of a workshop's carrier by its WorkshopType.StringId; a street load (a man's) for any other trade.</summary>
        public static string ForWorkshop(string workshopTypeId, int draw)
        {
            switch (workshopTypeId)
            {
                case "tannery": return "_to_carry_merchandise_hides_b";
                case "linen_weavery":
                case "wool_weavery":
                case "velvet_weavery": return "_to_carry_bd_fabric_c";
                case "wine_press":
                case "olive_press":
                case "brewery": return "_to_carry_kitchen_pitcher_a";
                case "pottery_shop": return "_to_carry_kitchen_pot_c";
                default: return Street(false, draw);
            }
        }

        /// <summary>The carrying walk native gives the load (the suffix of CommonTownsfolkCampaignBehavior.GetActionSetSuffixAndMonsterForItem,
        /// copied so the tests can check every load has one; the game asks native at run time).</summary>
        public static string Walk(string load)
        {
            switch (load)
            {
                case "_to_carry_kitchen_pot_c": return "_villager_carry_right_hand";
                case "_to_carry_arm_kitchen_pot_c": return "_villager_carry_right_arm";
                case "_to_carry_kitchen_pitcher_a": return "_villager_carry_over_head";
                case "_to_carry_foods_basket_apple": return "_villager_carry_over_head_v2";
                case "_to_carry_merchandise_hides_b": return "_villager_with_backpack";
                case "_to_carry_foods_pumpkin_a": return "_villager_carry_front_v2";
                case "_to_carry_bd_fabric_c":
                case "_to_carry_foods_watermelon_a": return "_villager_carry_right_side";
                case "_to_carry_bed_convolute_a": return "_villager_carry_front";
                case "_to_carry_bed_convolute_g": return "_villager_carry_on_shoulder";
                case "_to_carry_bd_basket_a": return "_villager_with_backpack";
                default: return null;
            }
        }
    }
}
