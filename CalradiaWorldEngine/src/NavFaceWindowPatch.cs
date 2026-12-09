using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The height window in which an agent keeps his navmesh face (battle_settings nav_face_above_m / nav_face_below_m; 0 =
    /// the engine's 1.5 m, and with both 0 the patch is not installed).
    ///
    /// Why: the engine keeps an agent's face only while |his z - the face's plane| &lt; 1.5 m (TaleWorlds.Native v1.5.6, 0x3fce40;
    /// the 1.5f at 0xB2FDFC is shared by 275 instructions, so the constant is left alone). The world's 32 m grid navmesh
    /// leaves that window on hills: in 48 % of the twin's dry grid quads an agent on the ground stands more than 1.5 m over
    /// or under the face somewhere. Off the window his face update falls back to the face with the nearest edge in 2D, and
    /// when that is a neighbour he steers back to it, over and over (the hill walk's jitter, runs 20261108_101803 / _102042;
    /// tools/design/HYBRID_WORLD.md "Rock holes on hills").
    ///
    /// What: two hooks in the agent's face update (0x5f5930), both in code only it calls:
    ///   A1 keep the current face (in 0x3fce40)          andps abs / comiss tol,|dz| / seta al   -> dz in (-below, above)
    ///   A3 the neighbour search's window (in 0x4046b0)  subss / andps abs / comiss |dz|,tol / jae -> dz in (-below, above),
    ///                                                   then |dz| as before for its closest-layer ranking
    /// The path-face scan (unranked, the last match wins) and the scene's own face lookups (GetNavMeshFaceIndex, ValidateZ,
    /// path distance: 0x4cb540, its own 1.5 load) keep 1.5, so script lookups and path queries are unchanged.
    /// Layers: the current face is kept while the agent is inside it in 2D, and the neighbour search picks the closest layer,
    /// so a wider window adds no snap-up; a snap-down only where his own layer has no face within reach (a low deck).
    /// RE notes: the hybrid session's scratchpad re_navface\NOTES.md (2026-11-08).
    /// </summary>
    internal static class NavFaceWindowPatch
    {
        // Canon (v1.5.5) sites, resolved for the running build through EngineMap; the bytes are checked before any write.
        private const int A1 = 0x3fc702, A3 = 0x4040aa;
        private static readonly int[] CanonSites = { A1, A3 };
        // A1: andps xmm5, [rip+absmask] (the disp32 differs between builds: checked by what it points at); comiss xmm6, xmm5; seta al
        private static readonly byte[] A1Head = { 0x0F, 0x54, 0x2D };
        private static readonly byte[] A1Tail = { 0x0F, 0x2F, 0xF5, 0x0F, 0x97, 0xC0 };
        private const int A1Len = 13;
        // A3: subss xmm5, xmm0; andps xmm5, xmm6; comiss xmm5, xmm7; jae +0x10 (the reject path)
        private static readonly byte[] A3Bytes = { 0xF3, 0x0F, 0x5C, 0xE8, 0x0F, 0x54, 0xEE, 0x0F, 0x2F, 0xEF, 0x73, 0x10 };
        private const int A3Len = 12, A3Reject = 12 + 0x10;

        private static IntPtr _vars;   // float above, float -below
        private static bool _worldOpen;

        public static bool Active => _vars != IntPtr.Zero;
        public static string Status { get; private set; } = "not applied";

        /// <summary>The world mission starts (WorldExit.OnBehaviorInitialize): the window from the settings.</summary>
        public static void WorldOpened()
        {
            _worldOpen = true;
            if (_vars == IntPtr.Zero) return;
            SetWindow(Above, Below);
            Log.Info($"nav face window: the world opens -- {Status}");
        }

        /// <summary>The world ends (WorldExit.WorldEnds, either route): back to the engine's 1.5 m both ways. The hooks stay
        /// (rewriting code while agents may still tick on workers is the risk, not the cave): with 1.5 / 1.5 the caves do exactly
        /// what the original instructions did.</summary>
        public static void WorldClosed()
        {
            _worldOpen = false;
            if (_vars == IntPtr.Zero) return;
            SetWindow(1.5f, 1.5f);
            Log.Info("nav face window: the world ends -- windows 1.5/1.5 = original behaviour");
        }

        private static float Above => BattleSettings.NavFaceAboveM > 0f ? BattleSettings.NavFaceAboveM : 1.5f;
        private static float Below => BattleSettings.NavFaceBelowM > 0f ? BattleSettings.NavFaceBelowM : 1.5f;

        /// <summary>Whether the settings ask for it (either side set).</summary>
        public static bool Wanted => BattleSettings.NavFaceAboveM > 0f || BattleSettings.NavFaceBelowM > 0f;

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        /// <summary>Installs the hooks when the settings ask for it; when already in, sets the window from the settings (a
        /// set: on the mode line after load). Safe to call again.</summary>
        public static void Apply()
        {
            try
            {
                // Outside the world the engine's own window (1.5 both ways); the world's opening sets the switch values.
                float above = _worldOpen ? Above : 1.5f, below = _worldOpen ? Below : 1.5f;
                if (_vars != IntPtr.Zero)
                {
                    SetWindow(above, below);
                    return;
                }
                if (!Wanted || !BattleSettings.EnginePatches)
                {
                    Status = $"off (nav_face_above_m {BattleSettings.NavFaceAboveM:0.##}, nav_face_below_m {BattleSettings.NavFaceBelowM:0.##}" +
                             $"{(BattleSettings.EnginePatches ? "" : ", engine patches off")}): the engine's 1.5 m both ways";
                    Log.Info($"nav face window: {Status}");
                    return;
                }
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                if (!EngineMap.All(out string why, CanonSites))
                {
                    Status = $"not applied: {why}";
                    Log.Info($"nav face window patch {Status}");
                    return;
                }
                IntPtr a1 = EngineMap.Must(A1), a3 = EngineMap.Must(A3);
                if (!Matches(a1, A1Head) || !Matches(a1 + 7, A1Tail) || !Matches(a3, A3Bytes) || !AbsMaskAt(a1))
                {
                    Status = "not applied: unexpected bytes at the hooks";
                    Log.Info($"nav face window patch {Status}");
                    return;
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 128);
                if (cave == IntPtr.Zero)
                {
                    Status = "not applied: no cave near the DLL";
                    Log.Info($"nav face window patch {Status}");
                    return;
                }
                long vars = cave.ToInt64(), aboveV = vars, negBelowV = vars + 4;
                long c1 = vars + 16, c3 = vars + 64;
                long back1 = a1.ToInt64() + A1Len, in3 = a3.ToInt64() + A3Len, out3 = a3.ToInt64() + A3Reject;

                // A1 (xmm5 = signed dz on entry; the caller's tol in xmm6 is ignored -- both callers pass the 1.5 at 0xB2FDFC):
                var k1 = new List<byte>();
                k1.AddRange(new byte[] { 0x31, 0xC0 });                                   // xor eax, eax
                k1.AddRange(new byte[] { 0x0F, 0x2F, 0x2D }); Rel(k1, c1, aboveV);        // comiss xmm5, [above]
                k1.AddRange(new byte[] { 0x73, 0x0B });                                   // jae done      (dz >= above: lost)
                k1.AddRange(new byte[] { 0x0F, 0x2F, 0x2D }); Rel(k1, c1, negBelowV);     // comiss xmm5, [-below]
                k1.AddRange(new byte[] { 0x76, 0x02 });                                   // jbe done      (dz <= -below or NaN: lost)
                k1.AddRange(new byte[] { 0xB0, 0x01 });                                   // mov al, 1
                k1.Add(0xE9); Rel(k1, c1, back1);                                         // done: jmp back
                // A3 (xmm6 = the abs mask, xmm7 = 1.5, kept; xmm5 = the agent's z, xmm0 = the plane's z):
                var k3 = new List<byte>();
                k3.AddRange(new byte[] { 0xF3, 0x0F, 0x5C, 0xE8 });                       // subss xmm5, xmm0
                k3.AddRange(new byte[] { 0x0F, 0x2F, 0x2D }); Rel(k3, c3, aboveV);        // comiss xmm5, [above]
                k3.AddRange(new byte[] { 0x73, 0x11 });                                   // jae reject
                k3.AddRange(new byte[] { 0x0F, 0x2F, 0x2D }); Rel(k3, c3, negBelowV);     // comiss xmm5, [-below]
                k3.AddRange(new byte[] { 0x76, 0x08 });                                   // jbe reject
                k3.AddRange(new byte[] { 0x0F, 0x54, 0xEE });                             // andps xmm5, xmm6 (|dz|, for the ranking)
                k3.Add(0xE9); Rel(k3, c3, in3);                                           // jmp in-window
                k3.Add(0xE9); Rel(k3, c3, out3);                                          // reject: jmp
                if (k1.Count > 48 || k3.Count > 64) throw new InvalidOperationException("cave code too long");

                Marshal.Copy(new byte[128], 0, cave, 128);
                Marshal.Copy(k1.ToArray(), 0, new IntPtr(c1), k1.Count);
                Marshal.Copy(k3.ToArray(), 0, new IntPtr(c3), k3.Count);
                _vars = cave;
                SetWindow(above, below);

                var j1 = new List<byte> { 0xE9 }; Rel(j1, a1.ToInt64(), c1);
                while (j1.Count < A1Len) j1.Add(0x90);
                var j3 = new List<byte> { 0xE9 }; Rel(j3, a3.ToInt64(), c3);
                while (j3.Count < A3Len) j3.Add(0x90);
                Write(a1, j1.ToArray());
                Write(a3, j3.ToArray());
                Log.Info($"code patch: nav face window {Status}; in the world: {Below:0.##} m under to {Above:0.##} m over " +
                         $"(A1 at 0x{a1.ToInt64() - image.ToInt64():x}, A3 at 0x{a3.ToInt64() - image.ToInt64():x}, cave 0x{cave.ToInt64():x}); " +
                         "windows 1.5/1.5 = original behaviour (outside the world, and after it ends: the hooks stay, no byte-restore)");
            }
            catch (Exception ex)
            {
                Status = $"failed: {ex.GetType().Name}: {ex.Message}";
                Log.Info($"nav face window patch {Status}");
            }
        }

        private static void SetWindow(float above, float below)
        {
            if (_vars == IntPtr.Zero) return;
            Marshal.WriteInt32(_vars, BitConverter.ToInt32(BitConverter.GetBytes(above), 0));
            Marshal.WriteInt32(_vars + 4, BitConverter.ToInt32(BitConverter.GetBytes(-below), 0));
            Status = $"installed: an agent keeps his navmesh face from {below:0.##} m under it to {above:0.##} m over it (engine 1.5 both ways)";
        }

        /// <summary>A1's andps operand points at the engine's abs mask (four 0x7FFFFFFF dwords).</summary>
        private static bool AbsMaskAt(IntPtr a1)
        {
            int disp = Marshal.ReadInt32(a1 + 3);
            IntPtr mask = a1 + 7 + disp;
            for (int i = 0; i < 4; i++) if (Marshal.ReadInt32(mask + 4 * i) != 0x7FFFFFFF) return false;
            return true;
        }

        private static void Rel(List<byte> code, long codeBase, long target)
        {
            long next = codeBase + code.Count + 4;
            code.AddRange(BitConverter.GetBytes(checked((int)(target - next))));
        }

        private static bool Matches(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++) if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            return true;
        }

        private static void Write(IntPtr at, byte[] bytes)
        {
            VirtualProtect(at, (UIntPtr)bytes.Length, 0x40, out uint old);
            Marshal.Copy(bytes, 0, at, bytes.Length);
            VirtualProtect(at, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)bytes.Length);
        }
    }
}
