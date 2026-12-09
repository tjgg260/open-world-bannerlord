using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// flora_wind_fixed (finish-list item 12, "needles and grass sway in a noticeably frame by frame way"): the grass and
    /// tree shaders scroll their wind texture by wind x absolute time (grass.rsh:106 tex -= g_global_wind_direction x
    /// g_time_var x 0.08; flora_deform_functions.rsh:47 x 0.04), so every write of the wind jumps the pattern by
    /// d(wind) x t x k, and t is thousands of seconds. The clouds' mechanism again (cloud_scroll_fixed).
    /// Static RE (TaleWorlds.Native canon 0x6ac88eb2): SetGlobalWindVelocity (0x4CA720) and the strength-vector setter
    /// (0x4CA630) both write the scene's one wind object (scene+0x40AD8: +4/+8 the normalised direction, +0xC the
    /// magnitude); the last write wins. The per-frame render fill (0x1A4380, at 0x1A50ED) reads that object into the
    /// frame's constants (+0x16CE4/+0x16CE8 = direction x magnitude x k) - what the shaders see as g_global_wind_params.xy.
    /// Sails, cloth, physics and the weather read the same object elsewhere.
    /// The patch (in place, stamp- and byte-checked through EngineMap, switch flora_wind_fixed, 0 = not installed): the
    /// render fill's "mov rax, [rsi+0x40AD8]" becomes a jump to a cave that loads our own 16-byte block instead. The block
    /// mirrors the live object every frame until the hold time (flora_wind_hold_s after the mission starts, when the
    /// weather wind has settled), then keeps that value for the mission: the shaders' wind no longer moves, so the
    /// pattern never jumps, while everything else keeps the live, gusting wind. A new mission mirrors again.
    /// </summary>
    public static class WindRenderPatch
    {
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private const int Site = 0x1A50ED;                    // canon: mov rax, [rsi+0x40AD8] in the render fill 0x1A4380
        private static readonly byte[] SiteBytes = { 0x48, 0x8B, 0x86, 0xD8, 0x0A, 0x04, 0x00, 0x48, 0x85, 0xC0 };   // + test rax, rax
        private const int SceneWind = 0x40AD8;                // scene -> the wind object (read by identical-body functions)

        private static IntPtr _block;                         // our object: +4 dir.x, +8 dir.y, +0xC magnitude
        private static float _mission = -1f;
        public static bool Applied => _block != IntPtr.Zero;
        public static bool Holding { get; private set; }
        public static string Status { get; private set; } = "off";

        public static void Apply()
        {
            if (BattleSettings.FloraWindFixed <= 0) { Status = "off (flora_wind_fixed=0)"; return; }
            try
            {
                if (!EngineMap.All(out string why, Site, Site + 7)) { Status = "not applied, " + why; Log.Info("wind render patch: " + Status); return; }
                if (!EngineMap.Check(Site, SiteBytes)) { Status = "not applied, " + EngineMap.Why(Site); Log.Info("wind render patch: " + Status); return; }
                IntPtr cave = OcclusionLeakPatch.AllocNear(EngineMap.Image, 64);
                if (cave == IntPtr.Zero) { Status = "not applied, no memory near the engine"; Log.Info("wind render patch: " + Status); return; }
                IntPtr block = cave + 32;
                for (int i = 0; i < 16; i += 4) Marshal.WriteInt32(block + i, 0);   // zero wind until the first mirror
                var c = new List<byte> { 0x48, 0xB8 };                                // mov rax, block
                c.AddRange(BitConverter.GetBytes(block.ToInt64()));
                c.AddRange(new byte[] { 0xFF, 0x25, 0, 0, 0, 0 });                    // jmp [rip+0] -> site + 7 (test rax, rax)
                c.AddRange(BitConverter.GetBytes(EngineMap.Must(Site + 7).ToInt64()));
                Marshal.Copy(c.ToArray(), 0, cave, c.Count);
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)c.Count);
                IntPtr site = EngineMap.Must(Site);
                var jmp = new byte[7];
                jmp[0] = 0xE9;
                Array.Copy(BitConverter.GetBytes((int)(cave.ToInt64() - (site.ToInt64() + 5))), 0, jmp, 1, 4);
                jmp[5] = jmp[6] = 0x90;
                _block = block;   // before the jump goes in: the fill reads it from the next frame on
                VirtualProtect(site, (UIntPtr)7, 0x40, out uint old);
                Marshal.Copy(jmp, 0, site, 7);
                VirtualProtect(site, (UIntPtr)7, old, out _);
                FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)7);
                Status = "applied";
                Log.Info($"code patch: the shaders' wind reads our block (0x1A50ED), held {BattleSettings.FloraWindHoldSeconds:F0} s into each mission (flora_wind_fixed)");
            }
            catch (Exception e)
            {
                Status = $"failed: {e.GetType().Name}: {e.Message}";
                Log.Info("wind render patch: " + Status);
            }
        }

        /// <summary>The live wind object of the scene (IntPtr.Zero when none).</summary>
        public static IntPtr LiveObject(Scene scene)
        {
            IntPtr s = AtmosphereBlock.Ptr(scene);
            return s == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(s + SceneWind);
        }

        /// <summary>The block the shaders read (IntPtr.Zero when the patch is off).</summary>
        public static IntPtr Block => _block;

        /// <summary>Every frame (main thread, before the render fill of the next frame): mirror the live wind until the hold.</summary>
        public static void Tick(Scene scene, float missionTime)
        {
            if (_block == IntPtr.Zero || scene == null) return;
            if (missionTime < _mission - 1f) Holding = false;   // a new mission: mirror again
            _mission = missionTime;
            if (AbTick(missionTime)) { Mirror(scene); return; }   // test windab: this window mirrors the live wind (the unpatched look)
            if (Holding) return;
            if (!Mirror(scene)) return;
            if (missionTime >= BattleSettings.FloraWindHoldSeconds)
            {
                Holding = true;
                float x = AtmosphereBlock.ReadFloat(_block + 4), y = AtmosphereBlock.ReadFloat(_block + 8), m = AtmosphereBlock.ReadFloat(_block + 12);
                Log.Info($"wind render patch: shaders' wind held at direction ({x:F3},{y:F3}) x {m:F2} for this mission (t {missionTime:F0} s)");
            }
        }

        private static bool Mirror(Scene scene)
        {
            IntPtr live = LiveObject(scene);
            if (live == IntPtr.Zero) return false;
            Marshal.WriteInt32(_block + 4, Marshal.ReadInt32(live + 4));
            Marshal.WriteInt32(_block + 8, Marshal.ReadInt32(live + 8));
            Marshal.WriteInt32(_block + 12, Marshal.ReadInt32(live + 12));
            return true;
        }

        // ---- test "windab:S" (with flora_wind_fixed=1): after the hold, every S seconds the shaders' wind switches between
        // mirroring the live wind (off: what the unpatched game shows) and the held value (on), in one run at one spot, so
        // a cost of holding it is measured without run-to-run noise. Each window logs its frames (wall clock between ticks).
        private static float _abEvery = -1f, _abStart = -1f;
        private static int _abWindow = -1;
        private static readonly System.Collections.Generic.List<float> _abMs = new System.Collections.Generic.List<float>();
        private static readonly System.Diagnostics.Stopwatch _abClock = new System.Diagnostics.Stopwatch();
        private static Vec3Held _held;
        private struct Vec3Held { public int X, Y, M; public bool Set; }

        /// <summary>True when this frame is in an "off" window (mirror the live wind).</summary>
        private static bool AbTick(float t)
        {
            if (_abEvery < 0f)
            {
                _abEvery = 0f;
                string arg = System.Linq.Enumerable.FirstOrDefault(AutoTest.Arguments, a => a.StartsWith("windab:"));
                if (AutoTest.Enabled && arg != null) _abEvery = Math.Max(5f, float.Parse(arg.Substring(7), System.Globalization.CultureInfo.InvariantCulture));
            }
            if (_abEvery <= 0f || !Holding) return false;
            if (!_held.Set) { _held = new Vec3Held { X = Marshal.ReadInt32(_block + 4), Y = Marshal.ReadInt32(_block + 8), M = Marshal.ReadInt32(_block + 12), Set = true }; _abStart = t; }
            float ms = (float)_abClock.Elapsed.TotalMilliseconds;
            _abClock.Restart();
            int w = (int)((t - _abStart) / _abEvery);
            bool off = w % 2 == 1;   // first window on (held), then off, then on ...
            if (w != _abWindow)
            {
                if (_abWindow >= 0 && _abMs.Count > 10)
                {
                    _abMs.Sort();
                    float mean = 0f; foreach (float x in _abMs) mean += x; mean /= _abMs.Count;
                    Log.Info($"wind ab: window {_abWindow} {(_abWindow % 2 == 1 ? "OFF (mirrors the live wind)" : "ON (held)")}: {_abMs.Count} frames, mean {mean:F2} ms, p50 {_abMs[_abMs.Count / 2]:F2}, p90 {_abMs[_abMs.Count * 9 / 10]:F2}");
                }
                _abMs.Clear();
                _abWindow = w;
                if (!off) { Marshal.WriteInt32(_block + 4, _held.X); Marshal.WriteInt32(_block + 8, _held.Y); Marshal.WriteInt32(_block + 12, _held.M); }
            }
            else if (ms > 0f && ms < 1000f) _abMs.Add(ms);
            return off;
        }
    }
}
