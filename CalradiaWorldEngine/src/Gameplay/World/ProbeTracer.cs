using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The probe baker's ray tracer (LIGHTING_OWN_BAKER.md step 3): a BVH over a triangle soup and one probe's bake. No game
    /// types, so tools/baker/PrtBake calibrates this same code offline against native's files.
    /// - w: the cosine-weighted share of rays round each direction that reach the sky. The shader adds sky colour x w.
    /// - T: for each ray that hits a surface, how that point answers a sun from s: g(s) = max(0, n.s) x visible(s), projected
    ///   on the engine's basis over s: 1, -sqrt3 y, sqrt3 z, -sqrt3 x (Load 7's fit of the SH), for albedo 1.
    /// Triangles from SoftFrom on let a ray through with chance SoftPass: a canopy's gaps, since opaque cards block too much.
    /// One tracer can be built again and again (<see cref="Build"/>): its arrays are kept while they fit, so a worker baking tile after
    /// tile doesn't put hundreds of MB on the large-object heap each time.
    /// </summary>
    internal sealed class ProbeBvh
    {
        private const int LeafSize = 4, Bins = 16;
        private float[] _v;               // 9 floats a triangle
        private int _triangles;
        private int[] _order;
        private float[] _box;             // 6 floats a node
        private int[] _node;              // 2 ints a node: first child or first triangle; 0 or triangle count
        private float[] _centre, _lo, _hi;
        private int _used;
        public int Triangles => _triangles;
        public int SoftFrom = int.MaxValue;
        public uint SoftPass;   // of 2^32

        private static uint Next(ref uint state)
        {
            state ^= state << 13; state ^= state >> 17; state ^= state << 5;
            return state;
        }

        public ProbeBvh() { }

        public ProbeBvh(float[] triangles) { Build(triangles, triangles.Length / 9); }

        private static void Fit<T>(ref T[] a, int n) { if (a == null || a.Length < n) a = new T[n + n / 4]; }

        /// <summary>The first triangles x 9 floats of v, which the tracer keeps using until the next Build.</summary>
        public void Build(float[] v, int triangles)
        {
            _v = v;
            _triangles = triangles;
            int n = triangles;
            Fit(ref _order, n); Fit(ref _centre, n * 3); Fit(ref _lo, n * 3); Fit(ref _hi, n * 3);
            float[] centre = _centre, lo = _lo, hi = _hi;
            for (int i = 0; i < n; i++)
            {
                _order[i] = i;
                for (int c = 0; c < 3; c++)
                {
                    float a = _v[i * 9 + c], b = _v[i * 9 + 3 + c], d = _v[i * 9 + 6 + c];
                    lo[i * 3 + c] = Math.Min(a, Math.Min(b, d));
                    hi[i * 3 + c] = Math.Max(a, Math.Max(b, d));
                    centre[i * 3 + c] = (lo[i * 3 + c] + hi[i * 3 + c]) / 2;
                }
            }
            int cap = Math.Max(2, 2 * n);
            Fit(ref _box, cap * 6);
            Fit(ref _node, cap * 2);
            _used = 1;
            var stack = new Stack<(int node, int first, int count)>();
            stack.Push((0, 0, n));
            var binCount = new int[Bins];
            var binLo = new float[Bins * 3];
            var binHi = new float[Bins * 3];
            var rightCost = new float[Bins];
            var bl = new float[3]; var bh = new float[3]; var cl = new float[3]; var ch = new float[3];
            while (stack.Count > 0)
            {
                var (node, first, count) = stack.Pop();
                for (int c = 0; c < 3; c++) { bl[c] = cl[c] = float.MaxValue; bh[c] = ch[c] = float.MinValue; }
                for (int k = first; k < first + count; k++)
                {
                    int t = _order[k];
                    for (int c = 0; c < 3; c++)
                    {
                        bl[c] = Math.Min(bl[c], lo[t * 3 + c]); bh[c] = Math.Max(bh[c], hi[t * 3 + c]);
                        cl[c] = Math.Min(cl[c], centre[t * 3 + c]); ch[c] = Math.Max(ch[c], centre[t * 3 + c]);
                    }
                }
                for (int c = 0; c < 3; c++) { _box[node * 6 + c] = bl[c]; _box[node * 6 + 3 + c] = bh[c]; }
                int axis = -1, split = -1;
                float best = float.MaxValue;
                if (count > LeafSize)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        float extent = ch[c] - cl[c];
                        if (extent <= 1e-6f) continue;
                        Array.Clear(binCount, 0, Bins);
                        for (int b = 0; b < Bins; b++)
                            for (int q = 0; q < 3; q++) { binLo[b * 3 + q] = float.MaxValue; binHi[b * 3 + q] = float.MinValue; }
                        for (int k = first; k < first + count; k++)
                        {
                            int t = _order[k];
                            int b = Math.Min(Bins - 1, (int)((centre[t * 3 + c] - cl[c]) / extent * Bins));
                            binCount[b]++;
                            for (int q = 0; q < 3; q++)
                            {
                                binLo[b * 3 + q] = Math.Min(binLo[b * 3 + q], lo[t * 3 + q]);
                                binHi[b * 3 + q] = Math.Max(binHi[b * 3 + q], hi[t * 3 + q]);
                            }
                        }
                        // Each side's cost by a sweep, not bin by bin for every split: the same values (min and max don't round), so the
                        // same tree, at a fraction of the work on the half a million small nodes of a dense town.
                        var upper = Box.Empty;
                        for (int s = Bins - 1; s >= 1; s--) { upper.Add(binCount, binLo, binHi, s); rightCost[s] = upper.Cost; }
                        var lower = Box.Empty;
                        for (int s = 1; s < Bins; s++)
                        {
                            lower.Add(binCount, binLo, binHi, s - 1);
                            float cost = lower.Cost + rightCost[s];
                            if (cost < best) { best = cost; axis = c; split = s; }
                        }
                    }
                }
                if (axis < 0) { _node[node * 2] = first; _node[node * 2 + 1] = count; continue; }
                float e = ch[axis] - cl[axis];
                int i = first, j = first + count - 1;
                while (i <= j)
                {
                    int b = Math.Min(Bins - 1, (int)((centre[_order[i] * 3 + axis] - cl[axis]) / e * Bins));
                    if (b < split) i++;
                    else { int x = _order[i]; _order[i] = _order[j]; _order[j--] = x; }
                }
                int left = i - first;
                if (left == 0 || left == count) left = count / 2;
                int child = _used; _used += 2;
                _node[node * 2] = child; _node[node * 2 + 1] = 0;
                stack.Push((child, first, left));
                stack.Push((child + 1, first + left, count - left));
            }
        }

        /// <summary>Bins gathered into one side of a split: its triangles and bounds, and their surface-area cost.</summary>
        private struct Box
        {
            private int _n;
            private float _x0, _y0, _z0, _x1, _y1, _z1;
            public static Box Empty => new Box { _x0 = float.MaxValue, _y0 = float.MaxValue, _z0 = float.MaxValue, _x1 = float.MinValue, _y1 = float.MinValue, _z1 = float.MinValue };

            public void Add(int[] count, float[] lo, float[] hi, int b)
            {
                if (count[b] == 0) return;
                _n += count[b];
                _x0 = Math.Min(_x0, lo[b * 3]); _y0 = Math.Min(_y0, lo[b * 3 + 1]); _z0 = Math.Min(_z0, lo[b * 3 + 2]);
                _x1 = Math.Max(_x1, hi[b * 3]); _y1 = Math.Max(_y1, hi[b * 3 + 1]); _z1 = Math.Max(_z1, hi[b * 3 + 2]);
            }

            public float Cost
            {
                get
                {
                    if (_n == 0) return 0f;
                    float dx = _x1 - _x0, dy = _y1 - _y0, dz = _z1 - _z0;
                    return _n * (dx * dy + dy * dz + dz * dx);
                }
            }
        }

        /// <summary>The nearest hit: its triangle, or -1. any = stop at the first.</summary>
        public int Trace(float ox, float oy, float oz, float dx, float dy, float dz, float far, bool any, int[] stack, ref uint random, out float distance)
        {
            distance = far;
            int hit = -1, top = 0;
            if (Triangles == 0) return -1;
            float ix = 1f / dx, iy = 1f / dy, iz = 1f / dz;
            stack[top++] = 0;
            while (top > 0)
            {
                int node = stack[--top];
                int b = node * 6;
                float t1 = (_box[b] - ox) * ix, t2 = (_box[b + 3] - ox) * ix;
                float tn = Math.Min(t1, t2), tf = Math.Max(t1, t2);
                t1 = (_box[b + 1] - oy) * iy; t2 = (_box[b + 4] - oy) * iy;
                tn = Math.Max(tn, Math.Min(t1, t2)); tf = Math.Min(tf, Math.Max(t1, t2));
                t1 = (_box[b + 2] - oz) * iz; t2 = (_box[b + 5] - oz) * iz;
                tn = Math.Max(tn, Math.Min(t1, t2)); tf = Math.Min(tf, Math.Max(t1, t2));
                if (tf < 0f || tn > tf || tn > distance) continue;
                int count = _node[node * 2 + 1];
                if (count == 0)
                {
                    stack[top++] = _node[node * 2];
                    stack[top++] = _node[node * 2] + 1;
                    continue;
                }
                int first = _node[node * 2];
                for (int k = first; k < first + count; k++)
                {
                    int t = _order[k] * 9;
                    float ax = _v[t], ay = _v[t + 1], az = _v[t + 2];
                    float e1x = _v[t + 3] - ax, e1y = _v[t + 4] - ay, e1z = _v[t + 5] - az;
                    float e2x = _v[t + 6] - ax, e2y = _v[t + 7] - ay, e2z = _v[t + 8] - az;
                    float px = dy * e2z - dz * e2y, py = dz * e2x - dx * e2z, pz = dx * e2y - dy * e2x;
                    float det = e1x * px + e1y * py + e1z * pz;
                    if (det > -1e-9f && det < 1e-9f) continue;
                    float inv = 1f / det;
                    float sx = ox - ax, sy = oy - ay, sz = oz - az;
                    float u = (sx * px + sy * py + sz * pz) * inv;
                    if (u < 0f || u > 1f) continue;
                    float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
                    float v = (dx * qx + dy * qy + dz * qz) * inv;
                    if (v < 0f || u + v > 1f) continue;
                    float d = (e2x * qx + e2y * qy + e2z * qz) * inv;
                    if (d > 1e-3f && d < distance)
                    {
                        if (t / 9 >= SoftFrom && Next(ref random) < SoftPass) continue;
                        distance = d;
                        hit = t / 9;
                        if (any) return hit;
                    }
                }
            }
            return hit;
        }

        public void Normal(int tri, float dx, float dy, float dz, out float nx, out float ny, out float nz)
        {
            int t = tri * 9;
            float e1x = _v[t + 3] - _v[t], e1y = _v[t + 4] - _v[t + 1], e1z = _v[t + 5] - _v[t + 2];
            float e2x = _v[t + 6] - _v[t], e2y = _v[t + 7] - _v[t + 1], e2z = _v[t + 8] - _v[t + 2];
            nx = e1y * e2z - e1z * e2y; ny = e1z * e2x - e1x * e2z; nz = e1x * e2y - e1y * e2x;
            float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l < 1e-12f) { nx = ny = 0f; nz = 1f; return; }
            nx /= l; ny /= l; nz /= l;
            if (nx * dx + ny * dy + nz * dz > 0f) { nx = -nx; ny = -ny; nz = -nz; }   // facing the ray: two-sided
        }
    }

    internal static class ProbeBake
    {
        public const int Output = 30, StackSize = 256;   // w[6], then T[6][4]
        private const float Far = 3000f, Root3 = 1.7320508f;
        // +X, +Y, -X, -Y, down, up
        private static readonly float[,] Axes = { { 1, 0, 0 }, { 0, 1, 0 }, { -1, 0, 0 }, { 0, -1, 0 }, { 0, 0, -1 }, { 0, 0, 1 } };

        /// <summary>The sun's directions over the whole sphere (Fibonacci): T is a function of any sun.</summary>
        public static float[] Suns(int count)
        {
            var sun = new float[count * 3];
            for (int i = 0; i < count; i++)
            {
                float z = 1f - 2f * (i + 0.5f) / count, r = (float)Math.Sqrt(Math.Max(0f, 1f - z * z)), a = i * 2.39996323f;
                sun[i * 3] = r * (float)Math.Cos(a); sun[i * 3 + 1] = r * (float)Math.Sin(a); sun[i * 3 + 2] = z;
            }
            return sun;
        }

        /// <summary>One probe into output[at .. at + Output]; returns the rays cast. side x side rays a direction.</summary>
        public static long Probe(ProbeBvh bvh, float ox, float oy, float oz, int side, float[] sun, int[] stack, int seed, float[] output, int at)
        {
            var rng = new Random(seed);
            uint random = (uint)(seed * 2654435761u + 1u) | 1u;
            int suns = sun.Length / 3;
            long rays = 0;
            var t = new double[4];
            for (int d = 0; d < 6; d++)
            {
                float ax = Axes[d, 0], ay = Axes[d, 1], az = Axes[d, 2];
                // A frame round the axis.
                float ux = Math.Abs(az) > 0.5f ? 1f : 0f, uy = 0f, uz = Math.Abs(az) > 0.5f ? 0f : 1f;
                float vx = ay * uz - az * uy, vy = az * ux - ax * uz, vz = ax * uy - ay * ux;
                int misses = 0, count = side * side;
                Array.Clear(t, 0, 4);
                for (int i = 0; i < side; i++)
                    for (int j = 0; j < side; j++)
                    {
                        // Cosine-weighted, stratified.
                        double r1 = (i + rng.NextDouble()) / side, r2 = (j + rng.NextDouble()) / side;
                        float rr = (float)Math.Sqrt(r1), phi = (float)(2 * Math.PI * r2);
                        float a = rr * (float)Math.Cos(phi), b = rr * (float)Math.Sin(phi), c = (float)Math.Sqrt(Math.Max(0.0, 1.0 - r1));
                        float dx = a * ux + b * vx + c * ax, dy = a * uy + b * vy + c * ay, dz = a * uz + b * vz + c * az;
                        Fix(ref dx); Fix(ref dy); Fix(ref dz);
                        rays++;
                        int hit = bvh.Trace(ox, oy, oz, dx, dy, dz, Far, false, stack, ref random, out float dist);
                        if (hit < 0) { misses++; continue; }
                        bvh.Normal(hit, dx, dy, dz, out float nx, out float ny, out float nz);
                        float hx = ox + dx * dist + nx * 0.02f, hy = oy + dy * dist + ny * 0.02f, hz = oz + dz * dist + nz * 0.02f;
                        for (int s = 0; s < suns; s++)
                        {
                            float sx = sun[s * 3], sy = sun[s * 3 + 1], sz = sun[s * 3 + 2];
                            float g = nx * sx + ny * sy + nz * sz;
                            if (g <= 0f) continue;
                            float fx = sx, fy = sy, fz = sz;
                            Fix(ref fx); Fix(ref fy); Fix(ref fz);
                            rays++;
                            if (bvh.Trace(hx, hy, hz, fx, fy, fz, Far, true, stack, ref random, out _) >= 0) continue;
                            t[0] += g; t[1] += -Root3 * sy * g; t[2] += Root3 * sz * g; t[3] += -Root3 * sx * g;
                        }
                    }
                output[at + d] = misses / (float)count;
                for (int k = 0; k < 4; k++) output[at + 6 + d * 4 + k] = (float)(t[k] / (count * suns));
            }
            return rays;
        }

        private static void Fix(ref float v) { if (v > -1e-6f && v < 1e-6f) v = 1e-6f; }
    }
}
