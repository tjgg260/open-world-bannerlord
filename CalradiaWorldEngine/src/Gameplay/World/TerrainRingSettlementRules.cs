using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// terrain_ring_settlement_nodes (route A step 3, S5 2026-11-30; 0 = off): the terrain nodes under the native settlements'
    /// own ground, promoted to the fine heights after the player's ring and outside its terrain_ring_max_fine cap. vc13's run 2
    /// shot town_B1 on a coarse node: the ring had stopped at its 30th fine node (cap 30, demotion off) and node 5,4 was the
    /// 31st, so the gate floor drew on the level-7 grid, 1-2 m off the native ground. No engine types here (unit tested).
    /// </summary>
    public static class TerrainRingSettlementRules
    {
        /// <summary>m round a settlement's point that counts as its own ground (the largest core of the vc13 window is
        /// town_V7's 165 m; the rest are 130-160).</summary>
        public const float Reach = 200f;

        /// <summary>Node key as TerrainRing keeps it.</summary>
        public static long Key(int x, int y) => x * 1000L + y;

        /// <summary>The nodes (keys) of an nx by ny grid of nodeSize m whose square comes within reach of a settlement point
        /// (native_settlements_&lt;scene&gt;.tsv rows: id, kind, x, y in scene metres). Rows that do not parse are skipped.</summary>
        public static HashSet<long> Nodes(IEnumerable<string> rows, float nodeSize, int nx, int ny, float reach = Reach)
        {
            var keys = new HashSet<long>();
            if (rows == null || nodeSize <= 0f) return keys;
            foreach (string line in rows)
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#", StringComparison.Ordinal)) continue;
                string[] f = line.Split('\t');
                if (f.Length < 4) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)) continue;
                if (!float.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)) continue;
                int i0 = Math.Max(0, (int)Math.Floor((x - reach) / nodeSize)), i1 = Math.Min(nx - 1, (int)Math.Floor((x + reach) / nodeSize));
                int j0 = Math.Max(0, (int)Math.Floor((y - reach) / nodeSize)), j1 = Math.Min(ny - 1, (int)Math.Floor((y + reach) / nodeSize));
                for (int i = i0; i <= i1; i++)
                    for (int j = j0; j <= j1; j++)
                    {
                        // the nearest point of the node's square to the settlement
                        float qx = Math.Max(i * nodeSize, Math.Min(x, (i + 1) * nodeSize));
                        float qy = Math.Max(j * nodeSize, Math.Min(y, (j + 1) * nodeSize));
                        if ((qx - x) * (qx - x) + (qy - y) * (qy - y) <= reach * reach) keys.Add(Key(i, j));
                    }
            }
            return keys;
        }

        /// <summary>terrain_ring_settlement_reach_m: a coarse settlement node goes fine only when its centre is within the reach of
        /// the player (0 = every settlement node of the map, as before: 367 nodes and about 4 GB on the whole map, filled over the
        /// first minutes of play, run 20261207_222742).</summary>
        public static bool Promote(float distance, float reach) => reach <= 0f || distance <= reach;

        /// <summary>A fine settlement node may go back to coarse (with terrain_ring_demote_at on) once the player is a node past
        /// the reach; never with reach 0.</summary>
        public static bool Demote(float distance, float reach, float nodeSize) => reach > 0f && distance > reach + nodeSize;

        /// <summary>The fine nodes the cap counts: with settlement nodes on, a fine settlement node is not one of them.</summary>
        public static int Capped(IEnumerable<(long Key, bool Fine)> nodes, HashSet<long> settlement)
        {
            int n = 0;
            foreach (var (k, fine) in nodes)
                if (fine && (settlement == null || !settlement.Contains(k))) n++;
            return n;
        }
    }
}
