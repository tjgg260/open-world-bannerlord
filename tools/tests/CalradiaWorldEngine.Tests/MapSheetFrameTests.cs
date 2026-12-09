using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>map_sheet_window_origin (D084): the whole map's sheet on a window world.</summary>
    public class MapSheetFrameTests
    {
        [Fact]
        public void The_valley_window_shifts_by_its_origin()
        {
            MapSheetFrame.Offset(11396f, 16280f, false, out float dx, out float dy);
            Assert.Equal(11396f, dx);
            Assert.Equal(16280f, dy);
            // Sargot's gate: map (207.09, 386.96) x 50 = sheet metres (10354, 19348); the valley's scene puts it at map x 50 - origin.
            float sceneX = 207.0884f * 50f - 11396f, sceneY = 386.9565f * 50f - 16280f;
            Assert.Equal(207.0884f * 50f, sceneX + dx, 2);
            Assert.Equal(386.9565f * 50f, sceneY + dy, 2);
        }

        [Fact]
        public void A_whole_map_world_does_not_move()
        {
            MapSheetFrame.Offset(0f, 0f, false, out float dx, out float dy);
            Assert.Equal(0f, dx);
            Assert.Equal(0f, dy);
        }

        [Fact]
        public void A_world_with_its_own_bake_does_not_move()
        {
            MapSheetFrame.Offset(11396f, 16280f, true, out float dx, out float dy);
            Assert.Equal(0f, dx);
            Assert.Equal(0f, dy);
        }

        [Fact]
        public void An_unreadable_origin_does_not_move()
        {
            MapSheetFrame.Offset(float.NaN, 16280f, false, out float dx, out float dy);
            Assert.Equal(0f, dx);
            Assert.Equal(0f, dy);
        }

        [Theory]
        [InlineData(@"C:\M\CalradiaWorldEngineHybrid\GUI\MapTextures\cwe_naval_x15", "cwe_naval_x15", true)]
        [InlineData(@"C:\M\CalradiaWorldEngineHybrid\GUI\MapTextures\cwe_naval_x15\", "cwe_naval_x15", true)]
        [InlineData("C:/M/GUI/MapTextures/cwe_naval_x15", "CWE_NAVAL_X15", true)]
        [InlineData(@"C:\M\CalradiaWorldEngineHybrid\GUI\MapTextures", "cwe_naval_rm89vc12", false)]
        [InlineData(@"C:\M\CalradiaWorldEngineHybrid\GUI\MapTextures", "", false)]
        [InlineData(null, "cwe_naval_rm89vc12", false)]
        public void Own_bake_is_the_folder_named_for_the_world(string folder, string scene, bool own)
        {
            Assert.Equal(own, MapSheetFrame.IsOwnBake(folder, scene));
        }
    }
}
