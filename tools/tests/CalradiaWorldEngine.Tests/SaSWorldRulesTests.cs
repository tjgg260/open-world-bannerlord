using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_sas_world, slice A: the pay ledger and the sergeant's words (SaSWorldRules).</summary>
    public class SaSWorldRulesTests
    {
        private static SaSPayLedger Served(int days, int wage, int startDay = 100)
        {
            var l = new SaSPayLedger();
            l.Begin(startDay);
            for (int d = 0; d < days; d++) l.Accrue(wage);
            return l;
        }

        [Fact]
        public void The_wage_accrues_daily_and_a_wage_of_nothing_earns_nothing()
        {
            SaSPayLedger l = Served(5, 12);
            Assert.Equal(60, l.Owed);
            l.Accrue(0);
            l.Accrue(-3);
            Assert.Equal(60, l.Owed);   // a lord who could not pay: SaS adds no wage that day
        }

        [Fact]
        public void The_first_pay_day_comes_after_seven_days_and_pays_at_the_table_for_a_man_who_is_there()
        {
            SaSPayLedger l = Served(7, 12);
            Assert.False(l.Due(106));
            Assert.Equal(SaSPayLedger.Action.Wait, l.Decide(106, true));
            Assert.True(l.Due(107));
            Assert.Equal(SaSPayLedger.Action.PayAtTable, l.Decide(107, true));
            Assert.Equal(84, l.Take(107, false));
            Assert.Equal(0, l.Owed);
            Assert.Equal(107, l.LastPayDay);
            Assert.False(l.Due(113));   // the next week
            for (int d = 0; d < 7; d++) l.Accrue(12);
            Assert.False(l.Due(113));
            Assert.True(l.Due(114));
        }

        [Fact]
        public void A_pay_day_missed_waits_two_days_then_is_entered_and_no_coin_is_lost()
        {
            SaSPayLedger l = Served(7, 12);
            Assert.Equal(SaSPayLedger.Action.Wait, l.Decide(107, false));          // on the day, away: wait
            Assert.Equal(SaSPayLedger.Action.Wait, l.Decide(108, false));
            Assert.Equal(SaSPayLedger.Action.CreditEntered, l.Decide(109, false)); // two days on: entered
            Assert.Equal(84, l.Take(109, true));
            Assert.Equal(84, l.EnteredTotal);
            Assert.Equal(84, l.PaidTotal);
        }

        [Fact]
        public void Arrears_keep_growing_and_are_all_paid_together()
        {
            SaSPayLedger l = Served(7, 10);
            for (int d = 0; d < 7; d++) l.Accrue(10);   // a second week passes unpaid
            Assert.Equal(140, l.Owed);
            Assert.Equal(7, l.Overdue(114));
            Assert.Equal(140, l.Take(114, false));
        }

        [Fact]
        public void A_discharge_pays_all_that_is_owed_at_once_even_before_a_pay_day()
        {
            SaSPayLedger l = Served(3, 12);
            Assert.False(l.Due(103));
            Assert.Equal(36, l.Discharge(103));
            Assert.Equal(0, l.Owed);
            Assert.Equal(0, l.Discharge(103));   // nothing twice
            Assert.Equal(-1, l.LastPayDay);      // and the next service starts its own pay clock
            l.Begin(200);
            l.Accrue(12);
            Assert.False(l.Due(200));
        }

        [Fact]
        public void The_ledger_survives_a_save_and_load_and_a_damaged_save_starts_fresh()
        {
            SaSPayLedger l = Served(4, 12);
            l.Take(104, false);
            l.Accrue(12); l.Accrue(12);
            SaSPayLedger back = SaSPayLedger.Parse(l.Serialize());
            Assert.Equal(l.Owed, back.Owed);
            Assert.Equal(l.LastPayDay, back.LastPayDay);
            Assert.Equal(l.PaidTotal, back.PaidTotal);
            Assert.Equal(l.EnteredTotal, back.EnteredTotal);
            foreach (string bad in new[] { null, "", "v2;1;2;3;4", "v1;x;1;1;1", "v1;-5;1;1;1", "v1;1;2", "garbage" })
            {
                SaSPayLedger fresh = SaSPayLedger.Parse(bad);
                Assert.Equal(0, fresh.Owed);
                Assert.Equal(-1, fresh.LastPayDay);
            }
        }

        [Fact]
        public void A_loaded_service_does_not_restart_its_pay_clock()
        {
            SaSPayLedger l = Served(7, 12, 100);
            SaSPayLedger back = SaSPayLedger.Parse(l.Serialize());
            back.Begin(150);                      // seen again after a load, much later
            Assert.Equal(100, back.LastPayDay);   // the clock is the saved one
            Assert.True(back.Due(150));
        }

        [Theory]
        [InlineData("guard_duty", "the picket line")]
        [InlineData("cook", "the cooking fire")]
        [InlineData("scout", "scouting ahead of the column")]
        [InlineData("none", "")]
        [InlineData("a_duty_a_later_version_adds", "")]
        [InlineData(null, "")]
        public void Duties_are_named_aloud_and_an_unknown_one_is_just_the_plain_call(string id, string phrase) => Assert.Equal(phrase, SaSWorldText.DutyPhrase(id));

        [Fact]
        public void The_dawn_call_names_the_duty_and_the_rank()
        {
            string call = SaSWorldText.DawnCall("Recruit", "guard_duty");
            Assert.Contains("Recruit", call);
            Assert.Contains("the picket line", call);
            Assert.DoesNotContain("duty today", SaSWorldText.DawnCall("Recruit", "none"));
            Assert.StartsWith("Up, Soldier!", SaSWorldText.DawnCall("", "cook"));
        }

        [Fact]
        public void The_record_reads_in_a_few_short_lines()
        {
            var lines = SaSWorldText.Record("Veteran", 21, 1700, 3400, false, "cook", 36, 72, 400, 40);
            Assert.True(lines.Count >= 4 && lines.Count <= 6);
            Assert.Contains(lines, l => l.Contains("21 days"));
            Assert.Contains(lines, l => l.Contains("1700 more") || l.Contains("more to the next rank"));
            Assert.Contains(lines, l => l.Contains("owes you 72"));
            Assert.Contains(lines, l => l.Contains("40 days"));
            var paid = SaSWorldText.Record("Recruit", 1, 0, 600, false, "none", 12, 0, 0, 0);
            Assert.Contains(paid, l => l.Contains("paid up"));
            Assert.Contains(paid, l => l.Contains("1 day of"));
            Assert.Contains(SaSWorldText.Record("Captain", 90, 9000, 9000, true, "sergeant", 70, 0, 0, 0), l => l.Contains("officer"));
        }

        [Fact]
        public void Duties_with_a_place_in_camp_have_a_post_and_the_rest_have_none()
        {
            Assert.Equal(SaSWorldText.Post.Picket, SaSWorldText.PostOf("guard_duty"));
            Assert.Equal(SaSWorldText.Post.Fire, SaSWorldText.PostOf("cook"));
            Assert.Equal(SaSWorldText.Post.Medic, SaSWorldText.PostOf("surgeon"));
            Assert.Equal(SaSWorldText.Post.Stores, SaSWorldText.PostOf("quartermaster"));
            foreach (string d in new[] { "scout", "strategist", "diplomat", "navigator", "none", "", "grunt_work" })
                Assert.Equal(SaSWorldText.Post.None, SaSWorldText.PostOf(d));
        }

        [Theory]
        [InlineData(0f, 10f, "north")]
        [InlineData(10f, 10f, "north-east")]
        [InlineData(10f, 0f, "east")]
        [InlineData(10f, -10f, "south-east")]
        [InlineData(0f, -10f, "south")]
        [InlineData(-10f, -10f, "south-west")]
        [InlineData(-10f, 0f, "west")]
        [InlineData(-10f, 10f, "north-west")]
        [InlineData(1f, 20f, "north")]
        [InlineData(-1f, 20f, "north")]
        public void The_compass_names_the_wind_a_step_points_to(float dx, float dy, string wind)
        {
            Assert.Equal(wind, SaSWorldText.Compass(dx, dy));
        }

        [Fact]
        public void No_step_has_no_wind_and_a_post_beside_him_is_here()
        {
            Assert.Equal("", SaSWorldText.Compass(0f, 0f));
            Assert.Contains("here beside you", SaSWorldText.PostLine(SaSWorldText.Post.Fire, 1f, 2f));
            Assert.Equal("", SaSWorldText.PostLine(SaSWorldText.Post.None, 50f, 0f));
        }

        [Fact]
        public void A_post_line_gives_paces_in_fives_and_the_wind()
        {
            string line = SaSWorldText.PostLine(SaSWorldText.Post.Picket, -43f, 0f);
            Assert.Contains("the picket line", line);
            Assert.Contains("45 paces west", line);
            Assert.Contains("15 paces north", SaSWorldText.PostLine(SaSWorldText.Post.Fire, 0f, 12.6f));
        }

        [Fact]
        public void Every_post_has_a_name_and_a_word_at_the_post()
        {
            foreach (var p in new[] { SaSWorldText.Post.Picket, SaSWorldText.Post.Fire, SaSWorldText.Post.Medic, SaSWorldText.Post.Stores })
            {
                Assert.NotEqual("", SaSWorldText.PostName(p));
                Assert.NotEqual("", SaSWorldText.AtPost(p));
            }
            Assert.Equal("", SaSWorldText.PostName(SaSWorldText.Post.None));
            Assert.Equal("", SaSWorldText.AtPost(SaSWorldText.Post.None));
        }

        [Fact]
        public void The_farewell_is_spoken_only_for_endings_a_sergeant_speaks_to()
        {
            foreach (string r in new[] { "retired", "released", "vassalage", "left_for_vassalage", "lord_left_kingdom" })
                Assert.NotEqual("", SaSWorldText.Farewell(r));
            foreach (string r in new[] { "deserted", "jailed_for_desertion", "lord_died", "lord_captured", "player_captured", "lord_lost_party", "ended", "" })
                Assert.Equal("", SaSWorldText.Farewell(r));
        }

        [Fact]
        public void The_promotion_word_names_the_new_rank_and_the_quartermaster_greets_by_rank()
        {
            Assert.Contains("Corporal", SaSWorldText.PromotionWord("Corporal"));
            Assert.DoesNotContain("  ", SaSWorldText.PromotionWord(""));
            Assert.NotEqual(SaSWorldText.QuartermasterWord(false, 1), SaSWorldText.QuartermasterWord(false, 5));
            Assert.NotEqual(SaSWorldText.QuartermasterWord(false, 5), SaSWorldText.QuartermasterWord(true, 5));
        }
    }
}
