// R-122: least-cost travel on a cost grid, the land run's one heavy kernel (the whole map is 4096 x 4096 cells; numpy and pure Python are out of
// reach there). C# 5 so the .NET Framework's own csc.exe builds it (tools/world/gridcost.py). The costs are the run's: a step from u to v costs
// 0.5 (c[u] + c[v]) times 1 or sqrt 2; an infinite cell is never entered. Deterministic: ties go to the smaller cell index.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

static class GridCost
{
    sealed class Heap
    {
        public float[] K = new float[1 << 16]; public int[] V = new int[1 << 16]; public int N;
        static bool Less(float a, int x, float b, int y) { return a < b || (a == b && x < y); }
        public void Push(float k, int v)
        {
            if (N == K.Length) { Array.Resize(ref K, N * 2); Array.Resize(ref V, N * 2); }
            int i = N++;
            while (i > 0)
            {
                int p = (i - 1) >> 2;
                if (!Less(k, v, K[p], V[p])) break;
                K[i] = K[p]; V[i] = V[p]; i = p;
            }
            K[i] = k; V[i] = v;
        }
        public void Pop(out float k, out int v)
        {
            k = K[0]; v = V[0];
            float lk = K[--N]; int lv = V[N], i = 0;
            while (true)
            {
                int c = (i << 2) + 1; if (c >= N) break;
                int m = c, e = Math.Min(c + 4, N);
                for (int q = c + 1; q < e; q++) if (Less(K[q], V[q], K[m], V[m])) m = q;
                if (!Less(K[m], V[m], lk, lv)) break;
                K[i] = K[m]; V[i] = V[m]; i = m;
            }
            K[i] = lk; V[i] = lv;
        }
    }

    static float[] ReadF(string p, int n) { var b = File.ReadAllBytes(p); var a = new float[n]; Buffer.BlockCopy(b, 0, a, 0, n * 4); return a; }
    static int[] ReadI(string p, int n) { var b = File.ReadAllBytes(p); var a = new int[n]; Buffer.BlockCopy(b, 0, a, 0, n * 4); return a; }
    static void Write(string p, Array a, int n) { var b = new byte[n * 4]; Buffer.BlockCopy(a, 0, b, 0, n * 4); File.WriteAllBytes(p, b); }
    static readonly int[] Di = { -1, 1, 0, 0, -1, -1, 1, 1 }, Dj = { 0, 0, -1, 1, -1, 1, -1, 1 };

    /// Distance and label of every cell from the labelled cells (label >= 0).
    static void Multi(float[] c, int n0, int n1, int[] lab, float[] D, float maxD)
    {
        var h = new Heap();
        for (int u = 0; u < D.Length; u++) { D[u] = float.PositiveInfinity; if (lab[u] >= 0) { D[u] = 0f; h.Push(0f, u); } }
        while (h.N > 0)
        {
            float d; int u; h.Pop(out d, out u);
            if (d > D[u]) continue;
            int i = u / n1, j = u - i * n1; float cu = c[u]; if (float.IsInfinity(cu)) cu = 1f;
            for (int q = 0; q < 8; q++)
            {
                int a = i + Di[q], b = j + Dj[q]; if (a < 0 || b < 0 || a >= n0 || b >= n1) continue;
                int v = a * n1 + b; if (float.IsInfinity(c[v])) continue;
                float e = d + 0.5f * (cu + c[v]) * (q < 4 ? 1f : 1.41421356f);
                if (e < D[v] && e <= maxD) { D[v] = e; lab[v] = lab[u]; h.Push(e, v); }
            }
        }
    }

    sealed class Job { public int Dest; public int[] Src; public float[] Dist; public int[][] Path; }

