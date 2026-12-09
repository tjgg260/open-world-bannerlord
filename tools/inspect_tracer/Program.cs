// The world inspector's tracer (R-132, roadmap/WORLD_PREVIEW_PLAN.md section 3, WP2): processor only, no game types.
//
//   InspectTracer --scene scene.bin --rays rays.bin --out hits.bin [--threads 4] [--far 3000]
//   InspectTracer --scene scene.bin --serve [--threads 4]   (stdin lines "<rays>	<out>[	<far>]", one "ok n s" line each)
//
// scene.bin (little-endian, written by tools/world/inspector/tracer.py):
//   "WIS1"; int meshes; per mesh: int triangles, float[triangles * 9] in the mesh's own frame
//   int instances; per instance: int mesh, int id, float[12] (3 x 4, row-major: world = R local + t)
//   int grids; per grid: float x0, y0, step, int nx, ny, float[ny * nx] heights (row y, column x; NaN = no ground here); the
//     first grid holding a height at a point is the ground there (the fine ring before the coarse ground, as the caller orders)
//   float sea (the level the sea is drawn at wherever the ground is lower; NaN = none)
//   int water triangles, float[n * 9] (rivers, planes: world frame)
// rays.bin: float32 (n, 6): origin, direction (any length: t is in its units).
// hits.bin: per ray int kind (0 sky, 1 ground, 2 water: the sea or a water triangle, 3 instance), int id (the instance's id, the
//   grid's index, or the water triangle), float t, float nx, ny, nz (unit, facing the ray).
// Two levels: one BVH per distinct mesh (ProbeBvh), and one over the instances' world boxes; a ray meets an instance in the mesh's
// own frame (the inverse of its 3 x 4), so t is the same. The ground is marched as a height field (bilinear), refined by bisection.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CalradiaWorldEngine.Gameplay.World;

internal sealed class Grid
{
    public float X0, Y0, Step; public int Nx, Ny; public float[] H; public float Max;
    public bool At(float x, float y, out float h)
    {
        float fx = (x - X0) / Step, fy = (y - Y0) / Step;
        h = float.NaN;
        if (fx < 0 || fy < 0 || fx > Nx - 1.001f || fy > Ny - 1.001f) return false;
        int i = (int)fx, j = (int)fy; float u = fx - i, v = fy - j;
        int k = j * Nx + i;
        float a = H[k], b = H[k + 1], c = H[k + Nx], d = H[k + Nx + 1];
        if (float.IsNaN(a) || float.IsNaN(b) || float.IsNaN(c) || float.IsNaN(d)) return false;
        // the engine's terrain: each quad two triangles split along (0,0)-(1,1) (the referee, run 20261128_140307: the game's
        // terrain heights match it to 2 cm at the 90th percentile on a slope; bilinear was off up to 0.5 m)
        h = u >= v ? a + (b - a) * u + (d - b) * v : a + (c - a) * v + (d - c) * u;
        return true;
    }
}

internal static class Program
{
    static int[] _mesh, _id; static float[] _m, _inv, _ibox; static ProbeBvh[] _bvh; static Grid[] _grids; static float _sea; static ProbeBvh _water;
    static int[] _tnode; static float[] _tbox; static int[] _torder;

    static float[] ReadFloats(BinaryReader r, int n) { var b = r.ReadBytes(n * 4); var f = new float[n]; Buffer.BlockCopy(b, 0, f, 0, b.Length); return f; }

