using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// R-133 step 5, the square end caps (vc13's river_fast shot: line 6's head drawn as a straight cut across 20+ m of water).
    /// Pure (xUnit RibbonEndsTests). A reach's first or last section that meets no other water -- no section of ANOTHER reach
    /// within Reach x its half width (a confluence, a reach continuing past a fall, a trunk beside a tributary's end all have one)
    /// -- is an open end: the ribbon narrows to a rounded point over its last two sections (width x EndWidth, then x NextWidth)
    /// instead of stopping square. -> per section the width factor (1 = as drawn).
    /// </summary>
    public static class RibbonEnds
    {
        public const float EndWidth = 0.15f, NextWidth = 0.6f, Reach = 1.5f;

        public static float[] Factors(int[] reach, float[] lx, float[] ly, float[] rx, float[] ry)
        {
            int n = reach.Length;
            var f = new float[n];
            for (int k = 0; k < n; k++) f[k] = 1f;
            for (int k = 0; k < n; k++)
            {
                bool start = k == 0 || reach[k - 1] != reach[k];
                bool end = k == n - 1 || reach[k + 1] != reach[k];
                if (!start && !end) continue;
                if (start && end) continue;                       // (a one-section reach: nothing to narrow along)
                float cx = (lx[k] + rx[k]) * 0.5f, cy = (ly[k] + ry[k]) * 0.5f;
                float half = 0.5f * (float)Math.Sqrt((rx[k] - lx[k]) * (rx[k] - lx[k]) + (ry[k] - ly[k]) * (ry[k] - ly[k]));
                float lim = Reach * Math.Max(half, 1f);
                bool meets = false;
                for (int j = 0; j < n && !meets; j++)
                {
                    if (reach[j] == reach[k]) continue;
                    float jx = (lx[j] + rx[j]) * 0.5f, jy = (ly[j] + ry[j]) * 0.5f;
                    float jh = 0.5f * (float)Math.Sqrt((rx[j] - lx[j]) * (rx[j] - lx[j]) + (ry[j] - ly[j]) * (ry[j] - ly[j]));
                    float d = (float)Math.Sqrt((jx - cx) * (jx - cx) + (jy - cy) * (jy - cy));
                    meets = d <= lim + jh;
                }
                if (meets) continue;
                int next = start ? k + 1 : k - 1;
                f[k] = Math.Min(f[k], EndWidth);
                if (next >= 0 && next < n && reach[next] == reach[k]) f[next] = Math.Min(f[next], NextWidth);
            }
            return f;
        }
    }
}
