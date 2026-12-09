using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CalradiaWorldEngine.Gameplay.Pacing;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-163 B1, the time adapter (tools/design/MOD_TIME.md): every mod timer kind the 12-06 scan found has a known treatment; the rests
    /// of pass_time end at the right dawn; a room's price; the cap on a mod's fast-forward; and what a mod's "N days" costs in play.
    /// </summary>
    public class ModTimeRulesTests
    {
        [Theory]
        [InlineData("CampaignEvents::get_HourlyTickEvent", ModTimeRules.Kind.HourlyTick)]
        [InlineData("CampaignEvents::get_HourlyTickPartyEvent", ModTimeRules.Kind.HourlyTick)]
        [InlineData("CampaignEvents::get_HourlyTickSettlementEvent", ModTimeRules.Kind.HourlyTick)]
        [InlineData("CampaignEvents::get_DailyTickEvent", ModTimeRules.Kind.DailyTick)]
        [InlineData("CampaignEvents::get_WeeklyTickEvent", ModTimeRules.Kind.WeeklyTick)]
        [InlineData("CampaignTime::Days", ModTimeRules.Kind.DaySpan)]
        [InlineData("CampaignTime::DaysFromNow", ModTimeRules.Kind.DaySpan)]
        [InlineData("CampaignTime::get_ElapsedDaysUntilNow", ModTimeRules.Kind.DaySpan)]
        [InlineData("CampaignTime::get_RemainingDaysFromNow", ModTimeRules.Kind.DaySpan)]
        [InlineData("CampaignTime::Hours", ModTimeRules.Kind.HourSpan)]
        [InlineData("CampaignTime::HoursFromNow", ModTimeRules.Kind.HourSpan)]
        [InlineData("CampaignTime::get_ElapsedHoursUntilNow", ModTimeRules.Kind.HourSpan)]
        [InlineData("CampaignTime::get_RemainingHoursFromNow", ModTimeRules.Kind.HourSpan)]
        [InlineData("CampaignTime::Years", ModTimeRules.Kind.YearSpan)]
        [InlineData("CampaignTime::YearsFromNow", ModTimeRules.Kind.YearSpan)]
        [InlineData("B:TaleWorlds.CampaignSystem.ComponentInterfaces.PregnancyModel", ModTimeRules.Kind.Pregnancy)]
        [InlineData("H:TaleWorlds.CampaignSystem.GameComponents.DefaultPregnancyModel.PregnancyDurationInDays", ModTimeRules.Kind.Pregnancy)]
        [InlineData("GameModels::get_PregnancyModel", ModTimeRules.Kind.Pregnancy)]
        [InlineData("CampaignGameStarter::AddWaitGameMenu", ModTimeRules.Kind.WaitMenu)]
        [InlineData("Campaign::set_TimeControlMode", ModTimeRules.Kind.TimeMode)]
        [InlineData("Campaign::SetTimeSpeed", ModTimeRules.Kind.TimeMode)]
        [InlineData("TaleWorlds.CampaignSystem.CampaignTimeControlMode", ModTimeRules.Kind.TimeMode)]
        [InlineData("Campaign::get_SpeedUpMultiplier", ModTimeRules.Kind.SpeedUp)]
        [InlineData("Campaign::set_SpeedUpMultiplier", ModTimeRules.Kind.SpeedUp)]
        [InlineData("", ModTimeRules.Kind.Unknown)]
        [InlineData("MobileParty::SetMoveGoToPoint", ModTimeRules.Kind.Unknown)]
        public void Each_api_has_its_kind(string api, ModTimeRules.Kind kind) => Assert.Equal(kind, ModTimeRules.Classify(api));

        [Fact]
        public void Only_waits_a_player_feels_are_moments_and_only_the_fast_forward_is_scaled()
        {
            foreach (ModTimeRules.Kind k in Enum.GetValues(typeof(ModTimeRules.Kind)))
            {
                ModTimeRules.Treatment t = ModTimeRules.TreatmentOf(k);
                bool moment = k == ModTimeRules.Kind.DaySpan || k == ModTimeRules.Kind.YearSpan || k == ModTimeRules.Kind.Pregnancy;
                Assert.Equal(moment ? ModTimeRules.Treatment.Moment : k == ModTimeRules.Kind.SpeedUp ? ModTimeRules.Treatment.Scale : ModTimeRules.Treatment.Nothing, t);
                Assert.False(string.IsNullOrEmpty(ModTimeRules.Why(k)));
            }
        }

        /// <summary>Every A4 member in the shipped scan (tools/design/open_world_fit.tsv) is a kind we know: a new timer kind fails here
        /// until MOD_TIME.md decides it.</summary>
        [Fact]
        public void Every_timer_in_the_scan_is_a_known_kind()
        {
            string tsv = Path.Combine(Path.GetDirectoryName(FindSrc().TrimEnd(Path.DirectorySeparatorChar)), "..", "tools", "design", "open_world_fit.tsv");
            Assert.True(File.Exists(tsv), tsv);
            int mods = 0, apis = 0;
            foreach (string line in File.ReadLines(tsv))
            {
                string[] c = line.Split('\t');
                // The assumptions column (c[6]) names A4 whether or not a piece covers it ("why", c[10], drops covered ones);
                // a mod given A4 only by a wait menu in MOD_MENUS.md has no A4 code evidence and is skipped.
                if (c.Length < 12 || c[0] == "id" || !c[6].Split(',').Contains("A4")) continue;
                Match m = Regex.Match(c[11], @"A4\[\d+\]:(.*?)(?: \| A\d\[|$)");
                if (!m.Success) continue;
                mods++;
                foreach (string api in m.Groups[1].Value.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
                {
                    apis++;
                    Assert.True(ModTimeRules.Classify(api) != ModTimeRules.Kind.Unknown, $"{c[0]}: {api}");
                }
            }
            Assert.InRange(mods, 70, 400);   // 76 on 12-06
            Assert.True(apis >= mods);
        }

        [Theory]
        [InlineData(22.0, 1, 8.0)]    // to bed at 22:00: up at 06:00
        [InlineData(3.0, 1, 3.0)]     // after midnight: this morning's dawn
        [InlineData(6.0, 1, 24.0)]    // at dawn itself: tomorrow's
        [InlineData(14.0, 1, 16.0)]   // a room by day: through to the next dawn
        [InlineData(22.0, 3, 56.0)]
        [InlineData(22.0, 7, 152.0)]
        [InlineData(22.0, 30, 152.0)] // clamped to a week
        [InlineData(22.0, 0, 8.0)]    // at least a night
        [InlineData(46.0, 1, 8.0)]    // an hour past 24 wraps
        [InlineData(-2.0, 1, 8.0)]
        public void A_rest_ends_at_its_dawn(double hour, int nights, double hours) => Assert.Equal(hours, ModTimeRules.HoursToDawn(hour, nights), 6);

        [Fact]
        public void The_rests_offered_are_a_night_three_and_a_week()
        {
            Assert.Equal(new[] { 1, 3, 7 }, ModTimeRules.RestNights);
            Assert.Equal(ModTimeRules.MaxNights, ModTimeRules.RestNights.Max());
            foreach (int n in ModTimeRules.RestNights)
                for (double h = 0; h < 24; h += 0.5)
                {
                    double end = h + ModTimeRules.HoursToDawn(h, n);
                    Assert.Equal(ModTimeRules.DawnHour, end % 24.0, 6);   // always wakes at dawn
                    Assert.InRange(ModTimeRules.HoursToDawn(h, n), 24.0 * (n - 1), 24.0 * n);
                }
        }

        [Theory]
        [InlineData(1, 1, 6)]
        [InlineData(20, 1, 11)]
        [InlineData(20, 3, 33)]
        [InlineData(100, 7, 217)]
        [InlineData(0, 1, 6)]
        [InlineData(-5, 1, 6)]
        [InlineData(20, 0, 11)]
        [InlineData(20, 99, 77)]
        public void A_room_costs_by_the_night(int men, int nights, int cost) => Assert.Equal(cost, ModTimeRules.BedCost(men, nights));

        [Fact]
        public void A_room_for_the_party_costs_about_what_a_meal_does_a_night()
        {
            // InnRules.MealCost = 4 + men / 3: a night's bed is in the same few-denar range (the user's realistic prices).
            foreach (int men in new[] { 1, 10, 50, 150 })
            {
                int bed = ModTimeRules.BedCost(men, 1), meal = 4 + men / 3;
                Assert.InRange(bed, meal / 2, meal * 2);
            }
        }

        [Theory]
        [InlineData(1f, 4f, 8f, 1f)]       // native: unchanged
        [InlineData(1f, 8f, 8f, 1f)]       // at the cap: unchanged
        [InlineData(1f, 16f, 8f, 0.5f)]    // a mod doubled past the cap: halved
        [InlineData(0.5f, 32f, 8f, 0.125f)]
        [InlineData(1f, 64f, 0f, 1f)]      // cap off
        [InlineData(1f, 0f, 8f, 1f)]       // a broken multiplier: unchanged
        public void A_mods_fast_forward_is_held_to_the_cap(float wait, float speedUp, float cap, float scale)
        {
            float got = ModTimeRules.WaitTimeScale(wait, speedUp, cap);
            Assert.Equal(scale, got, 5);
            if (cap > 0f && speedUp > cap) Assert.Equal(cap * wait, got * speedUp, 4);   // runs exactly as fast as the cap
        }

        [Fact]
        public void Due_is_at_or_after()
        {
            Assert.False(ModTimeRules.Due(10.0, 10.5));
            Assert.True(ModTimeRules.Due(10.5, 10.5));
            Assert.True(ModTimeRules.Due(11.0, 10.5));
        }

        /// <summary>The design's numbers (MOD_TIME.md "What a mod's days cost in play"): a day in 47 minutes on foot, 20 s resting.</summary>
        [Fact]
        public void What_a_mods_days_cost_in_play()
        {
            const double day = 46.6, wait = 20.0;
            Assert.InRange(ModTimeRules.FeltMinutes(3, day, wait, false), 139, 141);      // "3 days", never sleeping
            Assert.InRange(ModTimeRules.FeltMinutes(3, day, wait, true), 93, 95);         // sleeping each night
            Assert.InRange(ModTimeRules.FeltMinutes(36, day, wait, true) / 60.0, 18, 19);  // a pregnancy, living it day by day
            Assert.Equal(0, ModTimeRules.FeltMinutes(0, day, wait, true));
            // three nights at an inn from 22:00 pass in about 47 s; a week in about two minutes
            Assert.InRange(ModTimeRules.RestSeconds(22.0, 3, wait), 46, 47);
            Assert.InRange(ModTimeRules.RestSeconds(22.0, 7, wait), 126, 127);
        }

        [Fact]
        public void The_blink_is_short()
        {
            float total = ModTimeRules.FadeOut + ModTimeRules.Black + ModTimeRules.FadeIn;
            Assert.InRange(total, 1.5f, 3f);
        }

        private static string FindSrc()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                if (File.Exists(Path.Combine(src, "BattleSettings.cs"))) return src;
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src not found above " + AppContext.BaseDirectory);
        }
    }
}
