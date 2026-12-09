using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// loot_bodies (R-59, LOOT_AND_AMBUSH.md): native's loot laid on the man who wore each piece. LootPlan.Lay is the rule: the same
    /// item first, else the same kind, else the least laden body; the dearest piece placed first; goods spread over the least laden.
    /// Ported from the 11-14 console checks (tools/unittests/RuleTests/Program.cs at 9d16660c), same expectations.
    /// </summary>
    public class LootPlanTests
    {
        private const int Sword = 1, Mail = 2, Bow = 3, Spear = 4, Bread = 5;
        private const int KindSword = 10, KindMail = 11, KindBow = 12, KindSpear = 13;

        private static LootPlan.Piece Wear(int item, int kind, int value) => new LootPlan.Piece { Item = item, Kind = kind, Value = value, Wearable = true };
        private static LootPlan.Piece Goods(int item, int value) => new LootPlan.Piece { Item = item, Kind = -1, Value = value, Wearable = false };

        private static LootPlan.Body Man(params int[] wornItemKind)
        {
            var b = new LootPlan.Body { WornItems = new List<int>(), WornKinds = new List<int>() };
            for (int i = 0; i < wornItemKind.Length; i += 2) { b.WornItems.Add(wornItemKind[i]); b.WornKinds.Add(wornItemKind[i + 1]); }
            return b;
        }

        [Fact]
        public void EachPieceLiesOnTheManWhoWoreIt()
        {
            var bodies = new List<LootPlan.Body> { Man(Sword, KindSword), Man(Mail, KindMail), Man(Bow, KindBow) };
            var pieces = new List<LootPlan.Piece> { Wear(Sword, KindSword, 500), Wear(Mail, KindMail, 900), Wear(Bow, KindBow, 300) };
            LootPlan.Result r = LootPlan.Lay(pieces, bodies);
            Assert.Equal(new[] { 0, 1, 2 }, r.Body);
            Assert.Equal(3, r.OnWearer);
            Assert.Equal(0, r.OnKind);
            Assert.Equal(0, r.OnAnyone);
        }

        [Fact]
        public void TwoOfOneSwordGoToTwoMenWhoWoreIt()
        {
            var bodies = new List<LootPlan.Body> { Man(Sword, KindSword), Man(Sword, KindSword) };
            LootPlan.Result r = LootPlan.Lay(new List<LootPlan.Piece> { Wear(Sword, KindSword, 500), Wear(Sword, KindSword, 500) }, bodies);
            Assert.NotEqual(r.Body[0], r.Body[1]);
        }

        [Fact]
        public void APieceNoOneWoreGoesToTheKindThenToAnyone()
        {
            var bodies = new List<LootPlan.Body> { Man(Sword, KindSword), Man(Bow, KindBow) };
            LootPlan.Result r = LootPlan.Lay(new List<LootPlan.Piece> { Wear(99, KindBow, 400) }, bodies);
            Assert.Equal(1, r.Body[0]);
            Assert.Equal(1, r.OnKind);
            Assert.Equal(0, r.OnWearer);

            r = LootPlan.Lay(new List<LootPlan.Piece> { Wear(98, KindSpear, 400) }, new List<LootPlan.Body> { Man(Sword, KindSword), Man(Bow, KindBow) });
            Assert.Equal(1, r.OnAnyone);
            Assert.Equal(0, r.OnWearer);
            Assert.Equal(0, r.OnKind);
        }

        [Fact]
        public void GoodsAreSpreadOverTheLeastLadenAndNeverCountedWearable()
        {
            var bodies = new List<LootPlan.Body> { Man(), Man(), Man() };
            var goods = new List<LootPlan.Piece>();
            for (int i = 0; i < 7; i++) goods.Add(Goods(Bread + i, 10));
            LootPlan.Result r = LootPlan.Lay(goods, bodies);
            Assert.True(bodies.Max(b => b.Laid) - bodies.Min(b => b.Laid) <= 1, $"seven goods over three men leave 3, 2, 2 ({string.Join(",", bodies.Select(b => b.Laid))})");
            Assert.Equal(0, r.OnWearer + r.OnKind + r.OnAnyone);
        }

        [Fact]
        public void EveryPieceIsPlacedExactlyOnceAndTheTotalsAreNatives()
        {
            var bodies = new List<LootPlan.Body> { Man(Sword, KindSword), Man(Mail, KindMail), Man(Bow, KindBow, Spear, KindSpear), Man() };
            var pieces = new List<LootPlan.Piece> { Wear(Sword, KindSword, 500), Wear(Mail, KindMail, 900), Goods(Bread, 10), Wear(Bow, KindBow, 300), Wear(Spear, KindSpear, 120), Goods(Bread, 10), Wear(77, KindMail, 40) };
            LootPlan.Result r = LootPlan.Lay(pieces, bodies);
            Assert.All(r.Body, i => Assert.InRange(i, 0, bodies.Count - 1));
            Assert.Equal(pieces.Count, bodies.Sum(b => b.Laid));
        }

        [Fact]
        public void AnEmptyFieldOrNoBodiesIsANoOp()
        {
            var bodies = new List<LootPlan.Body> { Man(Sword, KindSword) };
            var pieces = new List<LootPlan.Piece> { Wear(Sword, KindSword, 500) };
            Assert.Empty(LootPlan.Lay(new List<LootPlan.Piece>(), bodies).Body);
            Assert.All(LootPlan.Lay(pieces, new List<LootPlan.Body>()).Body, i => Assert.Equal(0, i));   // the caller keeps the loot screen
        }

        [Fact]
        public void ABodyWhoseKitWasNotReadIsGivenGoodsAndNeverCountedAWearer()
        {
            var bodies = new List<LootPlan.Body> { new LootPlan.Body(), Man(Sword, KindSword) };
            LootPlan.Result r = LootPlan.Lay(new List<LootPlan.Piece> { Wear(Sword, KindSword, 500), Goods(Bread, 10) }, bodies);
            Assert.Equal(1, r.Body[0]);   // the sword: the man whose kit was read and who wore one
            Assert.Equal(0, r.Body[1]);   // the goods: the body with least on it
        }

        [Fact]
        public void TheSameInputLaysTheSameWay()
        {
            List<LootPlan.Body> Fresh() => new List<LootPlan.Body> { Man(Sword, KindSword), Man(Mail, KindMail), Man(Bow, KindBow, Spear, KindSpear), Man() };
            var pieces = new List<LootPlan.Piece> { Wear(Sword, KindSword, 500), Wear(Mail, KindMail, 900), Goods(Bread, 10), Wear(Bow, KindBow, 300), Wear(Spear, KindSpear, 120), Goods(Bread, 10), Wear(77, KindMail, 40) };
            Assert.Equal(LootPlan.Lay(pieces, Fresh()).Body, LootPlan.Lay(pieces, Fresh()).Body);
        }

        [Fact]
        public void TheDearestPieceIsPlacedFirstAndAManWhoWoreOneSwordGetsOne()
        {
            var bodies = new List<LootPlan.Body> { Man(Sword, KindSword), Man(Mail, KindMail) };
            LootPlan.Result r = LootPlan.Lay(new List<LootPlan.Piece> { Wear(55, KindSword, 100), Wear(Sword, KindSword, 800) }, bodies);
            Assert.Equal(0, r.Body[1]);   // the dearer sword takes the man who wore it
            Assert.Equal(1, r.OnWearer);
            Assert.Equal(1, r.Body[0]);   // the other goes to the least laden body, not a second sword on the same man
            Assert.Equal(0, r.OnKind);
            Assert.Equal(1, r.OnAnyone);
        }
    }
}
