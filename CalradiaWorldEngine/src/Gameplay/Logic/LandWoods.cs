using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-125 (the valley RPG brief, 2026-11-24; tools/design/VALLEY_ACTIVITIES.md): where the simulation's woods are, as a mask in scene metres
    /// (land_woods_&lt;scene&gt;.tsv, written by tools/design/things_to_do/woods_table.py from S5's land use: closed woodland is 1, everything else 0).
    /// The campaign map's terrain faces know nothing of woods painted onto the ground, so the wildlife planner read the valley's woods as plain land and
    /// never planned a boar there; this is what tells it. Header "# land_woods v1 cell=25 cols=392 rows=392", then a row of '0' and '1' a line, row i the
    /// strip of y from i x cell, column j of x from j x cell. No game types: the xUnit project compiles it (LandWoodsTests).
    /// </summary>
    public sealed class LandWoods
    {
        public float Cell { get; private set; }
        public int Cols { get; private set; }
        public int Rows { get; private set; }
        public int Closed { get; private set; }
        public readonly List<string> Problems = new List<string>();
        private bool[] _wood = new bool[0];

        /// <summary>Is the point in closed woodland? A point off the mask is not.</summary>
        public bool At(float x, float y)
        {
            int j = (int)Math.Floor(x / Cell), i = (int)Math.Floor(y / Cell);
            return j >= 0 && i >= 0 && j < Cols && i < Rows && _wood[i * Cols + j];
        }

        /// <summary>The nearest stand of woods to a point within reach: the centre of the closest closed cell that has at least <paramref name="neighbours"/> closed cells
        /// among its eight (a stray cell is not a wood), and how far it is. False when there is none.</summary>
        public bool Nearest(float x, float y, float reach, out float wx, out float wy, out float metres, int neighbours = 3)
        {
            wx = wy = 0f;
            metres = float.MaxValue;
            if (Cols == 0) return false;
            int r = (int)Math.Ceiling(reach / Cell) + 1;
            int cj = (int)Math.Floor(x / Cell), ci = (int)Math.Floor(y / Cell);
            for (int i = Math.Max(0, ci - r); i <= Math.Min(Rows - 1, ci + r); i++)
            {
                for (int j = Math.Max(0, cj - r); j <= Math.Min(Cols - 1, cj + r); j++)
                {
                    if (!_wood[i * Cols + j]) continue;
                    float px = (j + 0.5f) * Cell, py = (i + 0.5f) * Cell, d = (float)Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
                    if (d >= metres || d > reach) continue;
                    int around = 0;
                    for (int a = -1; a <= 1; a++)
                        for (int b = -1; b <= 1; b++)
                            if ((a != 0 || b != 0) && i + a >= 0 && i + a < Rows && j + b >= 0 && j + b < Cols && _wood[(i + a) * Cols + j + b]) around++;
                    if (around < neighbours) continue;
                    metres = d;
                    wx = px;
                    wy = py;
                }
            }
            return metres <= reach;
        }

        /// <summary>The share of the square of half-side <paramref name="half"/> round a point that is closed woodland (cells counted whole; 0 off the mask).</summary>
        public float Fraction(float x, float y, float half)
        {
            if (Cols == 0) return 0f;
            int j0 = (int)Math.Floor((x - half) / Cell), j1 = (int)Math.Floor((x + half) / Cell), i0 = (int)Math.Floor((y - half) / Cell), i1 = (int)Math.Floor((y + half) / Cell);
            int n = 0, wood = 0;
            for (int i = i0; i <= i1; i++)
            {
                for (int j = j0; j <= j1; j++)
                {
                    n++;
                    if (j >= 0 && i >= 0 && j < Cols && i < Rows && _wood[i * Cols + j]) wood++;
                }
            }
            return n == 0 ? 0f : wood / (float)n;
        }

        /// <summary>Read a file's lines. A bad header leaves an empty mask and says so; a short or odd row is read as far as it goes and said.</summary>
        public static LandWoods Read(IEnumerable<string> lines)
        {
            var w = new LandWoods();
            int row = 0;
            bool header = false;
            foreach (string raw in lines)
            {
                string line = raw == null ? "" : raw.TrimEnd('\r', '\n');
                if (line.Length == 0) continue;
                if (line[0] == '#')
                {
                    if (!header && line.Contains("land_woods"))
                    {
                        header = w.ReadHeader(line);
                        if (!header) return w;
                    }
                    continue;
                }
                if (!header) { w.Problems.Add("no header line (# land_woods v1 cell=25 cols=N rows=N)"); return w; }
                if (row >= w.Rows) { w.Problems.Add($"more rows than the header's {w.Rows}"); break; }
                if (line.Length != w.Cols) w.Problems.Add($"row {row} has {line.Length} cells, the header says {w.Cols}");
                for (int j = 0; j < Math.Min(line.Length, w.Cols); j++)
                {
                    if (line[j] == '1') { w._wood[row * w.Cols + j] = true; w.Closed++; }
                    else if (line[j] != '0') { w.Problems.Add($"row {row} cell {j}: '{line[j]}' is not 0 or 1"); break; }
                }
                row++;
            }
            if (header && row < w.Rows) w.Problems.Add($"{row} rows of the header's {w.Rows}");
            return w;
        }

        private bool ReadHeader(string line)
        {
            float cell = 0f;
            int cols = 0, rows = 0;
            foreach (string token in line.Split(' '))
            {
                int eq = token.IndexOf('=');
                if (eq <= 0) continue;
                string v = token.Substring(eq + 1);
                switch (token.Substring(0, eq))
                {
                    case "cell": float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out cell); break;
                    case "cols": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out cols); break;
                    case "rows": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out rows); break;
                }
            }
            if (cell <= 0f || cols <= 0 || rows <= 0 || (long)cols * rows > 4_000_000L) { Problems.Add($"header '{line}' needs cell, cols and rows (at most 4 million cells)"); return false; }
            Cell = cell;
            Cols = cols;
            Rows = rows;
            _wood = new bool[cols * rows];
            return true;
        }
    }

    /// <summary>
    /// R-125: when wolves are abroad. At night (21-5) as native's wildlife has it; with wildlife_wolves_dusk also from 19 h, in woods: a pack comes for a
    /// rider at dusk where the trees close in, which the brief asks for ("wolves at dusk"). A pack already out stays till dawn whatever the player does.
    /// </summary>
    public static class WolfHours
    {
        public const float DuskFrom = 19f, NightFrom = 21f, DawnTo = 5f, WoodsNeeded = 0.4f;

        /// <summary>May a pack be rolled for now? woodsAround: the share of woodland within 100 m of the player.</summary>
        public static bool MayRoll(float hour, bool duskOn, float woodsAround) =>
            hour >= NightFrom || hour < DawnTo || (duskOn && hour >= DuskFrom && woodsAround >= WoodsNeeded);

        /// <summary>Does a pack that is out still stay out? Dusk counts as its own hours when the switch is on.</summary>
        public static bool Stays(float hour, bool duskOn) => hour >= NightFrom || hour < DawnTo || (duskOn && hour >= DuskFrom);
    }
}
