using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Enlarges the engine's two per-frame render-object scratch allocators (TaleWorlds.Native.dll 0x6ac88eb2;
    /// tools/re/render_alloc_notes.md). Each render list takes one 160-byte and one 304-byte slot per object per frame
    /// from paged pools inline in the engine object (engine+0x23C8 / +0x2860, double-buffered, 0x248 bytes each:
    /// a lock-xadd cursor, pages[64], notReady[64]); a page holds 4,096 entries (shift 12) and nothing checks the page
    /// index, so a frame with more than 262,144 objects runs past page 63 into the notReady bytes and every worker spins
    /// for ever (the first-frames freeze, 2026-10-18). This raises the page shift at every writer and reader -- the two
    /// allocators (0xDA1C0, 0xDA0E0), the two fillers the render-list job calls (0xD6F90, 0xD70D0), the memory stats
    /// (0xB2E10), the per-frame trim of unused pages (0xB34D0) and the GPU upload (0xB39D0: its buffer is sized from
    /// the pages in use, each page copied to page x page-bytes) -- with the page allocations and the upload's page
    /// stride to match. 26 instruction sites, each checked against its exact original bytes, all or nothing; same
    /// instruction lengths, no new code. Pages are still allocated on demand and trimmed each frame, so memory follows
    /// the frame's real object count.
    ///
    /// battle_settings.txt render_alloc_shift: 15 (default: 2,097,152 objects a frame, 8x), 13 or 14; 12 = off.
    /// There is no room for a bounds check in place: past 64 pages the engine still hangs, only much later.
    /// Applied at module load (between frames, on the main thread). The engine has rendered by then, so the pages it
    /// made at the old size are retired first (cursors to 0, page pointers to null, the old pages left unfreed): a page
    /// made at the old size and indexed with the new shift would be overrun.
    /// </summary>
    internal static class RenderAllocPatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr a, UIntPtr size, uint prot, out uint old);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr a, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private const int VanillaShift = 12;
        private const int EngineGlobal = 0xD9E160;            // the engine object (the upload loads it: 0xB3A1D)
        private static readonly int[] PagesAt = { 0x23D0, 0x23D0 + 0x248, 0x2868, 0x2868 + 0x248 };   // pages[64] of each pool's two buffers

        private enum Kind { Shift, PageBytes160, PageBytes304, Upload160Shift, TrimLimit, ShrinkJump }

        /// <summary>(rva, original bytes, what the site holds) -- tools/re/render_alloc_notes.md lists each one.</summary>
        private static readonly (int Rva, string Bytes, Kind Kind)[] Sites =
        {
            // 0xDA1C0: the 160-byte allocator (first and last page of the reservation; the page allocation)
            (0xda1de, "c1e80c", Kind.Shift), (0xda1e6, "48c1ef0c", Kind.Shift), (0xda227, "ba00000a00", Kind.PageBytes160),
            // 0xDA0E0: the 304-byte allocator
            (0xda0fe, "c1e80c", Kind.Shift), (0xda106, "48c1ef0c", Kind.Shift), (0xda147, "ba00001300", Kind.PageBytes304),
            // 0xD6F90: the list filler (per object: page = index >> s, offset = index - (page << s)), 160 then 304
            (0xd7009, "c1ea0c", Kind.Shift), (0xd7049, "c1e00c", Kind.Shift), (0xd7071, "c1ea0c", Kind.Shift), (0xd708b, "c1e00c", Kind.Shift),
            // 0xD70D0: the single-object filler, 160 then 304
            (0xd710d, "41c1e80c", Kind.Shift), (0xd7119, "c1e10c", Kind.Shift), (0xd714c, "c1ea0c", Kind.Shift), (0xd7151, "c1e10c", Kind.Shift),
            // 0xB2E10: memory stats (pages allocated << s)
            (0xb2ece, "41c1e00c", Kind.Shift), (0xb2f1e, "41c1e00c", Kind.Shift),
            // 0xB34D0: the trim (frees the pages above the cursor's last, when engine+0xF18 is set); with
            // render_alloc_keep_pages its "cmp ebx, 64" becomes "cmp ebx, 0", so it frees nothing and the pages made once
            // stay (no 5-10 MB pages freed and made again)
            (0xb357b, "c1eb0c", Kind.Shift), (0xb35e1, "c1eb0c", Kind.Shift),
            (0xb3580, "83fb40", Kind.TrimLimit), (0xb35e6, "83fb40", Kind.TrimLimit),
            // 0xB39D0: the GPU upload -- pages in use, buffer elements (pages << s), the per-page copy size and its
            // destination (160: page * 5 << 17; 304: page * 0x130000)
            (0xb3a69, "c1eb0c", Kind.Shift), (0xb3a78, "c1e60c", Kind.Shift), (0xb3c60, "b800000a00", Kind.PageBytes160), (0xb3c77, "48c1e111", Kind.Upload160Shift),
            (0xb3e55, "c1eb0c", Kind.Shift), (0xb3e64, "c1e60c", Kind.Shift), (0xb4090, "b800001300", Kind.PageBytes304), (0xb40a3, "4869c800001300", Kind.PageBytes304),
            // 0xB39D0: the GPU buffers only ever grow ("cmp [buf+0x44], elements; jae keep"): after the start-up spike
            // (one frame past 262,144 objects, run 2026-10-19 00:42: +0x44 = 294,912) every frame uploaded into buffers
            // sized for it, ~90 ms a frame. With render_alloc_shrink the jae becomes je: kept only at the exact size, so
            // they come back down (and still grow); at shift 15 the size changes only when the object count crosses a
            // multiple of 32,768
            (0xb3a8a, "0f8388010000", Kind.ShrinkJump), (0xb3e76, "0f83c7010000", Kind.ShrinkJump),
        };

        public static int Shift { get; private set; } = VanillaShift;

        public static void Apply()
        {
            try
            {
                int shift = BattleSettings.RenderAllocShift;
                if (shift == VanillaShift) { Log.Info("render alloc patch: off (render_alloc_shift=12)"); return; }
                if (shift < 13 || shift > 15) { Log.Info($"render alloc patch: shift {shift} not supported (13-15, or 12 for off)"); return; }
                // Canon addresses (0x6ac88eb2) resolved for the running build (EngineMap); the engine object's fields
                // (+0x23D0...) are read by functions whose bodies are identical in every mapped build.
                var canon = new List<int> { EngineGlobal };
                foreach (var s in Sites) canon.Add(s.Rva);
                if (!EngineMap.All(out string why, canon.ToArray())) { Log.Info("render alloc patch: not applied, " + why); return; }
                // Pages made at the old size (0xA0000 / 0x130000) must not be indexed with the new shift: the engine has
                // rendered (and made pages) before any module loads (run 2026-10-18 23:52), so they are retired below.
                IntPtr engine = Marshal.ReadIntPtr(EngineMap.Must(EngineGlobal));
                var writes = new List<(int Rva, byte[] Patched)>();
                foreach ((int rva, string hex, Kind kind) in Sites)
                {
                    byte[] orig = Bytes(hex);
                    var current = new byte[orig.Length];
                    Marshal.Copy(EngineMap.Must(rva), current, 0, current.Length);
                    for (int i = 0; i < orig.Length; i++)
                    {
                        if (current[i] != orig[i]) { Log.Info($"render alloc patch: site 0x{rva:x} differs (other build, or patched already), skipped"); return; }
                    }
                    byte[] patched = (byte[])orig.Clone();
                    switch (kind)
                    {
                        case Kind.Shift: patched[patched.Length - 1] = (byte)shift; break;
                        case Kind.Upload160Shift: patched[patched.Length - 1] = (byte)(shift + 5); break;   // 160 << s = 5 << (s + 5)
                        case Kind.PageBytes160: Array.Copy(BitConverter.GetBytes(160 << shift), 0, patched, patched.Length - 4, 4); break;
                        case Kind.PageBytes304: Array.Copy(BitConverter.GetBytes(304 << shift), 0, patched, patched.Length - 4, 4); break;
                        case Kind.TrimLimit: if (BattleSettings.RenderAllocKeepPages) patched[patched.Length - 1] = 0; break;
                        case Kind.ShrinkJump: if (BattleSettings.RenderAllocShrink) patched[1] = 0x84; break;   // jae rel32 -> je rel32
                    }
                    writes.Add((rva, patched));
                }
                // Retire the pages made before the patch: every cursor to 0 (so the upload copies nothing from the old
                // frame and the trim stops at once) and every page pointer to null (the allocators then make new pages at
                // the new size on demand). The old pages are left where they are -- not freed through the engine's heap,
                // a few MB at most -- so pointers into them that last frame's objects still hold stay valid. Done between
                // frames (module load runs on the main thread), right before the code is patched.
                int retired = 0;
                if (engine != IntPtr.Zero)
                {
                    foreach (int at in PagesAt)
                    {
                        Marshal.WriteInt32(engine + at - 8, 0);   // the buffer's cursor (pages[] is at +8)
                        for (int k = 0; k < 64; k++)
                        {
                            if (Marshal.ReadIntPtr(engine + at + 8 * k) == IntPtr.Zero) continue;
                            Marshal.WriteIntPtr(engine + at + 8 * k, IntPtr.Zero);
                            retired++;
                        }
                    }
                }
                foreach ((int rva, byte[] patched) in writes)
                {
                    IntPtr at = EngineMap.Must(rva);
                    var size = (UIntPtr)(uint)patched.Length;
                    VirtualProtect(at, size, 0x40, out uint old);
                    Marshal.Copy(patched, 0, at, patched.Length);
                    VirtualProtect(at, size, old, out _);
                    FlushInstructionCache(GetCurrentProcess(), at, size);
                }
                Shift = shift;
                Log.Info($"render alloc patch: page shift 12 -> {shift} ({writes.Count} sites{(BattleSettings.RenderAllocKeepPages ? ", pages kept" : "")}{(BattleSettings.RenderAllocShrink ? ", GPU buffers shrink" : "")}): {64 << shift:N0} render objects a frame per pool " +
                         $"(was 262,144), pages {160 << shift >> 10} KB / {304 << shift >> 10} KB on demand; {retired} pages made before the patch retired");
            }
            catch (Exception e)
            {
                Log.Info($"render alloc patch: failed ({e.Message}); nothing written unless logged above");
            }
        }

        private static IntPtr _image;
        private static int _peak160, _peak304, _peakEver, _peak384, _peak384Ever;
        // (diagnostics: is the GPU buffer recreated, or are pages freed and made again, frame after frame?)
        private static IntPtr _buf1590, _buf15a8;
        private static int _bufChanges, _pageChanges, _ticks, _reports;
        private static readonly IntPtr[] _pageSeen = new IntPtr[8];
        private static DateTime _nextReport = DateTime.MinValue;

        /// <summary>Every application tick: the two pools' cursors (both buffers: one is being filled, the other was the
        /// last frame's), the highest seen -- the render objects a frame, against the pool's capacity (64 << shift).
        /// Logged every 10 s while it is above 10,000, so a run shows how close the frames come to the limit.</summary>
        /// <summary>The two render lists' object counts as they stand (160-byte pool, double-buffered: one is the last
        /// finished frame, the other may be filling). (-1, -1) when the engine is not reachable. For the flicker probe.</summary>
        public static (int A, int B) FrameObjects()
        {
            try
            {
                if (_image == IntPtr.Zero) _image = GetModuleHandle("TaleWorlds.Native.dll");
                if (_image == IntPtr.Zero) return (-1, -1);
                IntPtr engineAt = EngineMap.At(EngineGlobal);
                if (engineAt == IntPtr.Zero) return (-1, -1);
                IntPtr engine = Marshal.ReadIntPtr(engineAt);
                if (engine == IntPtr.Zero) return (-1, -1);
                return (Marshal.ReadInt32(engine + 0x23C8), Marshal.ReadInt32(engine + 0x23C8 + 0x248));
            }
            catch (Exception) { return (-1, -1); }
        }

        public static void Tick()
        {
            try
            {
                if (_image == IntPtr.Zero) _image = GetModuleHandle("TaleWorlds.Native.dll");
                if (_image == IntPtr.Zero) return;
                IntPtr engineAt = EngineMap.At(EngineGlobal);
                if (engineAt == IntPtr.Zero) return;
                IntPtr engine = Marshal.ReadIntPtr(engineAt);
                if (engine == IntPtr.Zero) return;
                for (int k = 0; k < 2; k++)
                {
                    _peak160 = Math.Max(_peak160, Marshal.ReadInt32(engine + 0x23C8 + k * 0x248));
                    _peak304 = Math.Max(_peak304, Marshal.ReadInt32(engine + 0x2860 + k * 0x248));
                    // The third pool (384-byte entries, engine+0xF470, its buffer index at +0xF900; allocator 0xD7180,
                    // called from 0xC3090): not patched -- still 64 pages of 4,096, 262,144 a frame.
                    _peak384 = Math.Max(_peak384, Marshal.ReadInt32(engine + 0xF470 + k * 0x248));
                }
                _ticks++;
                IntPtr b1 = Marshal.ReadIntPtr(engine + 0x1590), b2 = Marshal.ReadIntPtr(engine + 0x15A8);
                if (b1 != _buf1590 || b2 != _buf15a8) { _bufChanges++; _buf1590 = b1; _buf15a8 = b2; }
                for (int i = 0; i < 8; i++)
                {
                    IntPtr pg = Marshal.ReadIntPtr(engine + 0x23D0 + (i >= 4 ? 0x248 : 0) + 8 * (i & 3));
                    if (pg != _pageSeen[i]) { _pageChanges++; _pageSeen[i] = pg; }
                }
                if (DateTime.UtcNow < _nextReport) return;
                _nextReport = DateTime.UtcNow.AddSeconds(10);
                int peak = Math.Max(_peak160, _peak304);
                _peakEver = Math.Max(_peakEver, peak);
                _peak384Ever = Math.Max(_peak384Ever, _peak384);
                if (peak > 10000 || _peak384 > 10000)
                {
                    _reports++;   // (in the world: two all-thread snapshots of ordinary frames, ~20 and ~40 s in)
                    if (_reports == 2 || _reports == 4) HangSampler.RequestSnapshot($"an ordinary frame, {_reports * 10} s into the world");
                    int elems = b1 != IntPtr.Zero ? Marshal.ReadInt32(b1 + 0x44) : -1;
                    Log.Info($"render alloc: peak {_peak160:N0} / {_peak304:N0} render objects a frame in the last 10 s (160 / 304-byte pools; " +
                             $"capacity {64 << Shift:N0}, vanilla 262,144; highest this session {_peakEver:N0}); over {_ticks} ticks the GPU buffers " +
                             $"were replaced {_bufChanges} times (+0x44 now {elems:N0}) and the first page pointers changed {_pageChanges} times; " +
                             $"third pool (384-byte, unpatched, capacity 262,144) peak {_peak384:N0}, highest this session {_peak384Ever:N0}");
                }
                _peak160 = _peak304 = _peak384 = 0;
                _bufChanges = _pageChanges = _ticks = 0;
            }
            catch (Exception) { }
        }

        private static byte[] Bytes(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(2 * i, 2), 16);
            return b;
        }
    }
}
