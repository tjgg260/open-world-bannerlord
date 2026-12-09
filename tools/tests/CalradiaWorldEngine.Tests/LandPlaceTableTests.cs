using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-125: the land simulation's places and what an event may ask of them (LIVING_LAND.md sections 2 and 8).</summary>
    public class LandPlaceTableTests
    {
        private const string Head = "# id\tkind\tx\ty\tz\tfacing\tcause_code\tfounded\tfounder\tfate\tchanged\troles\troad\tlinks\tharvest\tflow\tdied\towner\tculture";
        private const string Mill = "lp_mill_1\tmill\t1000.5\t2000.25\t30\t90\tgrain\t120\tvillage_V1_1\tlived_in\t300\tmiller:6-18;watch:20-6\t140\tmarket:town_V1;shrine:lp_shrine_2\t1.1\t0.2\t\ttown_V1\tvlandia";
        private const string Dead = "lp_hamlet_9\thamlet\t5000\t5000\t31\t0\tplague\t60\t\tdeserted\t280\t\t36\tdeserted_of:lp_hamlet_4\t\t\t14:plague\t\tbattania";

        private static LandPlaceTable Table(params string[] rows) => LandPlaceTable.Read(new[] { Head }.Concat(rows));

        [Fact]
        public void ARowIsReadByName()
        {
            LandPlaceTable t = Table(Mill);
            Assert.Empty(t.Problems);
            LandPlace p = t.Get("lp_mill_1");
            Assert.Equal("mill", p.Kind);
            Assert.Equal(1000.5f, p.X);
            Assert.Equal(90f, p.Facing);
            Assert.Equal(120, p.Founded);
            Assert.Equal(300, p.Changed);
            Assert.Equal(120f, p.Number("founded"));
            Assert.Equal(140f, p.RoadMetres);
            Assert.Equal(0.2f, p.Flow);
            Assert.Equal("town_V1", p.Link("market"));
            Assert.Equal(2, p.Roles.Count);
            Assert.Null(p.Link("kin"));
        }

        [Fact]
        public void TheTableAsSFiveWritesIt()
        {
            // the columns S5 settled on 2026-11-22; a lurk and a kind we don't know are read and simply not told of
            LandPlaceTable t = LandPlaceTable.Read(new[]
            {
                "# id\tkind\tx\ty\tz\tfacing\tuse_x\tuse_y\tradius\tbuilt\towner\towner2\tfounder\tculture\tcause_code\tfounded\tchanged\tfate\tdied\thouseholds\tharvest\tstock\tflow\tmakes\tgrudge\tlinks\troles\troad\tref",
                "lp_alehouse_0\talehouse\t7847.5\t5405.5\t30\t90\t7850\t5400\t20\t6\ttown_EW1\t\ttown_EW1\tempire\tdrinkers\t140\t\tlived_in\t\t5\t\t\t\tbeer\t\tmarket:town_EW1\talewife:8-22\t12\t",
                "lp_lurk_1\tlurk\t100\t200\t5\t0\t\t\t60\t1\t\t\t\t\tlonely\t\t\t\t\t\t\t\t\t\t\t\t\t\t",
                "lp_pound_2\tpound\t300\t200\t5\t0\t\t\t20\t2\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t\t40\t",
            });
            Assert.Empty(t.Problems);
            LandPlace a = t.Get("lp_alehouse_0");
            Assert.Equal("drinkers", a.Cause);
            Assert.Equal("beer", a.Word("makes"));
            Assert.Equal(5f, a.Number("households"));
            Assert.Equal(("alewife", 8f, 22f), a.Roles.Single());
            Assert.Equal(140, a.Founded);
            Assert.Null(a.Number("changed"));
            Assert.Equal(7850f, a.UseX);
            Assert.Equal(6, a.Built);
            Assert.Equal("lived_in", a.Word("fate"));
            Assert.Null(t.Get("lp_lurk_1").Word("fate"));           // natural ground has no fate
            Assert.True(float.IsNaN(t.Get("lp_lurk_1").UseX));
            Assert.Equal(0f, MeetingRules.Tell(t.Get("lp_pound_2").Kind));
        }

        [Fact]
        public void ACauseConditionNeedsTheCodeNotTheSentence()
        {
            LandPlaceTable t = LandPlaceTable.Read(new[] { "# id\tkind\tx\ty\tz\tcause\tcause_code", "a\tcross\t1\t2\t3\tSomeone drowned here\tDROWNED", "b\tcross\t1\t2\t3\tSomeone drowned here\t" });
            PlaceCondition c = PlaceCondition.Parse("cause=drowned", out string error);
            Assert.Null(error);
            Assert.True(c.Holds(t.Get("a")));
            Assert.False(c.Holds(t.Get("b")));
        }

        [Fact]
        public void ColumnsMayComeInAnyOrderAndUnknownOnesAreSkipped()
        {
            LandPlaceTable t = LandPlaceTable.Read(new[] { "# zz\tkind\tid\tz\ty\tx", "9\tshrine\ts1\t5\t20\t10" });
            Assert.Empty(t.Problems);
            Assert.Equal(10f, t.Get("s1").X);
            Assert.Equal(20f, t.Get("s1").Y);
        }

        [Fact]
        public void AnEmptyCellIsUnknownNotZero()
        {
            LandPlace p = Table(Dead).Get("lp_hamlet_9");
            Assert.Null(p.Number("harvest"));
            Assert.Null(p.Number("flow"));
            Assert.Equal(36f, p.Number("road"));
            Assert.Null(p.Word("founder"));           // the file has none
            Assert.Null(p.Number("nothing"));
            Assert.Null(p.Word("grudge"));
            Assert.Equal("14:plague", p.Word("died"));
        }

        [Fact]
        public void BadRowsAreLeftOutAndSaid()
        {
            LandPlaceTable t = Table(Mill, Mill, "x\tmill\tNaNx\t1\t1", "\tmill\t1\t1\t1", "y\tmill\t1\t1\t1\t0\tgrain\t\t\t\t\twatch\t\tmarket\t");
            Assert.Equal(2, t.Places.Count);                              // lp_mill_1 and y
            Assert.Contains(t.Problems, s => s.Contains("id lp_mill_1 twice"));
            Assert.Contains(t.Problems, s => s.Contains("not a number"));
            Assert.Contains(t.Problems, s => s.Contains("no id"));
            Assert.Contains(t.Problems, s => s.Contains("role 'watch'"));
            Assert.Contains(t.Problems, s => s.Contains("link 'market'"));
        }

        [Fact]
        public void NoHeaderIsSaid()
        {
            LandPlaceTable t = LandPlaceTable.Read(new[] { "lp_mill_1\tmill\t1\t2\t3" });
            Assert.Empty(t.Places);
            Assert.Contains(t.Problems, s => s.Contains("no header"));
        }

        [Fact]
        public void PlacesNearAPointComeFromTheGrid()
        {
            LandPlaceTable t = Table(Mill, Dead);
            var near = new List<LandPlace>();
            t.Near(1000f, 2100f, 200f, near);
            Assert.Equal("lp_mill_1", near.Single().Id);
            t.Near(0f, 0f, 100f, near);
            Assert.Empty(near);
            t.Near(3000f, 3500f, 4000f, near);
            Assert.Equal(2, near.Count);
        }

        [Fact]
        public void ARoleCoversItsHoursOverMidnightToo()
        {
            Assert.True(LandPlaceTable.Present(6f, 18f, 12f));
            Assert.False(LandPlaceTable.Present(6f, 18f, 18f));
            Assert.True(LandPlaceTable.Present(20f, 6f, 23f));
            Assert.True(LandPlaceTable.Present(20f, 6f, 5.9f));
            Assert.False(LandPlaceTable.Present(20f, 6f, 12f));
        }

        private static bool Holds(string condition, string row)
        {
            PlaceCondition c = PlaceCondition.Parse(condition, out string error);
            Assert.True(c != null, error);
            return c.Holds(Table(row).Places[0]);
        }

        [Fact]
        public void ConditionsReadTheRow()
        {
            Assert.True(Holds("kind=mill;flow<0.5;fate=lived_in", Mill));
            Assert.False(Holds("kind=mill;flow>0.5", Mill));
            Assert.True(Holds("harvest>=1.1;culture=vlandia", Mill));
            Assert.True(Holds("died~plague;kind=hamlet", Dead));
            Assert.True(Holds("cause!=levy", Dead));
            Assert.True(Holds("", Mill));
        }

        [Fact]
        public void WhatTheRowDoesNotKnowIsNeverTrue()
        {
            Assert.False(Holds("flow<0.5", Dead));
            Assert.False(Holds("flow>=0", Dead));
            Assert.False(Holds("grudge~lp", Mill));
            Assert.True(Holds("grudge!=lp_stone_3", Mill));       // no grudge is not that grudge
        }

        [Fact]
        public void AWrongConditionIsAnErrorNotAnEventThatNeverComes()
        {
            foreach (string bad in new[] { "colour=red", "flow", "flow<low", "kind<3", "died~", "harvest~1" })
                Assert.True(PlaceCondition.Parse(bad, out string error) == null && error != null, bad);
        }
    }
}
