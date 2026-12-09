using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Compat.FeastMod;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Compat workstream 8, FeastMod in the world (compat_feastmod; tools/design/COMPAT_FEASTMOD.md): the pure rules, and the
    /// hall gathering's (HallRules) shared with our wedding feast and Bellum's rally.</summary>
    public class FeastRulesTests
    {
        [Theory]
        [InlineData("Feast", HallRules.Feast)]
        [InlineData("Wedding", HallRules.Wedding)]
        [InlineData("Funeral", HallRules.Funeral)]
        [InlineData("Birthday", HallRules.Birthday)]
        [InlineData("Tourney", HallRules.Feast)]
        [InlineData(null, HallRules.Feast)]
        public void Its_event_types_are_hall_kinds(string type, string kind) => Assert.Equal(kind, FeastRules.HallKind(type));

        [Fact]
        public void A_gathering_key_is_its_place_and_start_in_any_culture()
        {
            var was = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("town_V1@1234.500", FeastRules.Key("town_V1", 1234.5));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = was; }
        }

        [Fact]
        public void Only_the_players_own_gatherings_are_cried_at_their_end()
        {
            Assert.True(FeastRules.CryEnd(true));
            Assert.False(FeastRules.CryEnd(false));
        }

        [Fact]
        public void Each_kind_is_cried_in_its_own_tone()
        {
            Assert.Contains("bids the great of the realm to a feast at Sargot", FeastRules.Started(HallRules.Feast, "Derthert", null, null, "Sargot"));
            Assert.Contains("Ira and Garios are wed", FeastRules.Started(HallRules.Wedding, "Derthert", "Ira", "Garios", "Sargot"));
            Assert.Contains("Garios is dead. Rites are held at Sargot", FeastRules.Started(HallRules.Funeral, "Derthert", "Garios", null, "Sargot"));
            Assert.Contains("Ira keeps a birthday at Sargot", FeastRules.Started(HallRules.Birthday, "Derthert", "Ira", null, "Sargot"));
            Assert.DoesNotContain("feast", FeastRules.Started(HallRules.Funeral, "Derthert", "Garios", null, "Sargot"));
        }

        [Fact]
        public void Names_missing_still_make_a_cry()
        {
            Assert.Contains("A wedding feast is kept at Sargot", FeastRules.Started(HallRules.Wedding, null, "Ira", null, "Sargot"));
            Assert.StartsWith("Hear this! The lord bids", FeastRules.Started(HallRules.Feast, null, null, null, "Sargot"));
            Assert.Contains("the house bids", FeastRules.Started(HallRules.Birthday, null, "Ira", null, "Sargot"));
        }

        [Fact]
        public void The_end_is_cried_by_kind()
        {
            Assert.Equal("The rites at Sargot are done. The mourners ride home.", FeastRules.Ended(HallRules.Funeral, "Sargot"));
            Assert.Contains("wedding feast at Sargot is ended", FeastRules.Ended(HallRules.Wedding, "Sargot"));
            Assert.Contains("The feast at Sargot is ended", FeastRules.Ended(HallRules.Birthday, "Sargot"));
        }

        [Fact]
        public void A_toast_gives_its_mingle_numbers_once_per_guest_per_gathering()
        {
            Assert.Equal(1, FeastRules.ToastGain(false));
            Assert.Equal(2, FeastRules.ToastGain(true));
            Assert.Equal("feast:town_V1@10.000:lord_1_1", FeastRules.ToastKey(FeastRules.Key("town_V1", 10), "lord_1_1"));
            Assert.NotEqual(FeastRules.ToastKey(FeastRules.Key("town_V1", 10), "lord_1_1"), FeastRules.ToastKey(FeastRules.Key("town_V1", 50), "lord_1_1"));
        }

        [Fact]
        public void A_funeral_is_condolence_and_a_rally_an_ear_never_a_toast()
        {
            Assert.DoesNotContain("cup", FeastRules.ToastLine(HallRules.Funeral));
            Assert.Contains("sorrow", FeastRules.ToastLine(HallRules.Funeral));
            Assert.Contains("cause", FeastRules.ToastLine(HallRules.Rally));
            Assert.Contains("cup", FeastRules.ToastLine(HallRules.Feast));
        }

        [Fact]
        public void The_answer_says_the_warmth_in_words()
        {
            Assert.Contains("generous hall", FeastRules.ToastAnswer(HallRules.Feast, 30));
            Assert.Contains("fine table, and good company", FeastRules.ToastAnswer(HallRules.Feast, 0));
            Assert.Contains("judged you too quickly", FeastRules.ToastAnswer(HallRules.Feast, -5));
            Assert.Contains("heavy day", FeastRules.ToastAnswer(HallRules.Funeral, -50));
            foreach (float r in new[] { -100f, 0f, 50f }) Assert.DoesNotMatch("[0-9]", FeastRules.ToastAnswer(HallRules.Feast, r));
        }

        [Fact]
        public void The_log_names_the_gathering()
        {
            Assert.Equal("the wedding feast of Garios and Ira", FeastRules.Title(HallRules.Wedding, "Derthert", "Garios", "Ira"));
            Assert.Equal("the rites for Garios", FeastRules.Title(HallRules.Funeral, null, "Garios", null));
            Assert.Equal("a feast", FeastRules.Title(HallRules.Feast, null, null, null));
        }

        // ---------------------------------------------------------------- the hall

        [Fact]
        public void Only_gatherings_fill_the_hall()
        {
            foreach (string k in new[] { HallRules.Feast, HallRules.Wedding, HallRules.Funeral, HallRules.Birthday, HallRules.Rally }) Assert.True(HallRules.IsGathering(k));
            Assert.False(HallRules.IsGathering("night"));
            Assert.False(HallRules.IsGathering(""));
            Assert.False(HallRules.IsGathering(null));
        }

        [Fact]
        public void The_couple_takes_the_high_seat_at_a_wedding_only()
        {
            Assert.True(HallRules.HighSeat(HallRules.Wedding));
            Assert.False(HallRules.HighSeat(HallRules.Funeral));
            Assert.False(HallRules.HighSeat(HallRules.Feast));
            Assert.False(HallRules.HighSeat(HallRules.Rally));
        }

        [Fact]
        public void The_real_guests_take_the_places_of_extras_but_the_hall_never_empties()
        {
            Assert.Equal(14, HallRules.Want(HallRules.Feast, 0));
            Assert.Equal(6, HallRules.Want(HallRules.Feast, 8));
            Assert.Equal(4, HallRules.Want(HallRules.Feast, 20));
            Assert.Equal(8, HallRules.Want(HallRules.Funeral, 0));
            Assert.Equal(3, HallRules.Want(HallRules.Funeral, 12));
            Assert.Equal(10, HallRules.Want(HallRules.Rally, -3));
        }

        [Fact]
        public void A_funeral_hall_never_cheers_and_a_feast_does()
        {
            for (int i = 0; i < 8; i++)
            {
                foreach (string p in HallRules.Poses(HallRules.Funeral, i, false)) { Assert.DoesNotContain("cheer", p); Assert.DoesNotContain("applaud", p); }
                foreach (string p in HallRules.Poses(HallRules.Rally, i, false)) Assert.DoesNotContain("cheer", p);
            }
            Assert.StartsWith("act_cheer_", HallRules.Poses(HallRules.Feast, 3, false)[0]);
            Assert.Equal("act_cutscene_wedding_male_loop", HallRules.Poses(HallRules.Wedding, 0, true)[0]);
            Assert.Equal("act_cutscene_wedding_female_loop", HallRules.Poses(HallRules.Wedding, 1, true)[0]);
        }
    }
}
