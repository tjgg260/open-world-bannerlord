using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// R-133 step 5 (re-targeted 2026-11-30 at water_surface.rs): the bake's flow as ONE world-space texture our river pixel
    /// shader reads (slot 14), because water_surface.rs's vertex shader passes no vertex colour. Pure (xUnit RiverFlowTextureTests).
    /// Per ribbon vertex (sections x Across, left to right): the bake's colour (WaterFlowBake: r = 0.5 + 0.5 along, g = 0.5 - 0.5
    /// across, a = foam; along on the section's downstream tangent, across on its left -> right unit, water_bake.py) turned into a
    /// WORLD direction, plus the section's speed. Each quad between two sections of a chunk is filled (two triangles, values
    /// interpolated), then the filled area grows by Grow pixels (each empty pixel takes its filled neighbours' mean), so linear
    /// sampling at a bank never reads "no flow". Texel: r, g = 0.5 + 0.5 x the world direction, b = speed / MaxSpeed (m/s), a = foam.
    /// The shader places it by the mesh's vector argument (origin x, origin y, 1 / extent).
    /// </summary>
    public static class RiverFlowTexture
    {
        public const float MaxSpeed = 3f;   // m/s at b = 1 (the shader's cwe_step uses the same 3)
        public const int Grow = 3;

        public sealed class Result
        {
            public byte[] Rgba;
            public int Size;
            public float OriginX, OriginY, InvExtent;
            public int Filled;
        }

        public static Result Build(float[] lx, float[] ly, float[] rx, float[] ry, float[] speed, uint[] col, int across, int[] c0, int[] c1,
                                   int size = 2048, float margin = 30f)
        {
            int n = lx.Length;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int k = 0; k < n; k++)
            {
                x0 = Math.Min(x0, Math.Min(lx[k], rx[k])); x1 = Math.Max(x1, Math.Max(lx[k], rx[k]));
                y0 = Math.Min(y0, Math.Min(ly[k], ry[k])); y1 = Math.Max(y1, Math.Max(ly[k], ry[k]));
            }
            if (n == 0) { x0 = y0 = 0; x1 = y1 = 1; }
            x0 -= margin; y0 -= margin;
            float extent = Math.Max(x1 + margin - x0, y1 + margin - y0);
            var res = new Result { Size = size, OriginX = x0, OriginY = y0, InvExtent = 1f / extent };
            float px = size / extent;                                   // pixels a metre
            var acc = new float[size * size * 4];
            var hit = new bool[size * size];
            // per vertex: world (dx, dy), speed, foam
            var vd = new float[n * across * 4];
            for (int k = 0; k < n; k++)
            {
                float cx = (lx[k] + rx[k]) * 0.5f, cy = (ly[k] + ry[k]) * 0.5f;
                int kn = k + 1 < n ? k + 1 : k, kp = k > 0 ? k - 1 : k;
                float tx, ty;
                // the downstream tangent: to the next section of the same chunk run, else from the previous one
                if (InChunk(c0, c1, k, k + 1)) { tx = (lx[kn] + rx[kn]) * 0.5f - cx; ty = (ly[kn] + ry[kn]) * 0.5f - cy; }
                else { tx = cx - (lx[kp] + rx[kp]) * 0.5f; ty = cy - (ly[kp] + ry[kp]) * 0.5f; }
                float tl = (float)Math.Sqrt(tx * tx + ty * ty);
                if (tl < 1e-4f) { tx = 1; ty = 0; } else { tx /= tl; ty /= tl; }
                float ax = rx[k] - lx[k], ay = ry[k] - ly[k];
                float al = (float)Math.Sqrt(ax * ax + ay * ay);
                if (al < 1e-4f) { ax = ty; ay = -tx; } else { ax /= al; ay /= al; }
                for (int m = 0; m < across; m++)
                {
                    uint c = col[k * across + m];
                    float along = ((c >> 16) & 255) / 255f * 2f - 1f, acr = -(((c >> 8) & 255) / 255f * 2f - 1f), foam = (c >> 24) / 255f;
                    float dx = along * tx + acr * ax, dy = along * ty + acr * ay;
                    float dl = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (dl < 1e-4f) { dx = tx; dy = ty; } else { dx /= dl; dy /= dl; }
                    int o = (k * across + m) * 4;
                    vd[o] = dx; vd[o + 1] = dy; vd[o + 2] = Math.Max(0f, speed[k]); vd[o + 3] = foam;
                }
            }
            for (int ch = 0; ch < c0.Length; ch++)
                for (int k = c0[ch]; k < c1[ch]; k++)
                    for (int m = 0; m + 1 < across; m++)
                    {
                        int a = k * across + m, b = a + 1, c = (k + 1) * across + m + 1, d = (k + 1) * across + m;
                        Tri(a, b, c); Tri(a, c, d);
                    }
            for (int g = 0; g < Grow; g++) Dilate(acc, hit, size);
            var rgba = new byte[size * size * 4];
            int filled = 0;
            for (int i = 0; i < size * size; i++)
            {
                if (!hit[i]) continue;                                  // (b = 0: no flow; the shader keeps native's there)
                filled++;
                float dx = acc[i * 4], dy = acc[i * 4 + 1];
                float dl = (float)Math.Sqrt(dx * dx + dy * dy);
                if (dl > 1e-4f) { dx /= dl; dy /= dl; }
                rgba[i * 4] = B(0.5f + 0.5f * dx);
                rgba[i * 4 + 1] = B(0.5f + 0.5f * dy);
                rgba[i * 4 + 2] = (byte)Math.Max(1, (int)B(acc[i * 4 + 2] / MaxSpeed));   // (filled water is never b = 0)
                rgba[i * 4 + 3] = B(acc[i * 4 + 3]);
            }
            res.Rgba = rgba;
            res.Filled = filled;
            return res;

            void Tri(int i0, int i1, int i2)
            {
                float X(int v) => (Vx(v) - x0) * px;
                float Y(int v) => (Vy(v) - y0) * px;
                float ax_ = X(i0), ay_ = Y(i0), bx = X(i1), by = Y(i1), cx_ = X(i2), cy_ = Y(i2);
                float den = (by - cy_) * (ax_ - cx_) + (cx_ - bx) * (ay_ - cy_);
                if (Math.Abs(den) < 1e-9f) return;
                int minx = Math.Max(0, (int)Math.Floor(Math.Min(ax_, Math.Min(bx, cx_)))), maxx = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(ax_, Math.Max(bx, cx_))));
                int miny = Math.Max(0, (int)Math.Floor(Math.Min(ay_, Math.Min(by, cy_)))), maxy = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(ay_, Math.Max(by, cy_))));
                for (int yy = miny; yy <= maxy; yy++)
                    for (int xx = minx; xx <= maxx; xx++)
                    {
                        float pxc = xx + 0.5f, pyc = yy + 0.5f;
                        float w0 = ((by - cy_) * (pxc - cx_) + (cx_ - bx) * (pyc - cy_)) / den;
                        float w1 = ((cy_ - ay_) * (pxc - cx_) + (ax_ - cx_) * (pyc - cy_)) / den;
                        float w2 = 1f - w0 - w1;
                        if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;
                        int p = yy * size + xx;
                        for (int ch_ = 0; ch_ < 4; ch_++)
                            acc[p * 4 + ch_] = w0 * vd[i0 * 4 + ch_] + w1 * vd[i1 * 4 + ch_] + w2 * vd[i2 * 4 + ch_];
                        hit[p] = true;
                    }
            }

            float Vx(int v) { int k = v / across, m = v % across; float f = m / (float)(across - 1); return lx[k] + (rx[k] - lx[k]) * f; }
            float Vy(int v) { int k = v / across, m = v % across; float f = m / (float)(across - 1); return ly[k] + (ry[k] - ly[k]) * f; }
        }

        private static bool InChunk(int[] c0, int[] c1, int k, int k2)
        {
            for (int c = 0; c < c0.Length; c++) if (k >= c0[c] && k2 <= c1[c]) return true;
            return false;
        }

        private static void Dilate(float[] acc, bool[] hit, int size)
        {
            var add = new System.Collections.Generic.List<int>();
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int p = y * size + x;
                    if (hit[p]) continue;
                    if ((x > 0 && hit[p - 1]) || (x + 1 < size && hit[p + 1]) || (y > 0 && hit[p - size]) || (y + 1 < size && hit[p + size])) add.Add(p);
                }
            var vals = new float[add.Count * 4];
            for (int i = 0; i < add.Count; i++)
            {
                int p = add[i], x = p % size, y = p / size, cnt = 0;
                foreach (int q in new[] { x > 0 ? p - 1 : -1, x + 1 < size ? p + 1 : -1, y > 0 ? p - size : -1, y + 1 < size ? p + size : -1 })
                {
                    if (q < 0 || !hit[q]) continue;
                    for (int c = 0; c < 4; c++) vals[i * 4 + c] += acc[q * 4 + c];
                    cnt++;
                }
                for (int c = 0; c < 4; c++) vals[i * 4 + c] /= cnt;
            }
            for (int i = 0; i < add.Count; i++)
            {
                for (int c = 0; c < 4; c++) acc[add[i] * 4 + c] = vals[i * 4 + c];
                hit[add[i]] = true;
            }
        }

        private static byte B(float f) => (byte)Math.Round(255f * Math.Min(1f, Math.Max(0f, f)));
    }
}