    /// The cheapest way of every source to one destination, on the box round them with a margin.
    static void Ways(float[] c, int n0, int n1, Job w, int margin)
    {
        int i0 = w.Dest / n1, j0 = w.Dest % n1, a0 = i0, a1 = i0, b0 = j0, b1 = j0;
        foreach (int s in w.Src) { int i = s / n1, j = s % n1; a0 = Math.Min(a0, i); a1 = Math.Max(a1, i); b0 = Math.Min(b0, j); b1 = Math.Max(b1, j); }
        a0 = Math.Max(0, a0 - margin); b0 = Math.Max(0, b0 - margin); a1 = Math.Min(n0 - 1, a1 + margin); b1 = Math.Min(n1 - 1, b1 + margin);
        int m0 = a1 - a0 + 1, m1 = b1 - b0 + 1, n = m0 * m1;
        var D = new float[n]; var P = new int[n]; for (int u = 0; u < n; u++) { D[u] = float.PositiveInfinity; P[u] = -1; }
        var want = new HashSet<int>(); foreach (int s in w.Src) want.Add((s / n1 - a0) * m1 + s % n1 - b0);
        int left = want.Count, src = (i0 - a0) * m1 + j0 - b0; D[src] = 0f;
        var h = new Heap(); h.Push(0f, src);
        var done = new bool[n];
        while (h.N > 0 && left > 0)
        {
            float d; int u; h.Pop(out d, out u); if (done[u] || d > D[u]) continue; done[u] = true;
            if (want.Contains(u)) left--;
            int i = u / m1, j = u - i * m1; float cu = c[(i + a0) * n1 + j + b0]; if (float.IsInfinity(cu)) cu = 1f;
            for (int q = 0; q < 8; q++)
            {
                int a = i + Di[q], b = j + Dj[q]; if (a < 0 || b < 0 || a >= m0 || b >= m1) continue;
                float cv = c[(a + a0) * n1 + b + b0]; if (float.IsInfinity(cv)) continue;
                int v = a * m1 + b; float e = d + 0.5f * (cu + cv) * (q < 4 ? 1f : 1.41421356f);
                if (e < D[v]) { D[v] = e; P[v] = u; h.Push(e, v); }
            }
        }
        w.Dist = new float[w.Src.Length]; w.Path = new int[w.Src.Length][];
        for (int k = 0; k < w.Src.Length; k++)
        {
            int u = (w.Src[k] / n1 - a0) * m1 + w.Src[k] % n1 - b0; w.Dist[k] = D[u];
            var p = new List<int>();
            if (!float.IsInfinity(D[u])) for (int v = u; v >= 0; v = P[v]) p.Add((v / m1 + a0) * n1 + v % m1 + b0);
            w.Path[k] = p.ToArray();
        }
    }

    static int Main(string[] a)
    {
        var I = CultureInfo.InvariantCulture;
        if (a.Length < 7) { Console.Error.WriteLine("gridcost multi cost n0 n1 labels out_d out_lab [max]  |  gridcost ways cost n0 n1 jobs out margin threads"); return 2; }
        int n0 = int.Parse(a[2], I), n1 = int.Parse(a[3], I); var c = ReadF(a[1], n0 * n1);
        if (a[0] == "multi")
        {
            var lab = ReadI(a[4], n0 * n1); var D = new float[n0 * n1];
            Multi(c, n0, n1, lab, D, a.Length > 7 ? float.Parse(a[7], I) : float.PositiveInfinity);
            Write(a[5], D, D.Length); Write(a[6], lab, lab.Length); return 0;
        }
        // jobs: int32 count; each: dest, source count, sources
        var jb = File.ReadAllBytes(a[4]); int at = 0; Func<int> next = delegate { int v = BitConverter.ToInt32(jb, at); at += 4; return v; };
        var jobs = new Job[next()];
        for (int k = 0; k < jobs.Length; k++) { var w = new Job(); w.Dest = next(); w.Src = new int[next()]; for (int q = 0; q < w.Src.Length; q++) w.Src[q] = next(); jobs[k] = w; }
        int margin = int.Parse(a[6], I), threads = int.Parse(a[7], I), turn = -1;
        var ts = new Thread[threads];
        for (int t = 0; t < threads; t++) { ts[t] = new Thread(delegate() { int k; while ((k = Interlocked.Increment(ref turn)) < jobs.Length) Ways(c, n0, n1, jobs[k], margin); }); ts[t].Start(); }
        foreach (var t in ts) t.Join();
        using (var o = new BinaryWriter(File.Create(a[5])))
            foreach (var w in jobs) for (int k = 0; k < w.Src.Length; k++) { o.Write(w.Dist[k]); o.Write(w.Path[k].Length); foreach (int v in w.Path[k]) o.Write(v); }
        return 0;
    }
}
