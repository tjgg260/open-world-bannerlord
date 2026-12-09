using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Scene.ImportNavigationMeshPrefab (native load_nav_mesh_prefab 0x4C6710) appends a prefab's faces, edges and
    /// vertices to the scene navmesh and then redoes the whole navmesh, which is ~0.7 s on the 3.55M-face War Sails world
    /// for a ship deck of ~100 faces:
    /// - 0x3FEA30 (the merge), 0x400510..0x400603: every face's island id reset to -1, the island counter reset to 1, and
    ///   every island flooded again (0x3FE6A0);
    /// - 0x3FD850, right after: every vertex's flags cleared and re-derived from every edge, then every face's centre,
    ///   neighbours and radii (0x3F9FA0) and normals (0x3FB9A0 tail) recomputed.
    /// An imported prefab's faces only use its own new vertices and edges (checked below on every import), so both passes
    /// give the old part of the navmesh what it already has. This patch makes them cover only the new part:
    /// - A (call site 0x4C6A82, call 0x3FEA30): a cave records the face / vertex / edge counts and the last pointer of each
    ///   vector before the merge, and arms the patch;
    /// - B (0x400510, the island recompute inside the merge): when armed, managed <see cref="Islands"/> checks the new
    ///   faces link only to new vertices, edges and faces and the old vectors kept their prefix, then floods just the new
    ///   faces' islands with fresh ids (old ids stay; ids are only compared for equality). On any doubt it returns 0 and
    ///   the engine's whole recompute runs, unchanged;
    /// - C (call site 0x4C6A8E, call 0x3FD850): when B succeeded, 0x3FD850 runs over the new elements only, by moving the
    ///   three vectors' begin pointers past the old elements for the call (all its loops index from begin) and back.
    /// Only the scripting import (0x4C6710) arms it: scene load (0x1B7840 -> 0x3FEA30) and the other import entry points
    /// keep the engine's path. Main thread only, like the import itself.
    ///
    /// D (0x4020D0, SetAbilityOfFacesWithId 0x402040): that call walks all 3.55M faces for an id (~30-60 ms) even when the
    /// id's faces are one imported block at the end. Every incremental import records its block (face ids lo..hi, first
    /// face index) in a native table; the walk then starts at the block's first face when the id is in a block, the first
    /// face's id is in it and the face before is not (the block has not moved). Whoever calls it: several engine and DLC
    /// callers (e.g. MissionObject.SetAbilityOfConditionalFaces) get Scene.SetAbilityOfFacesWithId inlined and never reach
    /// a Harmony patch. Faces before the block are skipped only for ids that live in the block alone (dynamic id blocks
    /// from Mission.GetNextDynamicNavMeshIdStart); an older block with overlapping ids is dropped from the table.
    ///
    /// E (0x3FEBF4 / 0x3FEF1E / 0x3FF1CF in the merge): it reserves the vertex, edge and face pointer vectors to exactly
    /// size + new, so every import reallocated and copied all three (~80 MB of pointers on the world: most of what was
    /// left of an import, ~30 ms). When they must grow, they now grow by an eighth more (~10 MB of slack once), so
    /// thousands of later imports fit without a copy. Applies to every merge, scene load included.
    /// </summary>
    internal static class NavmeshImportPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int IslandsFn(IntPtr nav, long firstFace);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int FloodFn(IntPtr nav, IntPtr face, int id);

        private const int SiteA = 0x4C6A82, Merge = 0x3FEA30;
        private const int SiteB = 0x400510, SiteBBack = 0x400518, IslandsDone = 0x400605;
        private const int SiteC = 0x4C6A8E, Derive = 0x3FD850;
        private const int Flood = 0x3FE6A0;
        private static readonly byte[] SiteBBytes = { 0x4D, 0x8D, 0x94, 0x24, 0x78, 0x04, 0x00, 0x00 };   // lea r10, [r12+0x478]
        private const int SiteD = 0x4020D0, SiteDBack = 0x4020D8;
        private static readonly byte[] SiteDBytes = { 0x45, 0x8B, 0xF9, 0x4C, 0x89, 0x4C, 0x24, 0x28 };   // mov r15d, r9d; mov [rsp+0x28], r9
        private const int TableSize = 256;
        // E: "test rbx, rbx; je skip" before each vector reallocation (rbx = the new capacity in elements).
        private static readonly int[] GrowSites = { 0x3FEBF4, 0x3FEF1E, 0x3FF1CF };
        private static readonly int[] GrowSkips = { 0x3FEC2F, 0x3FEF59, 0x3FF201 };

        // nav offsets (scene+0x2DA0): std::vector<T*> begin/end
        private const int Verts = 0x438, Edges = 0x458, Faces = 0x478, IslandCounter = 0x578;

        private static IslandsFn _islands;   // kept alive: native code calls it
        private static FloodFn _flood;
        private static IntPtr _data;         // armed, oldF, oldV, oldE, lastF, lastV, lastE, pIslands, table count, D hits
        private static IntPtr _table;        // TableSize x { int lo, int hi, long firstFace }
        private static IntPtr _nav;          // the navmesh the table describes
        private static readonly List<(int lo, int hi, long first)> Blocks = new List<(int, int, long)>();
        public static bool Active { get; private set; }

        /// <summary>Off = the engine's whole recompute (A/B profiling in one run).</summary>
        public static bool Enabled = true;
        public static int Imports, Incremental, Fallbacks;
        public static double LastMs;
        public static string LastFallback = "";
        /// <summary>SetAbilityOfFacesWithId walks started at a recorded block (hook D).</summary>
        public static long BlockWalks => _data == IntPtr.Zero ? 0 : Marshal.ReadInt64(_data + 72);
        public static int BlockCount => Blocks.Count;
        /// <summary>The recorded blocks (face ids lo..hi-1 from face index first): the faces a connected attach can join to
        /// the world (Gameplay/Sieges/NavIslandPatch, sieges round 3 -- not yet run).</summary>
        public static IReadOnlyList<(int lo, int hi, long first)> ImportedBlocks => Blocks;

        /// <summary>SubModule.OnMissionBehaviorInitialize, every mission: the recorded blocks and navmesh belong to the
        /// previous mission's scene (freed with it; dynamic ids restart), so FirstFaceOf must not read them and hook D
        /// must not use their table.</summary>
        public static void Reset()
        {
            Blocks.Clear();
            _nav = IntPtr.Zero;
            if (_data != IntPtr.Zero) Marshal.WriteInt32(_data + 64, 0);   // hook D's table count
        }

        public static void Apply()
        {
            try
            {
                if (!BattleSettings.EnginePatches || Active) return;
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) return;
                // Canon addresses (0x6ac88eb2) resolved for the running build (EngineMap); all or nothing.
                var canon = new System.Collections.Generic.List<int> { SiteA, Merge, SiteB, SiteBBack, IslandsDone, SiteC, Derive, Flood, SiteD, SiteDBack };
                canon.AddRange(GrowSites); canon.AddRange(GrowSkips); foreach (int g in GrowSites) canon.Add(g + 5);
                if (!EngineMap.All(out string why, canon.ToArray())) { Log.Info("navmesh import patch: not applied, " + why); return; }
                long img = image.ToInt64();
                if (!IsCall(EngineMap.Must(SiteA), EngineMap.Must(Merge).ToInt64()) || !IsCall(EngineMap.Must(SiteC), EngineMap.Must(Derive).ToInt64()) || !Matches(EngineMap.Must(SiteB), SiteBBytes) ||
                    !Matches(EngineMap.Must(SiteD), SiteDBytes) || !GrowSitesMatch(image))
                {
                    Log.Info("navmesh import patch: unexpected bytes at the sites; not applied");
                    return;
                }
                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 0x2000);
                if (cave == IntPtr.Zero) return;
                long data = cave.ToInt64() + 0x400;
                _data = new IntPtr(data);
                Marshal.Copy(new byte[128], 0, _data, 128);
                _table = cave + 0x1000;
                long tableCount = data + 64, hits = data + 72;
                long armed = data, oldF = data + 8, oldV = data + 16, oldE = data + 24, lastF = data + 32, lastV = data + 40, lastE = data + 48, pIslands = data + 56;
                _islands = Islands;
                _flood = Marshal.GetDelegateForFunctionPointer<FloodFn>(new IntPtr(EngineMap.Must(Flood).ToInt64()));
                Marshal.WriteIntPtr(new IntPtr(pIslands), Marshal.GetFunctionPointerForDelegate(_islands));

                long ca = cave.ToInt64(), cb = ca + 0x100, cc = ca + 0x200;

                // A: record counts and last pointers, arm, then the merge itself (tail jump: arguments untouched).
                var a = new List<byte>();
                Counts(a, ca, 0x478, 0x480, oldF, lastF);
                Counts(a, ca, 0x438, 0x440, oldV, lastV);
                Counts(a, ca, 0x458, 0x460, oldE, lastE);
                a.AddRange(new byte[] { 0x48, 0xC7, 0x05 }); Rel(a, ca, armed, 4); a.AddRange(BitConverter.GetBytes(1));   // mov qword [armed], 1
                int skip = a.Count;
                a.Add(0xE9); Rel(a, ca, EngineMap.Must(Merge).ToInt64());                                                                // skip: jmp merge
                foreach (int at in _skipFixups) a[at] = (byte)(skip - (at + 1));
                _skipFixups.Clear();

                // B: armed -> managed Islands(nav, oldF); handled -> past the engine's recompute.
                var b = new List<byte>();
                b.AddRange(new byte[] { 0x48, 0x83, 0x3D }); Rel(b, cb, armed, 1); b.Add(0x00);   // cmp qword [armed], 0
                b.AddRange(new byte[] { 0x75, 0x0D });                                            // jne fast (+13)
                int orig = b.Count;
                b.AddRange(SiteBBytes);                                                           // orig: lea r10, [r12+0x478]
                b.Add(0xE9); Rel(b, cb, EngineMap.Must(SiteBBack).ToInt64());                                         // jmp back
                b.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x20 });                                // fast: sub rsp, 0x20
                b.AddRange(new byte[] { 0x4C, 0x89, 0xE1 });                                      // mov rcx, r12 (nav)
                b.AddRange(new byte[] { 0x48, 0x8B, 0x15 }); Rel(b, cb, oldF);                    // mov rdx, [oldF]
                b.AddRange(new byte[] { 0xFF, 0x15 }); Rel(b, cb, pIslands);                      // call [pIslands]
                b.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x20 });                                // add rsp, 0x20
                b.AddRange(new byte[] { 0x85, 0xC0 });                                            // test eax, eax
                b.AddRange(new byte[] { 0x74, 0x05 });                                            // jz fallback
                b.Add(0xE9); Rel(b, cb, EngineMap.Must(IslandsDone).ToInt64());                                       // jmp past the recompute
                b.AddRange(new byte[] { 0x41, 0x8B, 0xF7 });                                      // fallback: mov esi, r15d
                b.AddRange(new byte[] { 0x45, 0x8B, 0xCF });                                      //           mov r9d, r15d
                b.Add(0xEB); b.Add((byte)(orig - (b.Count + 1)));                                 // jmp orig

                // C: Islands succeeded (armed == 2) -> 0x3FD850 over the new elements only; else the whole of it.
                var c = new List<byte>();
                c.AddRange(new byte[] { 0x48, 0x83, 0x3D }); Rel(c, cc, armed, 1); c.Add(0x02);   // cmp qword [armed], 2
                c.AddRange(new byte[] { 0x74, 0x10 });                                            // je fast (+16)
                c.AddRange(new byte[] { 0x48, 0xC7, 0x05 }); Rel(c, cc, armed, 4); c.AddRange(BitConverter.GetBytes(0));   // mov qword [armed], 0
                c.Add(0xE9); Rel(c, cc, EngineMap.Must(Derive).ToInt64());                                            // jmp 0x3FD850
                c.AddRange(new byte[] { 0x48, 0xC7, 0x05 }); Rel(c, cc, armed, 4); c.AddRange(BitConverter.GetBytes(0));   // fast: mov qword [armed], 0
                c.Add(0x53);                                                                      // push rbx
                c.AddRange(new byte[] { 0x48, 0x83, 0xEC, 0x20 });                                // sub rsp, 0x20
                c.AddRange(new byte[] { 0x48, 0x89, 0xCB });                                      // mov rbx, rcx (nav)
                Shift(c, cc, oldV, Verts, true);
                Shift(c, cc, oldE, Edges, true);
                Shift(c, cc, oldF, Faces, true);
                c.AddRange(new byte[] { 0x48, 0x89, 0xD9 });                                      // mov rcx, rbx
                c.Add(0xE8); Rel(c, cc, EngineMap.Must(Derive).ToInt64());                                            // call 0x3FD850
                Shift(c, cc, oldV, Verts, false);
                Shift(c, cc, oldE, Edges, false);
                Shift(c, cc, oldF, Faces, false);
                c.AddRange(new byte[] { 0x48, 0x83, 0xC4, 0x20 });                                // add rsp, 0x20
                c.Add(0x5B);                                                                      // pop rbx
                c.Add(0xC3);                                                                      // ret

                // D: SetAbilityOfFacesWithId's face walk starts at the id's recorded block (r8d = id, rdx = faces, rax = count,
                // ebx / [rsp+0x20] = index and r15 / [rsp+0x28] = byte offset, both 0 here; rcx, r10, r11 free).
                long cd = ca + 0x300;
                var d = new Asm(cd);
                d.Bytes(0x4C, 0x8D, 0x15); d.Rel32(cave.ToInt64() + 0x1000);   // lea r10, [table]
                d.Bytes(0x8B, 0x0D); d.Rel32(tableCount);                      // mov ecx, [count]
                d.Label("next");
                d.Bytes(0x85, 0xC9); d.Jcc(0x74, "none");                      // test ecx, ecx; jz none
                d.Bytes(0xFF, 0xC9);                                           // dec ecx
                d.Bytes(0x41, 0x89, 0xCB);                                     // mov r11d, ecx
                d.Bytes(0x49, 0xC1, 0xE3, 0x04);                               // shl r11, 4
                d.Bytes(0x4D, 0x01, 0xD3);                                     // add r11, r10
                d.Bytes(0x45, 0x3B, 0x03); d.Jcc(0x7C, "next");                // cmp r8d, [r11].lo; jl next
                d.Bytes(0x45, 0x3B, 0x43, 0x04); d.Jcc(0x7D, "next");          // cmp r8d, [r11].hi; jge next
                d.Bytes(0x4D, 0x8B, 0x53, 0x08);                               // mov r10, [r11].first
                d.Bytes(0x49, 0x39, 0xC2); d.Jcc(0x73, "none");                // cmp r10, rax; jae none
                d.Bytes(0x4D, 0x85, 0xD2); d.Jcc(0x74, "none");                // test r10, r10; jz none
                d.Bytes(0x4A, 0x8B, 0x0C, 0xD2);                               // mov rcx, [rdx+r10*8]      (first face)
                d.Bytes(0x8B, 0x89, 0x30, 0x01, 0x00, 0x00);                   // mov ecx, [rcx+0x130]      (its id)
                d.Bytes(0x41, 0x3B, 0x0B); d.Jcc(0x7C, "none");                // in the block, or walk everything
                d.Bytes(0x41, 0x3B, 0x4B, 0x04); d.Jcc(0x7D, "none");
                d.Bytes(0x4A, 0x8B, 0x4C, 0xD2, 0xF8);                         // mov rcx, [rdx+r10*8-8]    (the face before)
                d.Bytes(0x8B, 0x89, 0x30, 0x01, 0x00, 0x00);                   // mov ecx, [rcx+0x130]
                d.Bytes(0x41, 0x3B, 0x0B); d.Jcc(0x7C, "start");               // outside the block: it starts at first
                d.Bytes(0x41, 0x3B, 0x4B, 0x04); d.Jcc(0x7C, "none");
                d.Label("start");
                d.Bytes(0x44, 0x89, 0xD3);                                     // mov ebx, r10d
                d.Bytes(0x89, 0x5C, 0x24, 0x20);                               // mov [rsp+0x20], ebx
                d.Bytes(0x49, 0xC1, 0xE2, 0x03);                               // shl r10, 3
                d.Bytes(0x4D, 0x89, 0xD7);                                     // mov r15, r10
                d.Bytes(0x4C, 0x89, 0x7C, 0x24, 0x28);                         // mov [rsp+0x28], r15
                d.Bytes(0x48, 0xFF, 0x05); d.Rel32(hits);                      // inc qword [hits]
                d.Bytes(0xE9); d.Rel32(EngineMap.Must(SiteDBack).ToInt64());
                d.Label("none");
                d.Bytes(SiteDBytes);                                           // the original two moves
                d.Bytes(0xE9); d.Rel32(EngineMap.Must(SiteDBack).ToInt64());
                byte[] dc = d.Build();

                // E: rbx += rbx / 8 before the allocation (rax is dead there: the next use is the allocation's result).
                var grows = new List<byte[]>();
                for (int k = 0; k < GrowSites.Length; k++)
                {
                    var e = new Asm(ca + 0x500 + k * 0x40);
                    e.Bytes(0x48, 0x85, 0xDB);                                 // test rbx, rbx
                    e.Bytes(0x0F, 0x84); e.Rel32(EngineMap.Must(GrowSkips[k]).ToInt64());          // jz skip (as the original)
                    e.Bytes(0x48, 0x89, 0xD8);                                 // mov rax, rbx
                    e.Bytes(0x48, 0xC1, 0xE8, 0x03);                           // shr rax, 3
                    e.Bytes(0x48, 0x01, 0xC3);                                 // add rbx, rax
                    e.Bytes(0xE9); e.Rel32(EngineMap.Must(GrowSites[k] + 5).ToInt64());            // back to the allocation
                    grows.Add(e.Build());
                }

                if (a.Count > 0x100 || b.Count > 0x100 || c.Count > 0x100 || dc.Length > 0x100) throw new InvalidOperationException("cave overflow");
                if (b[orig - 1] != 0x0D) throw new InvalidOperationException("cave B layout");   // the hand-placed jne
                Marshal.Copy(a.ToArray(), 0, new IntPtr(ca), a.Count);
                Marshal.Copy(b.ToArray(), 0, new IntPtr(cb), b.Count);
                Marshal.Copy(c.ToArray(), 0, new IntPtr(cc), c.Count);
                Marshal.Copy(dc, 0, new IntPtr(cd), dc.Length);
                for (int k = 0; k < grows.Count; k++) Marshal.Copy(grows[k], 0, new IntPtr(ca + 0x500 + k * 0x40), grows[k].Length);
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)0x1000);
                var jd = new List<byte> { 0xE9 }; Rel(jd, EngineMap.Must(SiteD).ToInt64(), cd);
                while (jd.Count < SiteDBytes.Length) jd.Add(0x90);

                var ja = new List<byte> { 0xE8 }; Rel(ja, EngineMap.Must(SiteA).ToInt64(), ca);
                var jc = new List<byte> { 0xE8 }; Rel(jc, EngineMap.Must(SiteC).ToInt64(), cc);
                var jb = new List<byte> { 0xE9 }; Rel(jb, EngineMap.Must(SiteB).ToInt64(), cb);
                while (jb.Count < SiteBBytes.Length) jb.Add(0x90);
                Write(EngineMap.Must(SiteB), jb.ToArray());
                Write(EngineMap.Must(SiteC), jc.ToArray());
                Write(EngineMap.Must(SiteA), ja.ToArray());
                Write(EngineMap.Must(SiteD), jd.ToArray());
                for (int k = 0; k < GrowSites.Length; k++)
                {
                    var je = new List<byte> { 0xE9 }; Rel(je, EngineMap.Must(GrowSites[k]).ToInt64(), ca + 0x500 + k * 0x40);
                    Write(EngineMap.Must(GrowSites[k]), je.ToArray());
                }
                Active = true;
                Log.Info("code patch: navmesh prefab imports redo islands and face data for the new faces only (0x4C6A82 / 0x400510 / 0x4C6A8E); " +
                         "face switches by id walk only the id's imported block (0x4020D0); navmesh vectors grow with slack (0x3FEBF4 / 0x3FEF1E / 0x3FF1CF)");
            }
            catch (Exception ex)
            {
                Log.Info($"navmesh import patch failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Called by cave B inside the merge, armed. 1 = islands of the new faces done (arms cave C with 2); 0 = the
        /// engine's whole recompute runs (and cave C the whole 0x3FD850).</summary>
        private static int Islands(IntPtr nav, long firstFace)
        {
            var sw = Stopwatch.StartNew();
            Imports++;
            try
            {
                string why = Enabled ? Check(nav, firstFace) : "switched off";
                if (why != null)
                {
                    Marshal.WriteInt64(_data, 0);
                    Fallbacks++;
                    LastFallback = why;
                    Log.Info($"navmesh import patch: whole recompute ({why})");
                    return 0;
                }
                IntPtr faces = Marshal.ReadIntPtr(nav + Faces);
                long n = (Marshal.ReadInt64(nav + Faces + 8) - faces.ToInt64()) / 8;
                for (long i = firstFace; i < n; i++) Marshal.WriteInt32(Marshal.ReadIntPtr(faces + (int)(i * 8)) + 0x128, -1);
                for (long i = firstFace; i < n; i++)
                {
                    IntPtr f = Marshal.ReadIntPtr(faces + (int)(i * 8));
                    if (Marshal.ReadInt32(f + 0x128) != -1) continue;
                    byte flags = Marshal.ReadByte(f + 0x139);
                    if ((flags & 1) == 0 || (flags & 2) != 0) continue;   // disabled or blocker: no island (as the engine)
                    int id = Marshal.ReadInt32(nav + IslandCounter) + 1;
                    Marshal.WriteInt32(nav + IslandCounter, id);
                    _flood(nav, f, id);
                }
                Marshal.WriteInt64(_data, 2);
                Incremental++;
                Record(nav, faces, firstFace, n);
                return 1;
            }
            catch (Exception e)
            {
                Marshal.WriteInt64(_data, 0);
                Fallbacks++;
                LastFallback = e.GetType().Name;
                Log.Info($"navmesh import patch: whole recompute after {e.GetType().Name}: {e.Message}");
                return 0;
            }
            finally
            {
                LastMs = sw.Elapsed.TotalMilliseconds;
            }
        }

        /// <summary>The block [first, n) into the hook-D table: its id range; older blocks sharing an id are dropped.</summary>
        private static void Record(IntPtr nav, IntPtr faces, long first, long n)
        {
            if (n <= first) return;
            if (nav != _nav) { Blocks.Clear(); BakedBlocks.Clear(); _nav = nav; }
            int lo = int.MaxValue, hi = int.MinValue;
            for (long i = first; i < n; i++)
            {
                int id = Marshal.ReadInt32(Marshal.ReadIntPtr(faces + (int)(i * 8)) + 0x130);
                if (id < lo) lo = id;
                if (id > hi) hi = id;
            }
            if (lo <= 0)
            {
                WriteTable();   // (Blocks may have just been cleared for a new navmesh)
                return;   // a block holding static ids (0, 1, ...): not a dynamic id block
            }
            Blocks.RemoveAll(bk => bk.lo <= hi && lo < bk.hi);
            Blocks.Add((lo, hi + 1, first));
            WriteTable();
        }

        /// <summary>Baked blocks (the world bake's siege-layer faces, BakedSiegeNav): kept ahead of the imported ones, never
        /// evicted by them.</summary>
        private static readonly List<(int lo, int hi, long first)> BakedBlocks = new List<(int, int, long)>();

        private static void WriteTable()
        {
            int room = Math.Max(0, TableSize - BakedBlocks.Count);
            if (Blocks.Count > room) Blocks.RemoveRange(0, Blocks.Count - room);
            int k = 0;
            foreach ((int lo, int hi, long first) in BakedBlocks.Concat(Blocks))
            {
                if (k >= TableSize) break;
                Marshal.WriteInt32(_table + k * 16, lo);
                Marshal.WriteInt32(_table + k * 16 + 4, hi);
                Marshal.WriteInt64(_table + k * 16 + 8, first);
                k++;
            }
            Marshal.WriteInt32(_data + 64, k);
        }

        /// <summary>A block of face ids [lo, hi] baked into the scene's static navmesh from face index first (contiguous):
        /// SetAbilityOfFacesWithId on its ids then walks from that face instead of from the first of the whole navmesh.
        /// False (nothing recorded) when the patch is off or the faces there do not carry the block's ids.</summary>
        public static bool RegisterBaked(Scene scene, int lo, int hi, long first)
        {
            if (!Active || _table == IntPtr.Zero || scene == null || first <= 0) return false;
            IntPtr nav = new IntPtr((long)scene.Pointer.ToUInt64() + 0x2DA0);
            if (nav != _nav) { Blocks.Clear(); BakedBlocks.Clear(); _nav = nav; }
            IntPtr faces = Marshal.ReadIntPtr(nav + Faces);
            long n = (Marshal.ReadInt64(nav + Faces + 8) - faces.ToInt64()) / 8;
            if (first >= n) return false;
            int a = Marshal.ReadInt32(Marshal.ReadIntPtr(faces + (int)(first * 8)) + 0x130);
            int b = Marshal.ReadInt32(Marshal.ReadIntPtr(faces + (int)((first - 1) * 8)) + 0x130);
            if (a < lo || a > hi || (b >= lo && b <= hi)) return false;
            BakedBlocks.RemoveAll(bk => bk.lo <= hi && lo < bk.hi);
            BakedBlocks.Add((lo, hi + 1, first));
            WriteTable();
            return true;
        }

        /// <summary>First face index of the recorded block holding this face id, if the block is still where it was
        /// (its first face has an id in the block, the face before it has not); -1 otherwise. For walks by id elsewhere
        /// (NavmeshScanPatch: AttachNavigationMeshFaces).</summary>
        public static long FirstFaceOf(int id)
        {
            if (_nav == IntPtr.Zero) return -1;
            var all = BakedBlocks.Concat(Blocks).ToList();
            for (int k = all.Count - 1; k >= 0; k--)
            {
                (int lo, int hi, long first) = all[k];
                if (id < lo || id >= hi) continue;
                IntPtr faces = Marshal.ReadIntPtr(_nav + Faces);
                long n = (Marshal.ReadInt64(_nav + Faces + 8) - faces.ToInt64()) / 8;
                if (first <= 0 || first >= n) return -1;
                int a = Marshal.ReadInt32(Marshal.ReadIntPtr(faces + (int)(first * 8)) + 0x130);
                int b = Marshal.ReadInt32(Marshal.ReadIntPtr(faces + (int)((first - 1) * 8)) + 0x130);
                return a >= lo && a < hi && (b < lo || b >= hi) ? first : -1;
            }
            return -1;
        }

        /// <summary>Byte emitter with labels and short (rel8) jumps.</summary>
        private sealed class Asm
        {
            private readonly long _base;
            private readonly List<byte> _code = new List<byte>();
            private readonly Dictionary<string, int> _labels = new Dictionary<string, int>();
            private readonly List<(int at, string label)> _jumps = new List<(int, string)>();
            public Asm(long codeBase) { _base = codeBase; }
            public void Bytes(params byte[] b) => _code.AddRange(b);
            public void Rel32(long target) => _code.AddRange(BitConverter.GetBytes(checked((int)(target - (_base + _code.Count + 4)))));
            public void Label(string name) => _labels[name] = _code.Count;
            public void Jcc(byte op, string label) { _code.Add(op); _jumps.Add((_code.Count, label)); _code.Add(0); }
            public byte[] Build()
            {
                foreach ((int at, string label) in _jumps) _code[at] = (byte)checked((sbyte)(_labels[label] - (at + 1)));
                return _code.ToArray();
            }
        }

        /// <summary>null when the new faces (index >= firstFace) are a closed piece: the old part of each vector unchanged
        /// (same count prefix, same last pointer), and every vertex, edge, edge neighbour and extra link of a new face new.</summary>
        private static string Check(IntPtr nav, long firstFace)
        {
            if (firstFace <= 0) return "empty navmesh";
            var newF = Range(nav, Faces, firstFace, Marshal.ReadIntPtr(_data + 32), out string why);
            if (newF == null) return "faces: " + why;
            var newV = Range(nav, Verts, Marshal.ReadInt64(_data + 16), Marshal.ReadIntPtr(_data + 40), out why);
            if (newV == null) return "vertices: " + why;
            var newE = Range(nav, Edges, Marshal.ReadInt64(_data + 24), Marshal.ReadIntPtr(_data + 48), out why);
            if (newE == null) return "edges: " + why;
            foreach (long f in newF)
            {
                var face = new IntPtr(f);
                int nv = Marshal.ReadByte(face + 0xA8);
                if (nv < 3 || nv > 4) return $"face with {nv} sides";
                for (int j = 0; j < nv; j++)
                {
                    if (!newV.Contains(Marshal.ReadInt64(face + 0x80 + j * 8))) return "a new face uses an old vertex";
                    long e = Marshal.ReadInt64(face + 0x60 + j * 8);
                    if (!newE.Contains(e)) return "a new face uses an old edge";
                    // edge +0x10/+0x18: its faces; +0x20: how many (1 = boundary: the second slot is not read by the engine)
                    long f0 = Marshal.ReadInt64(new IntPtr(e) + 0x10), f1 = Marshal.ReadByte(new IntPtr(e) + 0x20) >= 2 ? Marshal.ReadInt64(new IntPtr(e) + 0x18) : 0;
                    if ((f0 != 0 && !newF.Contains(f0)) || (f1 != 0 && !newF.Contains(f1))) return "a new edge borders an old face";
                }
                long lb = Marshal.ReadInt64(face + 0xF8), le = Marshal.ReadInt64(face + 0x100);
                for (long p = lb; p != 0 && p < le; p += 8)
                    if (!newF.Contains(Marshal.ReadInt64(new IntPtr(p)))) return "a new face is linked to an old one";
            }
            return null;
        }

        private static HashSet<long> Range(IntPtr nav, int vec, long first, IntPtr lastOld, out string why)
        {
            IntPtr begin = Marshal.ReadIntPtr(nav + vec);
            long n = (Marshal.ReadInt64(nav + vec + 8) - begin.ToInt64()) / 8;
            why = null;
            if (n < first) { why = $"shrank {first} -> {n}"; return null; }
            if (first > 0 && Marshal.ReadIntPtr(begin + (int)((first - 1) * 8)) != lastOld) { why = "old elements moved"; return null; }
            var set = new HashSet<long>();
            for (long i = first; i < n; i++) set.Add(Marshal.ReadInt64(begin + (int)(i * 8)));
            return set;
        }

        private static readonly List<int> _skipFixups = new List<int>();

        /// <summary>count = (end - begin) / 8 into countSlot; last pointer into lastSlot; count 0 -> skip (not armed).</summary>
        private static void Counts(List<byte> a, long codeBase, int beginOff, int endOff, long countSlot, long lastSlot)
        {
            a.AddRange(new byte[] { 0x48, 0x8B, 0x81 }); a.AddRange(BitConverter.GetBytes(endOff));     // mov rax, [rcx+end]
            a.AddRange(new byte[] { 0x49, 0x89, 0xC2 });                                               // mov r10, rax
            a.AddRange(new byte[] { 0x48, 0x2B, 0x81 }); a.AddRange(BitConverter.GetBytes(beginOff));   // sub rax, [rcx+begin]
            a.AddRange(new byte[] { 0x48, 0xC1, 0xF8, 0x03 });                                         // sar rax, 3
            a.AddRange(new byte[] { 0x48, 0x89, 0x05 }); Rel(a, codeBase, countSlot);                  // mov [count], rax
            a.AddRange(new byte[] { 0x48, 0x85, 0xC0 });                                               // test rax, rax
            a.Add(0x74); _skipFixups.Add(a.Count); a.Add(0);                                           // jz skip
            a.AddRange(new byte[] { 0x4D, 0x8B, 0x52, 0xF8 });                                         // mov r10, [r10-8]
            a.AddRange(new byte[] { 0x4C, 0x89, 0x15 }); Rel(a, codeBase, lastSlot);                   // mov [last], r10
        }

        /// <summary>[rbx+vec] += / -= [slot] * 8.</summary>
        private static void Shift(List<byte> c, long codeBase, long slot, int vec, bool add)
        {
            c.AddRange(new byte[] { 0x48, 0x8B, 0x05 }); Rel(c, codeBase, slot);                       // mov rax, [slot]
            c.AddRange(new byte[] { 0x48, 0xC1, 0xE0, 0x03 });                                         // shl rax, 3
            c.AddRange(new byte[] { 0x48, add ? (byte)0x01 : (byte)0x29, 0x83 }); c.AddRange(BitConverter.GetBytes(vec));   // add/sub [rbx+vec], rax
        }

        /// <summary>Appends the rel32 to target, from the end of the instruction: this field plus <paramref name="trailing"/>
        /// immediate bytes that follow it.</summary>
        private static void Rel(List<byte> code, long codeBase, long target, int trailing = 0)
        {
            long next = codeBase + code.Count + 4 + trailing;
            code.AddRange(BitConverter.GetBytes(checked((int)(target - next))));
        }

        private static bool GrowSitesMatch(IntPtr image)
        {
            for (int k = 0; k < GrowSites.Length; k++)
            {
                IntPtr at = EngineMap.Must(GrowSites[k]);
                if (Marshal.ReadByte(at) != 0x48 || Marshal.ReadByte(at + 1) != 0x85 || Marshal.ReadByte(at + 2) != 0xDB || Marshal.ReadByte(at + 3) != 0x74) return false;
                if (GrowSites[k] + 5 + (sbyte)Marshal.ReadByte(at + 4) != GrowSkips[k]) return false;
            }
            return true;
        }

        private static bool IsCall(IntPtr at, long target)
        {
            if (Marshal.ReadByte(at) != 0xE8) return false;
            return at.ToInt64() + 5 + Marshal.ReadInt32(at + 1) == target;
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
