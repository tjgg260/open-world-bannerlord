using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (the valley RPG brief; tools/design/VALLEY_ACTIVITIES.md): where the world's water is, as points, for "the brook is that way" and for a place's
    /// distance to water. Read from the module's own water tables: the river ribbons' cross-sections (water_ribbons_&lt;scene&gt;.tsv: reach, line, k, x, y, width,
    /// ...) and the water planes (water_planes_&lt;scene&gt;.tsv: x, y, level, width, depth: a body of water, sampled every <see cref="PlaneStep"/> m). Scene metres.
    /// No game types: the xUnit project compiles it (LandWaterTests).
    /// </summary>
    public sealed class LandWater
    {
        public const float PlaneStep = 40f, GridCell = 128f;
        private readonly Dictionary<long, List<float[]>> _grid = new Dictionary<long, List<float[]>>();
        public int Count { get; private set; }

        private static long Key(int cx, int cy) => ((long)cx << 32) ^ (uint)cy;

        private void Add(float x, float y, float half)
        {
            long k = Key((int)Math.Floor(x / GridCell), (int)Math.Floor(y / GridCell));
            if (!_grid.TryGetValue(k, out List<float[]> cell)) _grid[k] = cell = new List<float[]>();
            cell.Add(new[] { x, y, half });
            Count++;
        }

        private static bool Num(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        /// <summary>A ribbon row: the cross-section's centre and half its width.</summary>
        public void AddRibbon(string line)
        {
            if (string.IsNullOrEmpty(line) || line[0] == '#') return;
            string[] f = line.Split('\t');
            if (f.Length >= 6 && Num(f[3], out float x) && Num(f[4], out float y) && Num(f[5], out float w)) Add(x, y, w * 0.5f);
        }

        /// <summary>A plane row: a body of water of this width and depth (metres) about its point.</summary>
        public void AddPlane(string line)
        {
            if (string.IsNullOrEmpty(line) || line[0] == '#') return;
            string[] f = line.Split('\t');
            if (f.Length < 5 || !Num(f[0], out float x) || !Num(f[1], out float y) || !Num(f[3], out float w) || !Num(f[4], out float h)) return;
            for (int i = 0; i <= (int)(w / PlaneStep); i++)
                for (int j = 0; j <= (int)(h / PlaneStep); j++)
                    Add(x - w * 0.5f + i * PlaneStep, y - h * 0.5f + j * PlaneStep, PlaneStep * 0.5f);
        }

        /// <summary>The nearest water to a point within reach (the edge of a cross-section or a sample); false when there is none.</summary>
        public bool Nearest(float x, float y, float reach, out float wx, out float wy, out float metres)
        {
            wx = wy = 0f;
            metres = float.MaxValue;
            int r = (int)Math.Ceiling((reach + 64f) / GridCell);
            int cx = (int)Math.Floor(x / GridCell), cy = (int)Math.Floor(y / GridCell);
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (!_grid.TryGetValue(Key(cx + dx, cy + dy), out List<float[]> cell)) continue;
                    foreach (float[] p in cell)
                    {
                        float d = Math.Max(0f, (float)Math.Sqrt((p[0] - x) * (p[0] - x) + (p[1] - y) * (p[1] - y)) - p[2]);
                        if (d >= metres) continue;
                        metres = d;
                        wx = p[0];
                        wy = p[1];
                    }
                }
            }
            return metres <= reach;
        }
    }
}
