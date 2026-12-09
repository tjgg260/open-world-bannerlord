using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// V2 on rivers (water_global_height_rivers): what WaterDryDraw's mask needs beyond the field's own cells, with no game types
    /// (tools/tests). The mask is toroidal, n x n RGBA8 texels of 8 m (WaterMaskCode's encoding).
    /// 1. <see cref="Edge"/>: the texels without water (class SEA) beside a river's -- on land or in the real sea, which the field
    ///    does not tell apart; the caller asks the ground.
    /// 2. <see cref="Finish"/>: a land edge texel takes the mean level of the river texels beside it (the surface runs on under the
    ///    bank, so the ground draws the shore and not the 8 m cells); a river texel within easeMetres of the real sea eases from
    ///    calm to the sea's full waves.
    /// </summary>
    internal static class WaterMaskRivers
    {
        internal const byte None = 0, River = 1, Other = 2;      // Other: perched water that is no river, and DRY

        internal static List<int> Edge(byte[] kind, int n)
        {
            var edge = new List<int>();
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                if (kind[i * n + j] != None) continue;
                bool beside = false;
                for (int di = -1; di <= 1 && !beside; di++)
                for (int dj = -1; dj <= 1 && !beside; dj++)
                    beside = kind[((i + di + n) % n) * n + (j + dj + n) % n] == River;
                if (beside) edge.Add(i * n + j);
            }
            return edge;
        }

        /// <summary>sea[k]: edge texel k lies in the real sea (its ground is under the sea's level).</summary>
        internal static void Finish(byte[] px, byte[] kind, int n, float cell, List<int> edge, bool[] sea, float easeMetres)
        {
            // how far each river texel is from the real sea, along the river (8 neighbours, 1 and 1.41 cells), to easeMetres
            var dist = new Dictionary<int, float>();
            var open = new List<int>();
            for (int k = 0; k < edge.Count; k++)
                if (sea[k])
                    Around(edge[k], n, (q, d) =>
                    {
                        if (kind[q] == River && (!dist.TryGetValue(q, out float old) || d * cell < old)) { dist[q] = d * cell; open.Add(q); }
                    });
            for (int at = 0; at < open.Count; at++)      // (relaxed until nothing improves: a few thousand texels at most)
            {
                int p = open[at];
                float here = dist[p];
                Around(p, n, (q, d) =>
                {
                    float to = here + d * cell;
                    if (kind[q] == River && to < easeMetres && (!dist.TryGetValue(q, out float old) || to < old - 0.01f)) { dist[q] = to; open.Add(q); }
                });
            }
            foreach (var kv in dist)
            {
                float t = Math.Max(0f, Math.Min(1f, 1f - kv.Value / easeMetres));
                px[kv.Key * 4 + 3] = (byte)(1 + (int)Math.Round(254 * t * t * (3f - 2f * t)));
            }
            for (int k = 0; k < edge.Count; k++)
            {
                if (sea[k]) continue;
                int sum = 0, count = 0, waves = 1;
                Around(edge[k], n, (q, d) =>
                {
                    if (kind[q] != River) return;
                    sum += (px[q * 4 + 1] << 8) | px[q * 4 + 2];
                    count++;
                    waves = Math.Max(waves, px[q * 4 + 3]);
                });
                if (count == 0) continue;
                int code = (int)Math.Round(sum / (double)count), o = edge[k] * 4;
                px[o] = 255; px[o + 1] = (byte)(code >> 8); px[o + 2] = (byte)(code & 0xFF); px[o + 3] = (byte)waves;
            }
        }

        private static void Around(int p, int n, Action<int, float> visit)
        {
            int i = p / n, j = p % n;
            for (int di = -1; di <= 1; di++)
            for (int dj = -1; dj <= 1; dj++)
                if (di != 0 || dj != 0) visit(((i + di + n) % n) * n + (j + dj + n) % n, di != 0 && dj != 0 ? 1.41421f : 1f);
        }
    }
}
