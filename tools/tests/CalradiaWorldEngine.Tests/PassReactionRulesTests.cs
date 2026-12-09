using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>pass_reactions / player_greet (R-148): who reacts and how as the player passes (PassReactionRules.cs).</summary>
    public class PassReactionRulesTests
    {
        private static Passer Near(PasserRole role = PasserRole.Townsfolk, float dist = 6f, bool sees = true) =>
            new Passer { Role = role, Dist = dist, Ahead = -2f, Lateral = 5f, Sees = sees };

        private static Dictionary<Reaction, int> Spread(PlayerLook p, Passer o)
        {
            var d = new Dictionary<Reaction, int>();
            for (int i = 0; i < 1000; i++)
            {
                Reaction r = PassReactionRules.Decide(in p, in o, i / 1000.0);
                d.TryGetValue(r, out int n);
                d[r] = n + 1;
            }
            return d;
        }

        private static int Of(Dictionary<Reaction, int> d, Reaction r) => d.TryGetValue(r, out int n) ? n : 0;

        [Fact]
        public void BusyOrFarNeverReacts()
        {
            var p = new PlayerLook { Rank = 2, Hostile = true };
            var busy = Near();
            busy.Busy = true;
            Assert.Equal(Reaction.None, PassReactionRules.Decide(in p, in busy, 0.0));
            var far = Near(dist: 16f);
            Assert.Equal(Reaction.None, PassReactionRules.Decide(in p, in far, 0.0));
        }

        [Fact]
        public void EnemyOfTheRealm_TownsfolkFleeGuardsStare()
        {
            var p = new PlayerLook { Hostile = true };
            var t = Near();
            var c = Near(PasserRole.Child);
            var g = Near(PasserRole.Guard);
            var far = Near(dist: 13f);
            Assert.Equal(Reaction.Flee, PassReactionRules.Decide(in p, in t, 0.9));
            Assert.Equal(Reaction.Flee, PassReactionRules.Decide(in p, in c, 0.9));
            Assert.Equal(Reaction.Stare, PassReactionRules.Decide(in p, in g, 0.0));
            Assert.Equal(Reaction.Stare, PassReactionRules.Decide(in p, in far, 0.0));   // (too far to run: watches)
            var wanted = new PlayerLook { Criminal = true };
            Assert.Equal(Reaction.Flee, PassReactionRules.Decide(in wanted, in t, 0.5));
        }

        [Theory]
        [InlineData(PasserRole.Townsfolk)]
        [InlineData(PasserRole.Guard)]
        [InlineData(PasserRole.Child)]
        public void ARiderInTheLaneMakesAnyoneStepAside(PasserRole role)
        {
            var p = new PlayerLook { Mounted = true, Speed = 3f };
            var o = new Passer { Role = role, Dist = 6f, Ahead = 6f, Lateral = 1f, Sees = false };
            Assert.Equal(Reaction.StepAside, PassReactionRules.Decide(in p, in o, 0.99));
        }

        [Fact]
        public void NoStepAsideOutOfTheLaneBehindOrAtAWalk()
        {
            var p = new PlayerLook { Mounted = true, Speed = 3f };
            var off = new Passer { Dist = 6f, Ahead = 6f, Lateral = 3f };
            var behind = new Passer { Dist = 6f, Ahead = -6f, Lateral = 0f };
            Assert.NotEqual(Reaction.StepAside, PassReactionRules.Decide(in p, in off, 0.99));
            Assert.NotEqual(Reaction.StepAside, PassReactionRules.Decide(in p, in behind, 0.99));
            var slow = new PlayerLook { Mounted = true, Speed = 1f };
            var lane = new Passer { Dist = 6f, Ahead = 6f, Lateral = 0f };
            Assert.NotEqual(Reaction.StepAside, PassReactionRules.Decide(in slow, in lane, 0.99));
        }

        [Fact]
        public void ANobleIsBowedToMostly_ACommonerSeldomGreeted()
        {
            var noble = Spread(new PlayerLook { Rank = 2 }, Near());
            var common = Spread(new PlayerLook { Rank = 0 }, Near());
            Assert.InRange(Of(noble, Reaction.Bow), 750, 850);
            Assert.InRange(Of(common, Reaction.Greet), 150, 250);
            Assert.Equal(0, Of(common, Reaction.Bow));
        }

        [Fact]
        public void GoodRelationGreetsMore_BadRelationSnubs()
        {
            var liked = Spread(new PlayerLook { Relation = 80f }, Near());
            var hated = Spread(new PlayerLook { Relation = -50f }, Near());
            Assert.True(Of(liked, Reaction.Greet) > 350);
            Assert.InRange(Of(hated, Reaction.Snub), 350, 450);
        }

        [Fact]
        public void NoGreetingUnseen()
        {
            var p = new PlayerLook { Rank = 2 };
            var o = Near(sees: false);
            Assert.Equal(Reaction.None, PassReactionRules.Decide(in p, in o, 0.0));
        }

        [Fact]
        public void BloodAndSteel()
        {
            var bloody = new PlayerLook { Bloody = true };
            var close = Near(dist: 4f);
            var guard = Near(PasserRole.Guard, 4f);
            Assert.Equal(Reaction.Flee, PassReactionRules.Decide(in bloody, in close, 0.1));
            Assert.Equal(Reaction.Stare, PassReactionRules.Decide(in bloody, in close, 0.5));
            Assert.Equal(Reaction.Stare, PassReactionRules.Decide(in bloody, in guard, 0.1));
            var armed = new PlayerLook { Armed = true, Rank = 2 };
            var guardUnseeing = Near(PasserRole.Guard, sees: false);
            var t = Near();
            Assert.Equal(Reaction.Stare, PassReactionRules.Decide(in armed, in guardUnseeing, 0.99));
            Assert.Equal(Reaction.Stare, PassReactionRules.Decide(in armed, in t, 0.5));
            Assert.Equal(Reaction.None, PassReactionRules.Decide(in armed, in t, 0.8));
        }

        [Fact]
        public void ChildrenFollowSome_NotAFastRider()
        {
            var walk = Spread(new PlayerLook { Speed = 1.4f }, Near(PasserRole.Child));
            Assert.InRange(Of(walk, Reaction.Follow), 150, 250);
            var fast = Spread(new PlayerLook { Mounted = true, Speed = 6f }, Near(PasserRole.Child));
            Assert.Equal(0, Of(fast, Reaction.Follow));
            var far = Spread(new PlayerLook { Speed = 1.4f }, Near(PasserRole.Child, 12f));
            Assert.Equal(0, Of(far, Reaction.Follow));
        }

        [Fact]
        public void GuardsKeepTheirWatchForCommoners_SaluteLords()
        {
            var common = Spread(new PlayerLook(), Near(PasserRole.Guard));
            Assert.Equal(0, Of(common, Reaction.Greet));
            Assert.InRange(Of(common, Reaction.Stare), 100, 200);
            var lord = Spread(new PlayerLook { Rank = 2 }, Near(PasserRole.Guard));
            Assert.InRange(Of(lord, Reaction.Bow), 750, 850);
        }

        [Theory]
        [InlineData(0f, false, "act_greeting_front_")]
        [InlineData(30f, false, "act_greeting_front_")]
        [InlineData(60f, false, "act_greeting_left_")]
        [InlineData(-60f, false, "act_greeting_right_")]
        [InlineData(-90f, true, "act_greeting_front_")]
        public void GreetingBySide(float deg, bool bow, string prefix)
        {
            for (int d = -3; d < 9; d++)
            {
                string a = PassReactionRules.GreetAction(deg, bow, d == -3 ? int.MinValue : d);
                Assert.StartsWith(prefix, a);
                int k = int.Parse(a.Substring(prefix.Length));
                Assert.InRange(k, 1, 4);
            }
        }

        [Fact]
        public void ScaredClipsInNativesRange()
        {
            for (int d = 0; d < 12; d++)
            {
                Assert.Matches("^act_scared_reaction_[12]$", PassReactionRules.ScaredStart(d));
                Assert.Matches("^act_scared_idle_[123]$", PassReactionRules.ScaredIdle(d));
                Assert.Matches("^act_scared_to_normal_[123]$", PassReactionRules.ScaredEnd(d));
            }
        }

        [Fact]
        public void EveryReactionHasATagAndAHold()
        {
            foreach (Reaction r in Enum.GetValues(typeof(Reaction)))
            {
                if (r == Reaction.None) { Assert.Null(PassReactionRules.Tag(r)); continue; }
                Assert.StartsWith("react_", PassReactionRules.Tag(r));
                Assert.True(PassReactionRules.HoldFor(r, 0.0) > 0f);
                Assert.InRange(PassReactionRules.Delay(r, 0.99), 0f, 0.8f);
            }
        }

        [Fact]
        public void CooldownGapAndCap()
        {
            var rules = new PassReactionRules();
            Assert.True(rules.CanStart(10, 1, Reaction.Greet, 0));
            rules.Started(10, 1);
            Assert.False(rules.CanStart(11, 1, Reaction.Greet, 0));                                 // per person
            Assert.False(rules.CanStart(10.1, 2, Reaction.Greet, 1));                               // the gap between starts
            Assert.True(rules.CanStart(10.1, 2, Reaction.StepAside, 1));                            // safety skips the gap
            Assert.True(rules.CanStart(10.5, 2, Reaction.Greet, 1));
            Assert.False(rules.CanStart(20, 3, Reaction.Flee, PassReactionRules.MaxAtOnce));        // never the cap
            Assert.True(rules.CanStart(10 + PassReactionRules.PersonCooldown, 1, Reaction.Greet, 0));
            Assert.False(rules.CanStart(20, 4, Reaction.None, 0));
        }

        [Fact]
        public void APassedPersonIsNotAskedAgainAndPruneForgets()
        {
            var rules = new PassReactionRules();
            rules.Passed(5, 7);
            Assert.False(rules.CanStart(6, 7, Reaction.Greet, 0));
            rules.Prune(5 + PassReactionRules.PersonCooldown * 2 + 1);
            Assert.Equal(0, rules.Known);
        }

        [Fact]
        public void StepsAwayFromTheLane()
        {
            Assert.Equal(1f, PassReactionRules.StepSide(0.5f));
            Assert.Equal(-1f, PassReactionRules.StepSide(-0.5f));
            Assert.Equal(1f, PassReactionRules.StepSide(0f));
        }
    }
}
