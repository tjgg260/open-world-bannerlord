using System.Text.RegularExpressions;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>ambush_sites_frame: both readers of the road graph in AmbushSites take the window's origin off, and only there (the source text,
    /// as the engine's Vec2 is not in these tests).</summary>
    public class AmbushFrameTests
    {
        [Fact]
        public void BothReadersTakeTheOriginOff()
        {
            string src = StubShapeTests.Source("Gameplay/Ambush/AmbushSites.cs");
            Assert.Equal(2, Regex.Matches(src, Regex.Escape("pts.Add(new Vec2(x, y) - shift);")).Count);
            Assert.DoesNotContain("pts.Add(new Vec2(x, y));", src);
            Assert.Equal(2, Regex.Matches(src, Regex.Escape("Vec2 shift = GraphShift;")).Count);
            Assert.Contains("BattleSettings.AmbushSitesFrame ? -LivingWorld.MapToScene(Vec2.Zero) : Vec2.Zero", src);
        }

        [Fact]
        public void TheShippedDefaultIsOn() => Assert.Contains("Int(\"ambush_sites_frame\", 1)", StubShapeTests.Source("BattleSettings.cs"));
    }
}
