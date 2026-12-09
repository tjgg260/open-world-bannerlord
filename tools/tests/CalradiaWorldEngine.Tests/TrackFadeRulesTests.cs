using CalradiaWorldEngine.Gameplay.Realm;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D074: party_tracks_fade -- a rut never appears or vanishes at once.</summary>
    public class TrackFadeRulesTests
    {
        private const float Show = 160f;   // PartyTracks.ShowMetres: a mark is made within it

        [Fact]
        public void AMarkMadeAtTheShowDistance_IsInvisible()
        {
            Assert.Equal(0f, TrackFadeRules.Alpha(1f, Show, 10f, -1f, Show), 4);
        }

        [Fact]
        public void AMarkMadeClose_StartsInvisible_AndIsWholeAfterTheFade()
        {
            Assert.Equal(0f, TrackFadeRules.Alpha(1f, 20f, 0f, -1f, Show), 4);
            Assert.InRange(TrackFadeRules.Alpha(1f, 20f, 1f, -1f, Show), 0.49f, 0.51f);
            Assert.Equal(1f, TrackFadeRules.Alpha(1f, 20f, TrackFadeRules.Seconds, -1f, Show), 4);
        }

        [Fact]
        public void ALostTrack_FadesOut_ThenIsRemoved()
        {
            Assert.Equal(1f, TrackFadeRules.Alpha(1f, 20f, 30f, 0f, Show), 4);
            Assert.InRange(TrackFadeRules.Alpha(1f, 20f, 30f, 1f, Show), 0.49f, 0.51f);
            Assert.False(TrackFadeRules.FadedOut(1.9f));
            Assert.True(TrackFadeRules.FadedOut(TrackFadeRules.Seconds));
            Assert.False(TrackFadeRules.FadedOut(-1f));
        }

        [Fact]
        public void TheDistanceFade_IsSmoothAndOneWay()
        {
            float last = 2f;
            for (float d = 0f; d <= 240f; d += 5f)
            {
                float a = TrackFadeRules.ByDistance(d, TrackFadeRules.NearMetres, Show);
                Assert.True(a <= last + 1e-6f);
                Assert.True(System.Math.Abs(a - last) < 0.2f || last > 1f);   // no step of a fifth in 5 m
                last = a;
            }
            Assert.Equal(1f, TrackFadeRules.ByDistance(TrackFadeRules.NearMetres, TrackFadeRules.NearMetres, Show), 4);
            Assert.Equal(0f, TrackFadeRules.ByDistance(220f, TrackFadeRules.NearMetres, Show), 4);
        }

        [Fact]
        public void TheAgeFade_StillApplies()
        {
            Assert.Equal(0.25f, TrackFadeRules.Alpha(0.25f, 20f, 30f, -1f, Show), 4);
        }
    }
}
