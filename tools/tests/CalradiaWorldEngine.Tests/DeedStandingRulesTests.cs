using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Companions;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-150 deeds_spoken: what a place thinks of the player from the deeds it has heard (Companions/DeedStandingRules).</summary>
    public class DeedStandingRulesTests
    {
        private static HeardDeed D(string kind, string against = null, bool named = true, double age = 0, bool regional = false, bool distorted = false, int id = 1)
            => new HeardDeed { FactId = id, Kind = kind, Against = against, Named = named, AgeHours = age, Regional = regional, Distorted = distorted };

        [Fact]
        public void Tones_turn_with_whose_realm_it_was()
        {
            Assert.Equal(1.0, DeedStandingRules.Tone("Victory", "looters", "vlandia"));
            Assert.True(DeedStandingRules.Tone("Victory", "vlandia", "vlandia") < 0);           // (you beat our own men)
            Assert.True(DeedStandingRules.Tone("Raid", "vlandia", "vlandia") < DeedStandingRules.Tone("Raid", "empire", "vlandia"));
            Assert.True(DeedStandingRules.Tone("Raid", "empire", "vlandia") < 0);              // (raiders are feared anywhere)
            Assert.True(DeedStandingRules.Tone("Crime", "vlandia", "vlandia") < DeedStandingRules.Tone("Crime", "empire", "vlandia"));
            Assert.True(DeedStandingRules.Tone("Helped", null, "vlandia") > 0);
            Assert.True(DeedStandingRules.Tone("Job", null, null) > 0);
            Assert.Equal(0.0, DeedStandingRules.Tone("Defeat", "looters", "vlandia"));
            Assert.Equal(0.0, DeedStandingRules.Tone(null, null, "vlandia"));                  // (an old fact without its kind)
            Assert.Equal(0.0, DeedStandingRules.Tone("Something", null, "vlandia"));
        }

        [Fact]
        public void A_deed_fades_by_half_in_ten_days()
        {
            Assert.Equal(1.0, DeedStandingRules.Weight(0, false, false), 6);
            Assert.Equal(0.5, DeedStandingRules.Weight(240, false, false), 6);
            Assert.Equal(0.25, DeedStandingRules.Weight(480, false, false), 6);
            Assert.Equal(1.3, DeedStandingRules.Weight(0, true, false), 6);
            Assert.Equal(0.6, DeedStandingRules.Weight(0, false, true), 6);
            Assert.Equal(1.0, DeedStandingRules.Weight(-5, false, false), 6);
            Assert.Equal(1.0, DeedStandingRules.Weight(double.NaN, false, false), 6);
        }

        [Fact]
        public void A_strangers_deed_is_put_on_the_player_only_by_one_who_knows_their_face()
        {
            var heard = new List<HeardDeed> { D("Victory", named: false) };
            Assert.Equal(0.0, DeedStandingRules.Standing(heard, 1, "vlandia", false, out int none));
            Assert.Equal(-1, none);
            Assert.True(DeedStandingRules.Standing(heard, 1, "vlandia", true, out int spoken) > 0);
            Assert.Equal(0, spoken);
            Assert.True(DeedStandingRules.PutOnPlayer(true, false));
        }

        [Fact]
        public void Standing_stays_within_minus_one_and_one()
        {
            var many = new List<HeardDeed>();
            for (int i = 0; i < 100; i++) many.Add(D("Helped", id: i));
            double s = DeedStandingRules.Standing(many, many.Count, "vlandia", false, out _);
            Assert.True(s > 0.99 && s <= 1.0);
            var bad = new List<HeardDeed>();
            for (int i = 0; i < 100; i++) bad.Add(D("Crime", "vlandia", id: i));
            double b = DeedStandingRules.Standing(bad, bad.Count, "vlandia", false, out _);
            Assert.True(b < -0.99 && b >= -1.0);
            Assert.Equal(0.0, DeedStandingRules.Standing(null, 3, "vlandia", false, out int sp));
            Assert.Equal(-1, sp);
        }

        [Fact]
        public void The_deed_spoken_of_is_the_strongest_and_only_if_strong_enough()
        {
            var heard = new List<HeardDeed>
            {
                D("Contest", id: 10),                         // 0.5
                D("Victory", "looters", id: 11, age: 24),     // ~0.93
                D("Crime", "vlandia", id: 12, age: 720),      // -2 x 0.125 = -0.25: too faint
            };
            DeedStandingRules.Standing(heard, heard.Count, "vlandia", false, out int spoken);
            Assert.Equal(1, spoken);
            var faint = new List<HeardDeed> { D("Contest", age: 240) };   // 0.25
            DeedStandingRules.Standing(faint, 1, "vlandia", false, out int none);
            Assert.Equal(-1, none);
            var dark = new List<HeardDeed> { D("Helped", id: 1), D("Raid", "vlandia", id: 2) };
            DeedStandingRules.Standing(dark, 2, "vlandia", false, out int which);
            Assert.Equal(1, which);   // (the raid weighs more than the help)
        }

        [Fact]
        public void Count_limits_the_deeds_read_so_a_reused_buffer_works()
        {
            var buf = new List<HeardDeed> { D("Helped"), D("Crime", "vlandia") };
            double one = DeedStandingRules.Standing(buf, 1, "vlandia", false, out _);
            Assert.True(one > 0);
            double both = DeedStandingRules.Standing(buf, 2, "vlandia", false, out _);
            Assert.True(both < one);
            Assert.Equal(both, DeedStandingRules.Standing(buf, 99, "vlandia", false, out _));
        }

        [Fact]
        public void Prices_shift_by_the_name_never_past_five_percent()
        {
            Assert.Equal(1.0, DeedStandingRules.PriceFactor(0, true), 9);
            Assert.Equal(0.96, DeedStandingRules.PriceFactor(1, true), 9);    // (a good name buys cheaper)
            Assert.Equal(1.04, DeedStandingRules.PriceFactor(1, false), 9);   // (and sells dearer)
            Assert.Equal(1.04, DeedStandingRules.PriceFactor(-1, true), 9);
            Assert.Equal(0.96, DeedStandingRules.PriceFactor(-1, false), 9);
            Assert.Equal(0.95, DeedStandingRules.PriceFactor(50, true), 9);   // (clamped)
            Assert.Equal(1.0, DeedStandingRules.PriceFactor(double.NaN, true), 9);
        }

        [Fact]
        public void A_small_shift_still_moves_the_price_to_the_nearest_denar()
        {
            Assert.Equal(66, DeedStandingRules.ShiftedPrice(67, 0.32, true));    // run 20261203_093208: 67 stayed 67 when rounded up
            Assert.Equal(28, DeedStandingRules.ShiftedPrice(28, 0.32, false));   // (28.36: under half a denar, no change)
            Assert.Equal(29, DeedStandingRules.ShiftedPrice(28, 1.0, false));
            Assert.Equal(96, DeedStandingRules.ShiftedPrice(100, 1.0, true));
            Assert.Equal(104, DeedStandingRules.ShiftedPrice(100, -1.0, true));   // (a bad name pays more)
            Assert.Equal(67, DeedStandingRules.ShiftedPrice(67, 0, true));
            Assert.Equal(1, DeedStandingRules.ShiftedPrice(1, 1.0, true));
        }

        [Fact]
        public void A_guard_questions_only_a_bad_name_with_a_crime_known_once_a_day_and_short_of_arrest()
        {
            Assert.True(DeedStandingRules.GuardStops(-0.5, true, 10, 30, false));
            Assert.False(DeedStandingRules.GuardStops(-0.5, false, 10, 30, false));   // (no crime or raid known)
            Assert.False(DeedStandingRules.GuardStops(-0.2, true, 10, 30, false));    // (not bad enough)
            Assert.False(DeedStandingRules.GuardStops(-0.5, true, 10, 30, true));     // (already today)
            Assert.False(DeedStandingRules.GuardStops(-0.5, true, 40, 30, false));    // (Law's arrest takes it)
            Assert.True(DeedStandingRules.GuardStops(DeedStandingRules.SuspectAt, true, 0, 30, false));
        }

        [Fact]
        public void Talking_past_a_guard_is_likelier_with_charm_and_never_sure()
        {
            Assert.Equal(0.3, DeedStandingRules.AnswerChance(0), 9);
            Assert.Equal(0.3, DeedStandingRules.AnswerChance(-20), 9);
            Assert.Equal(0.6, DeedStandingRules.AnswerChance(90), 9);
            Assert.Equal(0.9, DeedStandingRules.AnswerChance(300), 9);
            Assert.True(DeedStandingRules.AnswerChance(150) > DeedStandingRules.AnswerChance(50));
            Assert.True(DeedStandingRules.Toll > 0);
        }

        [Fact]
        public void Variants_are_stable_per_person_and_deed_and_in_range()
        {
            int a = DeedStandingRules.Variant(7, 1234, 8);
            Assert.Equal(a, DeedStandingRules.Variant(7, 1234, 8));
            var seen = new HashSet<int>();
            for (int p = 0; p < 200; p++)
            {
                int v = DeedStandingRules.Variant(7, p, 8);
                Assert.InRange(v, 0, 7);
                seen.Add(v);
            }
            Assert.True(seen.Count >= 6);   // (different people tell it differently)
            Assert.Equal(0, DeedStandingRules.Variant(7, 1, 1));
            Assert.Equal(0, DeedStandingRules.Variant(7, 1, 0));
            Assert.NotEqual(DeedStandingRules.SpokenKey(1, 2), DeedStandingRules.SpokenKey(2, 1));
            Assert.NotEqual(DeedStandingRules.SpokenKey(1, -1), DeedStandingRules.SpokenKey(1, 1));
            Assert.Equal(DeedStandingRules.StableHash("town_V1"), DeedStandingRules.StableHash("town_V1"));
            Assert.Equal(unchecked((int)2166136261u), DeedStandingRules.StableHash(""));   // (FNV-1a: the same in every process)
            Assert.NotEqual(DeedStandingRules.StableHash("town_V1"), DeedStandingRules.StableHash("town_V2"));
        }
    }
}
