using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>The tests' measure of the player's column in a camp raid (ColumnHurry.JoinedShare). column_hurries_to_fight was removed 11-27 for camp_waits_for_column.</summary>
    public class ColumnHurryTests
    {
        [Fact]
        public void TheJoinedShareCountsTheMenWithinSixtyMetres()
        {
            Assert.Equal(0f, ColumnHurry.JoinedShare(new float[0]));
            Assert.Equal(0.5f, ColumnHurry.JoinedShare(new[] { 60f, 61f }), 3);
            Assert.Equal(0.75f, ColumnHurry.JoinedShare(new[] { 1f, 30f, 59f, 400f }), 3);
        }
    }
}
