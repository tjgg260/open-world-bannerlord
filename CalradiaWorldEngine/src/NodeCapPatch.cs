using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Lifts the engine's 16x16 terrain-node limit (TaleWorlds.Native.dll 0x6ac88eb2; tools/re/terrain_node_notes.md
    /// section 8). The only place it lives is the per-node settings table (scene+0x994b0, 0x6c bytes per node, index
    /// x*16+y): every lazy allocation of it (size 0x6c00, 0x100 entries), its x stride (0x6c0), the x*16 index shifts,
    /// and the xscene &lt;nodes&gt; idx/idy clamp (15). The ZGR4/5 loader keeps x*16+y for the file's own fixed 16x16
    /// offset table, so its settings-table address is recomputed in a small detour. Opt-in: node_cap.txt in the module
    /// folder holding N (32, 64 or 128). All sites are checked against their exact original bytes; all or nothing.
    /// </summary>
    internal static class NodeCapPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, UIntPtr size, uint prot, out uint old);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr a, UIntPtr size, uint type, uint prot);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr a, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Every canon address this patch touches (incl. the +1 / +5 / +9 forms it computes), checked before anything is written.
        private static readonly int[] CanonSites = { 0x10000, 0x1b4c9f, 0x1b4cb9, 0x1b4cca, 0x1b4d35, 0x1bd59d, 0x1bd607, 0x1bd613, 0x1d2aad, 0x1d2abe, 0x1d2ad2, 0x4099b7, 0x409b61, 0x409b79, 0x409b94, 0x409bae, 0x409bbf, 0x409bed, 0x40ce98, 0x426e2b, 0x426e3c, 0x426eda, 0x426f3e, 0x426f46, 0x426f51, 0x426f64, 0x426fd1, 0x426ffc, 0x427015, 0x42701d, 0x427030, 0x427038, 0x427052, 0x42706c, 0x42707c, 0x427a50, 0x427a7a, 0x427aa2, 0x427ad5, 0x427b3b, 0x427ba1, 0x427c2f, 0x427c86, 0x427ce6, 0x42803c, 0x4299f6, 0x429a02, 0x429a16, 0x429a52, 0x42ab58, 0x42acab, 0x42aff8, 0x42b14b, 0x42b49c, 0x42b5f3, 0x42c0f0, 0x42c200, 0x42c3a0, 0x42c3bb, 0x42c3cc, 0x42d02d, 0x42d047, 0x42d058, 0x42d085, 0x42d08d, 0x4481cc, 0x4481d7, 0x4481e9, 0x4481ff, 0x448246, 0x4482e7, 0x448327, 0x448333, 0x448f32, 0x44942d, 0x449581, 0x44982d, 0x449850, 0x449883, 0x50f060, 0x50f07a, 0x50f08b, 0x50f13b, 0x9dc0c1 };
        private static readonly int[] AllocSizeSites = { 0x409b94, 0x409bae, 0x1b4c9f, 0x1b4cb9, 0x1d2aad, 0x1d2abe, 0x4299f6, 0x429a02, 0x42c3a0, 0x42c3bb, 0x42d02d, 0x42d047, 0x50f060, 0x50f07a };
        private static readonly int[] CountSites = { 0x409bbf, 0x1b4cca, 0x1d2ad2, 0x429a16, 0x42c3cc, 0x42d058, 0x50f08b };
        private static readonly int[] ShiftSites = { 0x429a52, 0x42c0f0, 0x42c200 };
        // The LOD pass (0x426e20) and its neighbour balance (0x4279e0) index their per-node arrays y*16+x ("shl r32, 4"). Past 16 nodes across,
        // (x, y) and (x+16, y-1) share a slot: both draw at the level written last, so a node under the camera could take one 26 km away.
        private static readonly int[] LodShiftSites = { 0x426f64, 0x427052, 0x427a50, 0x427a7a, 0x427aa2, 0x427ad5, 0x427b3b, 0x427ba1, 0x427c2f, 0x427c86, 0x427ce6 };
        // (rva, imm32 offset within the instruction) of the x stride 0x6c0
        private static readonly (int Rva, int ImmOffset)[] StrideSites = { (0x409bed, 3), (0x1b4d35, 3), (0x40ce98, 3), (0x50f13b, 2) };
        private const int ZgrDetour = 0x42d085, ZgrResume = 0x42d08d;

        public static int Nodes { get; private set; } = 16;

        /// <summary>Written and verified (WorldReady lists it); Cap = nodes per axis, 16 when the engine's own.</summary>
        public static bool Applied { get; private set; }
        public static int Cap { get; private set; } = 16;
        public static bool Requested { get; private set; }

        public static void Apply()
        {
            try
            {
                string cfg = Path.Combine(ModulePaths.Own, "node_cap.txt");
                if (!File.Exists(cfg)) return;
                Requested = true;
                int n = int.Parse(File.ReadAllText(cfg).Trim());
                if (n != 32 && n != 64 && n != 128) { Log.Info($"node cap patch: {n} not supported (32, 64, 128)"); return; }
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                int pe = Marshal.ReadInt32(image + 0x3C);
                if (!EngineMap.All(out string why, CanonSites)) { Log.Info("node cap patch: not applied, " + why); return; }   // canon addresses (0x6ac88eb2) resolved for the running build, all or nothing
                int shift = n == 32 ? 5 : n == 64 ? 6 : 7;
                var writes = new List<(int Rva, byte[] Original, byte[] Patched)>();
                byte[] Le(int v) => BitConverter.GetBytes(v);
                byte[] Cat(params byte[][] parts) { var l = new List<byte>(); foreach (var p in parts) l.AddRange(p); return l.ToArray(); }
                // clamp of idx/idy in the xscene <nodes> parser
                writes.Add((0x4099b7, new byte[] { 0xbe, 0x0f, 0, 0, 0 }, Cat(new byte[] { 0xbe }, Le(n - 1))));
                writes.Add((0x409b61, new byte[] { 0x83, 0xf8, 0x0f }, new byte[] { 0x83, 0xf8, (byte)(n - 1) }));
                // terrain creation (0x427ee0) clamps the copied node dimensions to 1..16 ("mov edx, 0x10" + cmovg):
                // without this the terrain object stays 16x16 while the file holds n x n, and the per-node chunks are
                // read with the wrong layout (a height PNG fails to decode -> NULL read at 0x418fd0)
                writes.Add((0x42803c, new byte[] { 0xba, 0x10, 0x00, 0x00, 0x00 }, new byte[] { 0xba, (byte)n, 0x00, 0x00, 0x00 }));
                writes.Add((0x409b79, new byte[] { 0x41, 0x83, 0xf8, 0x0f }, new byte[] { 0x41, 0x83, 0xf8, (byte)(n - 1) }));
                foreach (int rva in AllocSizeSites)
                {
                    bool r8 = Marshal.ReadByte(EngineMap.Must(rva)) == 0x41;
                    byte[] op = r8 ? new byte[] { 0x41, 0xb8 } : new byte[] { 0xba };
                    writes.Add((rva, Cat(op, Le(0x6c00)), Cat(op, Le(n * n * 0x6c))));
                }
                foreach (int rva in CountSites)
                {
                    byte b0 = Marshal.ReadByte(EngineMap.Must(rva));
                    byte[] op = b0 == 0x41 ? new byte[] { 0x41, Marshal.ReadByte(EngineMap.Must(rva + 1)) } : new byte[] { b0 };
                    writes.Add((rva, Cat(op, Le(0x100)), Cat(op, Le(n * n))));
                }
                foreach (int rva in ShiftSites)
                {
                    byte[] orig = new byte[4];
                    Marshal.Copy(EngineMap.Must(rva), orig, 0, 4);
                    if (orig[3] != 4) { Log.Info($"node cap patch: unexpected shift at {rva:x}"); return; }
                    writes.Add((rva, orig, new byte[] { orig[0], orig[1], orig[2], (byte)shift }));
                }
                if (BattleSettings.TerrainLodStride)
                {
                    foreach (int rva in LodShiftSites)
                    {
                        byte[] orig = new byte[3];
                        Marshal.Copy(EngineMap.Must(rva), orig, 0, 3);
                        if (orig[0] != 0xc1 || (orig[1] != 0xe0 && orig[1] != 0xe3) || (orig[2] != 4 && orig[2] != shift)) { Log.Info($"node cap patch: unexpected LOD shift at {rva:x}"); return; }
                        writes.Add((rva, new byte[] { orig[0], orig[1], 4 }, new byte[] { orig[0], orig[1], (byte)shift }));
                    }
                }
                foreach ((int rva, int off) in StrideSites)
                {
                    byte[] orig = new byte[off + 4];
                    Marshal.Copy(EngineMap.Must(rva), orig, 0, orig.Length);
                    if (BitConverter.ToInt32(orig, off) != 0x6c0) { Log.Info($"node cap patch: unexpected stride at {rva:x}"); return; }
                    byte[] p = (byte[])orig.Clone();
                    Array.Copy(Le(n * 0x6c), 0, p, off, 4);
                    writes.Add((rva, orig, p));
                }
                // rglTerrain_renderer keeps a per-node vector table inline at +0x70 (16x16 of 0x20 bytes; push 0x448f32, read
                // 0x44942d, clear 0x449581) with one pointer after it at +0x2070: past node 15 the table overran that pointer
                // and the heap, and the garbage read back as a vector died in the allocator ("could not get new memory", a
                // negative size, 0x3230ae). Grow the object and the table, and move the pointer after it.
                int rendererTable = 0x70 + n * n * 0x20;
                foreach (int rva in new[] { 0x448f32, 0x44942d, 0x449581 })
                    writes.Add((rva, new byte[] { 0x48, 0xc1, 0xe1, 0x04 }, new byte[] { 0x48, 0xc1, 0xe1, (byte)shift }));
                foreach (int rva in new[] { 0x1bd59d, 0x449883 }) // allocation and sized delete
                    writes.Add((rva, Cat(new byte[] { 0xba }, Le(0x2078)), Cat(new byte[] { 0xba }, Le(rendererTable + 8))));
                foreach (int rva in new[] { 0x1bd607, 0x449850 }) // table construct and destruct
                    writes.Add((rva, Cat(new byte[] { 0x41, 0xb8 }, Le(0x100)), Cat(new byte[] { 0x41, 0xb8 }, Le(n * n))));
                foreach (int rva in new[] { 0x1bd613, 0x4481cc, 0x4481d7, 0x4481e9, 0x4481ff, 0x448246, 0x4482e7, 0x448327, 0x448333, 0x44982d })
                {
                    byte[] orig = new byte[7];
                    Marshal.Copy(EngineMap.Must(rva), orig, 0, 7);
                    if (orig[0] != 0x48 || BitConverter.ToInt32(orig, 3) != 0x2070) { Log.Info($"node cap patch: unexpected renderer field at {rva:x}"); return; }
                    byte[] moved = (byte[])orig.Clone();
                    Array.Copy(Le(rendererTable), 0, moved, 3, 4);
                    writes.Add((rva, orig, moved));
                }
                // Verify everything first.
                foreach (var w in writes)
                {
                    var cur = new byte[w.Original.Length];
                    Marshal.Copy(EngineMap.Must(w.Rva), cur, 0, cur.Length);
                    if (!Same(cur, w.Original) && !Same(cur, w.Patched)) { Log.Info($"node cap patch: unexpected bytes at {w.Rva:x}"); return; }
                }
                byte[] zgrOrig = { 0x4c, 0x6b, 0x45, 0xbf, 0x6c, 0x4d, 0x03, 0xc6 };
                var zgrCur = new byte[8];
                Marshal.Copy(EngineMap.Must(ZgrDetour), zgrCur, 0, 8);
                if (!Same(zgrCur, zgrOrig)) { Log.Info("node cap patch: unexpected bytes at the ZGR4/5 detour site"); return; }
                // Detour for the ZGR4/5 loader: r8 = table + x*(n*0x6c) + y*0x6c (r15 = x, r12 = y, r14 = table).
                IntPtr stub = AllocNear(image, 64);
                if (stub == IntPtr.Zero) { Log.Info("node cap patch: no memory near the engine for the detour"); return; }
                var code = new List<byte> { 0x4d, 0x69, 0xc7 };
                code.AddRange(Le(n * 0x6c));                              // imul r8, r15, n*0x6c
                code.AddRange(new byte[] { 0x49, 0x6b, 0xc4, 0x6c });     // imul rax, r12, 0x6c
                code.AddRange(new byte[] { 0x49, 0x01, 0xc0 });           // add r8, rax
                code.AddRange(new byte[] { 0x4d, 0x03, 0xc6 });           // add r8, r14
                long jmpFrom = stub.ToInt64() + code.Count + 5;
                code.Add(0xe9);
                code.AddRange(Le((int)(EngineMap.Must(ZgrResume).ToInt64() - jmpFrom)));
                Marshal.Copy(code.ToArray(), 0, stub, code.Count);
                FlushInstructionCache(GetCurrentProcess(), stub, (UIntPtr)code.Count);
                var jmp = new List<byte> { 0xe9 };
                jmp.AddRange(Le((int)(stub.ToInt64() - (EngineMap.Must(ZgrDetour + 5).ToInt64()))));
                jmp.AddRange(new byte[] { 0x90, 0x90, 0x90 });
                writes.Add((ZgrDetour, zgrOrig, jmp.ToArray()));
                // The ZGR6 HGHT / WGHT / PHYM loaders copy the per-node offset table (N*N*4 bytes) into a 1 KB stack
                // buffer (256 nodes) and hand its address to the per-node tasks: both go to a heap buffer per loader.
                // Copy site: lea rcx,[rbp+0x20]; call memcpy -> call stubA (rcx = buffer; tail-jump to memcpy).
                // Table site: lea rax,[rbp+0x20]; mov [rsp+0x40],rax -> call stubB (stores the buffer at caller [rsp+0x40]).
                IntPtr block = AllocNear(image, 4096);
                if (block == IntPtr.Zero) { Log.Info("node cap patch: no memory near the engine for the loader stubs"); return; }
                int[] copySites = { 0x42ab58, 0x42aff8, 0x42b49c };
                int[] tableSites = { 0x42acab, 0x42b14b, 0x42b5f3 };
                byte[] tableOrig = { 0x48, 0x8d, 0x45, 0x20, 0x48, 0x89, 0x44, 0x24, 0x40 };
                long memcpy = EngineMap.Must(0x9dc0c1).ToInt64();
                for (int k = 0; k < 3; k++)
                {
                    IntPtr buf = Marshal.AllocHGlobal(Math.Max(n * n * 4, 0x400) + 64);
                    IntPtr slot = block + 8 * k;
                    Marshal.WriteIntPtr(slot, buf);
                    IntPtr stubA = block + 64 + 64 * k, stubB = stubA + 32;
                    var a = new List<byte> { 0x48, 0x8b, 0x0d };
                    a.AddRange(Le((int)(slot.ToInt64() - (stubA.ToInt64() + 7))));
                    a.Add(0xe9);
                    a.AddRange(Le((int)(memcpy - (stubA.ToInt64() + 12))));
                    Marshal.Copy(a.ToArray(), 0, stubA, a.Count);
                    var bb = new List<byte> { 0x48, 0x8b, 0x05 };
                    bb.AddRange(Le((int)(slot.ToInt64() - (stubB.ToInt64() + 7))));
                    bb.AddRange(new byte[] { 0x48, 0x89, 0x44, 0x24, 0x48, 0xc3 });
                    Marshal.Copy(bb.ToArray(), 0, stubB, bb.Count);
                    var copyOrig = new byte[9];
                    Marshal.Copy(EngineMap.Must(copySites[k]), copyOrig, 0, 9);
                    if (copyOrig[0] != 0x48 || copyOrig[1] != 0x8d || copyOrig[2] != 0x4d || copyOrig[3] != 0x20 || copyOrig[4] != 0xe8 ||
                        EngineMap.Must(copySites[k] + 9).ToInt64() + BitConverter.ToInt32(copyOrig, 5) != memcpy)
                    { Log.Info($"node cap patch: unexpected bytes at loader copy {copySites[k]:x}"); return; }
                    var tcur = new byte[9];
                    Marshal.Copy(EngineMap.Must(tableSites[k]), tcur, 0, 9);
                    if (!Same(tcur, tableOrig)) { Log.Info($"node cap patch: unexpected bytes at loader table {tableSites[k]:x}"); return; }
                    var callA = new List<byte> { 0xe8 };
                    callA.AddRange(Le((int)(stubA.ToInt64() - (EngineMap.Must(copySites[k] + 5).ToInt64()))));
                    callA.AddRange(new byte[] { 0x90, 0x90, 0x90, 0x90 });
                    writes.Add((copySites[k], copyOrig, callA.ToArray()));
                    var callB = new List<byte> { 0xe8 };
                    callB.AddRange(Le((int)(stubB.ToInt64() - (EngineMap.Must(tableSites[k] + 5).ToInt64()))));
                    callB.AddRange(new byte[] { 0x90, 0x90, 0x90, 0x90 });
                    writes.Add((tableSites[k], tableOrig, callB.ToArray()));
                }
                FlushInstructionCache(GetCurrentProcess(), block, (UIntPtr)4096);
                if (!RendererFrame(image, n, writes)) return;
                foreach (var w in writes)
                {
                    IntPtr at = EngineMap.Must(w.Rva);
                    VirtualProtect(at, (UIntPtr)w.Patched.Length, 0x40, out uint old);
                    Marshal.Copy(w.Patched, 0, at, w.Patched.Length);
                    VirtualProtect(at, (UIntPtr)w.Patched.Length, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)w.Patched.Length);
                }
                Nodes = n;
                Applied = true;
                Cap = n;
                Log.Info($"node cap patch: terrains may have up to {n}x{n} nodes (was 16x16); {writes.Count} sites");
            }
            catch (Exception e)
            {
                Log.Info($"node cap patch failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>
        /// rglTerrain vfunc 0x426e20 (per-node LOD pass) keeps three per-node arrays in its 0xd48-byte stack frame,
        /// sized for 256 nodes: floats at rsp+0x30 (disp8 encodings, so they stay put and grow upward), node pointers
        /// at +0x430, bytes at +0xc30; the /GS cookie at +0xd30 and a local at +0xd40. With more nodes the pointer
        /// copy ran off the stack (write fault at 0x426f05). The frame is enlarged for n*n nodes: the prologue's
        /// "sub rsp, 0xd48" becomes a call to a stub that probes each 4 KB page on the way down (frames over a page
        /// need it) and allocates the new size; every disp32 above the floats is moved, and the epilogue and the two
        /// home-space accesses (+0xd90, above the frame) follow the new size.
        /// </summary>
        private static bool RendererFrame(IntPtr image, int n, List<(int Rva, byte[] Original, byte[] Patched)> writes)
        {
            int nodes = n * n;
            int floats = 0x30, ptrs = (floats + 4 * nodes + 7) & ~7, bytes = ptrs + 8 * nodes;
            int cookie = (bytes + nodes + 15) & ~15, local = cookie + 0x10;
            int frame = ((local + 8 + 15) & ~15) + 8;                  // same alignment as 0xd48 (== 8 mod 16)
            int home = frame + (0xd90 - 0xd48);
            (int Rva, string Bytes, int DispOffset, int NewDisp)[] sites =
            {
                (0x426e3c, "48898424300d0000", 4, cookie),
                (0x42706c, "488b8c24300d0000", 4, cookie),
                (0x426f46, "4889bc24400d0000", 4, local),
                (0x427015, "488bbc24400d0000", 4, local),
                (0x426f3e, "48899c24900d0000", 4, home),
                (0x42701d, "488b9c24900d0000", 4, home),
                (0x426eda, "4c8d842430040000", 4, ptrs),
                (0x426f51, "4c8b94fc30040000", 4, ptrs),
                (0x427030, "488b84f430040000", 4, ptrs),
                (0x426fd1, "4488840c300c0000", 4, bytes),
                (0x426ffc, "88840c300c0000", 3, bytes),
                (0x427038, "488d8c24300c0000", 4, bytes),
                (0x42707c, "4881c4480d0000", 3, frame),
            };
            foreach (var s in sites)
            {
                byte[] orig = Hex(s.Bytes), cur = new byte[orig.Length];
                Marshal.Copy(EngineMap.Must(s.Rva), cur, 0, cur.Length);
                if (!Same(cur, orig)) { Log.Info($"node cap patch: unexpected bytes at renderer site {s.Rva:x}"); return false; }
                byte[] patched = (byte[])orig.Clone();
                Array.Copy(BitConverter.GetBytes(s.NewDisp), 0, patched, s.DispOffset, 4);
                writes.Add((s.Rva, orig, patched));
            }
            // Prologue: sub rsp, 0xd48 (7 bytes) -> call stub; nop; nop.
            byte[] subOrig = Hex("4881ec480d0000"), subCur = new byte[7];
            Marshal.Copy(EngineMap.Must(0x426e2b), subCur, 0, 7);
            if (!Same(subCur, subOrig)) { Log.Info("node cap patch: unexpected bytes at the renderer prologue"); return false; }
            IntPtr stub = AllocNear(image, 64);
            if (stub == IntPtr.Zero) { Log.Info("node cap patch: no memory near the engine for the renderer stub"); return false; }
            var c = new List<byte>();
            c.AddRange(new byte[] { 0x41, 0x5b });                       // pop r11 (return address)
            c.Add(0xb8); c.AddRange(BitConverter.GetBytes(frame));       // mov eax, frame
            int loop = c.Count;
            c.AddRange(new byte[] { 0x3d, 0x00, 0x10, 0x00, 0x00 });     // cmp eax, 0x1000
            c.AddRange(new byte[] { 0x72, 0x12 });                       // jb last (+18: sub 7 + test 4 + sub 5 + jmp 2)
            c.AddRange(new byte[] { 0x48, 0x81, 0xec, 0x00, 0x10, 0x00, 0x00 });   // sub rsp, 0x1000
            c.AddRange(new byte[] { 0x48, 0x85, 0x24, 0x24 });           // test [rsp], rsp (touches the page)
            c.AddRange(new byte[] { 0x2d, 0x00, 0x10, 0x00, 0x00 });     // sub eax, 0x1000
            c.Add(0xeb); c.Add((byte)(loop - (c.Count + 1)));            // jmp loop
            c.AddRange(new byte[] { 0x48, 0x29, 0xc4 });                 // last: sub rsp, rax
            c.AddRange(new byte[] { 0x48, 0x85, 0x24, 0x24 });           // test [rsp], rsp
            c.AddRange(new byte[] { 0x41, 0xff, 0xe3 });                 // jmp r11
            Marshal.Copy(c.ToArray(), 0, stub, c.Count);
            FlushInstructionCache(GetCurrentProcess(), stub, (UIntPtr)c.Count);
            var call = new List<byte> { 0xe8 };
            call.AddRange(BitConverter.GetBytes((int)(stub.ToInt64() - (EngineMap.Must(0x426e2b + 5).ToInt64()))));
            call.AddRange(new byte[] { 0x90, 0x90 });
            writes.Add((0x426e2b, subOrig, call.ToArray()));
            Log.Info($"node cap patch: terrain LOD pass frame 0xd48 -> 0x{frame:x} bytes for {nodes} nodes");
            return true;
        }

        private static byte[] Hex(string s)
        {
            var r = new byte[s.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
            return r;
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>An executable block within rel32 reach of the engine image (below it, 64 KB steps).</summary>
        private static IntPtr AllocNear(IntPtr image, int size)
        {
            long start = image.ToInt64() & ~0xFFFFL;
            for (long a = start - 0x10000; a > start - 0x7FF00000L && a > 0; a -= 0x10000)
            {
                IntPtr p = VirtualAlloc(new IntPtr(a), (UIntPtr)size, 0x3000, 0x40);   // MEM_COMMIT|MEM_RESERVE, RWX
                if (p != IntPtr.Zero) return p;
            }
            return IntPtr.Zero;
        }
    }
}
