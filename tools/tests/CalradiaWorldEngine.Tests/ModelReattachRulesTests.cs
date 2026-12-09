using CalradiaWorldEngine.Gameplay.Compat;
using Xunit;
using K = CalradiaWorldEngine.Gameplay.Compat.ModelReattachRules.Kind;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>compat_model_reattach: where a call into the 1.5.7 model stack ends (ModelReattachRules). The cases are the
    /// 12-06 static scan's real stacks (tools/design/MOD_AUDIT.md §9).</summary>
    public class ModelReattachRulesTests
    {
        [Fact]
        public void The_switch_ships_on()
        {
            Assert.True(BattleSettings.CompatModelReattach);
        }

        [Fact]
        public void Native_alone_needs_nothing()
        {
            Assert.Equal(-1, ModelReattachRules.CutAt(new[] { K.Native }));
            Assert.Equal(-1, ModelReattachRules.CutAt(new K[0]));
        }

        [Fact]
        public void Models_that_call_down_reach_native()
        {
            // SettlementLoyaltyModel: SettlementCultureDrift, FourberieNaval, Fourberie, BellumCivile all call BaseModel, then native.
            Assert.Equal(-1, ModelReattachRules.CutAt(new[] { K.Stack, K.Stack, K.Stack, K.Stack, K.Native }));
        }

        [Fact]
        public void A_replacing_model_under_callers_is_where_ours_goes()
        {
            // VolunteerModel: RecruitableMinorFactionTroops calls down to AdonnaysTroopChanger, which never calls native.
            Assert.Equal(1, ModelReattachRules.CutAt(new[] { K.Stack, K.Replace, K.Native }));
        }

        [Fact]
        public void A_model_calling_native_directly_or_not_overriding_lets_ours_run()
        {
            // PartySpeedModel: ChampionsRelics calls down to ImprovedGarrisons, which calls base.CalculateFinalSpeed (native).
            Assert.Equal(-1, ModelReattachRules.CutAt(new[] { K.Stack, K.Base, K.Stack, K.Native }));
            Assert.Equal(-1, ModelReattachRules.CutAt(new[] { K.Stack, K.Inherit }));
        }

        [Fact]
        public void The_top_replacing_wins_even_over_replacers_below()
        {
            Assert.Equal(0, ModelReattachRules.CutAt(new[] { K.Replace, K.Replace, K.Native }));
        }

        [Fact]
        public void Classify_reads_the_override()
        {
            Assert.Equal(K.Inherit, ModelReattachRules.Classify(false, false, false, false));
            Assert.Equal(K.Native, ModelReattachRules.Classify(true, true, false, false));
            Assert.Equal(K.Stack, ModelReattachRules.Classify(true, false, true, true));
            Assert.Equal(K.Base, ModelReattachRules.Classify(true, false, false, true));
            Assert.Equal(K.Replace, ModelReattachRules.Classify(true, false, false, false));
        }
    }
}
