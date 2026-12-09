using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// read_pool_reuse (BattleSettings.ReadPoolReuse, default 0): every Scene.Read keeps its two big working pools for the next
    /// read instead of handing them back to Windows.
    /// <list type="bullet">
    /// <item>Why: each read parses its xml into a fixed pool (document setup 0x415AA0: mi_malloc of 512 MB since XmlPoolPatch,
    /// 32 MB native) and the script pass (0x1A9F30) builds its entity list in a 64 MB local pool (1 MB native). Both are
    /// mimalloc huge blocks: allocated with VirtualAlloc and freed with VirtualFree(MEM_RELEASE) every read -- a piece of a few
    /// KB commits and releases 576 MB. R1H_so1 (2026-11-09): 39 of 134 stalled piece-read samples sat in those calls (31 the
    /// frees: 23 the xml pool at 0x1B5B82, 5 the list at 0x1AA701).</item>
    /// <item>How: a cave near the DLL with one slot per pool. The free sites (0x1B5B7D, the xml pool's descriptor in rcx instead
    /// of its buffer: 0x1B5B75 "mov rcx,[rbx]" becomes "mov rcx,rbx"; 0x1AA6FC, the list's buffer, its bump offset at the
    /// caller's [rsp+0x78]) zero the bytes the pool handed out (its bump offset, at most the pool size) and park the
    /// buffer in the slot when the slot is empty; otherwise they free it as before (mi_free 0x73C740). The allocation sites
    /// (0x415B00, 0x1A9F89, mi_malloc 0x717660) take the parked buffer when there is one. A reused pool is byte for byte what
    /// a fresh VirtualAlloc gives (all zero, the same size, read-write); the pools are bump allocators that never write past
    /// their offset. Leaf code, volatile registers only, no stack use.</item>
    /// <item>Cost: the two parked pools stay committed (576 MB of commit; only the pages a read touched are resident).</item>
    /// <item>Only for the builds in <see cref="Builds"/> (6aeb01c6 v1.5.6, 6af2ff4c v1.5.7), every site's bytes checked; all or nothing; installed once.</item>
    /// </list>
    /// </summary>
    internal static class ReadPoolReuse
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        // Per engine build (RVAs written for 6aeb01c6 above; 6af2ff4c = v1.5.7, mapped by the port lane 2026-11-14 through
        // tools/port/funcmap.py: every one inside a function whose normalised body is identical, bytes compared). Installed on
        // 6af2ff4c in runs 20261114_152849, 20261114_160412 and 20261114_164159 ("read_pool_reuse on").
        private struct Sites { public int XmlSizeImm, XmlAlloc, XmlFreeLoad, XmlFree, ListSizeImm, ListAlloc, ListFree, MiMalloc, MiFree, ListOffUse; }
        private static readonly Dictionary<(uint, uint), Sites> Builds = new Dictionary<(uint, uint), Sites>
        {
            [(0x6aeb01c6u, 0xED3000u)] = new Sites { XmlSizeImm = 0x415AF5, XmlAlloc = 0x415B00, XmlFreeLoad = 0x1B5B75, XmlFree = 0x1B5B7D,
                ListSizeImm = 0x1A9F7E, ListAlloc = 0x1A9F89, ListFree = 0x1AA6FC, MiMalloc = 0x717660, MiFree = 0x73C740, ListOffUse = 0x1AA093 },
            [(0x6af2ff4cu, 0xED3000u)] = new Sites { XmlSizeImm = 0x415B15, XmlAlloc = 0x415B20, XmlFreeLoad = 0x1B5B75, XmlFree = 0x1B5B7D,
                ListSizeImm = 0x1A9F7E, ListAlloc = 0x1A9F89, ListFree = 0x1AA6FC, MiMalloc = 0x717690, MiFree = 0x73C770, ListOffUse = 0x1AA093 },
        };

        private static IntPtr _cave;
        public static bool Installed => _cave != IntPtr.Zero;
        public static string Status { get; private set; } = "off";

        // cave data (offsets)
        private const int SlotXml = 0x00, SlotList = 0x08, LimXml = 0x10, LimList = 0x18, OrigAlloc = 0x20, OrigFree = 0x28;
        private const int Hits = 0x30, Kept = 0x38, Freed = 0x40, Zeroed = 0x48;   // two dwords each (xml, list); Zeroed: two qwords
        private const int Fresh = 0x58;   // two dwords: allocations of the pool size that found the slot empty (the first, or another read held it)
        private const int Code = 0x80;

        public static void Install()
        {
            if (Installed) return;
            try
            {
                IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
                if (image == IntPtr.Zero) { Status = "no engine image"; return; }
                int pe = Marshal.ReadInt32(image + 0x3C);
                uint stamp = (uint)Marshal.ReadInt32(image + pe + 8), size = (uint)Marshal.ReadInt32(image + pe + 0x50);
                if (!Builds.TryGetValue((stamp, size), out Sites b)) { Status = $"engine build {stamp:x8}/{size:x}, no sites for it: off"; return; }
                int XmlSizeImm = b.XmlSizeImm, XmlAlloc = b.XmlAlloc, XmlFreeLoad = b.XmlFreeLoad, XmlFree = b.XmlFree;
                int ListSizeImm = b.ListSizeImm, ListAlloc = b.ListAlloc, ListFree = b.ListFree, MiMalloc = b.MiMalloc, MiFree = b.MiFree;
                long img = image.ToInt64();
                bool CallTo(int site, int target) => Marshal.ReadByte(image + site) == 0xE8 && img + site + 5 + Marshal.ReadInt32(image + site + 1) == img + target;
                if (!CallTo(XmlAlloc, MiMalloc) || !CallTo(ListAlloc, MiMalloc) || !CallTo(XmlFree, MiFree) || !CallTo(ListFree, MiFree)) { Status = "a call site is not the expected call: off"; return; }
                if (Marshal.ReadByte(image + XmlSizeImm - 1) != 0xBA || Marshal.ReadByte(image + ListSizeImm - 1) != 0xBA) { Status = "pool size immediates not found: off"; return; }
                byte[] xmlFreeCtx = { 0x48, 0x8B, 0x0B, 0x48, 0x85, 0xC9, 0x74, 0x05 };   // mov rcx,[rbx]; test rcx,rcx; je +5
                for (int i = 0; i < xmlFreeCtx.Length; i++) if (Marshal.ReadByte(image + XmlFreeLoad + i) != xmlFreeCtx[i]) { Status = "xml pool free site differs: off"; return; }
                byte[] listFreeCtx = { 0x48, 0x8B, 0x4C, 0x24, 0x68, 0x48, 0x85, 0xC9, 0x74, 0x08 };   // mov rcx,[rsp+0x68]; test; je +8
                for (int i = 0; i < listFreeCtx.Length; i++) if (Marshal.ReadByte(image + ListFree - 10 + i) != listFreeCtx[i]) { Status = "list pool free site differs: off"; return; }
                // the list pool's bump offset is the dword at [rsp+0x78] of 0x1A9F30's frame (checked at its first use, 0x1AA093)
                byte[] listOff = { 0x8B, 0x44, 0x24, 0x78 };
                for (int i = 0; i < listOff.Length; i++) if (Marshal.ReadByte(image + b.ListOffUse + i) != listOff[i]) { Status = "list pool offset not at [rsp+0x78]: off"; return; }
                long limXml = (uint)Marshal.ReadInt32(image + XmlSizeImm), limList = (uint)Marshal.ReadInt32(image + ListSizeImm);

                IntPtr cave = OcclusionLeakPatch.AllocNear(image, 0x400);
                if (cave == IntPtr.Zero) { Status = "no memory near the engine: off"; return; }
                long at = cave.ToInt64();
                Marshal.Copy(new byte[Code], 0, cave, Code);
                Marshal.WriteInt64(cave + LimXml, limXml);
                Marshal.WriteInt64(cave + LimList, limList);
                Marshal.WriteInt64(cave + OrigAlloc, img + MiMalloc);
                Marshal.WriteInt64(cave + OrigFree, img + MiFree);

                var c = new List<byte>();
                long Here() => at + Code + c.Count;
                void B(params byte[] b) => c.AddRange(b);
                void Rip(int data, int extra = 0) => c.AddRange(BitConverter.GetBytes(checked((int)(at + data - (Here() + 4 + extra)))));
                int Jcc(byte op) { B(op, 0x00); return c.Count - 1; }
                void Land(int fix) => c[fix] = (byte)checked((sbyte)(c.Count - (fix + 1)));

                long Alloc(int slot, int lim, int hits, int fresh)
                {
                    long entry = Here();
                    B(0x48, 0x3B, 0x15); Rip(lim);                  // cmp rdx, [lim]   (the size asked is the pool's)
                    int other = Jcc(0x75);                          // jne go
                    B(0x31, 0xC0);                                  // xor eax, eax
                    B(0x48, 0x87, 0x05); Rip(slot);                 // xchg rax, [slot]
                    B(0x48, 0x85, 0xC0);                            // test rax, rax
                    int go = Jcc(0x74);                             // jz go
                    B(0xF0, 0xFF, 0x05); Rip(hits);                 // lock inc dword [hits]
                    B(0xC3);                                        // ret
                    Land(go);
                    B(0xF0, 0xFF, 0x05); Rip(fresh);                // lock inc dword [fresh]   (the pool's size, the slot empty)
                    Land(other);
                    B(0xFF, 0x25); Rip(OrigAlloc);                  // jmp [mi_malloc]
                    return entry;
                }

                // rdx = buffer, r8 = bytes handed out
                long Common(int slot, int lim, int kept, int freed, int zeroed)
                {
                    long entry = Here();
                    B(0x48, 0x8B, 0x05); Rip(lim);                  // mov rax, [lim]
                    B(0x49, 0x39, 0xC0);                            // cmp r8, rax
                    B(0x4C, 0x0F, 0x47, 0xC0);                      // cmova r8, rax
                    B(0x48, 0x83, 0x3D); Rip(slot, 1); B(0x00);     // cmp qword [slot], 0
                    int full = Jcc(0x75);                           // jne free
                    B(0x49, 0x83, 0xC0, 0x0F);                      // add r8, 15
                    B(0x49, 0x83, 0xE0, 0xF0);                      // and r8, -16
                    B(0xF0, 0x4C, 0x01, 0x05); Rip(zeroed);         // lock add [zeroed], r8
                    B(0x49, 0x89, 0xD1);                            // mov r9, rdx
                    B(0x66, 0x0F, 0xEF, 0xC0);                      // pxor xmm0, xmm0
                    int loop = c.Count;
                    B(0x4D, 0x85, 0xC0);                            // test r8, r8
                    int done = Jcc(0x74);                           // jz done
                    B(0xF3, 0x41, 0x0F, 0x7F, 0x01);                // movdqu [r9], xmm0
                    B(0x49, 0x83, 0xC1, 0x10);                      // add r9, 16
                    B(0x49, 0x83, 0xE8, 0x10);                      // sub r8, 16
                    B(0xEB, (byte)checked((sbyte)(loop - (c.Count + 2))));   // jmp loop
                    Land(done);
                    B(0x31, 0xC0);                                  // xor eax, eax
                    B(0xF0, 0x48, 0x0F, 0xB1, 0x15); Rip(slot);     // lock cmpxchg [slot], rdx
                    int lost = Jcc(0x75);                           // jne free
                    B(0xF0, 0xFF, 0x05); Rip(kept);                 // lock inc dword [kept]
                    B(0xC3);                                        // ret
                    Land(full); Land(lost);
                    B(0xF0, 0xFF, 0x05); Rip(freed);                // lock inc dword [freed]
                    B(0x48, 0x89, 0xD1);                            // mov rcx, rdx
                    B(0xFF, 0x25); Rip(OrigFree);                   // jmp [mi_free]
                    return entry;
                }

                long allocXml = Alloc(SlotXml, LimXml, Hits, Fresh);
                long allocList = Alloc(SlotList, LimList, Hits + 4, Fresh + 4);
                long commonXml = Common(SlotXml, LimXml, Kept, Freed, Zeroed);
                long commonList = Common(SlotList, LimList, Kept + 4, Freed + 4, Zeroed + 8);
                // xml pool free: rcx = the pool's descriptor ([rcx] buffer, [rcx+8] bump offset)
                long freeXml = Here();
                B(0x48, 0x8B, 0x11);                                // mov rdx, [rcx]
                B(0x48, 0x85, 0xD2);                                // test rdx, rdx
                int none1 = Jcc(0x74);                              // jz ret
                B(0x4C, 0x8B, 0x41, 0x08);                          // mov r8, [rcx+8]
                B(0xE9); c.AddRange(BitConverter.GetBytes(checked((int)(commonXml - (Here() + 4)))));   // jmp common
                Land(none1); B(0xC3);
                // list pool free: rcx = the buffer; its bump offset is the caller's dword [rsp+0x78] = ours [rsp+0x80]
                long freeList = Here();
                B(0x48, 0x89, 0xCA);                                // mov rdx, rcx
                B(0x48, 0x85, 0xD2);                                // test rdx, rdx
                int none2 = Jcc(0x74);                              // jz ret
                B(0x44, 0x8B, 0x84, 0x24, 0x80, 0x00, 0x00, 0x00);  // mov r8d, [rsp+0x80]
                B(0xE9); c.AddRange(BitConverter.GetBytes(checked((int)(commonList - (Here() + 4)))));  // jmp common
                Land(none2); B(0xC3);
                if (Code + c.Count > 0x400) { Status = "cave too long: off"; return; }
                Marshal.Copy(c.ToArray(), 0, cave + Code, c.Count);
                FlushInstructionCache(GetCurrentProcess(), cave, (UIntPtr)0x400);

                byte[] Call(int site, long target) { var b = new List<byte> { 0xE8 }; b.AddRange(BitConverter.GetBytes(checked((int)(target - (img + site + 5))))); return b.ToArray(); }
                // (installed on the main thread before the settlements stream: no read is under way)
                Write(image + XmlAlloc, Call(XmlAlloc, allocXml));
                Write(image + ListAlloc, Call(ListAlloc, allocList));
                Write(image + ListFree, Call(ListFree, freeList));
                var xf = new List<byte> { 0x48, 0x89, 0xD9, 0x48, 0x85, 0xC9, 0x74, 0x05 };   // mov rcx, rbx; test; je
                xf.AddRange(Call(XmlFree, freeXml));
                Write(image + XmlFreeLoad, xf.ToArray());
                _cave = cave;
                Status = $"on: the read's xml pool ({limXml >> 20} MB) and script-pass list pool ({limList >> 20} MB) kept for the next read";
            }
            catch (Exception e) { Status = $"failed: {e.GetType().Name}: {e.Message}"; }
        }

        /// <summary>Counts since install: pools taken from the slot, parked, freed as before, and MB zeroed (xml; list).</summary>
        public static string Report()
        {
            if (!Installed) return "read_pool_reuse " + Status;
            int R(int o) => Marshal.ReadInt32(_cave + o);
            long Z(int o) => Marshal.ReadInt64(_cave + o) >> 20;
            string counts = $"read pools reused: xml {R(Hits)} (fresh {R(Fresh)}, parked {R(Kept)}, freed {R(Freed)}, zeroed {Z(Zeroed)} MB), " +
                            $"list {R(Hits + 4)} (fresh {R(Fresh + 4)}, parked {R(Kept + 4)}, freed {R(Freed + 4)}, zeroed {Z(Zeroed + 8)} MB)";
            // arrival_mem_one_call: the same figures follow in the line from ProcessMemory(), so no second snapshot here
            if (BattleSettings.ArrivalMemOneCall) return counts;
            using (var p = System.Diagnostics.Process.GetCurrentProcess())
                return counts + $"; private {p.PrivateMemorySize64 >> 20} MB, working set {p.WorkingSet64 >> 20} MB";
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
