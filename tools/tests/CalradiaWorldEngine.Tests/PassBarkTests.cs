using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-148 the lines (pass_barks; AmbientTalkRules.PlanReaction, tools/design/PASS_REACTIONS.md "The lines"): what people say as
    /// they react to the player passing, and their answer to the greeting key.</summary>
    public class PassBarkTests
    {
        private static string RepoPath(params string[] parts) =>
            Path.GetFullPath(Path.Combine(new[] { AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".." }.Concat(parts).ToArray()));

        private static readonly Func<string, string, bool> AllVoiced = (v, k) => v != null;

        private static HashSet<string> Tags(params string[] t) => new HashSet<string>(t) { "anywhere" };

        private static TalkPerson P(int id, string role = "towns") =>
            new TalkPerson { Id = id, Role = role, Voice = role == "guard" ? "guard1" : "towns1", X = 3, Y = 0, Dist = 3, InFront = true, FacesPlayer = true, Free = true };

        private const string Small = TalkTable.Header + "\n" +
            "bark_plain\tbark\tline\t\ttowns\tanywhere\tGood day.\n" +
            "react_greet\tbark\tline\t\ttowns\tanywhere\tGod keep you.\n" +
            "react_greet\tbark\tline\t\ttowns\tanswer anywhere\tAnd good day to you.\n" +
            "react_bow\tbark\tline\t\ttowns\tmale anywhere\tMy lord.\n" +
            "react_bow\tbark\tline\t\ttowns\tfemale anywhere\tMy lady.\n" +
            "react_step_aside\tbark\tline\t\ttowns\tmounted anywhere\tMind the horse!\n" +
            "react_flee\tbark\tline\t\ttowns\tthreatened anywhere\tDon't hurt me!\n";

        private static AmbientTalkRules Rules(string table = Small, int seed = 1) => new AmbientTalkRules(TalkTable.Parse(table), seed);

        /// <summary>A rules object whose chance roll always passes (the answer path needs no roll; for passing reactions, try seeds).</summary>
        private static TalkScene React(AmbientTalkRules r, double now, TalkPerson p, string tag, ICollection<string> tags, bool female = false) =>
            React(r, now, p, tag, tags, out _, female);

        /// <summary>Asks until the chance roll passes (the gap and the person's cooldown are set only when a line is planned); at: when.</summary>
        private static TalkScene React(AmbientTalkRules r, double now, TalkPerson p, string tag, ICollection<string> tags, out double at, bool female = false)
        {
            for (int i = 0; i < 50; i++, now += 1)
            {
                TalkScene s = r.PlanReaction(now, p, tag, false, false, female, tags, AllVoiced);
                if (s != null) { at = now; return s; }
            }
            at = now;
            return null;
        }

        [Fact]
        public void ReactionLinesAreNeverSaidInPassing()
        {
            var r = Rules();
            var tags = Tags("mounted", "male", "answer", "threatened");
            for (int i = 0; i < 40; i++)
            {
                TalkScene s = r.PlanBark(i * 100, new List<TalkPerson> { P(i + 1) }, tags, AllVoiced, false);
                Assert.NotNull(s);
                Assert.Equal("bark_plain", s.SetId);
                r.Ended(s, i * 100 + 1, tags);
            }
        }

        [Fact]
        public void TheLineComesFromTheReactionsOwnSet()
        {
            var r = Rules();
            TalkScene s = React(r, 0, P(1), "react_step_aside", Tags("mounted"));
            Assert.NotNull(s);
            Assert.Equal("Mind the horse!", s.Turns.Single().Line.Text);
            Assert.Equal(1, r.ReactsPlanned);
        }

        [Fact]
        public void TheBowKnowsTheSexOfThePlayer()
        {
            Assert.Equal("My lord.", React(Rules(), 0, P(1), "react_bow", Tags()).Turns[0].Line.Text);
            Assert.Equal("My lady.", React(Rules(), 0, P(1), "react_bow", Tags(), female: true).Turns[0].Line.Text);
        }

        [Fact]
        public void AnswerLinesOnlyAnswerTheGreetingKey()
        {
            for (int seed = 0; seed < 20; seed++)
            {
                TalkScene s = React(Rules(seed: seed), 0, P(1), "react_greet", Tags());
                Assert.Equal("God keep you.", s.Turns[0].Line.Text);
            }
            bool answered = false;
            for (int seed = 0; seed < 20 && !answered; seed++)
                answered = Rules(seed: seed).PlanReaction(0, P(1), "react_greet", true, false, false, Tags(), AllVoiced).Turns[0].Line.Text == "And good day to you.";
            Assert.True(answered);
            Assert.Equal("Don't hurt me!", Rules().PlanReaction(0, P(1), "react_flee", true, true, false, Tags(), AllVoiced).Turns[0].Line.Text);
            Assert.Null(React(Rules(), 0, P(1), "react_flee", Tags()));   // not threatened: no line fits
        }

        [Fact]
        public void ACrowdReactingIsOneVoiceNotAChorus()
        {
            var r = Rules();
            var tags = Tags("mounted");
            TalkScene first = React(r, 0, P(1), "react_step_aside", tags, out double at);
            Assert.NotNull(first);
            for (int i = 2; i < 30; i++)
                Assert.Null(r.PlanReaction(at + 0.5, P(i), "react_step_aside", false, false, false, tags, AllVoiced));   // a bark plays
            r.Ended(first, at + 1, tags);
            for (int i = 2; i < 30; i++)
                Assert.Null(r.PlanReaction(at + 2.9, P(i), "react_step_aside", false, false, false, tags, AllVoiced));   // within the 3 s gap
            Assert.NotNull(React(r, at + 3, P(2), "react_step_aside", tags));                                           // then the next
        }

        [Fact]
        public void TheSamePersonIsNotHeardAgainSoonButAlwaysAnswers()
        {
            var r = Rules();
            var tags = Tags("mounted");
            TalkScene first = React(r, 0, P(1), "react_step_aside", tags, out double at);
            r.Ended(first, at + 1, tags);
            for (double t = at + 4; t < at + 119; t += 3.5)
                Assert.Null(r.PlanReaction(t, P(1), "react_step_aside", false, false, false, tags, AllVoiced));   // under 120 s
            TalkScene answer = r.PlanReaction(at + 60, P(1), "react_greet", true, false, false, tags, AllVoiced);
            Assert.NotNull(answer);                                                                                // the greeting key is always answered
            r.Ended(answer, at + 61, tags);
            Assert.NotNull(React(r, at + 181, P(1), "react_step_aside", tags));                                      // 120 s after the answer
        }

        [Fact]
        public void HowOftenEachReactionIsSaid()
        {
            Assert.Equal(0f, AmbientTalkRules.ReactChance("react_follow"));   // no child's voice is cast
            Assert.Equal(0f, AmbientTalkRules.ReactChance(null));
            Assert.True(AmbientTalkRules.ReactChance("react_stare") < AmbientTalkRules.ReactChance("react_greet"));
            var r = Rules();
            int said = 0;
            for (int i = 0; i < 400; i++)
            {
                TalkScene s = r.PlanReaction(i * 4.0, P(i + 1), "react_greet", false, false, false, Tags(), AllVoiced);
                if (s != null) { said++; r.Ended(s, i * 4.0 + 1, Tags()); }
            }
            Assert.InRange(said, 200, 280);   // 6 in 10
            var off = Rules();
            off.Rate = 0;
            Assert.Null(off.PlanReaction(0, P(1), "react_greet", true, false, false, Tags(), AllVoiced));
        }

        /// <summary>The shipped Vlandian table: every reaction but the child's follow has a line for townsfolk, for a lord and a lady.</summary>
        [Theory]
        [InlineData("react_greet", "towns", "")]
        [InlineData("react_bow", "towns", "")]
        [InlineData("react_bow", "guard", "")]
        [InlineData("react_step_aside", "towns", "mounted")]
        [InlineData("react_step_aside", "guard", "mounted")]
        [InlineData("react_stare", "towns", "armed")]
        [InlineData("react_stare", "guard", "")]
        [InlineData("react_snub", "towns", "")]
        [InlineData("react_flee", "towns", "")]
        public void TheShippedTableHasALineForEachReaction(string tag, string role, string tag2)
        {
            TalkTable t = TalkTable.Parse(File.ReadAllText(RepoPath("CalradiaWorldEngine", "ModuleData", "AmbientTalk", "vlandia.tsv")));
            Assert.True(t.Problems.Count == 0, string.Join(" | ", t.Problems));
            foreach (bool female in new[] { false, true })
            {
                var tags = tag2.Length > 0 ? Tags("street", "day", tag2) : Tags("street", "day");
                TalkScene s = React(new AmbientTalkRules(t, 3), 0, P(1, role), tag, tags, female);
                Assert.True(s != null, $"{tag}: no line for a {role} to a {(female ? "lady" : "lord")}");
            }
        }
    }
}
