using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.WorldStory.Sim;
using Xunit;
using Xunit.Abstractions;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-126 phase 2: the pacing rules (Sim/QuestPacing.cs) and the director's near tier (Sim/QuestDirectorRules.cs), pure.</summary>
    public class WorldQuestsPacingTests
    {
        private static readonly PaceRules R = PaceRules.Default;

        [Fact]
        public void The_first_offer_of_a_session_waits_for_nothing()
        {
            Assert.True(QuestPacing.MayOffer(R, new PaceState(), true, false, 0, 0, 0.5, 30, out string why), why);
            Assert.True(QuestPacing.MayOffer(R, null, false, false, 0, 0, 0.5, 30, out why), why);
        }

        [Fact]
        public void The_next_waits_both_play_seconds_and_campaign_hours()
        {
            var s = new PaceState();
            QuestPacing.Offered(s, 10, 100, "hunt");
            // a rest: three campaign days in 60 s of play -- the hours pass, the play doesn't
            Assert.False(QuestPacing.MayOffer(R, s, true, false, 1, 0, 82, 160, out string why));
            Assert.Equal(QuestPacing.SpacePlay, why);
            // riding: five minutes of play but under three campaign hours (5 min is 2.6 h at real pace)
            Assert.False(QuestPacing.MayOffer(R, s, true, false, 1, 0, 12.6, 400, out why));
            Assert.Equal(QuestPacing.SpaceCampaign, why);
            Assert.True(QuestPacing.MayOffer(R, s, true, false, 1, 0, 13.1, 400, out why), why);
        }

        [Fact]
        public void The_cap_holds_far_causes_keep_to_two_slots_and_one_kind_to_two()
        {
            var s = new PaceState();
            Assert.False(QuestPacing.MayOffer(R, s, true, false, 4, 0, 50, 5000, out string why));
            Assert.Equal(QuestPacing.Cap, why);
            Assert.False(QuestPacing.MayOffer(R, s, false, false, 2, 0, 50, 5000, out why));
            Assert.Equal(QuestPacing.NearSlots, why);
            Assert.True(QuestPacing.MayOffer(R, s, false, false, 1, 0, 50, 5000, out why), why);
            Assert.True(QuestPacing.MayOffer(R, s, true, false, 3, 1, 50, 5000, out why), why);
            Assert.False(QuestPacing.MayOffer(R, s, true, false, 3, 2, 50, 5000, out why));
            Assert.Equal(QuestPacing.SameCause, why);
        }

        [Fact]
        public void A_job_the_player_asked_for_waits_only_for_the_cap()
        {
            var s = new PaceState();
            QuestPacing.Offered(s, 10, 100, "hunt");
            Assert.True(QuestPacing.MayOffer(R, s, true, true, 3, 0, 10.1, 101, out string why), why);
            Assert.False(QuestPacing.MayOffer(R, s, true, true, 4, 0, 10.1, 101, out why));
        }

        [Fact]
        public void The_last_shell_goes_to_the_back_and_the_rest_keep_their_order()
        {
            Assert.Equal(new[] { 1, 2, 0 }, QuestPacing.ShellOrder(new[] { "warn", "hunt", "relief" }, "warn"));
            Assert.Equal(new[] { 0, 1 }, QuestPacing.ShellOrder(new[] { "hunt", "warn" }, null));
            Assert.Equal(new[] { 0, 1 }, QuestPacing.ShellOrder(new[] { "hunt", "warn" }, "letter"));
        }

        [Fact]
        public void Near_comes_before_far_whatever_the_distance_and_no_tiers_is_todays_order()
        {
            var d = new List<float> { 120f, 40f, 90f };
            var kinds = new List<string> { "raided", "robbed", "band" };
            var keys = new List<string> { "a", "b", "c" };
            Assert.Equal(new[] { 1, 2, 0 }, QuestDirectorRules.Order(d, kinds, keys, null, ""));
            Assert.Equal(new[] { 1, 2, 0 }, QuestDirectorRules.Order(d, kinds, keys, null, "", null));
            // 40 is far (tier 3), 90 near and heard of (0), 120 near (1)
            var tiers = new List<int> { QuestPacing.Tier(true, false), QuestPacing.Tier(false, false), QuestPacing.Tier(true, true) };
            Assert.Equal(new[] { 2, 0, 1 }, QuestDirectorRules.Order(d, kinds, keys, null, "", tiers));
            Assert.Equal(new[] { 2, 0, 1 }, QuestDirectorRules.Order(d, kinds, keys, null, "SALT", tiers));
        }

        [Fact]
        public void A_band_by_a_village_can_be_hunted_or_warned_of()
        {
            var band = new QuestCause("band", "band:looters_1", new[] { QuestParts.FBand, QuestParts.FRaider, QuestParts.FNext });
            List<QuestPlan> plans = QuestParts.Compose(band, "");
            Assert.Equal(new[] { "hunt", "warn" }, plans.Select(p => p.Shell).ToArray());
            Assert.Empty(QuestParts.Compose(new QuestCause("band", "band:gone"), ""));   // no cause, no quest: a band nobody can find
            Assert.Empty(QuestParts.Problems());
        }
    }

    /// <summary>
    /// R-126 phase 2, the offline check against the two vc6 arms (tree 79422385, world cwe_naval_rm89vc6): the causes they really met
    /// (Fixtures/r126_vc6_arms.tsv, from their logs by tools/design/world_quests/vc6_arms_fixture.py) replayed through phase 1's director and
    /// phase 2's, each arm with its own campaign's salt.
    /// <list type="bullet">
    /// <item>Phase 1 must give what the game gave, or the replay is wrong: L1 nothing; L2 four in under 40 s of play, all over 5 km, and not
    /// the 2.6 km robbery (the cap was full).</item>
    /// <item>Phase 2: an offer within 10 minutes in each arm; none within 5 minutes of another; near before far, so L2's robbery is offered;
    /// the two arms' offers differ.</item>
    /// </list>
    /// What the logs can't give, and the replay leaves out (so it is a floor): bands within 3 km but beyond the 700 m of the "shown" lines;
    /// looted villages; whether a band has a village with a free notable in sight of it (taken as yes); what the player heard and reported.
    /// A band seen at t counts as near from t for two campaign hours; one seen again starts again.
    /// </summary>
    public class WorldQuestsVc6ReplayTests
    {
        private readonly ITestOutputHelper _out;
        public WorldQuestsVc6ReplayTests(ITestOutputHelper output) => _out = output;

        private sealed class Row
        {
            public string Arm, Kind, Id;
            public double T, Hours;
            public float Metres;
            public bool Local;
        }

        public sealed class Offer
        {
            public string Arm, Kind, Id, Shell;
            public double T, Hours;
            public float Metres;
            public override string ToString() => $"{Shell} from {Kind} {Id} at {T / 60:F1} min ({Hours:F1} h), {Metres:F0} m";
        }

        private static readonly Dictionary<string, string> Salt = new Dictionary<string, string> { ["L1"] = "BaY5Z97Qryxe", ["L2"] = "qVSnUrEb9yiM" };
        private const float NearMetres = 3000f, LocalMetres = 8000f;
        private const double BandStays = 2.0;

        private static List<Row> Rows(string arm) => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "r126_vc6_arms.tsv")).Skip(1)
            .Select(l => l.Split('\t')).Where(c => c[0] == arm).Select(c => new Row
            {
                Arm = c[0], T = double.Parse(c[1], CultureInfo.InvariantCulture), Hours = double.Parse(c[2], CultureInfo.InvariantCulture), Kind = c[3], Id = c[4],
                Metres = float.Parse(c[5], CultureInfo.InvariantCulture), Local = c[7] == "1",
            }).ToList();

        /// <summary>Play seconds at a campaign hour: the arm's own clock, piecewise straight between its rows (a rest is three days in a minute).</summary>
        private static double PlayAt(List<Row> rows, double hours)
        {
            var pts = new List<(double h, double t)> { (0, 0) };
            pts.AddRange(rows.Select(r => (r.Hours, r.T)));
            pts.Sort((a, b) => a.h.CompareTo(b.h));
            for (int i = 1; i < pts.Count; i++)
                if (hours <= pts[i].h)
                {
                    double span = pts[i].h - pts[i - 1].h;
                    return span <= 0 ? pts[i].t : pts[i - 1].t + (pts[i].t - pts[i - 1].t) * (hours - pts[i - 1].h) / span;
                }
            return pts[pts.Count - 1].t;
        }

        /// <summary>What we know of a cause, as the quest parts' facts. Not in the log, so taken as true: a band has a next village; the robbed carts
        /// were a village's own goods and their band lived on; a raider or war party was still in the field.</summary>
        private static QuestCause CauseOf(Row r)
        {
            switch (r.Kind)
            {
                case "band": return new QuestCause("band", r.Id, new[] { QuestParts.FBand, QuestParts.FRaider, QuestParts.FNext });
                case "robbed": return new QuestCause("robbed", r.Id, new[] { QuestParts.FGoods, QuestParts.FBand });
                case "raided": return new QuestCause("raided", r.Id, new[] { QuestParts.FVillage, QuestParts.FRaider, QuestParts.FNext });
                case "warloss": return new QuestCause("warloss", r.Id, new[] { QuestParts.FRaider, QuestParts.FNext });
                case "muster": return new QuestCause("muster", r.Id, new[] { QuestParts.FHost, QuestParts.FRaider, QuestParts.FNext });
            }
            return null;
        }

        /// <summary>How long a job stands (days, at least three: ArisingIssue's own floor).</summary>
        private static double Stands(string kind) => kind == "raided" ? 96 : kind == "muster" ? 144 : 72;

        /// <summary>The arm replayed hour by hour. phase2 false: phase 1 as the game ran it (local events hourly, 12 h apart; the realm's daily,
        /// 36 h apart; four at most). phase2 true: plus bands, the near tier, the kept slots, one kind to two, and the spacing.</summary>
        public static List<Offer> Replay(string arm, bool phase2, Func<string, List<string>> rowsLoader = null)
        {
            List<Row> rows = Rows(arm);
            double end = rows.Max(r => r.Hours);
            string salt = Salt[arm];
            // the daily pass: as the game ran it, anchored on L2's muster offer (its day 91078.4); L1 had none
            Row muster = rows.FirstOrDefault(r => r.Kind == "muster");
            int dailyPhase = muster == null ? 0 : (int)Math.Ceiling(muster.Hours) % 24;
            var offers = new List<Offer>();
            var standing = new List<(string kind, double until)>();
            var done = new HashSet<string>();
            var pace = new PaceState();
            PaceRules rules = PaceRules.Default;
            double nextLocal = 0, nextRealm = 0;
            string lastLocal = null, lastRealm = null;
            for (int h = 1; h <= (int)Math.Floor(end); h++)
            {
                standing.RemoveAll(s => s.until <= h);
                double play = PlayAt(rows, h);
                bool daily = h % 24 == dailyPhase;
                foreach (bool local in new[] { false, true })
                {
                    if (standing.Count >= rules.Cap) break;
                    if (!local && !daily) continue;
                    if (!phase2 && (local ? h < nextLocal : h < nextRealm)) continue;
                    // what is open now: events from their hour for their days; a band for two hours from each sighting, once
                    var open = new List<Row>();
                    foreach (Row r in rows)
                    {
                        if (r.Local != local || r.Hours > h || done.Contains(r.Id) || CauseOf(r) == null) continue;
                        if (r.Kind == "band") { if (!phase2 || h - r.Hours > BandStays || r.Metres > NearMetres) continue; }
                        else if (h - r.Hours > (r.Kind == "raided" ? 96 : 72) || r.Metres > LocalMetres) continue;
                        if (open.All(o => o.Id != r.Id)) open.Add(r);
                    }
                    if (open.Count == 0) continue;
                    List<int> tiers = phase2 ? open.Select(r => QuestPacing.Tier(r.Local && r.Metres <= NearMetres, false)).ToList() : null;
                    List<int> order = QuestDirectorRules.Order(open.Select(r => r.Metres / 50f).ToList(), open.Select(r => r.Kind).ToList(), open.Select(r => r.Id).ToList(),
                        local ? lastLocal : lastRealm, salt, tiers);
                    foreach (int i in order.Take(6))
                    {
                        Row r = open[i];
                        bool near = r.Local && r.Metres <= NearMetres;
                        if (phase2 && !QuestPacing.MayOffer(rules, pace, near, false, standing.Count, standing.Count(s => s.kind == r.Kind), h, play, out string _)) continue;
                        done.Add(r.Id);
                        List<QuestPlan> plans = QuestParts.Compose(CauseOf(r), salt);
                        if (plans.Count == 0) continue;
                        QuestPlan plan = phase2 ? plans[QuestPacing.ShellOrder(plans.Select(p => p.Shell).ToList(), pace.LastShell)[0]] : plans[0];
                        offers.Add(new Offer { Arm = arm, Kind = r.Kind, Id = r.Id, Shell = plan.Shell, T = play, Hours = h, Metres = r.Metres });
                        standing.Add((r.Kind, h + Stands(r.Kind)));
                        QuestPacing.Offered(pace, h, play, plan.Shell);
                        if (local) { lastLocal = r.Kind; nextLocal = h + 12; } else { lastRealm = r.Kind; nextRealm = h + 36; }
                        break;
                    }
                }
            }
            return offers;
        }

        private void Show(string what, List<Offer> offers)
        {
            _out.WriteLine($"{what}: {offers.Count} offer(s)");
            foreach (Offer o in offers) _out.WriteLine("  " + o);
        }

        [Fact]
        public void Phase_one_replayed_gives_what_the_game_gave()
        {
            List<Offer> l1 = Replay("L1", false), l2 = Replay("L2", false);
            Show("phase 1, L1", l1);
            Show("phase 1, L2", l2);
            Assert.Empty(l1);
            Assert.Equal(4, l2.Count);
            Assert.True(l2.Max(o => o.T) - l2.Min(o => o.T) < 40.0, "four in under 40 s of play");
            Assert.All(l2, o => Assert.True(o.Metres > 5000f, o.ToString()));
            Assert.DoesNotContain(l2, o => o.Kind == "robbed");
        }

        [Fact]
        public void Phase_two_offers_near_soon_and_one_at_a_time()
        {
            foreach (string arm in new[] { "L1", "L2" })
            {
                List<Offer> offers = Replay(arm, true);
                Show("phase 2, " + arm, offers);
                Assert.NotEmpty(offers);
                Assert.True(offers[0].T <= 600.0, $"{arm}: the first at {offers[0].T / 60:F1} min");
                for (int i = 1; i < offers.Count; i++) Assert.True(offers[i].T - offers[i - 1].T >= 300.0, $"{arm}: {offers[i - 1]} then {offers[i]}");
                Assert.All(offers, o => Assert.True(o.Metres <= NearMetres, $"{arm}: a far offer: {o}"));
                foreach (string shell in offers.Select(o => o.Shell).Distinct())
                    Assert.True(offers.Count(o => o.Shell == shell) <= Math.Max(1, (offers.Count + 1) / 2), $"{arm}: {shell} dominates");
            }
            // the robbery 2.6 km up the road, which phase 1's far burst kept out, now has its slot
            Assert.Contains(Replay("L2", true), o => o.Kind == "robbed");
        }

        [Fact]
        public void The_two_campaigns_offer_different_jobs()
        {
            List<string> Seq(string arm) => Replay(arm, true).Select(o => $"{o.Shell}:{o.Kind}:{o.Id}").ToList();
            Assert.NotEqual(Seq("L1"), Seq("L2"));
            Assert.Equal(Seq("L2"), Seq("L2"));   // the same campaign replays the same
        }
    }
}
