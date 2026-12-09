using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "townlevel:x,y,level[,physlevel]" (the living test): can one terrain node -- the one a town stands on -- go finer
    /// than the ring's level 10 (3.18 m on the whole-map world's 3256 m nodes): 11 (1.59 m, 2049 x 2049) or 12 (0.79 m,
    /// 4097 x 4097, the native scenes' own spacing)? Once the ring has its first 9 nodes fine, node (x, y)'s fine data is
    /// upsampled bilinearly to the level (the engine question needs no new data) and swapped in with TerrainLod, one stage
    /// a frame, the physics heightfield at <c>physlevel</c> (the level by default). Logged: each stage's ms, private memory
    /// before and after, 10 s of frame times before and after at the same spot, and the ground check (the engine's ground
    /// against the given heights at 25 points).
    /// </summary>
    public class TownLevel : MissionBehavior
    {
        public static bool Running { get; private set; }
        private readonly int _x, _y, _level, _phys;
        private float _t, _phase = -1f;
        private int _step;   // 0 wait, 1 baseline, 2 prepare, 3 swap, 4 settle, 5 after, 6 done
        private readonly List<float> _ms = new List<float>();
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private Task<(float[] H, long[] M, float[] PH, long[] PM, int V)> _prep;
        private TerrainLod.Swap _swap;
        private string _before;
        private long _mbBefore;
        private float[] _heights;
        private int _v;

        public TownLevel()
        {
            Running = true;
            string[] f = AutoTest.Arguments.First(a => a.StartsWith("townlevel:")).Substring(10).Split(',');
            _x = int.Parse(f[0]);
            _y = int.Parse(f[1]);
            _level = int.Parse(f[2]);
            _phys = f.Length > 3 ? int.Parse(f[3]) : _level;
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private static long PrivateMb() => System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 >> 20;

        public override void OnMissionTick(float dt)
        {
            float wall = (float)_clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (!Running) return;
            _t += dt;
            try { Step(wall); }
            catch (Exception e)
            {
                Log.Info($"autotest: town level: failed at step {_step}: {e}");
                Running = false;
            }
        }

        private void Step(float wall)
        {
            switch (_step)
            {
                case 0:
                    if (_t < 30f || TerrainRing.FineNodes < 9) return;
                    if (_phase < 0f) { _phase = _t; return; }
                    if (_t < _phase + 10f) return;   // the ring's last swaps settle
                    _step = 1; _phase = _t; _ms.Clear();
                    return;
                case 1:
                    if (_t < _phase + 10f) { _ms.Add(wall); return; }
                    _before = Stats(_ms);
                    _mbBefore = PrivateMb();
                    var node = TerrainRing.FineNode(_x, _y);
                    if (node == null) { Log.Info($"autotest: town level: node {_x},{_y} is not fine -- nothing to do"); Running = false; return; }
                    var (coarse, mats, file, hmin, hmax) = node.Value;
                    int level = _level, phys = _phys;
                    _prep = Task.Run(() => Prepare(file, hmin, hmax, coarse, mats, level, phys));
                    _step = 2;
                    Log.Info($"autotest: town level: node {_x},{_y} -> level {_level} (physics {_phys}); before: {_before}, private {_mbBefore} MB");
                    return;
                case 2:
                    if (!_prep.IsCompleted) return;
                    if (_prep.IsFaulted) { Log.Info($"autotest: town level: preparing failed: {_prep.Exception?.GetBaseException()}"); Running = false; return; }
                    var p = _prep.Result;
                    _heights = p.H;
                    _v = p.V;
                    _swap = _phys == _level
                        ? TerrainLod.Begin(Mission.Scene, _x, _y, _level, p.H, p.M)
                        : TerrainLod.Begin(Mission.Scene, _x, _y, _level, p.H, p.M, _phys, p.PH, p.PM);
                    _step = 3;
                    return;
                case 3:
                    if (!TerrainLod.Step(_swap)) return;
                    Log.Info($"autotest: town level: swap {(_swap.Error ?? _swap.ToString())}; private {PrivateMb()} MB (+{PrivateMb() - _mbBefore})");
                    _step = 4; _phase = _t;
                    return;
                case 4:
                    if (_t < _phase + 3f) return;
                    _step = 5; _phase = _t; _ms.Clear();
                    return;
                case 5:
                    if (_t < _phase + 10f) { _ms.Add(wall); return; }
                    Log.Info($"autotest: town level: after: {Stats(_ms)} (before {_before}); private {PrivateMb()} MB (+{PrivateMb() - _mbBefore}); {GroundCheck()}");
                    _step = 6;
                    Running = false;
                    return;
            }
        }

        private static (float[] H, long[] M, float[] PH, long[] PM, int V) Prepare(string file, float hmin, float hmax, int coarse, long[] coarseMats, int level, int phys)
        {
            byte[] raw = File.ReadAllBytes(file);
            const int v10 = 1025;
            float span = (hmax - hmin) / 65535f;
            var h10 = new float[v10 * v10];
            for (int i = 0; i < h10.Length; i++) h10[i] = hmin + (raw[2 * i] | (raw[2 * i + 1] << 8)) * span;
            int v = (1 << level) + 1;
            float[] h = TerrainLod.Resample(h10, v10, v);
            int v0 = (1 << coarse) + 1;
            long[] m = TerrainLod.ResampleMaterials(coarseMats, v0, v);
            float[] ph = null;
            long[] pm = null;
            if (phys != level)
            {
                int vp = (1 << phys) + 1;
                ph = TerrainLod.Resample(h10, v10, vp);
                pm = TerrainLod.ResampleMaterials(coarseMats, v0, vp);
            }
            return (h, m, ph, pm, v);
        }

        private string GroundCheck()
        {
            float size = TerrainRing.NodeSize;
            double max = 0, sum = 0;
            int n = 0;
            for (int i = 1; i <= 5; i++)
                for (int k = 1; k <= 5; k++)
                {
                    float u = i / 6f, w = k / 6f;
                    var at = new Vec2((_x + u) * size, (_y + w) * size);
                    float engine = Mission.Scene.GetTerrainHeight(at, true);
                    float fx = u * (_v - 1), fy = w * (_v - 1);
                    int a = Math.Min((int)fx, _v - 2), b = Math.Min((int)fy, _v - 2);
                    float tx = fx - a, ty = fy - b;
                    float want = (_heights[a * _v + b] * (1 - ty) + _heights[a * _v + b + 1] * ty) * (1 - tx) + (_heights[(a + 1) * _v + b] * (1 - ty) + _heights[(a + 1) * _v + b + 1] * ty) * tx;
                    double d = Math.Abs(engine - want);
                    max = Math.Max(max, d); sum += d; n++;
                }
            return $"ground check: max {max:F2} m, mean {sum / n:F2} m off the given heights at 25 points";
        }

        private static string Stats(List<float> ms)
        {
            if (ms.Count == 0) return "no frames";
            var s = ms.OrderBy(x => x).ToList();
            return $"{s.Count} frames, mean {s.Average():F1} ms, p50 {s[s.Count / 2]:F1}, p90 {s[(int)(s.Count * 0.9)]:F1}, worst {s[s.Count - 1]:F1}";
        }
    }
}
