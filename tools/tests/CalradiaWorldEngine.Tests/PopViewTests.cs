using System;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>pop_view (D069, D075; the user 11-27 "no visible pop in for anything"): what may appear or vanish where the camera looks.
    /// The R1 ride of 11-27 (20261127_071234) had 36 of its 40 party shows at 200-700 m, where the old rule asked nothing.</summary>
    public class PopViewTests
    {
        private static readonly float Fov65 = (float)(65.0 * Math.PI / 180.0);
        private const float Wide = 16f / 9f;
        private static float Cos(double degrees) => (float)Math.Cos(degrees * Math.PI / 180.0);

        [Fact]
        public void AManIsFourPixelsTallAtAboutThreeHundredAndEightyMetresThroughTheNativeLens()
        {
            // 1.8 m x 1080 / (2 tan 32.5 deg x 4) = 381 m; a rider (2.6 m) 551 m.
            Assert.InRange(PopView.TinyMetres(1.8f, Fov65), 378f, 384f);
            Assert.InRange(PopView.TinyMetres(PopView.RiderMetres, Fov65), 546f, 556f);
        }

        [Fact]
        public void ZoomingInMakesTheSameManLargerSoHeCountsFarther()
        {
            float zoomed = PopView.TinyMetres(1.8f, (float)(30.0 * Math.PI / 180.0));
            Assert.True(zoomed > 2f * PopView.TinyMetres(1.8f, Fov65));
        }

        [Fact]
        public void AnUnreadableLensFallsBackToTheNativeSixtyFiveDegrees()
        {
            float native = PopView.TinyMetres(1.8f, Fov65);
            Assert.Equal(native, PopView.TinyMetres(1.8f, float.NaN), 3);
            Assert.Equal(native, PopView.TinyMetres(1.8f, 65f), 3);   // (degrees by mistake: out of range, the default)
        }

        [Fact]
        public void TheOldRuleLetARiderAt450MetresAppearInPlainViewTheNewOneAsksTheRays()
        {
            // The old rule: past 200 m unseen, whatever the camera looks at. Now, straight ahead and over 4 px: only a ray can tell.
            Assert.Equal(PopView.Verdict.AskRay, PopView.Judge(450f, 1f, PopView.RiderMetres, Fov65, Wide));
            Assert.Equal(PopView.Verdict.AskRay, PopView.Judge(250f, 1f, 1.8f, Fov65, Wide));
        }

        [Fact]
        public void PastFourPixelsHeIsUnseenEvenStraightAhead()
        {
            Assert.Equal(PopView.Verdict.Tiny, PopView.Judge(600f, 1f, PopView.RiderMetres, Fov65, Wide));
            Assert.Equal(PopView.Verdict.Tiny, PopView.Judge(400f, 1f, 1.8f, Fov65, Wide));
        }

        [Fact]
        public void BehindTheCameraOrOutsideTheConeIsUnseenAtAnyDistance()
        {
            Assert.Equal(PopView.Verdict.OutOfView, PopView.Judge(300f, -1f, PopView.RiderMetres, Fov65, Wide));
            Assert.Equal(PopView.Verdict.OutOfView, PopView.Judge(50f, Cos(75), PopView.RiderMetres, Fov65, Wide));
            Assert.Equal(PopView.Verdict.AskRay, PopView.Judge(300f, Cos(65), PopView.RiderMetres, Fov65, Wide));
        }

        [Fact]
        public void WithinTwoHundredMetresTheOldConeRuleStandsWithoutARay()
        {
            Assert.Equal(PopView.Verdict.Seen, PopView.Judge(150f, 1f, PopView.RiderMetres, Fov65, Wide));
            Assert.Equal(PopView.Verdict.Seen, PopView.Judge(0.2f, -1f, PopView.RiderMetres, Fov65, Wide));
        }

        [Fact]
        public void ATinyThingCloseByIsUnseenOnlyUnderFourPixels()
        {
            // A hare (0.4 m) is 4 px at 85 m: at 150 m it may come; at 60 m straight ahead it may not.
            Assert.Equal(PopView.Verdict.Tiny, PopView.Judge(150f, 1f, PopView.AnimalMetres("hare"), Fov65, Wide));
            Assert.Equal(PopView.Verdict.Seen, PopView.Judge(60f, 1f, PopView.AnimalMetres("hare"), Fov65, Wide));
        }

        [Fact]
        public void TheConeIsTheOldSeventyDegreesOnANormalScreenAndWidensToAVeryWideScreensCorners()
        {
            Assert.Equal(Cos(70), PopView.ConeCos(Fov65, Wide), 4);
            Assert.Equal(Cos(70), PopView.ConeCos(Fov65, 21f / 9f), 4);
            // 32:9: the corner is about 67 deg off the axis, so the cone is 77 deg.
            float superWide = PopView.ConeCos(Fov65, 32f / 9f);
            Assert.True(superWide < Cos(75) && superWide > Cos(80));
        }

        [Fact]
        public void TheLandOverHisHeadHidesHimAWallMustHideHisMiddleToo()
        {
            // top ray 400 m long hit at 250 m: the land hides him.
            Assert.True(PopView.Occluded(true, 250f, true, 400f, false, 0f, 0f));
            // a body at his top only (a branch, a sign): seen.
            Assert.False(PopView.Occluded(true, 250f, false, 400f, false, 0f, 399f));
            Assert.True(PopView.Occluded(true, 250f, false, 400f, true, 251f, 399f));
            // a hit at the thing itself (within a metre of the top) is no cover; no hit is no cover.
            Assert.False(PopView.Occluded(true, 399.5f, true, 400f, false, 0f, 0f));
            Assert.False(PopView.Occluded(false, 0f, false, 400f, false, 0f, 0f));
        }

        [Fact]
        public void AnimalsAreJudgedForTheirOwnSize()
        {
            Assert.True(PopView.AnimalMetres("hare") < PopView.AnimalMetres("deer"));
            Assert.True(PopView.AnimalMetres("deer") < PopView.AnimalMetres("horse"));
            Assert.Equal(1.6f, PopView.AnimalMetres("unknown"));
            Assert.Equal(1.6f, PopView.AnimalMetres(null));
        }

        [Fact]
        public void ASeenAnswerIsKeptAMomentAHiddenOneOnlyForItsTick()
        {
            var rays = new PopRays(16);
            long a = PopRays.Key(100f, 200f, 30f), b = PopRays.Key(300f, 200f, 30f);
            rays.Put(a, 10f, false);
            rays.Put(b, 10f, true);
            Assert.True(rays.TryGet(a, 10.25f, out bool hidden) && !hidden);
            Assert.False(rays.TryGet(a, 10.35f, out _));   // (past 0.3 s: ask again)
            Assert.True(rays.TryGet(b, 10f, out hidden) && hidden);
            Assert.False(rays.TryGet(b, 10.02f, out _));   // (the next tick: a rider cresting a rise may see him now)
        }

        [Fact]
        public void SpotsInOneFourMetreCellShareAnAnswerOthersDoNot()
        {
            Assert.Equal(PopRays.Key(100.5f, 200.5f, 30.5f), PopRays.Key(103.5f, 203.5f, 31.5f));
            Assert.NotEqual(PopRays.Key(100.5f, 200.5f, 30.5f), PopRays.Key(104.5f, 200.5f, 30.5f));
            Assert.NotEqual(PopRays.Key(-1f, 0f, 0f), PopRays.Key(1f, 0f, 0f));
            var rays = new PopRays(16);
            rays.Put(PopRays.Key(100f, 200f, 30f), 5f, false);
            Assert.False(rays.TryGet(PopRays.Key(500f, 200f, 30f), 5f, out _));
        }

        [Fact]
        public void TheBudgetRefusesRaysPastItsCountUntilTheNextTick()
        {
            var rays = new PopRays(3);
            rays.Tick(1f);
            Assert.True(rays.TakeRay() && rays.TakeRay() && rays.TakeRay());
            Assert.False(rays.TakeRay());
            rays.Tick(1f);   // (the same tick again: still spent)
            Assert.False(rays.TakeRay());
            rays.Tick(1.016f);
            Assert.True(rays.TakeRay());
            Assert.Equal(4, rays.Cast);
            Assert.Equal(2, rays.Refused);
        }

        [Fact]
        public void TheSwitchIsOffUntilItsPair()
        {
            Assert.Contains("Int(\"pop_view\", 0)", StubShapeTests.Source("BattleSettings.cs"));
        }
    }
}
