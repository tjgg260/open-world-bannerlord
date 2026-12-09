using System;
using CalradiaWorldEngine.Gameplay.PopIn;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-129 (Gameplay/PopIn/PopTally): the pop-in gate's count per kind. The audit of 2026-11-27 (popin 3, tests 1): the gate logged party men only,
    /// so "0 POP" said nothing of grass, pieces, animals, ships or townsfolk.</summary>
    public class PopTallyTests
    {
        [Fact]
        public void Each_kind_is_counted_on_its_own()
        {
            var t = new PopTally();
            t.Add("animal", true, seen: true, faded: false, pop: true, distanceM: 140f);
            t.Add("animal", true, seen: true, faded: false, pop: true, distanceM: 90f);
            t.Add("animal", false, seen: false, faded: false, pop: false, distanceM: 700f);
            t.Add("piece", true, seen: true, faded: true, pop: false, distanceM: 300f);
            t.Add("piece", true, seen: false, faded: false, pop: false, distanceM: 300f);
            Assert.Equal(5, t.Events);
            Assert.Equal(2, t.Pops);
            Assert.Equal(2, t.Kinds);
            Assert.Equal(3, t.EventsOf("animal"));
            Assert.Equal(2, t.PopsOf("animal"));
            Assert.Equal(0, t.PopsOf("piece"));
            Assert.Equal(0, t.EventsOf("ship"));
            Assert.Equal(new[] { "animal", "piece" }, t.KindsSeen);
        }

        [Fact]
        public void The_table_names_every_wired_kind_even_when_none_came()
        {
            var t = new PopTally();
            t.Add("party", true, true, false, true, 320f);
            t.Add("party", false, true, true, false, 330f);
            t.Add("ship", false, false, false, false, 1500f);
            string table = t.Table(new[] { "party", "townsfolk", "ship", "party" });
            string[] rows = table.Split('\n');
            Assert.Equal("party: 1 in, 1 out, 2 seen (1 faded), 1 POP, nearest 320 m", rows[0]);
            Assert.Equal("townsfolk: none", rows[1]);
            Assert.Equal("ship: 0 in, 1 out, 0 seen (0 faded), 0 POP", rows[2]);
            Assert.Equal("all: 3 events, 1 POP", rows[3]);
            Assert.Equal(4, rows.Length);
            // A kind not named comes after the named ones, in the order it came.
            t.Add("torch", true, false, false, false, 50f);
            rows = t.Table(new[] { "ship" }).Split('\n');
            Assert.Equal("ship: 0 in, 1 out, 0 seen (0 faded), 0 POP", rows[0]);
            Assert.StartsWith("party:", rows[1]);
            Assert.StartsWith("torch:", rows[2]);
        }

        [Fact]
        public void Clearing_starts_a_new_count()
        {
            var t = new PopTally();
            t.Add(null, true, true, false, true, 5f);
            Assert.Equal(1, t.EventsOf(null));
            t.Clear();
            Assert.Equal(0, t.Events);
            Assert.Equal(0, t.Pops);
            Assert.Equal(0, t.Kinds);
            Assert.Equal("all: 0 events, 0 POP", t.Table());
        }

        [Fact]
        public void A_faded_change_is_never_counted_faded_unless_it_was_seen()
        {
            var t = new PopTally();
            t.Add("flock", true, seen: false, faded: true, pop: false, distanceM: 100f);
            Assert.Equal("flock: 1 in, 0 out, 0 seen (0 faded), 0 POP\nall: 1 events, 0 POP", t.Table());
        }

        [Fact]
        public void The_gate_costs_nothing_with_its_switch_off()
        {
            // Every wired caller tests PopLog.On (one settings read) before it builds anything for the gate.
            string log = StubShapeTests.Source("Gameplay/PopIn/PopLog.cs");
            Assert.Contains("public static bool On => BattleSettings.PopGateLog;", log);
            Assert.Contains("if (!BattleSettings.PopGateLog || !camKnown) return;", log);
            Assert.Contains("if (!BattleSettings.PopGateLog) return;", log);
            Assert.Contains("Int(\"pop_gate_log\", 0)", StubShapeTests.Source("BattleSettings.cs"));
        }
    }
}
