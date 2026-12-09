using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>What a native work spot is used for (ALIVE_WORLD 2.4).</summary>
    internal enum Labour { Digging, Harvest, Hedging, Wood, Fishing, Nets, Laundry, Cleaning, Smith, Craft, Grooming, Rest, Site }

    /// <summary>
    /// The calendar of visible work (ALIVE_WORLD 2.4): each native spot prefab that carries a work animation, the labour
    /// it stands for, and the share of such spots in use by season and hour. Native has no hoe, sowing or harvest
    /// action, so digging stands for ploughing and sowing, the scythe and pitchfork for hay and harvest. A spot is in use
    /// on a day or not by its own seeded draw against the share, so the same men work the same field all day.
    /// </summary>
    internal static class WorkCalendar
    {
        /// <summary>Tests: the hour and season the calendar reads instead of the campaign's (null: the campaign's).</summary>
        public static float? TestHour;
        public static CampaignTime.Seasons? TestSeason;
        public static int? TestDayOfSeason;

        /// <summary>A test run's word <c>workseason:autumn,5</c> (spring, summer, autumn or winter, then the day of the season from 1): the work calendar's season and day held there for the run, so a ride can meet the busiest days of the year (a run that starts in summer's first days meets little field work). Read once by WorkLife; nothing happens outside a test run.</summary>
        internal static void ReadRunWords()
        {
            try
            {
                if (!AutoTest.Enabled) return;
                foreach (string a in AutoTest.Arguments)
                {
                    if (!a.StartsWith("workseason:", StringComparison.Ordinal)) continue;
                    string[] f = a.Substring(11).Split(',');
                    if (f.Length == 2 && Enum.TryParse(f[0], true, out CampaignTime.Seasons s) && int.TryParse(f[1], out int day) && day >= 1)
                    {
                        TestSeason = s;
                        TestDayOfSeason = day - 1;
                        Log.Info($"alive: the work calendar is held at {s}, day {day} for this run (workseason)");
                    }
                }
            }
            catch (Exception) { }
        }

        private static readonly Dictionary<string, Labour> Spots = new Dictionary<string, Labour>
        {
            ["sp_npc_farmer_digging"] = Labour.Digging,
            ["sp_npc_villager_shoveling"] = Labour.Digging,
            ["sp_npc_farmer_scythe_using"] = Labour.Harvest,
            ["sp_npc_villager_pitchforking"] = Labour.Harvest,
            ["sp_villager_filling_cart"] = Labour.Harvest,
            ["sp_npc_farmer_bush_cutting"] = Labour.Hedging,
            ["sp_npc_farmer_bush_cutting_while_stand"] = Labour.Hedging,
            ["sp_villager_woodcutter"] = Labour.Wood,
            ["sp_npc_villager_lumberjack"] = Labour.Wood,
            ["sp_npc_villager_fishing"] = Labour.Fishing,
            ["sp_fishnet_repairer"] = Labour.Nets,
            ["sp_sitting_sharpening"] = Labour.Nets,
            ["sp_npc_villager_cloth_washing"] = Labour.Laundry,
            ["sp_villager_washing_floor"] = Labour.Laundry,
            ["sp_cleaner"] = Labour.Cleaning,
            ["sp_blacksmith_with_smithing_machine"] = Labour.Smith,
            ["sp_npc_villager_leather_cleaning"] = Labour.Craft,
            ["sp_npc_villager_working_while_stand"] = Labour.Craft,
            ["sp_npc_villager_working_while_stand_2"] = Labour.Craft,
            ["sp_npc_merchant_working"] = Labour.Craft,
            ["sp_npc_merchant_working_stand"] = Labour.Craft,
            ["sp_armorer_working"] = Labour.Craft,
            ["sp_weaponsmith_working"] = Labour.Craft,
            ["sp_merchant_grilling"] = Labour.Craft,
            ["sp_npc_horse_grooming"] = Labour.Grooming,
            // The waterside: a port's yard and quays.
            ["sp_villager_shipyard_repair"] = Labour.Craft,
            ["sp_villager_shipyard_repair_02"] = Labour.Craft,
            ["sp_shipyard_worker"] = Labour.Craft,
            ["sp_villager_sitting_on_dock"] = Labour.Rest,
            ["sp_villager_sitting_on_beach"] = Labour.Rest,
            // (More of the ports' and markets' work, G2: the saw and the merchant's cleaning.)
            ["sp_villager_sawing"] = Labour.Craft,
            ["sp_npc_merchant_cleaning"] = Labour.Cleaning,
            ["sp_npc_eating_apple"] = Labour.Rest,
            ["sp_npc_eating_alone"] = Labour.Rest,
            ["sp_sit_on_the_ground"] = Labour.Rest,
            ["sp_npc_sit_on_fence_wait"] = Labour.Rest,
            ["sp_npc_sit_feet_dangle"] = Labour.Rest,
            ["sp_villager_arms_on_fence_idle"] = Labour.Rest,
        };

        /// <summary>The day stops this labour in this settlement (work_rules): no field work on a feast day; none outdoors in
        /// heavy rain, a storm or a blizzard; no washing in any rain or snow.</summary>
        public static bool Stopped(Labour l, Settlement s)
        {
            if (!BattleSettings.WorkRules || s == null) return false;
            bool field = l == Labour.Digging || l == Labour.Harvest || l == Labour.Hedging || l == Labour.Wood || l == Labour.Site;
            if (field && Gameplay.Festivals.Festivals.HolyDay(s) != null) return true;
            bool outdoor = field || l == Labour.Fishing || l == Labour.Nets || l == Labour.Laundry || l == Labour.Rest;
            var e = Gameplay.Weather.WeatherEffects.EventAt(s.Position.ToVec2());
            if (outdoor && (e == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.HeavyRain ||
                            e == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Storm ||
                            e == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Blizzard)) return true;
            if (l == Labour.Laundry && (e == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.LightRain ||
                                        e == TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel.WeatherEvent.Snowy)) return true;
            return false;
        }

        public static bool IsWork(string prefab) => Spots.ContainsKey(prefab);
        public static bool Of(string prefab, out Labour labour) => Spots.TryGetValue(prefab, out labour);

        /// <summary>The hour of the day: the campaign's, or in a test run the forced hour (a run's livingnew hour word, with hourflow) the sky and the routine clock already follow, so work, flocks and the castle's watch keep one clock (CampaignTicker.ForcedHour is -1 in play).</summary>
        public static float Hour => TestHour ?? (CampaignTicker.ForcedHour >= 0f ? CampaignTicker.ForcedHour : CampaignTime.Now.CurrentHourInDay);
        public static CampaignTime.Seasons Season => TestSeason ?? CampaignTime.Now.GetSeasonOfYear;
        public static int DayOfSeason => TestDayOfSeason ?? CampaignTime.Now.GetDayOfSeason;
        /// <summary>A day number for the seeded draws (changes at midnight).</summary>
        public static int Day => TestSeason != null ? (int)TestSeason.Value * 100 + DayOfSeason : (int)CampaignTime.Now.ToDays;

        /// <summary>The share of a labour's spots in use now (0: none).</summary>
        public static float Share(Labour l) => Share(l, Season, DayOfSeason, Hour);

        public static float Share(Labour l, CampaignTime.Seasons s, int day, float h)
        {
            bool spring = s == CampaignTime.Seasons.Spring, summer = s == CampaignTime.Seasons.Summer,
                 autumn = s == CampaignTime.Seasons.Autumn, winter = s == CampaignTime.Seasons.Winter;
            bool lateSummer = summer && day >= 10, earlyAutumn = autumn && day < 10;
            switch (l)
            {
                case Labour.Digging:   // ploughing and sowing in spring, ploughing in autumn, a third in summer
                    return In(h, 6f, 18f) ? (spring || autumn ? 1f : summer ? 0.33f : 0f) : 0f;
                case Labour.Harvest:   // hay and harvest: late summer and early autumn
                    return In(h, 6f, 19f) ? (lateSummer || earlyAutumn ? 1f : 0f) : 0f;
                case Labour.Hedging:
                    return In(h, 8f, 16f) ? (autumn || winter ? 1f : 0f) : 0f;
                case Labour.Wood:
                    return In(h, 7f, 17f) ? (autumn || winter ? 1f : 0.5f) : 0f;
                case Labour.Fishing:   // spring to autumn, most at dawn and dusk
                    if (winter) return 0f;
                    return In(h, 5f, 8f) || In(h, 17f, 20f) ? 1f : In(h, 8f, 17f) ? 0.4f : 0f;
                case Labour.Nets:      // nets mended in winter
                    return In(h, 8f, 16f) ? (winter ? 1f : 0.3f) : 0f;
                case Labour.Laundry:   // all but deep winter
                    return In(h, 8f, 14f) ? (winter ? (day < 14 ? 0.3f : 0f) : 1f) : 0f;
                case Labour.Cleaning:
                    return In(h, 8f, 16f) ? 0.8f : 0f;
                case Labour.Smith:
                    return In(h, 7f, 19f) ? 1f : 0f;
                case Labour.Craft:
                    return In(h, 8f, 18f) ? 0.8f : 0f;
                case Labour.Grooming:
                    return In(h, 7f, 10f) || In(h, 16f, 19f) ? 1f : 0f;
                case Labour.Site:      // a countryside work site (WorkSites): a working day the year round, fewer in winter
                    return In(h, 7f, 17f) ? (winter ? 0.6f : 1f) : 0f;
                case Labour.Rest:      // the midday rest and the evening
                    return In(h, 12f, 13.5f) || In(h, 18f, 21f) ? 0.7f : 0f;
            }
            return 0f;
        }

        private static bool In(float h, float from, float to) => h >= from && h < to;

        /// <summary>Whether this spot is in use today at the share (a seeded draw per spot and day).</summary>
        public static bool Drawn(int spotIndex, float share)
        {
            if (share <= 0f) return false;
            if (share >= 1f) return true;
            unchecked
            {
                int x = spotIndex * 73856093 ^ Day * 19349663;
                x ^= x >> 13;
                x *= 1274126177;
                return (Math.Abs(x % 1000)) / 1000f < share;
            }
        }
    }
}
