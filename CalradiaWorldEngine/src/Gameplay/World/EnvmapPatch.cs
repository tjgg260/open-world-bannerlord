using System;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The world's one environment probe (envmap_prop, tag envmap_probe, at the south-west corner of cwe_naval_full)
    /// renders its six scene faces with a 50,000 m far plane: `movss xmm1, [rip+..]` at 0x380BFC loads 50000.0 from
    /// 0xB2E390 for 0x2AF340(camera, face, pos, far, ...) -- the whole 52 km world, ~270 ms a refresh
    /// (DAYNIGHT_SEASONS.md 1.2). The load is re-pointed at a float of ours next to the DLL, so the distance can be
    /// changed at run time (spike S2 tries 1,000 / 2,000 / 3,000 m in one run). Applied at start-up when
    /// envmap_far &gt; 0 or a day/night test asks for it; the float starts at the configured distance, or at the engine's
    /// own 50,000 m, so applying it alone changes nothing.
    /// </summary>
    internal static class EnvmapPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x380bfc };
        private const int Site = 0x380BFC;                     // movss xmm1, [rip+0x7AD78C] -> 0xB2E390 (50000.0)
        private static readonly byte[] Original = { 0xF3, 0x0F, 0x10, 0x0D, 0x8C, 0xD7, 0x7A, 0x00 };
        public const float EngineFar = 50000f;

        private static IntPtr _value;
        public static bool Active => _value != IntPtr.Zero;

        public static void Apply(bool requested)
        {
            if (Active) return;
            float far = BattleSettings.EnvmapFar;
            if (far <= 0f && !requested) return;
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) { Log.Info("envmap far-plane patch: other engine build; not applied"); return; }
                // movss xmm1, [rip+disp] -> 50000.0: the opcode, and the float it points at (the displacement differs per build)
                IntPtr siteAt = EngineMap.Must(Site);
                for (int i = 0; i < Original.Length; i++)
                {
                    if (i < 4 ? Marshal.ReadByte(siteAt + i) != Original[i] : i == 4 && AtmosphereBlock.ReadFloat(siteAt + 8 + Marshal.ReadInt32(siteAt + 4)) != EngineFar) { Log.Info("envmap far-plane patch: unexpected bytes; not applied"); return; }
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 64);
                if (cave == IntPtr.Zero) return;
                _value = cave;
                SetFar(far > 0f ? far : EngineFar);
                long next = EngineMap.Must(Site + 8).ToInt64();
                int disp = checked((int)(cave.ToInt64() - next));
                IntPtr at = EngineMap.Must(Site + 4);
                VirtualProtect(at, (UIntPtr)4, 0x40, out uint old);
                Marshal.WriteInt32(at, disp);
                VirtualProtect(at, (UIntPtr)4, old, out _);
                FlushInstructionCache(GetCurrentProcess(), EngineMap.Must(Site), (UIntPtr)8);
                Log.Info($"code patch: environment probe far plane from our float ({Far:F0} m; 0x380BFC)");
            }
            catch (Exception e)
            {
                _value = IntPtr.Zero;
                Log.Info($"envmap far-plane patch failed: {e.GetType().Name}: {e.Message}");
            }
        }

        public static float Far => Active ? AtmosphereBlock.ReadFloat(_value) : EngineFar;

        /// <summary>The probe's far plane from the next refresh on.</summary>
        public static void SetFar(float metres)
        {
            if (_value != IntPtr.Zero) AtmosphereBlock.WriteFloat(_value, Math.Max(10f, metres));
        }

        /// <summary>The world's probe entity (tag envmap_probe), or null.</summary>
        public static GameEntity Probe(Scene scene)
        {
            try
            {
                return scene?.FindEntityWithTag("envmap_probe");
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Moves the probe to a point (before a deliberate refresh: reflections show what is around the player,
        /// not the world's corner). Whether the probe re-reads its frame on each refresh is spike S2.</summary>
        public static bool MoveProbe(Scene scene, Vec3 at)
        {
            GameEntity probe = Probe(scene);
            if (probe == null) return false;
            MatrixFrame f = probe.GetGlobalFrame();
            f.origin = at;
            probe.SetGlobalFrame(in f);
            return true;
        }
    }
}