    static void Load(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (new string(r.ReadChars(4)) != "WIS1") throw new InvalidDataException("not a WIS1 scene");
        int nm = r.ReadInt32();
        _bvh = new ProbeBvh[nm];
        var lo = new float[nm * 3]; var hi = new float[nm * 3];
        for (int k = 0; k < nm; k++)
        {
            int t = r.ReadInt32();
            float[] v = ReadFloats(r, t * 9);
            _bvh[k] = new ProbeBvh(v);
            for (int c = 0; c < 3; c++) { lo[k * 3 + c] = float.MaxValue; hi[k * 3 + c] = float.MinValue; }
            for (int i = 0; i < t * 3; i++)
                for (int c = 0; c < 3; c++) { float x = v[i * 3 + c]; if (x < lo[k * 3 + c]) lo[k * 3 + c] = x; if (x > hi[k * 3 + c]) hi[k * 3 + c] = x; }
        }
        int ni = r.ReadInt32();
        _mesh = new int[ni]; _id = new int[ni]; _m = new float[ni * 12]; _inv = new float[ni * 12]; _ibox = new float[ni * 6];
        for (int k = 0; k < ni; k++)
        {
            _mesh[k] = r.ReadInt32(); _id[k] = r.ReadInt32();
            for (int c = 0; c < 12; c++) _m[k * 12 + c] = r.ReadSingle();
            Invert(_m, k * 12, _inv, k * 12);
            int ms = _mesh[k];
            for (int c = 0; c < 3; c++) { _ibox[k * 6 + c] = float.MaxValue; _ibox[k * 6 + 3 + c] = float.MinValue; }
            if (lo[ms * 3] > hi[ms * 3]) continue;   // an empty mesh: an empty box
            for (int corner = 0; corner < 8; corner++)
            {
                float x = (corner & 1) != 0 ? hi[ms * 3] : lo[ms * 3], y = (corner & 2) != 0 ? hi[ms * 3 + 1] : lo[ms * 3 + 1], z = (corner & 4) != 0 ? hi[ms * 3 + 2] : lo[ms * 3 + 2];
                for (int c = 0; c < 3; c++)
                {
                    float w = _m[k * 12 + c * 4] * x + _m[k * 12 + c * 4 + 1] * y + _m[k * 12 + c * 4 + 2] * z + _m[k * 12 + c * 4 + 3];
                    if (w < _ibox[k * 6 + c]) _ibox[k * 6 + c] = w; if (w > _ibox[k * 6 + 3 + c]) _ibox[k * 6 + 3 + c] = w;
                }
            }
        }
        int ng = r.ReadInt32();
        _grids = new Grid[ng];
        for (int g = 0; g < ng; g++)
        {
            var G = new Grid { X0 = r.ReadSingle(), Y0 = r.ReadSingle(), Step = r.ReadSingle(), Nx = r.ReadInt32(), Ny = r.ReadInt32() };
            G.H = ReadFloats(r, G.Nx * G.Ny);
            G.Max = float.MinValue;
            foreach (float h in G.H) if (!float.IsNaN(h) && h > G.Max) G.Max = h;
            _grids[g] = G;
        }
        _sea = r.ReadSingle();
        int nw = r.ReadInt32();
        _water = new ProbeBvh(ReadFloats(r, nw * 9));
        BuildTop(ni);
    }

    static void Invert(float[] m, int a, float[] o, int b)
    {
        // 3 x 3 inverse (adjugate) and -R^-1 t
        float m00 = m[a], m01 = m[a + 1], m02 = m[a + 2], m10 = m[a + 4], m11 = m[a + 5], m12 = m[a + 6], m20 = m[a + 8], m21 = m[a + 9], m22 = m[a + 10];
        float det = m00 * (m11 * m22 - m12 * m21) - m01 * (m10 * m22 - m12 * m20) + m02 * (m10 * m21 - m11 * m20);
        if (Math.Abs(det) < 1e-12f) det = 1e-12f;
        float id = 1f / det;
        float[] r = {
            (m11 * m22 - m12 * m21) * id, (m02 * m21 - m01 * m22) * id, (m01 * m12 - m02 * m11) * id,
            (m12 * m20 - m10 * m22) * id, (m00 * m22 - m02 * m20) * id, (m02 * m10 - m00 * m12) * id,
            (m10 * m21 - m11 * m20) * id, (m01 * m20 - m00 * m21) * id, (m00 * m11 - m01 * m10) * id };
        float tx = m[a + 3], ty = m[a + 7], tz = m[a + 11];
        for (int i = 0; i < 3; i++)
        {
            o[b + i * 4] = r[i * 3]; o[b + i * 4 + 1] = r[i * 3 + 1]; o[b + i * 4 + 2] = r[i * 3 + 2];
            o[b + i * 4 + 3] = -(r[i * 3] * tx + r[i * 3 + 1] * ty + r[i * 3 + 2] * tz);
        }
    }

