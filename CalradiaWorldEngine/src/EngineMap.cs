using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Engine addresses by build (the port to Bannerlord v1.5.6, 2026-11-04). Every engine patch keeps its addresses as
    /// written for the canon build, TaleWorlds.Native.dll stamp 0x6ac88eb2 (v1.5.5.124170), and asks this class where
    /// that address is in the running build:
    /// - canon: the address itself;
    /// - another build with a table (embedded EngineMaps/&lt;stamp&gt;.bin, tools/port/gen_engine_map.py): an address inside a
    ///   function whose normalised body is identical in both builds moves with its function (same offset); a data address
    ///   is an exact operand pair, or lies between two pairs with the same delta; the hand-ported sites in
    ///   <see cref="EngineMapOverrides"/> come first;
    /// - anything else: -1 (<see cref="Rva"/>) / IntPtr.Zero (<see cref="At"/>), and the patch must not apply.
    /// Byte checks stay in each patch, against the mapped address. Bytes holding a rel32 / RIP displacement differ between
    /// builds; such a check fails safe (the patch stays off) until its expected bytes are made per build.
    /// A future update or rollback is a new table (funcmap.py + gen_engine_map.py) plus overrides, not a code rewrite.
    /// </summary>
    internal static class EngineMap
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);

        public const uint Canon = 0x6ac88eb2;
        public const uint CanonSizeOfImage = 0xED1000;

        public static IntPtr Image { get { Read(); return _imageV; } private set => _imageV = value; }
        public static uint Stamp { get { Read(); return _stampV; } private set => _stampV = value; }
        public static uint SizeOfImage { get { Read(); return _sizeV; } private set => _sizeV = value; }
        public static bool IsCanon => Stamp == Canon && SizeOfImage == CanonSizeOfImage;
        /// <summary>The running build is canon or has a table: patches may look addresses up. Reading it reads the map first
        /// (the first 1.5.6 proof load: XmlPoolPatch asked Known before any Rva/At call and the world refused to open).</summary>
        public static bool Known { get { Read(); return _knownV; } private set => _knownV = value; }
        public static string Status { get { Read(); return _statusV; } private set => _statusV = value; }

        // Every public property reads the table first (Read is idempotent): a patch may ask Known before anything else did.
        private static IntPtr _imageV; private static uint _stampV, _sizeV; private static bool _knownV; private static string _statusV = "not read";
        private static uint[] _fb, _fe, _fn;        // functions: canon begin, canon end, target begin (sorted by begin)
        private static uint[] _dc, _dt;              // data: canon, target (sorted)
        private static Dictionary<int, int> _over;   // hand-ported sites for this build
        private static readonly object Gate = new object();
        private static bool _read, _inRead;

        private static void Read()
        {
            if (_read || _inRead) return;
            lock (Gate)
            {
                if (_read || _inRead) return;
                _inRead = true;   // the property getters below call Read() again: they see the fields as they are
                try
                {
                    Image = GetModuleHandle("TaleWorlds.Native.dll");
                    if (Image == IntPtr.Zero) { Status = "TaleWorlds.Native.dll not loaded"; return; }
                    int pe = Marshal.ReadInt32(Image + 0x3C);
                    Stamp = (uint)Marshal.ReadInt32(Image + pe + 8);
                    SizeOfImage = (uint)Marshal.ReadInt32(Image + pe + 24 + 56);
                    if (IsCanon) { Known = true; Status = $"canon build {Stamp:x8}"; return; }
                    _over = EngineMapOverrides.For(Stamp);
                    string name = $"EngineMaps.{Stamp:x8}.bin";
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                    {
                        if (s == null) { Status = $"build {Stamp:x8} (SizeOfImage {SizeOfImage:x}): no address table, engine patches off"; return; }
                        var r = new BinaryReader(s);
                        if (r.ReadUInt32() != 0x4D455743) { Status = $"{name}: bad header"; return; }
                        uint version = r.ReadUInt32();
                        if ((version != 1 && version != 2) || r.ReadUInt32() != Canon) { Status = $"{name}: bad header"; return; }
                        uint target = r.ReadUInt32(), size = r.ReadUInt32();
                        if (target != Stamp || size != SizeOfImage) { Status = $"{name}: for {target:x8} / {size:x}, running {Stamp:x8} / {SizeOfImage:x}"; return; }
                        int nf = r.ReadInt32();
                        _fb = new uint[nf]; _fe = new uint[nf]; _fn = new uint[nf];
                        for (int i = 0; i < nf; i++) { _fb[i] = r.ReadUInt32(); _fe[i] = r.ReadUInt32(); _fn[i] = r.ReadUInt32(); }
                        int nd = r.ReadInt32();
                        _dc = new uint[nd]; _dt = new uint[nd];
                        for (int i = 0; i < nd; i++) { _dc[i] = r.ReadUInt32(); _dt[i] = r.ReadUInt32(); }
                        int ns = version >= 2 ? r.ReadInt32() : 0;   // exact sites (tools/port/sites/*.tsv); hand overrides win
                        for (int i = 0; i < ns; i++) { int c = r.ReadInt32(), t = r.ReadInt32(); if (!_over.ContainsKey(c)) _over[c] = t; }
                        Known = true;
                        Status = $"build {Stamp:x8} mapped from canon {Canon:x8}: {nf} functions, {nd} data addresses, {_over.Count} exact sites";
                    }
                }
                catch (Exception e) { Status = $"engine map failed: {e.GetType().Name}: {e.Message}"; Known = false; }
                finally { _read = true; _inRead = false; }
            }
        }

        /// <summary>The running build's RVA for a canon RVA, or -1 when it is not known (the patch must stay off).</summary>
        public static int Rva(int canon)
        {
            Read();
            if (!Known) return -1;
            if (IsCanon) return canon;
            if (_over.TryGetValue(canon, out int o)) return o;
            uint c = (uint)canon;
            int i = Array.BinarySearch(_fb, c);
            if (i < 0) i = ~i - 1;
            if (i >= 0 && c < _fe[i]) return (int)(_fn[i] + (c - _fb[i]));
            if (i >= 0 && c < _fe[i] + 16 && c >= _fe[i]) return -1;   // padding after a function: not a site
            int d = Array.BinarySearch(_dc, c);
            if (d >= 0) return (int)_dt[d];
            d = ~d;
            if (d > 0 && d < _dc.Length)
            {
                long below = (long)_dt[d - 1] - _dc[d - 1], above = (long)_dt[d] - _dc[d];
                if (below == above && _dc[d] - _dc[d - 1] < 0x10000) return (int)(c + below);
            }
            return -1;
        }

        /// <summary>The running address for a canon RVA, or IntPtr.Zero when it is not known.</summary>
        public static IntPtr At(int canon)
        {
            int r = Rva(canon);
            return r < 0 ? IntPtr.Zero : Image + r;
        }

        /// <summary>True when the bytes at the mapped address are these (the patch's original-bytes check).</summary>
        public static bool Check(int canon, byte[] expected)
        {
            IntPtr p = At(canon);
            if (p == IntPtr.Zero) return false;
            for (int i = 0; i < expected.Length; i++)
                if (Marshal.ReadByte(p + i) != expected[i]) return false;
            return true;
        }

        /// <summary>All-or-nothing patches: true when every canon address is known in the running build; otherwise false
        /// and why (the first unknown), before anything is written.</summary>
        public static bool All(out string why, params int[] canon)
        {
            Read();
            why = null;
            if (!Known) { why = Status; return false; }
            foreach (int c in canon)
                if (Rva(c) < 0) { why = $"canon 0x{c:x} not mapped for build {Stamp:x8}"; return false; }
            return true;
        }

        /// <summary>The running address for a canon RVA; throws when unknown (only after <see cref="All"/> said yes).</summary>
        public static IntPtr Must(int canon)
        {
            IntPtr p = At(canon);
            if (p == IntPtr.Zero) throw new InvalidOperationException($"canon 0x{canon:x} not mapped for build {Stamp:x8}");
            return p;
        }

        /// <summary>For a patch's log line when it stays off.</summary>
        public static string Why(int canon) =>
            !Known ? Status : Rva(canon) < 0 ? $"canon 0x{canon:x} not mapped for build {Stamp:x8}" : $"bytes at canon 0x{canon:x} (now 0x{Rva(canon):x}) differ";
    }

    /// <summary>
    /// Hand-ported sites per build: canon RVA -> that build's RVA, for sites in functions whose body changed (the table
    /// cannot place them). Each entry says who found it and how it was checked.
    /// </summary>
    internal static class EngineMapOverrides
    {
        public static Dictionary<int, int> For(uint stamp)
        {
            var d = new Dictionary<int, int>();
            if (stamp == 0x6aeb01c6)
            {
                // v1.5.6 (Steam, 2026-11-04). Add RE'd sites here: d[0xCANON] = 0xNEW;   // lane, function, how checked
                // perf lane: tools/port/find_site.py (unique byte context) + the instruction compared old/new by disassembly.
                d[0x19F095] = 0x19EFB5;   // XmlPoolPatch load_near: mov byte [rdi+0x11],0 (context 79)
                d[0x3707A1] = 0x370EF1;   // XmlPoolPatch physics substeps: cmp eax,4 (context 70)
                d[0x1B4C9F] = 0x1B4BCF;   // NodeCap: mov edx,0x6c00 (alloc size), disassembly identical
                d[0x1B4CB9] = 0x1B4BE9;   // NodeCap: mov r8d,0x6c00 (memset size)
                d[0x1B4CCA] = 0x1B4BFA;   // NodeCap: mov edi,0x100 (node count)
                d[0x1B4D35] = 0x1B4C66;   // NodeCap: add rcx,0x6c0 (stride); the function's stack frame moved (rbp-0x20 -> rsp+0x38)
                d[0x5B7D55] = 0x5B8C05;   // NativePatcher angle block hook (context 89)
                d[0x676045] = 0x678C05;   // NativePatcher: comiss xmm0,[r13+0x47c]
                d[0x67604D] = 0x678C0D;   // NativePatcher: seta r9b
                d[0x380BFC] = 0x38136C;   // EnvmapPatch: movss xmm1,[rip+disp] (the displacement differs per build)
                d[0x384B50] = 0x3852C0;   // BakedGi release: function start, first instructions identical
                // S5 (port_nrw.py): call-site votes from mapped callers + bodies compared; tiny functions the hash tied.
                d[0x250A50] = 0x250970;   // NativeRiverWater MatKindRva: 35 of 36 call votes, body identical
                d[0x071520] = 0x071500;   // NativeRiverWater BaseRva (debug probe): 83 of 84 call votes, body identical
                // perf lane, diagnostics (find_site.py, unique context):
                d[0x097390] = 0x097370;   // AllocTrace texture-array trace entry (context 53; 6 prologue bytes checked at runtime)
                d[0x097396] = 0x097376;   // ... its resume (entry + 6)
                d[0x5B103C] = 0x5B1EEC;   // SpawnProfiler sample site (context 62)
                d[0x7377F1] = 0x738E71;   // SpawnProfiler sample site (context 69)
                d[0x1A2DE2] = 0x1A2D02;   // SpawnProfiler sample site (context 96)
                d[0x365E0B] = 0x36655B;   // PhysicsTickRate site: the only match of its masked bytes (find_physrate.py, S2 2026-11-08)
                // S1 (flora / terrain; s1_port156_flora_terrain.md): the changed functions found from their mapped neighbours, the
                // instruction streams aligned (port\align.py); leaf code by a masked byte search. The record build 0x3E6950 got another
                // stack frame and register allocation: FloraStream's CellTest / CellSeed caves have a v1.5.6 variant.
                d[0x3E6950] = 0x3E70C0;   // FloraStream BuildRecordRva: the record build, similarity 0.918, prologue identical
                d[0x3E707B] = 0x3E77EB;   // FloraStream RectSite: comiss/jbe/movaps x4, bytes identical
                d[0x3E7251] = 0x3E79D0;   // FloraStream CellStartSite: movss xmm5,[rsi+0x20]
                d[0x3E7297] = 0x3E7A17;   // FloraStream TreeRectSite: jne (to 0x3E7AA1, the same rel32)
                d[0x3E729D] = 0x3E7A1D;   // FloraStream the rect test (TreeRect cave's way on)
                d[0x3E730F] = 0x3E7A8F;   // FloraStream CellTestSite: comiss xmm2,xmm6 (xmm7 on v1.5.5)
                d[0x3E7317] = 0x3E7A97;   // FloraStream CellTestBack: cmova r10d,eax
                d[0x3E7321] = 0x3E7AA1;   // FloraStream the no-test way (TreeRect cave), lea eax,[r9+1]
                d[0x3E74D3] = 0x3E7C4B;   // TerrainFloraMasks CoarseSite: movsxd rax,[rbp-0x50]; mov r10,[rsi+rax*8+0x7a0]
                d[0x3E77B6] = 0x3E7F26;   // TerrainFloraMasks FineSite: movsxd rax,[rbp-0x50]; mov rcx,[r10+rax*8+0x720]
                d[0x3E87D9] = 0x3E8F49;   // TerrainFloraMasks CoarseSiteVirtual (same bytes)
                d[0x3E7A3C] = 0x3E81AC;   // FloraStream HeightSampleSite: the sampler's argument set-up, identical but the call's rel32
                d[0x3E7A63] = 0x3E81D3;   // FloraStream HeightSampleBack (now movss xmm9,[rbp+0x60]; was [rbp+0x38])
                d[0x3E856B] = 0x3E8CCB;   // FloraStream SkipWeightTarget: the jle 0x3E8617 / 0x3E75FF / jmp 0x3E8690 targets match one to one
                d[0x3E857E] = 0x3E8CDE;   // FloraStream SkipCellTarget: the jmp 0x3E74C0 / jle 0x3E869F / jmp 0x3E871F targets likewise
                d[0x3E8617] = 0x3E8D7D;   // FloraStream SkipWeightSite: test eax,eax; jle (rel32 differs, checked by target)
                d[0x3E8695] = 0x3E8E04;   // FloraStream SkipCellSite: mulss xmm6,xmm6 ...
                d[0x715D90] = 0x717400;   // FloraPalettes / FloraTrees: the engine object allocator, similarity 0.965, prologue identical
                d[0x06F6D0] = 0x06F6B0;   // FloraTrees: float -> half (leaf), masked bytes unique
                d[0x441BD4] = 0x442344;   // TerrainPalettes KeySite (leaf): shl edx,17; or edx,eax; mov [rcx+0x640],edx; ret, bytes identical
                d[0x178EC0] = 0x178DE0;   // TerrainLod TaskRun: similarity 0.992; the task vtable's slot 0x68 points there
                d[0x029540] = 0x029540;   // TerrainLod TaskDone (leaf, unmoved): task vtable slot 0x78
                d[0x06FC50] = 0x06FC30;   // TerrainLod TaskAddRef (leaf): task vtable slot 0x28
                d[0x9DC530] = 0x9DDBB0;   // TerrainLod: the __RTCastToVoid import thunk (VCRUNTIME140; IAT 0xA27D18 -> 0xA29D18)
            }
            // v1.5.7 (0x6af2ff4c, Steam 2026-11-14): no hand overrides. EngineMaps/6af2ff4c.bin was composed from 6aeb01c6.bin and
            // the overrides above (tools/port/compose_map.py: v1.5.6 -> v1.5.7 funcmap); its exact sites carry them, the agent-pool
            // sites re-found by a fresh scan (tools/port/check_agentpool.py) and tools/port/sites/6af2ff4c_hand.tsv.
            // Proven on MiniHy 2026-11-14 (cwe_runs): 20261114_152849 (world ready 12/12, every engine patch applied, save/load),
            // 20261114_154149 (siege assault), 20261114_160412 (2,000-fighter battle, 2,321 agents of a 2,900 pool),
            // 20261114_164159 (port: boarded and sailed out).
            return d;
        }
    }
}
