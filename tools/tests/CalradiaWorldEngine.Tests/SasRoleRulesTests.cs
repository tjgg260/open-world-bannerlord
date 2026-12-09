using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>Serve as Soldier's own test (IsEnlisted and not IsOfficer) for a soldier who is given no command in a fight.</summary>
    public class SasRoleRulesTests
    {
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]     // an officer commands
        [InlineData(false, false, false)]   // not serving
        [InlineData(false, true, false)]
        public void A_common_soldier_is_enlisted_and_not_an_officer(bool enlisted, bool officer, bool yes) =>
            Assert.Equal(yes, SasRoleRules.CommonSoldier(enlisted, officer));
    }
}