    // The instances' tree: median splits on the longest axis, 2 ints a node (first child or first instance; 0 or a count).
    static void BuildTop(int n)
    {
        _torder = new int[n];
        for (int i = 0; i < n; i++) _torder[i] = i;
        var nodes = new List<int>(); var boxes = new List<float>();
        void Fill(int slot, int first, int count)
        {
            float[] b = { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
            for (int k = first; k < first + count; k++)
                for (int c = 0; c < 3; c++) { b[c] = Math.Min(b[c], _ibox[_torder[k] * 6 + c]); b[3 + c] = Math.Max(b[3 + c], _ibox[_torder[k] * 6 + 3 + c]); }
            for (int c = 0; c < 6; c++) boxes[slot * 6 + c] = b[c];
            if (count <= 2) { nodes[slot * 2] = first; nodes[slot * 2 + 1] = count; return; }
            int ax = 0; float ext = -1;
            for (int c = 0; c < 3; c++) if (b[3 + c] - b[c] > ext) { ext = b[3 + c] - b[c]; ax = c; }
            Array.Sort(_torder, first, count, Comparer<int>.Create((p, q) =>
                (_ibox[p * 6 + ax] + _ibox[p * 6 + 3 + ax]).CompareTo(_ibox[q * 6 + ax] + _ibox[q * 6 + 3 + ax])));
            int half = count / 2;
            int left = nodes.Count / 2;
            nodes[slot * 2] = left; nodes[slot * 2 + 1] = 0;
            nodes.Add(0); nodes.Add(0); boxes.AddRange(new float[6]);
            nodes.Add(0); nodes.Add(0); boxes.AddRange(new float[6]);
            Fill(left, first, half); Fill(left + 1, first + half, count - half);
        }
        if (n == 0) { _tnode = new int[2]; _tbox = new float[6] { 1, 1, 1, -1, -1, -1 }; return; }
        nodes.Add(0); nodes.Add(0); boxes.AddRange(new float[6]);   // the root, then its subtree (children always adjacent)
        Fill(0, 0, n);
        _tnode = nodes.ToArray(); _tbox = boxes.ToArray();
    }

    static bool Slab(float[] box, int b, float ox, float oy, float oz, float ix, float iy, float iz, float far)
    {
        float t1 = (box[b] - ox) * ix, t2 = (box[b + 3] - ox) * ix;
        float tn = Math.Min(t1, t2), tf = Math.Max(t1, t2);
        t1 = (box[b + 1] - oy) * iy; t2 = (box[b + 4] - oy) * iy;
        tn = Math.Max(tn, Math.Min(t1, t2)); tf = Math.Min(tf, Math.Max(t1, t2));
        t1 = (box[b + 2] - oz) * iz; t2 = (box[b + 5] - oz) * iz;
        tn = Math.Max(tn, Math.Min(t1, t2)); tf = Math.Min(tf, Math.Max(t1, t2));
        return tf >= 0f && tn <= tf && tn <= far;
    }

    static void Fix(ref float v) { if (v > -1e-7f && v < 1e-7f) v = 1e-7f; }

    // One ray: the nearest of the instances, the water triangles and the ground (+ the sea where the ground is lower).
    static void Trace(float ox, float oy, float oz, float dx, float dy, float dz, float far, int[] stack, int[] top, out int kind, out int id, out float t, out float nx, out float ny, out float nz)
    {
        kind = 0; id = -1; t = far; nx = ny = 0; nz = 1;
        uint rnd = 1;
        Fix(ref dx); Fix(ref dy); Fix(ref dz);
        float ix = 1f / dx, iy = 1f / dy, iz = 1f / dz;
        int sp = 0; top[sp++] = 0;
        while (sp > 0)
        {
            int node = top[--sp];
            if (!Slab(_tbox, node * 6, ox, oy, oz, ix, iy, iz, t)) continue;
            int count = _tnode[node * 2 + 1];
            if (count == 0) { top[sp++] = _tnode[node * 2]; top[sp++] = _tnode[node * 2] + 1; continue; }
            int first = _tnode[node * 2];
            for (int k = first; k < first + count; k++)
            {
                int inst = _torder[k];
                if (!Slab(_ibox, inst * 6, ox, oy, oz, ix, iy, iz, t)) continue;
                int a = inst * 12;
                float lx = _inv[a] * ox + _inv[a + 1] * oy + _inv[a + 2] * oz + _inv[a + 3];
                float ly = _inv[a + 4] * ox + _inv[a + 5] * oy + _inv[a + 6] * oz + _inv[a + 7];
                float lz = _inv[a + 8] * ox + _inv[a + 9] * oy + _inv[a + 10] * oz + _inv[a + 11];
                float ldx = _inv[a] * dx + _inv[a + 1] * dy + _inv[a + 2] * dz;
                float ldy = _inv[a + 4] * dx + _inv[a + 5] * dy + _inv[a + 6] * dz;
                float ldz = _inv[a + 8] * dx + _inv[a + 9] * dy + _inv[a + 10] * dz;
                Fix(ref ldx); Fix(ref ldy); Fix(ref ldz);
                var bvh = _bvh[_mesh[inst]];
                int tri = bvh.Trace(lx, ly, lz, ldx, ldy, ldz, t, false, stack, ref rnd, out float d);
                if (tri >= 0 && d < t)
                {
                    t = d; kind = 3; id = _id[inst];
                    bvh.Normal(tri, ldx, ldy, ldz, out float mx, out float my, out float mz);
                    // the normal into the world: the inverse-transpose of the 3 x 3 (rows of the inverse)
                    nx = _inv[a] * mx + _inv[a + 4] * my + _inv[a + 8] * mz;
                    ny = _inv[a + 1] * mx + _inv[a + 5] * my + _inv[a + 9] * mz;
                    nz = _inv[a + 2] * mx + _inv[a + 6] * my + _inv[a + 10] * mz;
                    float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz); if (l > 0) { nx /= l; ny /= l; nz /= l; }
                }
            }
        }
        if (_water.Triangles > 0)
        {
            int wt = _water.Trace(ox, oy, oz, dx, dy, dz, t, false, stack, ref rnd, out float wd);
            if (wt >= 0 && wd < t) { t = wd; kind = 2; id = wt; _water.Normal(wt, dx, dy, dz, out nx, out ny, out nz); }
        }
        Ground(ox, oy, oz, dx, dy, dz, ref kind, ref id, ref t, ref nx, ref ny, ref nz);
    }

