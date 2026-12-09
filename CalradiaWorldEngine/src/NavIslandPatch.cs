using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Siege navmesh freezes (sieges lane, 2026-10-20: CampaignAssault frames of 9.8 and 17.6 s, HANG samples of 12-56 s):
    /// every navmesh face toggle and connected attach re-floods the island ids of the whole connected world navmesh
    /// (5M faces), twice. In place, byte-checked and switchable (battle_settings nav_island_patch), scoped to a siege
    /// (<see cref="Scope"/>), no cave and no detour:
    ///
    /// * Scene.SetAbilityOfFacesWithId (0x402040, reached only from managed code): the invalidate block (flood -1 from
    ///   every neighbour of a changed face, 0x402633, and the re-flood of what it invalidated, 0x40270A) is jumped over
    ///   (0x40254C), and the faces it enables are flooded with the world's island id W instead of a fresh id
    ///   (0x4026AC: `inc [nav+0x578]; mov r8d,[nav+0x578]` -> `mov r8d,W`). The flood (0x3FE6A0) stops at faces already
    ///   labelled W, so it costs the group plus any small island it joins (a town interior), never the world.
    ///   Disabled faces get -1 as before; the islands they used to split stay one.
    /// * The attachment update (0x410A10, also run natively when an attached entity moves -- ships, siege towers): the
    ///   five floods of the connected faces' islands (-1 from the old and new connected world faces and the piece's
    ///   connection faces, then fresh ids) are skipped by making their conditions unconditional (74/75 -> EB, one byte
    ///   each), and the last loop floods every connected piece face with W (0x4124F4 `jne` -> `jmp +0`,
    ///   0x4124F6 `mov r8d,-1` -> `mov r8d,W`). Each write is one atomic store and every intermediate state is valid
    ///   (the W immediate goes in before its loop floods unconditionally), since another thread may be in it.
    ///
    /// Island ids then only over-state reachability (one island where native has two across a closed gate): A* paths
    /// stay valid (disabled faces are never expanded) but an unreachable target is searched instead of failing at
    /// once, so the scope holds the siege A* cap, and keeps it after the siege until the next navmesh import (which
    /// recomputes every island exactly, 0x400510). DoesPathExistBetweenFaces reads true across closed gates meanwhile.
    /// W is the most common island id over a sample of faces, re-read after every import (imports renumber islands).
    /// Timings: every toggle, attach and import over 50 ms is logged, with the scope's worst in its close line.
    /// </summary>
    internal static class NavIslandPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Canon (0x6ac88eb2) addresses this file uses, resolved for the running build through EngineMap; checked before any write.
        private static readonly int[] CanonSites = { 0x3fe6a0, 0x400534, 0x40057c, 0x4005c6, 0x4005dd, 0x400862, 0x400870, 0x40087e, 0x400888, 0x40089d, 0x4008a7, 0x400b26, 0x400b37, 0x400b45, 0x400b4f, 0x4012d0, 0x4012de, 0x4012ec, 0x4012f6, 0x401f9a, 0x401fb2, 0x401fc0, 0x401fce, 0x401fe7, 0x401fed, 0x401ff9, 0x402002, 0x40254c, 0x4026ac, 0x402b6d, 0x402bad, 0x402bb3, 0x402bee, 0x402bf4, 0x412370, 0x4123bf, 0x412404, 0x412456, 0x4124a7, 0x4124f4, 0x4124f8 };
        private const int NavInScene = 0x2DA0, Faces = 0x478, Island = 0x128;

        private sealed class Site
        {
            public int Rva;
            public byte[] Old, New;
        }

        // 0x402040: jump over the invalidate block (cmp r12,r15; je 0x402672 -> jmp 0x402672).
        private static readonly Site ToggleSkip = new Site { Rva = 0x40254C,
            Old = new byte[] { 0x4D, 0x3B, 0xE7, 0x0F, 0x84, 0x1D, 0x01, 0x00, 0x00 },
            New = new byte[] { 0xE9, 0x21, 0x01, 0x00, 0x00, 0x90, 0x90, 0x90, 0x90 } };
        // 0x402040: enabled faces flooded with W (inc [r13+0x578]; mov r8d,[r13+0x578] -> mov r8d,W; nop x8).
        private const int ToggleId = 0x4026AC;
        private static readonly byte[] ToggleIdOld = { 0x41, 0xFF, 0x85, 0x78, 0x05, 0x00, 0x00, 0x45, 0x8B, 0x85, 0x78, 0x05, 0x00, 0x00 };
        // 0x410A10: the five island floods skipped (je/jne -> jmp, same displacement).
        private static readonly Site[] AttachSkips =
        {
            new Site { Rva = 0x412370, Old = new byte[] { 0x74 }, New = new byte[] { 0xEB } },
            new Site { Rva = 0x4123BF, Old = new byte[] { 0x74 }, New = new byte[] { 0xEB } },
            new Site { Rva = 0x412404, Old = new byte[] { 0x74 }, New = new byte[] { 0xEB } },
            new Site { Rva = 0x412456, Old = new byte[] { 0x75 }, New = new byte[] { 0xEB } },
            new Site { Rva = 0x4124A7, Old = new byte[] { 0x75 }, New = new byte[] { 0xEB } },
        };
        // 0x410A10: the last loop floods every connected piece face (jne +0B -> jmp +0) with W (mov r8d,-1 -> mov r8d,W).
        private static readonly Site AttachAlways = new Site { Rva = 0x4124F4, Old = new byte[] { 0x75, 0x0B }, New = new byte[] { 0xEB, 0x00 } };
        private const int AttachIdImm = 0x4124F8;   // imm32 of 0x4124F6 (41 B8 FF FF FF FF)
        // Import (0x3FEA30's island pass 0x400510..0x400603, main thread only): incremental and still exact. New faces are
        // constructed with island -1 (0x3F9AC7); existing islands are kept (the "every face -1" write and the counter
        // reset go), and the pass floods only -1 eligible faces, each component once with a fresh id -- exactly the
        // islands a full recompute gives, for a 5M-face scan instead of a 5M-face re-flood. The pass stops on its face
        // count, which now never runs out, so the end of the scan exits (it read one past the face list otherwise).
        private static readonly Site[] ImportSites =
        {
            new Site { Rva = 0x400534, Old = new byte[] { 0xC7, 0x80, 0x28, 0x01, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF },
                                       New = new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 } },
            new Site { Rva = 0x40057C, Old = new byte[] { 0x41, 0xC7, 0x84, 0x24, 0x78, 0x05, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00 },
                                       New = new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 } },
            new Site { Rva = 0x4005C6, Old = new byte[] { 0x74, 0x15 }, New = new byte[] { 0x74, 0x1A } },                           // found -> flood (0x4005E2)
            new Site { Rva = 0x4005DD, Old = new byte[] { 0x48, 0x85, 0xD2, 0x74, 0x23 }, New = new byte[] { 0xEB, 0x26, 0x90, 0x90, 0x90 } },   // end -> exit (0x400605)
        };

        // Scene.SeparateFacesWithId (0x400660), MergeFacesWithId (0x400920), SwapFaceConnectionsWithId (0x401360) and the
        // per-face toggle (0x402780) -- siege engines' own navmesh set-up (tower 2.65 s, ram) -- reached only from their
        // scripting wrappers (0x4C64xx), so main thread only: each floods the changed pair with -1 (the whole world island)
        // and then with fresh ids. Every -1 becomes W (`mov r8d,-1`, imm at +2) and every fresh id W (`inc [nav+0x578]` ->
        // nops, `mov r8d,[nav+0x578]` -> `mov r8d,W; nop`): the floods stop at W faces.
        private static readonly int[] MinusOneMovs = { 0x400862, 0x400870, 0x400B26, 0x400B37, 0x4012D0, 0x4012DE, 0x401F9A, 0x401FB2, 0x401FC0, 0x401FCE, 0x402B6D };
        private static readonly (int Inc, byte[] IncOld, int Mov, byte[] MovOld)[] Counters =
        {
            (0x40087E, new byte[] { 0x41, 0xFF, 0x86, 0x78, 0x05, 0x00, 0x00 }, 0x400888, new byte[] { 0x45, 0x8B, 0x86, 0x78, 0x05, 0x00, 0x00 }),
            (0x40089D, new byte[] { 0x41, 0xFF, 0x86, 0x78, 0x05, 0x00, 0x00 }, 0x4008A7, new byte[] { 0x45, 0x8B, 0x86, 0x78, 0x05, 0x00, 0x00 }),
            (0x400B45, new byte[] { 0x41, 0xFF, 0x85, 0x78, 0x05, 0x00, 0x00 }, 0x400B4F, new byte[] { 0x45, 0x8B, 0x85, 0x78, 0x05, 0x00, 0x00 }),
            (0x4012EC, new byte[] { 0x41, 0xFF, 0x85, 0x78, 0x05, 0x00, 0x00 }, 0x4012F6, new byte[] { 0x45, 0x8B, 0x85, 0x78, 0x05, 0x00, 0x00 }),
            (0x401FE7, new byte[] { 0xFF, 0x83, 0x78, 0x05, 0x00, 0x00 }, 0x401FED, new byte[] { 0x44, 0x8B, 0x83, 0x78, 0x05, 0x00, 0x00 }),
            (0x401FF9, new byte[] { 0xFF, 0x83, 0x78, 0x05, 0x00, 0x00 }, 0x402002, new byte[] { 0x44, 0x8B, 0x83, 0x78, 0x05, 0x00, 0x00 }),
            (0x402BAD, new byte[] { 0xFF, 0x85, 0x78, 0x05, 0x00, 0x00 }, 0x402BB3, new byte[] { 0x44, 0x8B, 0x85, 0x78, 0x05, 0x00, 0x00 }),
            (0x402BEE, new byte[] { 0xFF, 0x85, 0x78, 0x05, 0x00, 0x00 }, 0x402BF4, new byte[] { 0x44, 0x8B, 0x85, 0x78, 0x05, 0x00, 0x00 }),
        };
        private static readonly byte[] MovMinusOne = { 0x41, 0xB8, 0xFF, 0xFF, 0xFF, 0xFF };

        private static IntPtr _image;
        private static bool _ok, _on, _dirty;
        private static int _scopes, _w = -1;
        private static IDisposable _cap;
        private static readonly Stopwatch Clock = new Stopwatch();
        private static double _worstMs;
        private static string _worst = "";
        private static int _timed, _slow;
        // Per call kind and id within a scope: calls, total ms, and the changed-face count native returned (each call is a
        // linear scan of every face, ~30-50 ms on the whole map, even when nothing changes).
        private static readonly Dictionary<string, (int Calls, double Ms, long Changed)> ById = new Dictionary<string, (int, double, long)>();

        public static bool On => _on;
        public static int W => _w;

        /// <summary>Checks the image and every site once; patches nothing.</summary>
        public static void Apply(Harmony harmony)
        {
            try
            {
                _image = GetModuleHandle("TaleWorlds.Native.dll");
                if (_image == IntPtr.Zero) return;
                int pe = Marshal.ReadInt32(_image + 0x3C);
                if (!EngineMap.All(out string engineWhy, CanonSites)) { Log.Info("nav island patch: wrong engine build, off"); return; }
                bool bytesOk = Matches(ToggleSkip.Rva, ToggleSkip.Old) && Matches(ToggleId, ToggleIdOld) && Matches(AttachAlways.Rva, AttachAlways.Old) &&
                               Matches(AttachIdImm - 2, new byte[] { 0x41, 0xB8, 0xFF, 0xFF, 0xFF, 0xFF });
                foreach (Site s in AttachSkips) bytesOk &= Matches(s.Rva, s.Old);
                foreach (Site s in ImportSites) bytesOk &= Matches(s.Rva, s.Old);
                foreach (int m in MinusOneMovs) bytesOk &= Matches(m, MovMinusOne);
                foreach (var c in Counters) bytesOk &= Matches(c.Inc, c.IncOld) && Matches(c.Mov, c.MovOld);
                if (!bytesOk) { Log.Info("nav island patch: unexpected bytes, off"); return; }
                _ok = true;
                PatchTimers(harmony);
                Log.Info($"nav island patch: ready (nav_island_patch {(BattleSettings.NavIslandPatch ? "on: siege scopes skip the whole-map island re-floods" : "off")})");
            }
            catch (Exception e)
            {
                Log.Info($"nav island patch: failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>For the duration of a siege (layer load to unload): toggles and connected attaches stop re-flooding
        /// the world's islands. Nests; no-op when off.</summary>
        public static IDisposable Scope(string why) => new IslandScope(why, true);

        /// <summary>A scope for switches that never split the world's islands (baked siege faces switched off away from a
        /// siege: ladders, wall walks and breaches whose ends are on the world island already): no A* cap, none kept after.</summary>
        public static IDisposable QuietScope(string why) => new IslandScope(why, false);

        private sealed class IslandScope : IDisposable
        {
            private bool _open, _cap;
            public IslandScope(string why, bool cap)
            {
                if (!_ok || !BattleSettings.NavIslandPatch) return;
                _open = true;
                _cap = cap;
                if (cap) _splitScopes++;
                if (_scopes++ == 0) Install(why, cap);
                else if (cap) Capped();
            }
            public void Dispose()
            {
                if (!_open) return;
                _open = false;
                if (_cap) _splitScopes--;
                if (--_scopes == 0) Uninstall();
            }
        }

        private static void Capped()
        {
            if (_cap == null && BattleSettings.SiegePathSearchCap > 0) _cap = AStarCapPatch.Scope(BattleSettings.SiegePathSearchCap);
            _dirty = true;
        }

        private static void Install(string why, bool cap)
        {
            if (!RefreshW()) { Log.Info("nav island patch: no world island id found, not installed"); return; }
            if (cap) Capped();
            // The toggle (main thread only, which is this one): any order.
            Write(ToggleSkip.Rva, ToggleSkip.New);
            var id = new byte[14];
            id[0] = 0x41; id[1] = 0xB8;
            BitConverter.GetBytes(_w).CopyTo(id, 2);
            for (int i = 6; i < 14; i++) id[i] = 0x90;
            Write(ToggleId, id);
            // The attachment update (other threads may be in it): W first, then the skips, then the unconditional flood.
            WriteImm(AttachIdImm, _w);
            foreach (Site s in AttachSkips) Write(s.Rva, s.New);
            Write(AttachAlways.Rva, AttachAlways.New);
            if (BattleSettings.NavImportPatch) foreach (Site s in ImportSites) Write(s.Rva, s.New);
            foreach (int m in MinusOneMovs) WriteImm(m + 2, _w);
            foreach (var c in Counters)
            {
                var nops = new byte[c.IncOld.Length];
                for (int i = 0; i < nops.Length; i++) nops[i] = 0x90;
                Write(c.Inc, nops);
                var mov = new byte[7];
                mov[0] = 0x41; mov[1] = 0xB8;
                BitConverter.GetBytes(_w).CopyTo(mov, 2);
                mov[6] = 0x90;
                Write(c.Mov, mov);
            }
            _on = true;
            _worstMs = 0; _worst = ""; _timed = 0; _slow = 0;
            ById.Clear();
            _byId = null;
            if (cap) NavGridReport("siege scope open");
            Log.Info($"nav island patch: on ({why}) -- toggles and connected attaches flood with world island {_w}, no whole-map re-flood{(BattleSettings.NavImportPatch ? "; imports label only their new faces" : "")}");
        }

        private static void Uninstall()
        {
            if (!_on) return;
            if (_dirty) NavGridReport("siege scope close");
            foreach (Site s in ImportSites) Write(s.Rva, s.Old);   // the next import recomputes every island exactly
            foreach (var c in Counters) { Write(c.Mov, c.MovOld); Write(c.Inc, c.IncOld); }
            foreach (int m in MinusOneMovs) Write(m, MovMinusOne);
            Write(AttachAlways.Rva, AttachAlways.Old);
            foreach (Site s in AttachSkips) Write(s.Rva, s.Old);
            WriteImm(AttachIdImm, -1);
            Write(ToggleId, ToggleIdOld);
            Write(ToggleSkip.Rva, ToggleSkip.Old);
            _on = false;
            Log.Info($"nav island patch: {SkippedToggles} no-op toggles, {AnsweredIsAny} IsAnyFaceWithId and {SkippedLadderMarks} ladder marks of absent ids answered from the index so far");
            Log.Info($"nav island patch: off -- {_timed} toggles/attaches/imports timed in the scope, {_slow} over 50 ms, worst {_worstMs:F0} ms ({_worst})" +
                     (_dirty ? "; islands over-stated until the next navmesh import (A* cap kept until then)" : ""));
            var top = new List<KeyValuePair<string, (int Calls, double Ms, long Changed)>>(ById);
            top.Sort((a, b) => b.Value.Ms.CompareTo(a.Value.Ms));
            if (top.Count > 0)
                Log.Info("nav island patch: scope's costliest calls by id -- " + string.Join("; ", top.GetRange(0, Math.Min(20, top.Count))
                         .ConvertAll(kv => $"{kv.Key} x{kv.Value.Calls} {kv.Value.Ms:F0} ms ({kv.Value.Changed} changed)")));
        }

        /// <summary>W = the most common island id over up to 4096 faces spread over the face list; written into both
        /// immediates when it changed. False when the scene has no navmesh.</summary>
        private static bool RefreshW()
        {
            Scene scene = Mission.Current?.Scene;
            if (scene == null) return false;
            IntPtr nav = TerrainLod.ScenePointer(scene) + NavInScene;
            IntPtr begin = Marshal.ReadIntPtr(nav + Faces), end = Marshal.ReadIntPtr(nav + Faces + 8);
            long n = (end.ToInt64() - begin.ToInt64()) / 8;
            if (begin == IntPtr.Zero || n <= 0) return false;
            var counts = new Dictionary<int, int>();
            long step = Math.Max(1, n / 4096);
            for (long i = 0; i < n; i += step)
            {
                IntPtr face = Marshal.ReadIntPtr(new IntPtr(begin.ToInt64() + i * 8));
                if (face == IntPtr.Zero) continue;
                int island = Marshal.ReadInt32(face + Island);
                if (island < 0) continue;
                counts.TryGetValue(island, out int c);
                counts[island] = c + 1;
            }
            int best = -1, bestCount = 0;
            foreach (KeyValuePair<int, int> kv in counts) if (kv.Value > bestCount) { best = kv.Key; bestCount = kv.Value; }
            if (best < 0) return false;
            if (best != _w)
            {
                Log.Info($"nav island patch: world island {best} ({bestCount} of {counts.Values.Count} sampled islands' faces; was {_w})");
                _w = best;
                if (_on)
                {
                    WriteImm(ToggleId + 2, _w);
                    WriteImm(AttachIdImm, _w);
                    foreach (int m in MinusOneMovs) WriteImm(m + 2, _w);
                    foreach (var c in Counters) WriteImm(c.Mov + 2, _w);
                }
            }
            return true;
        }

        private static bool Matches(int rva, byte[] want)
        {
            for (int i = 0; i < want.Length; i++) if (Marshal.ReadByte(EngineMap.Must(rva) + i) != want[i]) return false;
            return true;
        }

        /// <summary>Writes bytes that lie within one aligned qword with one interlocked store (atomic for a thread
        /// executing there); longer runs (the toggle sites, main thread only) byte by byte.</summary>
        private static void Write(int rva, byte[] bytes)
        {
            IntPtr at = EngineMap.Must(rva);
            if (!VirtualProtect(at, (UIntPtr)bytes.Length, 0x40, out uint old)) throw new InvalidOperationException($"VirtualProtect at 0x{rva:X} failed");
            long a = at.ToInt64();
            long q = a & ~7L;
            if (((a + bytes.Length - 1) & ~7L) == q)
            {
                unsafe
                {
                    long* p = (long*)q;
                    while (true)
                    {
                        long was = *p;
                        byte[] b = BitConverter.GetBytes(was);
                        for (int i = 0; i < bytes.Length; i++) b[(int)(a - q) + i] = bytes[i];
                        if (Interlocked.CompareExchange(ref *p, BitConverter.ToInt64(b, 0), was) == was) break;
                    }
                }
            }
            else
            {
                for (int i = 0; i < bytes.Length; i++) Marshal.WriteByte(at + i, bytes[i]);
            }
            VirtualProtect(at, (UIntPtr)bytes.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)bytes.Length);
        }

        private static void WriteImm(int rva, int value) => Write(rva, BitConverter.GetBytes(value));

        // ---- timings and W refresh -------------------------------------------------------------------------------

        private static void PatchTimers(Harmony h)
        {
            if (h == null) return;
            var pre = new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(TimePrefix), BindingFlags.Static | BindingFlags.NonPublic));
            var post = new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(TimePostfix), BindingFlags.Static | BindingFlags.NonPublic));
            var postInt = new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(TimePostfixInt), BindingFlags.Static | BindingFlags.NonPublic));
            var importPost = new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(ImportPostfix), BindingFlags.Static | BindingFlags.NonPublic));
            int n = 0;
            foreach (MethodInfo m in typeof(Scene).GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (m.Name == nameof(Scene.SetAbilityOfFacesWithId) || m.Name == "SetAbilityOfFace" || m.Name == "MergeFacesWithId" ||
                    m.Name == "SeparateFacesWithId" || m.Name.StartsWith("SwapFaceConnectionsWith") || m.Name == "MarkFacesWithIdAsLadder" ||
                    m.Name == "IsAnyFaceWithId") { h.Patch(m, pre, m.ReturnType == typeof(int) ? postInt : post); n++; }
                if (m.Name == nameof(Scene.SetAbilityOfFacesWithId) && m.ReturnType == typeof(int))
                    h.Patch(m, prefix: new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(SkipNoopToggle), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last });
                if (m.Name == "MarkFacesWithIdAsLadder")
                    h.Patch(m, prefix: new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(SkipAbsentLadder), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last });
                if (m.Name == "IsAnyFaceWithId" && m.ReturnType == typeof(bool))
                    h.Patch(m, prefix: new HarmonyMethod(typeof(NavIslandPatch).GetMethod(nameof(AnswerIsAny), BindingFlags.Static | BindingFlags.NonPublic)) { priority = Priority.Last });
                else if (m.Name.StartsWith("ImportNavigationMeshPrefab")) { h.Patch(m, pre, importPost); n++; }
            }
            foreach (MethodInfo m in typeof(GameEntity).GetMethods(BindingFlags.Instance | BindingFlags.Public))
            {
                if (m.Name == nameof(GameEntity.AttachNavigationMeshFaces) || m.Name == "UpdateAttachedNavigationMeshFaces") { h.Patch(m, pre, post); n++; }
            }
            Log.Info($"nav island patch: {n} navmesh calls timed");
        }

        private static void TimePrefix(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void TimePostfix(MethodBase __originalMethod, long __state, object[] __args)
        {
            if (__originalMethod.Name == "MergeFacesWithId" || __originalMethod.Name == "SeparateFacesWithId") _byId = null;   // ids rewritten (0x4012C5)
            Tally(__originalMethod, __state, __args, 0);
            Timed(__originalMethod, __state, __args);
        }

        private static void TimePostfixInt(MethodBase __originalMethod, long __state, object[] __args, int __result)
        {
            Tally(__originalMethod, __state, __args, __result);
            // Faces switched off inside the scope: the islands they may have cut apart are split locally (bounded), so a
            // closed gate's interior stops sharing the world's island (paths into it fail at once again, not at the A* cap).
            if (_on && _splitScopes > 0 && __result > 0 && __originalMethod.Name == nameof(Scene.SetAbilityOfFacesWithId) && __args != null && __args.Length >= 2 &&
                __args[1] is bool enabled && !enabled && __args[0] is int id)
            {
                try { LocalSplit(id); }
                catch (Exception e) { Log.Info($"nav island patch: local split of id {id} failed: {e.GetType().Name}: {e.Message}"); }
            }
            Timed(__originalMethod, __state, __args);
        }

        /// <summary>The navmesh face grid (scene+0x2BB0: cells at +0 (0x28 bytes, vector&lt;Face*&gt; at +8), origin +8/+0xC,
        /// cell size +0x18/+0x1C, dims +0x20/+0x24; lookup 0x3F76E0). Every face-at-position query (0x543540 -> 0x4CAE70)
        /// point-in-face tests every entry of one cell, so the entries per cell set its cost. The fullest cell is named with
        /// its distinct faces (entries beyond them are the same face inserted again).</summary>
        public static void NavGridReport(string when)
        {
            try
            {
                Scene scene = Mission.Current?.Scene;
                if (scene == null) return;
                IntPtr g = TerrainLod.ScenePointer(scene) + 0x2BB0;
                IntPtr cells = Marshal.ReadIntPtr(g);
                float F(int o) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(g + o)), 0);
                float ox = F(8), oy = F(0xC), cx = F(0x18), cy = F(0x1C);
                int dx = Marshal.ReadInt32(g + 0x20), dy = Marshal.ReadInt32(g + 0x24);
                if (cells == IntPtr.Zero || dx <= 0 || dy <= 0 || (long)dx * dy > 50_000_000) { Log.Info($"nav grid ({when}): dims {dx}x{dy} -- not read"); return; }
                long total = 0, nonEmpty = 0, over500 = 0, over2000 = 0, max = 0, maxAt = -1;
                for (long i = 0; i < (long)dx * dy; i++)
                {
                    IntPtr c = new IntPtr(cells.ToInt64() + i * 0x28);
                    long n = (Marshal.ReadInt64(c + 0x10) - Marshal.ReadInt64(c + 8)) / 8;
                    if (n <= 0) continue;
                    nonEmpty++; total += n;
                    if (n > max) { max = n; maxAt = i; }
                    if (n > 500) over500++;
                    if (n > 2000) over2000++;
                }
                string worst = "";
                if (maxAt >= 0)
                {
                    IntPtr c = new IntPtr(cells.ToInt64() + maxAt * 0x28);
                    long b = Marshal.ReadInt64(c + 8);
                    var distinct = new HashSet<long>();
                    for (long k = 0; k < max; k++) distinct.Add(Marshal.ReadInt64(new IntPtr(b + k * 8)));
                    long ix = maxAt / dy, iy = maxAt % dy;
                    worst = $"; fullest cell ({ox + (ix + 0.5f) * cx:F0},{oy + (iy + 0.5f) * cy:F0}): {max} entries, {distinct.Count} distinct faces";
                }
                Log.Info($"nav grid ({when}): {dx}x{dy} cells of {cx:F1} x {cy:F1} m from ({ox:F0},{oy:F0}); {nonEmpty} non-empty, {total} face entries, " +
                         $"mean {(nonEmpty > 0 ? total / (double)nonEmpty : 0):F0}, max {max}, {over500} cells over 500, {over2000} over 2000{worst}");
            }
            catch (Exception e) { Log.Info($"nav grid ({when}): report failed: {e.Message}"); }
        }

        // ---- calls that change nothing, answered from the index ----------------------------------------------------
        public static int SkippedToggles, AnsweredIsAny;

        /// <summary>Inside a siege scope: SetAbilityOfFacesWithId for an id with no faces, or whose faces are all in the
        /// asked state already, returns 0 without native's whole-map scan (~30 ms) -- exactly what native returns, and
        /// native changes nothing then. Any face whose id no longer matches sends the call to native.</summary>
        private static bool SkipNoopToggle(object[] __args, ref int __result)
        {
            try
            {
                if (!_on || _splitScopes <= 0 || __args == null || __args.Length < 2 || !(__args[0] is int id) || !(__args[1] is bool on)) return true;
                Scene scene = Mission.Current?.Scene;
                if (scene == null) return true;
                IntPtr nav = TerrainLod.ScenePointer(scene) + NavInScene;
                List<IntPtr> faces = FacesWithId(nav, id);
                if (faces != null)
                {
                    foreach (IntPtr f in faces)
                    {
                        if (Marshal.ReadInt32(f + 0x130) != id) return true;
                        if (((Marshal.ReadByte(f + 0x139) & 1) != 0) != on) return true;
                    }
                }
                __result = 0;
                SkippedToggles++;
                return false;
            }
            catch (Exception) { return true; }
        }

        public static int SkippedLadderMarks;

        /// <summary>Inside a siege scope: MarkFacesWithIdAsLadder for an id with no faces does nothing natively but scan
        /// every face (~135 ms each in the sieges lane's EN1 run, x6, 0 faces): skipped.</summary>
        private static bool SkipAbsentLadder(object[] __args)
        {
            try
            {
                if (!_on || _splitScopes <= 0 || __args == null || __args.Length < 1 || !(__args[0] is int id)) return true;
                Scene scene = Mission.Current?.Scene;
                if (scene == null) return true;
                List<IntPtr> faces = FacesWithId(TerrainLod.ScenePointer(scene) + NavInScene, id);
                if (faces != null) foreach (IntPtr f in faces) if (Marshal.ReadInt32(f + 0x130) == id) return true;
                SkippedLadderMarks++;
                return false;
            }
            catch (Exception) { return true; }
        }

        /// <summary>Inside a siege scope: IsAnyFaceWithId from the index instead of native's scan.</summary>
        private static bool AnswerIsAny(object[] __args, ref bool __result)
        {
            try
            {
                if (!_on || _splitScopes <= 0 || __args == null || __args.Length < 1 || !(__args[0] is int id)) return true;
                Scene scene = Mission.Current?.Scene;
                if (scene == null) return true;
                List<IntPtr> faces = FacesWithId(TerrainLod.ScenePointer(scene) + NavInScene, id);
                bool any = false;
                if (faces != null) foreach (IntPtr f in faces) if (Marshal.ReadInt32(f + 0x130) == id) { any = true; break; }
                __result = any;
                AnsweredIsAny++;
                return false;
            }
            catch (Exception) { return true; }
        }

        // ---- local island split on switch-off ----------------------------------------------------------------------
        // Face: +0x60 Edge*[4], +0xA8 byte edge count, +0xF8/+0x100 vector<Face*> connections, +0x128 island, +0x130 id,
        // +0x139 flags (bit 0 enabled, bit 1 blocker). Edge: +0x10/+0x18 its faces, +0x20 byte face count.
        private const int SplitBudget = 15000;   // a town's walled interior is ~6.5k faces
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int FloodFn(IntPtr nav, IntPtr face, int id);
        private static FloodFn _flood;
        private static Dictionary<int, List<IntPtr>> _byId;
        private static IntPtr _indexNav;
        private static long _indexed;
        public static int Splits, SplitsTooBig;
        private static int _splitScopes;   // open siege scopes (quiet scopes switch faces that split nothing)

        /// <summary>Faces by id (id 0 left out), built by one pass over the face list and extended over faces appended
        /// since (imports push back). Rebuilt when the list shrank or the navmesh changed.</summary>
        private static List<IntPtr> FacesWithId(IntPtr nav, int id)
        {
            IntPtr begin = Marshal.ReadIntPtr(nav + Faces), end = Marshal.ReadIntPtr(nav + Faces + 8);
            long n = (end.ToInt64() - begin.ToInt64()) / 8;
            if (_byId == null || nav != _indexNav || n < _indexed) { _byId = new Dictionary<int, List<IntPtr>>(); _indexNav = nav; _indexed = 0; }
            for (long i = _indexed; i < n; i++)
            {
                IntPtr f = Marshal.ReadIntPtr(new IntPtr(begin.ToInt64() + i * 8));
                if (f == IntPtr.Zero) continue;
                int fid = Marshal.ReadInt32(f + 0x130);
                if (fid == 0) continue;
                if (!_byId.TryGetValue(fid, out List<IntPtr> l)) _byId[fid] = l = new List<IntPtr>();
                l.Add(f);
            }
            _indexed = n;
            return _byId.TryGetValue(id, out List<IntPtr> r) ? r : null;
        }

        private static bool Walkable(IntPtr f) => f != IntPtr.Zero && (Marshal.ReadByte(f + 0x139) & 3) == 1;

        private static void Neighbours(IntPtr f, List<IntPtr> into)
        {
            into.Clear();
            int ne = Marshal.ReadByte(f + 0xA8);
            for (int j = 0; j < ne && j < 4; j++)
            {
                IntPtr e = Marshal.ReadIntPtr(f + 0x60 + j * 8);
                if (e == IntPtr.Zero || Marshal.ReadByte(e + 0x20) < 2) continue;
                IntPtr a = Marshal.ReadIntPtr(e + 0x10), b = Marshal.ReadIntPtr(e + 0x18);
                into.Add(a == f ? b : a);
            }
            IntPtr cb = Marshal.ReadIntPtr(f + 0xF8), ce = Marshal.ReadIntPtr(f + 0x100);
            for (long p = cb.ToInt64(); cb != IntPtr.Zero && p < ce.ToInt64(); p += 8) into.Add(Marshal.ReadIntPtr(new IntPtr(p)));
        }

        /// <summary>After faces of <paramref name="id"/> were switched off: the walkable faces around them (seeds) are
        /// flooded from one at a time within <see cref="SplitBudget"/> faces. A side that closes off without reaching every
        /// other seed has been cut apart and gets a fresh island id (the engine's own flood, over that side only); a side
        /// over the budget is the world's and keeps its id.</summary>
        private static void LocalSplit(int id)
        {
            Scene scene = Mission.Current?.Scene;
            if (scene == null) return;
            IntPtr nav = TerrainLod.ScenePointer(scene) + NavInScene;
            List<IntPtr> group = FacesWithId(nav, id);
            if (group == null || group.Count == 0) return;
            var inGroup = new HashSet<IntPtr>(group);
            var nb = new List<IntPtr>(8);
            var seeds = new List<IntPtr>();
            var seedSet = new HashSet<IntPtr>();
            foreach (IntPtr f in group)
            {
                Neighbours(f, nb);
                foreach (IntPtr g in nb)
                    if (!inGroup.Contains(g) && Walkable(g) && seedSet.Add(g)) seeds.Add(g);
            }
            if (seeds.Count < 2) return;
            var sw = Stopwatch.StartNew();
            var resolved = new HashSet<IntPtr>();
            int relabelled = 0, big = 0;
            foreach (IntPtr s0 in seeds)
            {
                if (resolved.Contains(s0)) continue;
                var seen = new HashSet<IntPtr> { s0 };
                var queue = new Queue<IntPtr>();
                queue.Enqueue(s0);
                bool over = false;
                while (queue.Count > 0)
                {
                    if (seen.Count > SplitBudget) { over = true; break; }
                    IntPtr f = queue.Dequeue();
                    Neighbours(f, nb);
                    foreach (IntPtr g in nb)
                        if (Walkable(g) && seen.Add(g)) queue.Enqueue(g);
                }
                int reached = 0;
                foreach (IntPtr s in seeds) if (seen.Contains(s)) { resolved.Add(s); reached++; }
                if (over) { big++; continue; }
                if (reached == seeds.Count) break;   // every side still joined: no split
                // A closed-off side: a fresh island id over it alone.
                if (_flood == null) _flood = (FloodFn)Marshal.GetDelegateForFunctionPointer(EngineMap.Must(0x3FE6A0), typeof(FloodFn));
                int fresh = Marshal.ReadInt32(nav + 0x578) + 1;
                Marshal.WriteInt32(nav + 0x578, fresh);
                _flood(nav, s0, fresh);
                relabelled++;
            }
            if (relabelled > 0) Splits++;
            if (big > 1) SplitsTooBig++;
            if (relabelled > 0 || sw.ElapsedMilliseconds > 20)
                Log.Info($"nav island patch: id {id} off -- {seeds.Count} faces around it, {relabelled} side(s) split off with fresh islands, {big} over {SplitBudget} faces, {sw.ElapsedMilliseconds} ms");
        }

        private static void Tally(MethodBase m, long start, object[] args, int changed)
        {
            if (!_on || args == null || args.Length == 0) return;
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            string key = m.Name + "(" + args[0] + ")";
            ById.TryGetValue(key, out var v);
            ById[key] = (v.Calls + 1, v.Ms + ms, v.Changed + changed);
        }

        private static void ImportPostfix(MethodBase __originalMethod, long __state, object[] __args)
        {
            Timed(__originalMethod, __state, __args);
            // An import renumbers every island (0x400510): W again; outside a scope the islands are exact again.
            try
            {
                if (_on) RefreshW();
                else if (_dirty)
                {
                    _dirty = false;
                    _cap?.Dispose();
                    _cap = null;
                    Log.Info("nav island patch: islands exact again after an import -- the lingering A* cap is lifted");
                }
            }
            catch (Exception e) { Log.Info($"nav island patch: refresh failed: {e.Message}"); }
        }

        private static void Timed(MethodBase m, long start, object[] args)
        {
            double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            if (!_on && !BattleSettings.NavIslandTimes) return;
            _timed++;
            if (ms <= 50) return;
            _slow++;
            string what = $"{m.DeclaringType?.Name}.{m.Name}({(args != null && args.Length > 0 ? string.Join(",", args) : "")})";
            if (ms > _worstMs) { _worstMs = ms; _worst = what; }
            Log.Info($"nav island patch: {what} took {ms:F0} ms{(_on ? "" : " (patch off)")}");
        }
    }
}
