using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D161 evening life: who goes home when (EveningRules.cs).</summary>
    public class EveningRulesTests
    {
        [Theory]
        [InlineData(6f)]
        [InlineData(12f)]
        [InlineData(16.9f)]
        [InlineData(2f)]
        public void NobodyGoesHomeByDay(float hour) => Assert.Equal(0f, EveningRules.GoneShare(hour, false));

        [Fact]
        public void DarkIsTheNightCastsNotOurs()
        {
            Assert.Equal(0f, EveningRules.GoneShare(19f, true));
            Assert.Equal(0f, EveningRules.GoneShare(23f, true));
        }

        [Fact]
        public void TheShareGrowsThroughTheEveningAndStops()
        {
            float prev = -1f;
            for (float h = 17f; h <= 23.9f; h += 0.25f)
            {
                float s = EveningRules.GoneShare(h, false);
                Assert.True(s >= prev);
                Assert.InRange(s, 0f, EveningRules.FullShare);
                prev = s;
            }
            Assert.Equal(EveningRules.FullShare, EveningRules.GoneShare(20f, false), 3);
            Assert.Equal(EveningRules.FullShare, EveningRules.GoneShare(22f, false), 3);
            Assert.Equal(0.5f * EveningRules.FullShare, EveningRules.GoneShare(18.5f, false), 3);
        }

        [Fact]
        public void TheEveningLeavesSomeAbout() => Assert.True(EveningRules.FullShare < 1f);

        [Theory]
        [InlineData(0, 40, 0.5f, 20)]
        [InlineData(20, 20, 0.5f, 0)]
        [InlineData(25, 15, 0.5f, 0)]   // (more away than wanted: none come back from here)
        [InlineData(0, 10, 0f, 0)]
        [InlineData(5, 0, 0.75f, 0)]    // (nobody left to send)
        [InlineData(0, 3, 0.75f, 2)]
        public void ToSendMakesUpTheShare(int away, int present, float share, int want) =>
            Assert.Equal(want, EveningRules.ToSend(away, present, share));

        [Fact]
        public void ToSendNeverExceedsThosePresent()
        {
            for (int p = 0; p < 50; p++)
                for (int a = 0; a < 50; a += 7)
                    Assert.InRange(EveningRules.ToSend(a, p, 0.75f), 0, p);
        }

        [Theory]
        [InlineData("act_stand_1", true)]
        [InlineData("act_idle_unarmed", true)]
        [InlineData("act_walk_idle_unarmed", true)]
        [InlineData("act_sit_down_1", true)]
        [InlineData("act_cwe_idle_m_3", true)]
        [InlineData("act_none", true)]
        [InlineData(null, true)]
        [InlineData("act_talk_to_3", false)]
        [InlineData("act_listen_1", false)]
        [InlineData("act_gossip_2", false)]
        [InlineData("act_kneel_pray", false)]
        public void PosesAreNeverBusy(string name, bool pose) => Assert.Equal(pose, EveningRules.PoseName(name));

        [Fact]
        public void TalkTurnsAlternate()
        {
            Assert.Equal(0, EveningRules.Speaker(0f));
            Assert.Equal(1, EveningRules.Speaker(EveningRules.TurnSeconds + 0.1f));
            Assert.Equal(0, EveningRules.Speaker(2 * EveningRules.TurnSeconds + 0.1f));
        }

        [Fact]
        public void TalkLengthsStayInRange()
        {
            Assert.Equal(EveningRules.TalkSecondsMin, EveningRules.TalkSeconds(-1));
            Assert.Equal(EveningRules.TalkSecondsMax, EveningRules.TalkSeconds(2));
            Assert.InRange(EveningRules.TalkSeconds(0.5), EveningRules.TalkSecondsMin, EveningRules.TalkSecondsMax);
        }
    }
}