    static float Surface(float x, float y, out int grid, out bool sea)
    {
        sea = false; grid = -1;
        float h = float.NaN;
        for (int g = 0; g < _grids.Length; g++) if (_grids[g].At(x, y, out h)) { grid = g; break; }
        if (grid < 0) h = float.IsNaN(_sea) ? -1e9f : _sea - 8f;   // past every grid: 8 m under the sea (preview.py's rule)
        if (!float.IsNaN(_sea) && h < _sea) { sea = true; return _sea; }
        return h;
    }

    static void Ground(float ox, float oy, float oz, float dx, float dy, float dz, ref int kind, ref int id, ref float t, ref float nx, ref float ny, ref float nz)
    {
        if (_grids.Length == 0 && float.IsNaN(_sea)) return;
        float top = float.IsNaN(_sea) ? float.MinValue : _sea;
        foreach (var G in _grids) top = Math.Max(top, G.Max);
        float len = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        float step = float.MaxValue;
        foreach (var G in _grids) step = Math.Min(step, G.Step * 0.5f);
        if (step == float.MaxValue) step = 2f;
        float s = 0.05f / len, prev = s, limit = t;
        float h0 = Surface(ox + dx * s, oy + dy * s, out _, out _);
        bool above = oz + dz * s >= h0;
        if (!above) return;   // the eye under the ground: nothing of the ground is drawn
        while (s < limit)
        {
            float z = oz + dz * s;
            if (dz >= 0 && z > top) return;
            float ds = Math.Max(step, s * len * 0.002f) / len;
            prev = s; s += ds;
            if (s > limit) s = limit;
            float x = ox + dx * s, y = oy + dy * s;
            float h = Surface(x, y, out int g, out bool sea);
            if (oz + dz * s < h)
            {
                float a = prev, b = s;
                for (int it = 0; it < 18; it++)
                {
                    float m = (a + b) / 2;
                    if (oz + dz * m < Surface(ox + dx * m, oy + dy * m, out _, out _)) b = m; else a = m;
                }
                t = b;
                x = ox + dx * b; y = oy + dy * b;
                h = Surface(x, y, out g, out sea);
                kind = sea ? 2 : 1; id = sea ? -1 : g;
                if (sea) { nx = 0; ny = 0; nz = 1; return; }
                float e = g >= 0 ? _grids[g].Step : 2f;
                float hx = Surface(x + e, y, out _, out _) - Surface(x - e, y, out _, out _);
                float hy = Surface(x, y + e, out _, out _) - Surface(x, y - e, out _, out _);
                nx = -hx / (2 * e); ny = -hy / (2 * e); nz = 1f;
                float l = (float)Math.Sqrt(nx * nx + ny * ny + 1f); nx /= l; ny /= l; nz /= l;
                return;
            }
        }
    }

