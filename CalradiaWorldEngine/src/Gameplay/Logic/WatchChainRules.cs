using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-156 4c, the beacon chain by line of sight (switch beacon_chain_sight; owner R-134), game-free (tests:
    /// WatchChainRulesTests). The builder (tools/world/watch_sight.py, --watch-sight) finds which station each tower, beacon
    /// or fort can see on the drawn ground and writes watch_chain_&lt;scene&gt;.tsv: its next hop is its owner (it sees the
    /// walls), another station of the same owner (on the shortest seen path), or none (blind: nothing it sees carries the
    /// warning on). <c>Wilderness.BeaconChain</c> follows that table; a station the table does not name keeps the old
    /// nearest-station rule.
    /// </summary>
    public static class WatchChainRules
    {
        public enum Hop { Fallback, Owner, Station, Blind }

        /// <summary>A horn from a lighting station is heard within this (m): a war horn carries 1-2 km on open ground.</summary>
        public const float HornHear = 1500f;

        /// <summary>The table's rows: site id -> next ("owner", a station id, or "" for blind). Comment lines (#) and the
        /// header row (id ...) are skipped; a short or malformed row is left out (that site falls back).</summary>
        public static Dictionary<string, string> Parse(IEnumerable<string> lines)
        {
            var next = new Dictionary<string, string>(StringComparer.Ordinal);
            if (lines == null) return next;
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 5 || f[0] == "id" || f[0].Length == 0) continue;
                next[f[0]] = f[4].Trim();
            }
            return next;
        }

        /// <summary>Where a station's warning goes: the table's word, or <see cref="Hop.Fallback"/> when the site is not in
        /// it (or the table is empty). A named next station that is not among the stations is blind (its hop is gone).</summary>
        public static Hop Resolve(string siteId, IReadOnlyDictionary<string, string> table, Func<string, bool> isStation,
                                  out string nextId)
        {
            nextId = null;
            if (table == null || siteId == null || !table.TryGetValue(siteId, out string n)) return Hop.Fallback;
            if (n == "owner") return Hop.Owner;
            if (n.Length == 0 || isStation == null || !isStation(n)) return Hop.Blind;
            nextId = n;
            return Hop.Station;
        }

        /// <summary>The chain's last fire reaches the owner: word for SiegeNews when there is an owner and a host.</summary>
        public static bool TellsOwner(Hop hop, bool hasOwner, bool hasHost) => hop != Hop.Blind && hasOwner && hasHost;

        /// <summary>The horn is heard by the player at this distance (m).</summary>
        public static bool HornHeard(float metres) => metres >= 0f && metres <= HornHear;

        /// <summary>The station's source text for the town's word: "the beacon on the hill by Sargot".</summary>
        public static string Source(string kind, string ownerName)
        {
            string what = kind == "tower" ? "the watchtower" : kind == "fort" ? "the fort" : "the beacon";
            return string.IsNullOrEmpty(ownerName) ? what : string.Format(CultureInfo.InvariantCulture, "{0} near {1}", what, ownerName);
        }
    }
}
