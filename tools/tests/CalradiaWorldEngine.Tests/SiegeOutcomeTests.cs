using CalradiaWorldEngine.Gameplay.Sieges;
using Xunit;
using R = CalradiaWorldEngine.Gameplay.Sieges.SiegeAssault.Result;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// SiegeOutcome.Judge (SiegeOutcome.cs, compiled here unchanged): when an in-place assault is over and who won it, the rules in
    /// their order (first match wins). Each test is one rule at its edge: just short of it and just at it.
    /// </summary>
    [Collection("BattleSettings")]   // the defaults read the settings, which BattleSettingsTests reloads
    public class SiegeOutcomeTests
    {
        /// <summary>A middle-of-the-assault snapshot that no rule ends: 300 v 200 on the field, nothing taken, progress just now.</summary>
        private static SiegeOutcome.Snapshot Mid(float t = 100f) => new SiegeOutcome.Snapshot
        {
            T = t, AttStanding = 300, DefStanding = 200, AttInitial = 300, DefInitial = 200, AttFielded = 300, DefFielded = 200,
            LastProgress = t,
        };

        private static SiegeOutcome Rules(bool pullBack = true) => new SiegeOutcome
        {
            PullBackEnabled = pullBack, PullBackAt = 10, HoldSeconds = 30f, KeepHoldSeconds = 20f, StallSeconds = 420f, TimeLimit = 1500f, MinSeconds = 60f,
        };

        [Fact]
        public void Nothing_fielded_is_undecided()
        {
            Assert.Equal(R.Undecided, Rules().Judge(new SiegeOutcome.Snapshot { T = 500f }).Result);
        }

        [Fact]
        public void A_middle_snapshot_is_undecided()
        {
            Assert.Equal(R.Undecided, Rules().Judge(Mid()).Result);
        }

        [Theory]
        [InlineData(true, 10, R.DefendersPulledBack)]   // native's pull-back: the defenders gone, at least 10 of them fled
        [InlineData(true, 9, R.AttackersWon)]
        [InlineData(false, 50, R.AttackersWon)]         // pull-back off (not the player's assault): a plain victory
        public void No_defenders_left(bool pullBack, int fled, R want)
        {
            var s = Mid(5f);   // before MinSeconds too: the native rules don't wait
            s.DefStanding = 0; s.DefRouted = fled;
            Assert.Equal(want, Rules(pullBack).Judge(s).Result);
        }

        [Fact]
        public void No_attackers_left_is_the_defenders_win()
        {
            var s = Mid(5f);
            s.AttStanding = 0;
            Assert.Equal(R.DefendersWon, Rules().Judge(s).Result);
        }

        [Fact]
        public void Reserves_still_to_come_keep_a_side_in()
        {
            var s = Mid();
            s.DefStanding = 0; s.DefReserve = 1;
            Assert.Equal(R.Undecided, Rules().Judge(s).Result);
        }

        [Fact]
        public void The_decisive_rules_wait_for_MinSeconds()
        {
            var s = Mid(59f);
            s.DefFallen = 190; s.DefStanding = 10;   // rule 5 would end it
            Assert.Equal(R.Undecided, Rules().Judge(s).Result);
            s.T = 60f;
            Assert.Equal(R.DefendersPulledBack, Rules().Judge(s).Result);
        }

        /// <summary>Rule 3: a foothold of at least max(12, a tenth of the standing attackers) and twice the defenders near it, held 30 s.</summary>
        [Fact]
        public void The_walls_taken_after_the_hold()
        {
            SiegeOutcome rules = Rules();
            for (float t = 100f; t < 130f; t += 1f)
            {
                var s = Mid(t); s.AttFoothold = 30; s.DefNearFoothold = 15;
                Assert.Equal(R.Undecided, rules.Judge(s).Result);
                Assert.True(rules.Foothold);
            }
            var end = Mid(130f); end.AttFoothold = 30; end.DefNearFoothold = 15;
            Assert.Equal(R.DefendersPulledBack, rules.Judge(end).Result);
            Assert.Equal(R.AttackersWon, Run(Rules(pullBack: false), 30, 15));
        }

        private static R Run(SiegeOutcome rules, int foothold, int near)
        {
            R last = R.Undecided;
            for (float t = 100f; t <= 131f; t += 1f)
            {
                var s = Mid(t); s.AttFoothold = foothold; s.DefNearFoothold = near;
                last = rules.Judge(s).Result;
                if (last != R.Undecided) break;
            }
            return last;
        }

        [Theory]
        [InlineData(29, 0, false)]    // a tenth of 300 is 30
        [InlineData(30, 15, true)]
        [InlineData(30, 16, false)]   // not twice the defenders near it
        public void The_foothold_size(int foothold, int near, bool isFoothold)
        {
            SiegeOutcome rules = Rules();
            var s = Mid(); s.AttFoothold = foothold; s.DefNearFoothold = near;
            rules.Judge(s);
            Assert.Equal(isFoothold, rules.Foothold);
        }

        [Fact]
        public void A_small_assault_needs_12_on_the_walls()
        {
            SiegeOutcome rules = Rules();
            var s = Mid(); s.AttStanding = 50; s.DefStanding = 30; s.AttFoothold = 11;
            rules.Judge(s);
            Assert.False(rules.Foothold);
            s.AttFoothold = 12;
            rules.Judge(s);
            Assert.True(rules.Foothold);
        }

        [Fact]
        public void An_outnumbered_foothold_is_not_held()
        {
            SiegeOutcome rules = Rules();
            var s = Mid(); s.AttStanding = 140; s.DefStanding = 200; s.AttFoothold = 40;   // 140 * 4 < 200 * 3
            rules.Judge(s);
            Assert.False(rules.Foothold);
            s.AttStanding = 150;                                                         // 150 * 4 == 200 * 3
            rules.Judge(s);
            Assert.True(rules.Foothold);
        }

        [Fact]
        public void A_lost_foothold_starts_the_hold_again()
        {
            SiegeOutcome rules = Rules();
            for (float t = 100f; t < 125f; t += 1f) { var s = Mid(t); s.AttFoothold = 30; rules.Judge(s); }
            rules.Judge(Mid(125f));   // lost for a second
            for (float t = 126f; t < 155f; t += 1f) { var s = Mid(t); s.AttFoothold = 30; Assert.Equal(R.Undecided, rules.Judge(s).Result); }
            var end = Mid(156f); end.AttFoothold = 30;
            Assert.Equal(R.DefendersPulledBack, rules.Judge(end).Result);
        }

        /// <summary>Rule 4: the gate broken and 10 attackers at the hall door, twice its defenders, for 20 s.</summary>
        [Fact]
        public void Through_the_gate_to_the_keep()
        {
            SiegeOutcome rules = Rules();
            for (float t = 100f; t < 120f; t += 1f)
            {
                var s = Mid(t); s.GateBroken = true; s.AttAtKeep = 10; s.DefAtKeep = 5;
                Assert.Equal(R.Undecided, rules.Judge(s).Result);
            }
            var end = Mid(120f); end.GateBroken = true; end.AttAtKeep = 10; end.DefAtKeep = 5;
            Assert.Equal(R.DefendersPulledBack, rules.Judge(end).Result);
        }

        [Fact]
        public void The_keep_needs_the_gate_broken()
        {
            SiegeOutcome rules = Rules();
            for (float t = 100f; t <= 140f; t += 1f)
            {
                var s = Mid(t); s.GateBroken = false; s.AttAtKeep = 50;
                Assert.Equal(R.Undecided, rules.Judge(s).Result);
            }
        }

        /// <summary>Rule 5: three quarters of the defenders fallen or fled and the rest outnumbered 4:1.</summary>
        [Theory]
        [InlineData(149, 50, 300, R.Undecided)]          // 149 of 200 out: under three quarters
        [InlineData(150, 50, 300, R.DefendersPulledBack)]
        [InlineData(150, 50, 199, R.Undecided)]          // 50 left against 199: not 4:1
        public void The_defenders_broken(int defOut, int defLeft, int attLeft, R want)
        {
            var s = Mid(); s.DefFallen = defOut; s.DefStanding = defLeft; s.AttStanding = attLeft;
            Assert.Equal(want, Rules().Judge(s).Result);
        }

        /// <summary>Rule 6: 60 % of the attackers fallen or fled and no longer 3:2 up; or half the fielded attackers fled.</summary>
        [Theory]
        [InlineData(179, 121, 80, R.Undecided)]           // 179 of 300 out: under 60 %
        [InlineData(180, 119, 80, R.AttackersRepulsed)]   // 119 left against 80: under 3:2
        [InlineData(180, 120, 80, R.Undecided)]           // exactly 3:2 is still "up"
        public void The_attackers_broken(int attOut, int attLeft, int defLeft, R want)
        {
            var s = Mid(); s.AttFallen = attOut; s.AttStanding = attLeft; s.DefStanding = defLeft;
            Assert.Equal(want, Rules().Judge(s).Result);
        }

        [Theory]
        [InlineData(300, 149, R.Undecided)]
        [InlineData(300, 150, R.AttackersRepulsed)]   // half the fielded attackers fled
        [InlineData(19, 19, R.Undecided)]             // under 20 fielded: the rout rule waits
        public void The_attackers_rout(int fielded, int fled, R want)
        {
            var s = Mid(); s.AttFielded = fielded; s.AttRouted = fled; s.AttInitial = 1000;   // (60 % rule out of reach)
            Assert.Equal(want, Rules().Judge(s).Result);
        }

        /// <summary>Rule 7: no progress for 420 s (unless a foothold is held), or the 1,500 s limit.</summary>
        [Fact]
        public void A_stalled_assault_falls_back()
        {
            var s = Mid(600f); s.LastProgress = 181f;
            Assert.Equal(R.Undecided, Rules().Judge(s).Result);
            s.LastProgress = 180f;
            Assert.Equal(R.AttackersRepulsed, Rules().Judge(s).Result);
            SiegeOutcome off = Rules(); off.StallSeconds = 0f;   // 0 = the stall rule off
            Assert.Equal(R.Undecided, off.Judge(s).Result);
        }

        [Fact]
        public void A_foothold_stops_the_stall()
        {
            var s = Mid(600f); s.LastProgress = 0f; s.AttFoothold = 30;
            Assert.Equal(R.Undecided, Rules().Judge(s).Result);
        }

        [Fact]
        public void The_time_limit()
        {
            var s = Mid(1499f);
            Assert.Equal(R.Undecided, Rules().Judge(s).Result);
            s.T = 1500f; s.LastProgress = 1500f;
            Assert.Equal(R.AttackersRepulsed, Rules().Judge(s).Result);
            s.AttFoothold = 30;
            Assert.Equal(R.DefendersPulledBack, Rules().Judge(s).Result);   // time with the walls held
            SiegeOutcome off = Rules(); off.TimeLimit = 0f;
            s.AttFoothold = 0;
            Assert.Equal(R.Undecided, off.Judge(s).Result);
        }

        [Fact]
        public void Every_end_says_why()
        {
            var s = Mid(5f); s.DefStanding = 0;
            Assert.False(string.IsNullOrEmpty(Rules().Judge(s).Why));
            Assert.Null(Rules().Judge(Mid()).Why);
        }

        [Fact]
        public void The_defaults_follow_the_settings()
        {
            var rules = new SiegeOutcome();
            Assert.Equal(BattleSettings.SiegeHoldSeconds, rules.HoldSeconds);
            Assert.Equal(BattleSettings.SiegeStallSeconds, rules.StallSeconds);
            Assert.Equal(BattleSettings.SiegeTimeLimit, rules.TimeLimit);
            Assert.True(rules.PullBackEnabled);
            Assert.Equal(10, rules.PullBackAt);
        }
    }
}