    static (int, double) TraceFile(string rays, string outp, int threads, float far)
    {
        byte[] rb = File.ReadAllBytes(rays);
        var R = new float[rb.Length / 4]; Buffer.BlockCopy(rb, 0, R, 0, rb.Length);
        int n = R.Length / 6;
        var outK = new int[n]; var outI = new int[n]; var outF = new float[n * 4];
        var sw = Stopwatch.StartNew();
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = threads }, () => (new int[256], new int[256]), (k, st, s) =>
        {
            Trace(R[k * 6], R[k * 6 + 1], R[k * 6 + 2], R[k * 6 + 3], R[k * 6 + 4], R[k * 6 + 5], far, s.Item1, s.Item2,
                  out outK[k], out outI[k], out outF[k * 4], out outF[k * 4 + 1], out outF[k * 4 + 2], out outF[k * 4 + 3]);
            return s;
        }, _ => { });
        double tr = sw.Elapsed.TotalSeconds;
        using (var w = new BinaryWriter(File.Create(outp)))
            for (int k = 0; k < n; k++)
            {
                w.Write(outK[k]); w.Write(outI[k]);
                w.Write(outF[k * 4]); w.Write(outF[k * 4 + 1]); w.Write(outF[k * 4 + 2]); w.Write(outF[k * 4 + 3]);
            }
        return (n, tr);
    }

    static int Main(string[] args)
    {
        string scene = null, rays = null, outp = null; int threads = 4; float far = 3000f; bool serve = false;
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--scene": scene = args[++i]; break;
                case "--rays": rays = args[++i]; break;
                case "--out": outp = args[++i]; break;
                case "--threads": threads = int.Parse(args[++i]); break;
                case "--far": far = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--serve": serve = true; break;
            }
        var sw = Stopwatch.StartNew();
        Load(scene);
        double load = sw.Elapsed.TotalSeconds;
        if (serve)
        {
            // One scene, many ray files: each stdin line "<rays> <out> [far]" is traced and answered with one line ("ok n s");
            // an empty line or "quit" ends. (S1's passes: the scene loads once, not once a pass.)
            Console.WriteLine($"ready: {_bvh.Length} meshes, {_mesh.Length} instances, {_grids.Length} grids; load {load:F2} s");
            Console.Out.Flush();
            string line;
            while ((line = Console.ReadLine()) != null && line.Trim().Length > 0 && line.Trim() != "quit")
            {
                var f = line.Trim().Split((char)9);
                float fr = f.Length > 2 ? float.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture) : far;
                var (n1, t1) = TraceFile(f[0], f[1], threads, fr);
                Console.WriteLine($"ok {n1} {t1:F3}");
                Console.Out.Flush();
            }
            return 0;
        }
        var (n, tr) = TraceFile(rays, outp, threads, far);
        long mb = Process.GetCurrentProcess().PeakWorkingSet64 / (1024 * 1024);
        Console.WriteLine($"tracer: {_bvh.Length} meshes, {_mesh.Length} instances, {_grids.Length} grids; load {load:F2} s; {n:N0} rays in {tr:F2} s " +
                          $"({n / Math.Max(1e-3, tr) / 1e6:F2} M rays/s on {threads} threads); peak {mb} MB");
        return 0;
    }
}
