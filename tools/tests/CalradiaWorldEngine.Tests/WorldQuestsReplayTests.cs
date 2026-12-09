using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.WorldStory.Sim;
using Xunit;
using Xunit.Abstractions;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// R-126 phase 1, the offline check: the causes six fresh campaigns really had (Fixtures/r126_fresh_campaigns.tsv, from their run logs by
    /// tools/design/world_quests/fresh_runs_fixture.py) go through the director's order and the quest parts, each campaign with its own salt,
    /// over the first three campaign days (a campaign day is 46.6 minutes at real pace: about the first two hours). The director is replayed as
    /// the game runs it: the old causes once a day, 1.5 days apart; causes near the player (robberies, war losses, raids within 8 km) each hour,
    /// half a day apart; four open at most.
    /// Variant B adds, for the three runs that logged no robberies (their land meetings were off, so robberies went unrecorded, not unhappened),
    /// the local causes of one window of S5's 168-day campaign (Fixtures/r126_census_windows.tsv, census.py --fixture).
    /// </summary>
    public class WorldQuestsReplayTests
    {
        private readonly ITestOutputHelper _out;
        public WorldQuestsReplayTests(ITestOutputHelper output) => _out = output;

        private sealed class Row
        {
            public string Run, Cause, Id;
            public float Hour, Distance;
            public string[] Facts;
            public bool Local => Cause == "robbed" || Cause == "warloss" || Cause == "raided";
        }

        private static readonly string[] Runs = { "20261123_190804", "20261123_205538", "20261124_121020", "20261124_135514", "20261124_170731", "20261124_194505" };
        private static readonly string[] Unlogged = { "20261123_190804", "20261124_170731", "20261124_194505" };
        private static readonly int[] Windows = { 0, 18, 36 };
        private const float Hours = 72f;

        private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

        private static IEnumerable<string[]> Read(string name) =>
            File.ReadAllLines(Fixture(name)).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t'));

        private static List<Row> Recorded() => Read("r126_fresh_campaigns.tsv").Select(c => new Row
        {
            // a day's line is logged after the day's events: an opening labelled day N was there during day N (hours (N-1)*24 to N*24)
            Run = c[0], Hour = (int.Parse(c[1]) - 1) * 24f + (c[2] == "robbed" ? 12f : 0f), Cause = c[2], Id = c[3], Distance = float.Parse(c[4], System.Globalization.CultureInfo.InvariantCulture),
            Facts = c[5].Split(','),
        }).ToList();

        private static List<Row> Census(int window, string run) => Read("r126_census_windows.tsv").Where(c => int.Parse(c[0]) == window).Select(c => new Row
        {
            Run = run, Hour = float.Parse(c[1], System.Globalization.CultureInfo.InvariantCulture), Cause = c[2], Id = c[3],
            Distance = float.Parse(c[4], System.Globalization.CultureInfo.InvariantCulture), Facts = c[5].Split(','),
        }).ToList();

        /// <summary>What the director offers in the first <see cref="Hours"/>: (cause, the place or matter, want). world_quests off: the old causes
        /// only, as their old quests.</summary>
        private static List<string> Offers(List<Row> rows, string salt, bool worldQuests)
        {
            var offered = new List<string>();
            var done = new HashSet<string>();
            double nextRealm = 0, nextLocal = 0;
            string last = null;
            for (int h = 1; h <= Hours; h++)
            {
                bool daily = h % 24 == 0;
                foreach (bool local in new[] { false, true })
                {
                    if (offered.Count >= 4) break;
                    if (local && (!worldQuests || h < nextLocal)) continue;
                    if (!local && (!daily || h < nextRealm)) continue;
                    List<Row> open = rows.Where(r => r.Local == local && r.Hour <= h && !done.Contains(r.Id) && (!local || h - r.Hour <= 72f)).ToList();
                    if (open.Count == 0) continue;
                    List<int> order = QuestDirectorRules.Order(open.Select(r => r.Distance).ToList(), open.Select(r => r.Cause).ToList(), open.Select(r => r.Id).ToList(), last, salt);
                    foreach (int i in order.Take(6))
                    {
                        Row r = open[i];
                        done.Add(r.Id);
                        List<QuestPlan> plans = QuestParts.Compose(new QuestCause(r.Cause, r.Id, r.Facts), salt);
                        if (plans.Count == 0) continue;
                        offered.Add($"{Matter(r)}:{plans[0].Want}");
                        last = r.Cause;
                        if (local) nextLocal = h + 12; else nextRealm = h + 36;
                        break;
                    }
                }
            }
            return offered;
        }

        /// <summary>The same matter in two campaigns: the same host, the same claimant, the same village's carts.</summary>
        private static string Matter(Row r)
        {
            string[] p = r.Id.Split(':');
            return p.Length >= 2 ? p[0] + ":" + p[1] : r.Id;
        }

        private static double Jaccard(List<string> a, List<string> b)
        {
            var x = new HashSet<string>(a);
            var y = new HashSet<string>(b);
            int union = x.Union(y).Count();
            return union == 0 ? 1.0 : x.Intersect(y).Count() / (double)union;
        }

        private (double mean, int same, int pairs) Compare(Dictionary<string, List<string>> offers, string what)
        {
            var j = new List<double>();
            int same = 0;
            for (int i = 0; i < Runs.Length; i++)
                for (int k = i + 1; k < Runs.Length; k++)
                {
                    double v = Jaccard(offers[Runs[i]], offers[Runs[k]]);
                    j.Add(v);
                    if (v >= 0.999) same++;
                }
            foreach (string run in Runs) _out.WriteLine($"{what} {run}: {string.Join(", ", offers[run])}");
            _out.WriteLine($"{what}: two campaigns share {100 * j.Average():F0} % of their offers on average; {same} of {j.Count} pairs offer exactly the same");
            return (j.Average(), same, j.Count);
        }

        private Dictionary<string, List<string>> All(Func<string, List<Row>> rowsOf, Func<string, string> salt, bool worldQuests) =>
            Runs.ToDictionary(r => r, r => Offers(rowsOf(r), salt(r), worldQuests));

        [Fact]
        public void Today_the_six_campaigns_start_with_the_same_job_and_phase_one_makes_them_differ()
        {
            List<Row> rec = Recorded();
            Assert.Equal(Runs.Length, rec.Select(r => r.Run).Distinct().Count());

            // Today: no salt, the old causes only. Measured (a Python mirror, 2026-11-24): 53 % shared, 6 of 15 pairs exactly the same (four
            // campaigns open with the count of Battania's host and the letter about Romund's claim).
            var today = Compare(All(run => rec.Where(r => r.Run == run).ToList(), _ => "", false), "today");
            Assert.True(today.mean >= 0.5 && today.same >= 6, $"today {today.mean:F2} shared, {today.same} pairs the same");

            // Phase 1: each campaign its own salt (its UniqueGameId stands in as the run id), the causes near the player too. Measured: 26 %,
            // 3 pairs the same: the three runs that recorded no cause near the player (where only the giver, which this replay can't see, differs).
            var phase1 = Compare(All(run => rec.Where(r => r.Run == run).ToList(), run => "CAMPAIGN_" + run, true), "phase 1, recorded causes");
            Assert.True(phase1.mean < today.mean / 1.5, $"phase 1 {phase1.mean:F2} against today {today.mean:F2}");

            // Variant B: the three runs whose robberies went unlogged get one census window's local causes each.
            var withWindows = Compare(All(run =>
            {
                List<Row> rows = rec.Where(r => r.Run == run).ToList();
                int u = Array.IndexOf(Unlogged, run);
                if (u >= 0) rows.AddRange(Census(Windows[u], run));
                return rows;
            }, run => "CAMPAIGN_" + run, true), "phase 1, unlogged robberies from the census");
            Assert.True(withWindows.mean <= 1.0 / 3.0, $"share {withWindows.mean:F2} above a third");
            Assert.Equal(0, withWindows.same);
        }

        [Fact]
        public void The_same_campaign_replays_to_the_same_offers()
        {
            List<Row> rec = Recorded().Where(r => r.Run == "20261124_121020").ToList();
            Assert.Equal(Offers(rec, "CAMPAIGN_X", true), Offers(rec, "CAMPAIGN_X", true));
        }
    }
}
