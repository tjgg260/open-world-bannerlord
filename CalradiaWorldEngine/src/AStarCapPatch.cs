using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Caps the navmesh A* (0x4DCF50) at path_search_cap closed faces per search (battle_settings.txt, default 16384;
    /// 0 = off): a search for an unreachable target explores everything reachable -- up to the whole 3.5M-face world
    /// navmesh -- and with thousands of agents re-planning, those long searches were the slowest items at every
    /// parallel-for barrier. At the cap the search takes the engine's own "no path" exit (0x4DD8B4: path cleared, search
    /// slot released, false), exactly what an unreachable target returns; agents retry at their next re-plan.
    /// Two hooks into a cave near the DLL: the slot's counter (8 slots) is reset when a search takes a slot
    /// (0x4DD14E), counted and checked on every node expansion (0x4DD7D7).
    /// tools/re/battle_deadlock_notes.md, "A* cap".
    /// </summary>
    internal static class AStarCapPatch
    {
        /// <summary>The cap lives in a variable in the cave (not in the code), so it can change at runtime: path_search_cap
        /// when set, else none (int.MaxValue) -- and a siege assault scopes one to itself (<see cref="Scope"/>), so
        /// whole-map walkers stay uncapped outside sieges.</summary>
        private static IntPtr _capVar, _counters;
        private static int _baseCap = int.MaxValue;
        private static int _scopes;

        /// <summary>Whether the patch is in (the cap can be set).</summary>
        public static bool Installed => _capVar != IntPtr.Zero;

        /// <summary>The cap in force (faces per search), int.MaxValue = none.</summary>
        public static int CurrentCap => _capVar == IntPtr.Zero ? 0 : Marshal.ReadInt32(_capVar);

        /// <summary>A sample of the eight search slots' counters (each holds the faces its latest search has expanded so far):
        /// the largest, and how many stand at the cap. Read-only, for the field AI's log line; there is no running total.</summary>
        public static int SampleSearches(out int atCap)
        {
            atCap = 0;
            if (_counters == IntPtr.Zero) return 0;
            int cap = CurrentCap, largest = 0;
            for (int i = 0; i < 8; i++)
            {
                int n = Marshal.ReadInt32(_counters + i * 4);
                if (n > largest) largest = n;
                if (n >= cap) atCap++;
            }
            return largest;
        }

        /// <summary>A cap for the duration of the returned scope (the lowest of the base cap and every open scope's
        /// applies; scopes nest). Disposing it restores the base cap once no scope is open.</summary>
        public static IDisposable Scope(int cap) => new CapScope(cap);

        private sealed class CapScope : IDisposable
        {
            private static readonly List<int> Open = new List<int>();
            private int _cap;
            public CapScope(int cap)
            {
                _cap = cap;
                Open.Add(cap);
                _scopes++;
                Set();
            }
            public void Dispose()
            {
                if (_cap == 0) return;
                Open.Remove(_cap);
                _cap = 0;
                _scopes--;
                Set();
            }
            private static void Set()
            {
                if (_capVar == IntPtr.Zero) return;
                int cap = _baseCap;
                foreach (int c in Open) if (c > 0 && c < cap) cap = c;
                Marshal.WriteInt32(_capVar, cap);
                Log.Info($"A* cap: {(cap == int.MaxValue ? "none" : cap + " faces per search")} ({Open.Count} scopes open)");
            }
        }

        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x4dd14e, 0x4dd158, 0x4dd240, 0x4dd7d7, 0x4dd7e7, 0x4dd8b4 };
        private const int Hook1 = 0x4DD14E, Hook1Back = 0x4DD158;
        private const int Hook2 = 0x4DD7D7, Found = 0x4DD7E7, NextNode = 0x4DD240, GiveUp = 0x4DD8B4;
        private static readonly byte[] Hook1Bytes = { 0x4C, 0x63, 0xF0, 0x44, 0x89, 0xB5, 0x80, 0x01, 0x00, 0x00 };
        private static readonly byte[] Hook2Bytes = { 0x49, 0xBA, 0xAB, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0xAA, 0x2A, 0x0F, 0x8E, 0x59, 0xFA, 0xFF, 0xFF };

        public static void Apply()
        {
            try
            {
                // Installed whenever engine patches are on: with path_search_cap=0 the cap variable holds int.MaxValue (no
                // cap) until a siege scopes one.
                int cap = BattleSettings.PathSearchCap;
                if (!BattleSettings.EnginePatches) return;
                _baseCap = cap > 0 ? cap : int.MaxValue;
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) return;
                if (!Matches(EngineMap.Must(Hook1), Hook1Bytes) || !Matches(EngineMap.Must(Hook2), Hook2Bytes))
                {
                    Log.Info("A* cap patch: unexpected bytes at the hooks; not applied");
                    return;
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 256);
                if (cave == IntPtr.Zero) return;
                long counters = cave.ToInt64();          // 8 dwords
                long c1 = counters + 64, c2 = counters + 128;
                long capVar = counters + 48;             // the cap (dword), read on every node expansion
                long img = image.ToInt64();

                var a = new List<byte>();
                a.AddRange(new byte[] { 0x4C, 0x63, 0xF0 });                              // movsxd r14, eax
                a.AddRange(new byte[] { 0x44, 0x89, 0xB5, 0x80, 0x01, 0x00, 0x00 });      // mov [rbp+0x180], r14d
                a.AddRange(new byte[] { 0x4C, 0x8D, 0x1D }); Rel(a, c1, counters);        // lea r11, [rip+counters]
                a.AddRange(new byte[] { 0x43, 0xC7, 0x04, 0xB3, 0, 0, 0, 0 });            // mov dword [r11+r14*4], 0
                a.Add(0xE9); Rel(a, c1, EngineMap.Must(Hook1Back).ToInt64());                                 // jmp back

                var b = new List<byte>();
                for (int i = 0; i < 10; i++) b.Add(Hook2Bytes[i]);                        // movabs r10, 0x2AAA...AB (original)
                b.AddRange(new byte[] { 0x0F, 0x8F }); Rel(b, c2, EngineMap.Must(Found).ToInt64());           // jg found (cmp eax,edx flags)
                b.AddRange(new byte[] { 0x4C, 0x8D, 0x1D }); Rel(b, c2, counters);        // lea r11, [rip+counters]
                b.AddRange(new byte[] { 0x43, 0xFF, 0x04, 0x8B });                        // inc dword [r11+r9*4]
                b.AddRange(new byte[] { 0x47, 0x8B, 0x1C, 0x8B });                        // mov r11d, [r11+r9*4]
                b.AddRange(new byte[] { 0x44, 0x3B, 0x1D }); Rel(b, c2, capVar);           // cmp r11d, [rip+capVar]
                b.AddRange(new byte[] { 0x0F, 0x83 }); Rel(b, c2, EngineMap.Must(GiveUp).ToInt64());          // jae give_up
                b.Add(0xE9); Rel(b, c2, EngineMap.Must(NextNode).ToInt64());                                  // jmp next node

                Marshal.Copy(new byte[64], 0, cave, 64);
                Marshal.WriteInt32(new IntPtr(capVar), _baseCap);
                _capVar = new IntPtr(capVar);
                _counters = cave;
                Marshal.Copy(a.ToArray(), 0, new IntPtr(c1), a.Count);
                Marshal.Copy(b.ToArray(), 0, new IntPtr(c2), b.Count);

                var j1 = new List<byte> { 0xE9 }; Rel(j1, EngineMap.Must(Hook1).ToInt64(), c1);
                while (j1.Count < Hook1Bytes.Length) j1.Add(0x90);
                var j2 = new List<byte> { 0xE9 }; Rel(j2, EngineMap.Must(Hook2).ToInt64(), c2);
                while (j2.Count < Hook2Bytes.Length) j2.Add(0x90);
                Write(EngineMap.Must(Hook1), j1.ToArray());
                Write(EngineMap.Must(Hook2), j2.ToArray());
                Log.Info($"code patch: navmesh path search cap installed -- {(_baseCap == int.MaxValue ? "none until a siege scopes one" : $"give up after {_baseCap} faces")}");
            }
            catch (Exception ex)
            {
                Log.Info($"A* cap patch failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Appends the rel32 from the end of this 4-byte field (code placed at codeBase) to target.</summary>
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
