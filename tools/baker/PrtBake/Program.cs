// The probe baker offline, for the calibration (LIGHTING_OWN_BAKER.md step 3). The tracer is the module's own (ProbeTracer.cs).
//
//   PrtBake --probes probes.bin --out out.bin --rays 64 --suns 16 --threads 4 geom1.bin geom2.bin ... [--soft p tree1.bin ...]
//
// probes.bin: float32 (n, 3). geom: float32 triangles (t, 3, 3). out.bin: float32 (n, 30), per probe w[6], then T[6][4] for
// albedo 1, directions +X, +Y, -X, -Y, down, up; coefficients L0, L1y, L1z, L1x. Scales are fitted against native's file by
// calibrate.py, because the albedo is not known here.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CalradiaWorldEngine.Gameplay.World;

internal static class Program
{
    private static float[] ReadFloats(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        var f = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
        return f;
    }

    private static int Main(string[] args)
    {
        string probesPath = null, outPath = null;
        int rays = 64, suns = 16, threads = 4;
        var geom = new List<string>();
        var soft = new List<string>();
        float softPass = 0f;
        bool inSoft = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--probes": probesPath = args[++i]; break;
                case "--out": outPath = args[++i]; break;
                case "--rays": rays = int.Parse(args[++i]); break;
                case "--suns": suns = int.Parse(args[++i]); break;
                case "--threads": threads = int.Parse(args[++i]); break;
                case "--soft": softPass = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); inSoft = true; break;
                default: (inSoft ? soft : geom).Add(args[i]); break;
            }
        }
        float[] probes = ReadFloats(probesPath);
        var parts = new List<float[]>();
        long total = 0;
        foreach (string g in geom) { float[] f = ReadFloats(g); parts.Add(f); total += f.Length; }
        long hardFloats = total;
        foreach (string g in soft) { float[] f = ReadFloats(g); parts.Add(f); total += f.Length; }
        var all = new float[total];
        long at = 0;
        foreach (float[] f in parts) { Array.Copy(f, 0, all, at, f.Length); at += f.Length; }
        parts.Clear();
        var sw = Stopwatch.StartNew();
        var bvh = new ProbeBvh(all) { SoftFrom = (int)(hardFloats / 9), SoftPass = (uint)(softPass * uint.MaxValue) };
        Console.WriteLine($"bvh {bvh.Triangles:N0} triangles in {sw.Elapsed.TotalSeconds:F1} s");

        float[] sun = ProbeBake.Suns(suns);
        int n = probes.Length / 3;
        var result = new float[n * ProbeBake.Output];
        long rayCount = 0;
        sw.Restart();
        int side = Math.Max(1, (int)Math.Sqrt(rays));
        Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = threads }, () => new int[ProbeBake.StackSize], (p, state, stack) =>
        {
            long r = ProbeBake.Probe(bvh, probes[p * 3], probes[p * 3 + 1], probes[p * 3 + 2], side, sun, stack, p * 7919 + 13, result, p * ProbeBake.Output);
            Interlocked.Add(ref rayCount, r);
            return stack;
        }, _ => { });
        Console.WriteLine($"{n} probes, {rayCount:N0} rays in {sw.Elapsed.TotalSeconds:F1} s, {rayCount / Math.Max(0.001, sw.Elapsed.TotalSeconds) / 1e6:F2} M rays/s on {threads} threads");
        var bytes = new byte[result.Length * 4];
        Buffer.BlockCopy(result, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(outPath, bytes);
        return 0;
    }
}
