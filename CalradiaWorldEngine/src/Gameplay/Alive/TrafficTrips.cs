using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>One journey kind the road traffic may show (R-159, road_traffic): the settlement ledger's <c>trips</c> row (LAND_MODEL 2.2,
    /// columns from tools/world/ledger_schema.py), or the older <c>land_trips</c> row read into the same shape.</summary>
    public sealed class TrafficTrip
    {
        public string Id = "", From = "", To = "", Purpose = "", Who = "", Src = "", Settlement = "";
        public float PerDay, HourFrom, HourTo = 24f;
        public int People = 1, Beasts;
        /// <summary>The season column as written: digits 1-4 run together ("1234") or listed ("1,3"); empty means every season.</summary>
        public string Seasons = "";
        /// <summary>The ways it goes along, in order (ledger wids; in the 0a ledger and land_trips the old r/p ids).</summary>
        public readonly List<string> Ways = new List<string>();

        /// <summary>A campaign journey is a real party (PartyPresence shows it); every other row is the traffic's to show.</summary>
        public bool Ours => Src != "campaign";

        /// <summary>Whether it runs in a season numbered 1-4 (spring to winter).</summary>
        public bool InSeason(int season) => Seasons.Length == 0 || Seasons.IndexOf((char)('0' + season)) >= 0;
    }

    /// <summary>A way the traffic may walk: its id, polyline (scene metres) and the ledger's rank word (empty when it came from the road graph).</summary>
    public sealed class TrafficWay
    {
        public string Id = "", Rank = "";
        public float[] Xs, Ys;
        public int Tier;
    }

    /// <summary>
    /// The readers of the trips and ways tables, game-free for the xUnit tests. Both read by column name (LAND_MODEL 2.3: "readers read by
    /// column name"): a header line names the columns (the ledger's plain, land_trips' after "# "), other "#" lines are comments.
    /// </summary>
    public static class TrafficTrips
    {
        /// <summary>The ledger's purposes for land_trips' kinds (ledger_schema.py: "land_trips' 'castle' maps to garrison, 'hamlet' to kin").</summary>
        public static string Purpose(string landKind)
        {
            string k = (landKind ?? "").Trim().ToLowerInvariant();
            return k == "castle" ? "garrison" : k == "hamlet" ? "kin" : k;
        }

        /// <summary>A trip's hours, "from-to" (the ledger's "6-20").</summary>
        public static bool Hours(string s, out float from, out float to)
        {
            from = 0f; to = 24f;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string[] p = s.Split('-');
            return p.Length == 2 && Num(p[0], out from) && Num(p[1], out to) && to > from;
        }

        /// <summary>The settlement ledger's trips.tsv.</summary>
        public static List<TrafficTrip> ReadLedger(IEnumerable<string> lines, List<string> problems)
        {
            var o = new List<TrafficTrip>();
            foreach (Func<string, string> r in Rows(lines, problems))
            {
                var t = new TrafficTrip
                {
                    Id = r("tid"), From = r("from"), To = r("to"), Purpose = r("purpose").ToLowerInvariant(), Who = r("who"),
                    Src = r("src").ToLowerInvariant(), Settlement = r("settlement"), Seasons = r("season").Trim(),
                };
                if (t.From.Length == 0 || t.To.Length == 0 || !Num(r("per_day"), out t.PerDay)) { problems.Add($"trip '{t.Id}' is not readable"); continue; }
                if (r("hours").Length > 0 && !Hours(r("hours"), out t.HourFrom, out t.HourTo)) problems.Add($"trip '{t.Id}': hours '{r("hours")}' not read; all day");
                Fill(t, r("people"), r("beasts"), r("ways"));
                o.Add(t);
            }
            return o;
        }

        /// <summary>The older land_trips_&lt;world&gt;.tsv, into the ledger's shape: kind to purpose, run to ledger, path_ids to ways.</summary>
        public static List<TrafficTrip> ReadLandTrips(IEnumerable<string> lines, List<string> problems)
        {
            var o = new List<TrafficTrip>();
            int n = 0;
            foreach (Func<string, string> r in Rows(lines, problems))
            {
                string src = r("src").ToLowerInvariant();
                var t = new TrafficTrip
                {
                    Id = "lt" + n++, From = r("from"), To = r("to"), Purpose = Purpose(r("kind")), Src = src == "run" ? "ledger" : src,
                    Seasons = r("season").Trim(),
                };
                if (t.From.Length == 0 || t.To.Length == 0 || !Num(r("per_day"), out t.PerDay)) { problems.Add($"trip '{t.From}' to '{t.To}' is not readable"); continue; }
                if (Num(r("hour_from"), out float hf)) t.HourFrom = hf;
                if (Num(r("hour_to"), out float ht)) t.HourTo = ht;
                Fill(t, r("people"), r("beasts"), r("path_ids"));
                o.Add(t);
            }
            return o;
        }

        /// <summary>The ledger's ways.tsv: wid to its polyline ("x,y;x,y", scene metres) and rank. Ways without a polyline (the 0a ledger's
        /// r and p rows) are left out.</summary>
        public static Dictionary<string, TrafficWay> ReadWays(IEnumerable<string> lines, List<string> problems)
        {
            var o = new Dictionary<string, TrafficWay>(StringComparer.Ordinal);
            foreach (Func<string, string> r in Rows(lines, problems))
            {
                string id = r("wid"), poly = r("polyline");
                if (id.Length == 0 || poly.Length == 0) continue;
                string[] pts = poly.Split(new[] { ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var xs = new float[pts.Length]; var ys = new float[pts.Length];
                bool ok = pts.Length >= 2;
                for (int i = 0; i < pts.Length && ok; i++)
                {
                    string[] xy = pts[i].Split(',');
                    ok = xy.Length == 2 && Num(xy[0], out xs[i]) && Num(xy[1], out ys[i]);
                }
                if (!ok) { problems.Add($"way '{id}': polyline not read"); continue; }
                o[id] = new TrafficWay { Id = id, Xs = xs, Ys = ys, Rank = r("rank").ToLowerInvariant() };
            }
            return o;
        }

        /// <summary>P3's rank (RoadLifeRules) of a way: the ledger's rank word (main, lane, track, footpath), else the road graph's tier
        /// (T1 a road, T2 a lane, T3 a track); a footpath when neither says.</summary>
        public static int Rank(string ledgerRank, int tier)
        {
            switch (ledgerRank)
            {
                case "main": case "road": return RoadLifeRules.Road;
                case "lane": return RoadLifeRules.Lane;
                case "track": return RoadLifeRules.Track;
                case "footpath": return RoadLifeRules.Footpath;
            }
            return tier == 1 ? RoadLifeRules.Road : tier == 2 ? RoadLifeRules.Lane : tier == 3 ? RoadLifeRules.Track : RoadLifeRules.Footpath;
        }

        /// <summary>A way id's road graph edge: "r64" (land_trips and the 0a ledger) and "g64" (the ledger's graph rows) are edge 64 of
        /// native_road_graph, number for number (land_growth_tables.py). -1 for anything else.</summary>
        public static int GraphEdge(string wid)
        {
            if (wid == null || wid.Length < 2 || (wid[0] != 'r' && wid[0] != 'g')) return -1;
            return int.TryParse(wid.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int e) && e >= 0 ? e : -1;
        }

        private static void Fill(TrafficTrip t, string people, string beasts, string ways)
        {
            if (Num(people, out float p) && p >= 1f) t.People = (int)p;
            if (Num(beasts, out float b) && b >= 0f) t.Beasts = (int)b;
            foreach (string w in ways.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)) t.Ways.Add(w.Trim());
        }

        private static bool Num(string s, out float v) =>
            float.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        /// <summary>Rows as column-name lookups (an absent column reads empty). The header is the first line that is not a "#" comment, or
        /// a "# "-prefixed line holding tabs before any row (land_trips' style).</summary>
        private static IEnumerable<Func<string, string>> Rows(IEnumerable<string> lines, List<string> problems)
        {
            Dictionary<string, int> col = null;
            foreach (string raw in lines)
            {
                if (raw == null) continue;
                string line = raw.TrimEnd('\r', '\n');
                if (line.Trim().Length == 0) continue;
                if (line.StartsWith("#"))
                {
                    if (col == null && line.IndexOf('\t') >= 0) col = Header(line.TrimStart('#', ' '));
                    continue;
                }
                if (col == null) { col = Header(line); continue; }
                string[] f = line.Split('\t');
                Dictionary<string, int> c = col;
                yield return name => c.TryGetValue(name, out int i) && i < f.Length ? f[i].Trim() : "";
            }
            if (col == null) problems?.Add("no header line");
        }

        private static Dictionary<string, int> Header(string line)
        {
            var c = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string[] h = line.Split('\t');
            for (int i = 0; i < h.Length; i++) { string k = h[i].Trim(); if (k.Length > 0 && !c.ContainsKey(k)) c[k] = i; }
            return c;
        }
    }
}
