using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Spike R5a: our own water meshes drawn by the engine's native water pass, with the sea's look (static RE:
    /// s5_native_river_water_re.md in the shared notes; RIVERS_DESIGN.md 2.4). The sea is two render items a view (ctx+0x84E0
    /// shaded, ctx+0x84D8 depth), built by 0x1A5FB0 from the scene's private material copies (scene+0x640 / +0x648: the wave,
    /// normal and foam arrays, caustics, wake and scattering table filled in each frame) and drawn by the pass 0xCB390, which
    /// binds the refraction copy, scene depth, wake foam, the hull clip frames (t66) and the wave cbuffer first. A plain mesh
    /// with the named material gets none of that (R4c: a white mirror, water inside the hull).
    /// - Site P, 0x1A6932 (after the sea's items are built, scene render prep): our items, built the same way from our meshes
    ///   with copies of the scene's two materials without projected_grid (and displacement: the sea's wave height would heave a
    ///   river), their texture slots kept equal to the sea material's.
    /// - Sites R1 0xCC5C4 (shaded) and R2 0xCC15F (depth), the pass's two `call 0xD44E0`: the sea drawn, then ours, each with
    ///   the sea item's per-pass overrides copied over, while the pass's bindings still stand.
    /// A test only (water_spike_planes rows with the material "native"): off unless used, every site byte-checked.
    /// </summary>
    internal static class NativeRiverWater
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void PrepFn(IntPtr scene, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DrawFn(IntPtr view, IntPtr item, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr PoolFn(IntPtr unused);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte MatFn(IntPtr material);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte MeshPrepFn(IntPtr mesh, IntPtr at, byte kind, byte one);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr AllocFn(IntPtr heap, long size, long align, byte tag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CtorFn(IntPtr at);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ItemFn(IntPtr item, IntPtr ctx, IntPtr mesh, IntPtr frame, IntPtr parameters);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate byte ShadersFn(IntPtr cache, IntPtr ctx, IntPtr item, IntPtr zero, IntPtr material, IntPtr cache2, byte flag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SortFn(IntPtr unused, IntPtr item, IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BindFn(IntPtr device, int slot, IntPtr texture, int stages, int minusOne);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SetTextureFn(IntPtr material, int slot, IntPtr texture);

        // (addresses canon, v1.5.5 0x6ac88eb2; EngineMap resolves them for the running build)
        private const int SiteP = 0x1A6932, BackP = 0x1A6939, SiteR1 = 0xCC5C4, SiteR2 = 0xCC15F, DrawRva = 0xD44E0;
        private static readonly byte[] NativeP = { 0x48, 0x8B, 0x8D, 0x50, 0x01, 0x00, 0x00 };   // mov rcx, [rbp+0x150]
        private static readonly byte[] NativeR1 = { 0xE8, 0x17, 0x7F, 0x00, 0x00 };              // call 0xD44E0
        private static readonly byte[] NativeR2 = { 0xE8, 0x7C, 0x83, 0x00, 0x00 };              // call 0xD44E0
        private const int PoolRva = 0xC9F40, MatKindRva = 0x250A50, MeshPrepRva = 0x65970, AllocRva = 0x715D90, HeapGlobal = 0xDA9DF0,
            CacheCtorRva = 0x70550, ItemRva = 0x320CD0, ShadersRva = 0xC5290, SortARva = 0xD1030, SortBRva = 0xD0DB0, BindRva = 0x2C7190,
            SetTextureRva = 0x2503C0, DeviceGlobal = 0xD9E140;
        private const int SceneMaterial = 0x640, SceneDepthMaterial = 0x648, MaterialSlots = 0xB8, MaterialKind = 0x394,
            MeshMaterial = 0x1B8, MeshCache = 0x1D8, MeshCacheMade = 0xF9, MeshFlags = 0xFE, MeshParamA = 0x2A8, MeshParamB = 0x2B8,
            MaterialParamA = 0x290, MaterialParamB = 0x2A0, ItemMask = 0x31C, CtxMask = 0x1D4, ItemFlags = 0x2E8, CtxProbeView = 0xEA48,
            CtxSdfAtlas = 0x176A0, DeviceContext = 0x1CD8, CtxSeaShaded = 0x84E0, CtxSeaDepth = 0x84D8;
        private static readonly int[] SyncedSlots = { 0, 1, 2, 6, 7, 12, 13, 14 };

        // Site P's cave (S5 scratchpad fp/cave_p.py): the volatile registers and xmm0-5 kept, our builder called with (scene = rsi,
        // ctx = r14), then the moved instruction and back. rsp is 16-aligned at the site (0x1A5FB0: 7 pushes, sub rsp 0x200).
        private static readonly byte[] CaveP =
        {
            0x50, 0x51, 0x52, 0x41, 0x50, 0x41, 0x51, 0x41, 0x52, 0x41, 0x53,   // push rax, rcx, rdx, r8, r9, r10, r11
            0x48, 0x81, 0xEC, 0x88, 0x00, 0x00, 0x00,                           // sub rsp, 0x88
            0xF3, 0x0F, 0x7F, 0x44, 0x24, 0x20,                                 // movdqu [rsp+0x20], xmm0
            0xF3, 0x0F, 0x7F, 0x4C, 0x24, 0x30,                                 // movdqu [rsp+0x30], xmm1
            0xF3, 0x0F, 0x7F, 0x54, 0x24, 0x40,                                 // movdqu [rsp+0x40], xmm2
            0xF3, 0x0F, 0x7F, 0x5C, 0x24, 0x50,                                 // movdqu [rsp+0x50], xmm3
            0xF3, 0x0F, 0x7F, 0x64, 0x24, 0x60,                                 // movdqu [rsp+0x60], xmm4
            0xF3, 0x0F, 0x7F, 0x6C, 0x24, 0x70,                                 // movdqu [rsp+0x70], xmm5
            0x48, 0x89, 0xF1,                                                   // mov rcx, rsi (the scene)
            0x4C, 0x89, 0xF2,                                                   // mov rdx, r14 (the render context)
            0xFF, 0x15, 0x5E, 0x00, 0x00, 0x00,                                 // call [builder] (+0xA0)
            0xF3, 0x0F, 0x6F, 0x44, 0x24, 0x20,                                 // movdqu xmm0, [rsp+0x20]
            0xF3, 0x0F, 0x6F, 0x4C, 0x24, 0x30,                                 // movdqu xmm1, [rsp+0x30]
            0xF3, 0x0F, 0x6F, 0x54, 0x24, 0x40,                                 // movdqu xmm2, [rsp+0x40]
            0xF3, 0x0F, 0x6F, 0x5C, 0x24, 0x50,                                 // movdqu xmm3, [rsp+0x50]
            0xF3, 0x0F, 0x6F, 0x64, 0x24, 0x60,                                 // movdqu xmm4, [rsp+0x60]
            0xF3, 0x0F, 0x6F, 0x6C, 0x24, 0x70,                                 // movdqu xmm5, [rsp+0x70]
            0x48, 0x81, 0xC4, 0x88, 0x00, 0x00, 0x00,                           // add rsp, 0x88
            0x41, 0x5B, 0x41, 0x5A, 0x41, 0x59, 0x41, 0x58, 0x5A, 0x59, 0x58,   // pop r11, r10, r9, r8, rdx, rcx, rax
            0x48, 0x8B, 0x8D, 0x50, 0x01, 0x00, 0x00,                           // mov rcx, [rbp+0x150] (the moved instruction)
            0xFF, 0x25, 0x23, 0x00, 0x00, 0x00,                                 // jmp [back] (+0xA8)
        };
        private const int SlotBuilder = 0xA0, SlotBack = 0xA8, StubShaded = 0xC0, StubDepth = 0xD0, CaveQA = 0x100, CaveQF = 0x1C0, BlockSize = 0x280;

        // Site Q (route 1 static RE, s5_native_river_water_re.md): the per-view constants pass 0xC3090 gives per-mesh constant slots
        // (0xD70D0 allocates meshf0 / meshf1 entries, 0x31EF90 fills them from the item) only to the render lists and the sea's two
        // items. Ours kept the pool item's stale +0x214 / +0x218 / +0x288 / +0x290, so the GPU read another object's g_world: perf's
        // own-plane loads drew degenerate triangles (PS 0), and seamesh tessellated differently per pass. QA, after the sea's two
        // allocations (0xC3733, branch A): ours too, in the same bucket. QF, at 0xC4090 (after the sea's two fills; also the target of
        // 0xC4033's je): ours filled, their origin given back the camera (as 0xC3FC3..0xC4078 do for the sea's). "noslots" leaves it out.
        private const int SiteQA = 0xC3738, BackQA = 0xC3740, SiteQF = 0xC4090, BackQF = 0xC4097, SlotRva = 0xD70D0, FillRva = 0x31EF90,
            ItemMaterial = 0x280, ItemOrigin = 0xF8, CtxCamera = 0x158, SceneDepthMesh = 0x658;
        private static readonly byte[] NativeQA = { 0x0F, 0x57, 0xC0, 0xF3, 0x0F, 0x7F, 0x45, 0xB8 };   // xorps xmm0, xmm0; movdqu [rbp-0x48], xmm0
        private static readonly byte[] NativeQF = { 0x48, 0x8B, 0x8D, 0x78, 0x01, 0x00, 0x00 };         // mov rcx, [rbp+0x178]
        private static readonly byte[] ArgsQA = { 0x4C, 0x89, 0xE9, 0x4C, 0x89, 0xFA, 0x44, 0x8B, 0x85, 0x48, 0x0A, 0x00, 0x00 };   // rcx = r13 (manager), rdx = r15 (ctx), r8d = [rbp+0xA48] (bucket)
        private static readonly byte[] ArgsQF = { 0x4C, 0x89, 0xF9 };                                     // rcx = r15 (ctx)
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void QAllocFn(IntPtr manager, IntPtr ctx, int bucket);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void QFillFn(IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SlotFn(IntPtr manager, IntPtr zero, IntPtr item, int bucket);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FillFn(IntPtr item, IntPtr ctx);
        private static QAllocFn _qAlloc;
        private static QFillFn _qFill;
        private static SlotFn _slot;
        private static FillFn _fill;
        private static bool _qArmed, _noSlots;
        // Per render context, Q's state for the items Prep last built there: 0 built (Q may allocate), 1 allocated (Q may fill), 2 done.
        // Q writes only into items of state 0 / 1 whose context still holds the sea items Prep saw and whose material is ours: a Q
        // ahead of its view's Prep (the order 0x1A5FB0 -> 0xC3090 isn't proven) finds the last frame's set done, or another sea item.
        private static readonly ConcurrentDictionary<long, int> _q = new ConcurrentDictionary<long, int>();
        public static int QAllocated { get; private set; }
        public static int QFilled { get; private set; }
        public static int QSkipped { get; private set; }
        public static int QStale { get; private set; }
        public static int QUnserved { get; private set; }
        public static int QThread { get; private set; }
        private static string _qDump;

        /// <summary>A cave on cave P's pattern (volatile registers and xmm0-5 kept; rsp 16-aligned at both Q sites, which sit after a
        /// call): the argument moves, our hook, the moved instructions, back. Its two slots after it.</summary>
        private static void Cave(IntPtr at, byte[] args, IntPtr fn, byte[] moved, IntPtr back)
        {
            var b = new List<byte>();
            for (int i = 0; i < 54; i++) b.Add(CaveP[i]);                // the pushes, sub rsp 0x88, xmm0-5 saved
            b.AddRange(args);
            int call = b.Count;
            b.AddRange(new byte[] { 0xFF, 0x15, 0, 0, 0, 0 });            // call [fn]
            for (int i = 66; i < 120; i++) b.Add(CaveP[i]);              // xmm0-5 back, add rsp, the pops
            b.AddRange(moved);
            int jmp = b.Count;
            b.AddRange(new byte[] { 0xFF, 0x25, 0, 0, 0, 0 });            // jmp [back]
            while (b.Count % 8 != 0) b.Add(0xCC);
            int slot = b.Count;
            b.AddRange(BitConverter.GetBytes(fn.ToInt64()));
            b.AddRange(BitConverter.GetBytes(back.ToInt64()));
            byte[] code = b.ToArray();
            BitConverter.GetBytes(slot - (call + 6)).CopyTo(code, call + 2);
            BitConverter.GetBytes(slot + 8 - (jmp + 6)).CopyTo(code, jmp + 2);
            if (code.Length > 0xC0) throw new InvalidOperationException("cave Q too long");
            Marshal.Copy(code, 0, at, code.Length);
        }

        private sealed class Plane
        {
            public Mesh Shaded, Depth;      // kept: their native meshes back our items
            public IntPtr Frame;            // 64 bytes: s, f, u, origin
        }

        private static readonly List<Plane> _planes = new List<Plane>();
        // Per render context: the sea's two items at the build (ours are drawn only beside those: the items are the per-frame pool's) and ours.
        private static readonly ConcurrentDictionary<long, (IntPtr SeaShaded, IntPtr SeaDepth, IntPtr[] Shaded, IntPtr[] Depth)> _items =
            new ConcurrentDictionary<long, (IntPtr, IntPtr, IntPtr[], IntPtr[])>();
        private static readonly List<Material> _held = new List<Material>();   // the wrapped scene materials: never finalized (that would release the scene's)
        private static Material _shadedMaterial, _depthMaterial;
        private static IntPtr _image, _scene, _params, _block;
        private static bool _armed, _failed;
        // river_water_native_test: "nodepth" (no depth-only items of ours), "dump" (our first shaded item beside the sea's, once),
        // "stencil" (our items get the sea's stencil reference bit, see Item).
        private static bool _noDepth, _dumpWanted, _stencil, _buffers;
        private static int _statsState;   // "stats": 1 wanted, 2 queries issued, 3 read
        private static IntPtr _qSea, _qOurs;
        private static bool _statsDepth;   // "dstats": the same statistics around the depth pass's draws instead
        private static string _stats;
        private static bool _statesWanted, _greater, _seadup, _seamesh, _quadWanted, _depthPrep;
        private static string _quad;   // "states": the D3D state bound after each of the four draws, once
        private static readonly string[] _stateText = new string[4];   // sea shaded, ours shaded, sea depth, ours depth
        private static string _states;
        private static string _dump;
        private static float[] _probe;
        private static IntPtr _frame0, _mesh0;
        private const int SceneLevel = 0x4314, DumpBytes = 0x320, SceneSeaMesh = 0x650;

        private static float Float(IntPtr at) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(at)), 0);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr BaseFn(IntPtr link);
        private const int BaseRva = 0x71520;

        /// <summary>A mesh's geometry fields as 0x320CD0 reads them: +0xFD (bit 0x20: it is its own base), +0x1B0 the base link, +0x118
        /// its render data(?), +0x1FC its triangle count; and the base's (0x71520 on +0x1B0, as the builder resolves it).</summary>
        private static string MeshData(IntPtr mesh)
        {
            byte fd = Marshal.ReadByte(mesh + 0xFD);
            IntPtr link = Marshal.ReadIntPtr(mesh + 0x1B0);
            string s = $"; fd {fd:x} +1b0 {link.ToInt64():x} +118 {Marshal.ReadIntPtr(mesh + 0x118).ToInt64():x} +1fc {Marshal.ReadInt32(mesh + 0x1FC)} +258 {Marshal.ReadIntPtr(mesh + 0x258).ToInt64():x}";
            if ((fd & 0x20) == 0 && link != IntPtr.Zero)
            {
                IntPtr b = Fn<BaseFn>(BaseRva)(link);
                if (b != IntPtr.Zero)
                    s += $"; base {b.ToInt64():x} +118 {Marshal.ReadIntPtr(b + 0x118).ToInt64():x} +1fc {Marshal.ReadInt32(b + 0x1FC)}";
            }
            return s;
        }
        private static PrepFn _prep;
        private static DrawFn _shadedHook, _depthHook, _draw;
        private static PoolFn _pool;
        private static MatFn _matKind;
        private static MeshPrepFn _meshPrep;
        private static AllocFn _alloc;
        private static CtorFn _cacheCtor;
        private static ItemFn _item;
        private static ShadersFn _shaders;
        private static SortFn _sortA, _sortB;
        private static BindFn _bind;
        private static SetTextureFn _setTexture;

        public static int Built { get; private set; }
        public static int Rejected { get; private set; }
        public static int DrawnShaded { get; private set; }
        public static int DrawnDepth { get; private set; }
        public static int PrepThread { get; private set; }
        public static int RenderThread { get; private set; }

        /// <summary>A plane of the native water look: size m square at (x, y, z), flags removed from the scene's material copies.
        /// The first one arms the sites. Main thread, once the world has loaded.</summary>
        public static string Add(Scene scene, float x, float y, float z, float size, IList<string> removed)
        {
            IntPtr sp = TerrainLod.ScenePointer(scene);
            if (sp == IntPtr.Zero) return "no scene pointer";
            if (_failed) return "failed earlier";
            if (_shadedMaterial == null)
            {
                IntPtr ms = Marshal.ReadIntPtr(sp + SceneMaterial), md = Marshal.ReadIntPtr(sp + SceneDepthMaterial);
                if (ms == IntPtr.Zero || md == IntPtr.Zero) return "the scene has no water material (water_exists off?)";
                _shadedMaterial = Copy(ms, removed, out string a);
                _depthMaterial = Copy(md, removed, out string b);
                Log.Info($"native river water: scene water material copies, shaded {a}, depth {b}");
            }
            Mesh plane = Mesh.GetFromResource("editor_plane_high");
            if (plane == null) return "no editor_plane_high";
            var p = new Plane { Shaded = plane.CreateCopy(), Depth = plane.CreateCopy(), Frame = Marshal.AllocHGlobal(64) };
            p.Shaded.SetMaterial(_shadedMaterial);
            p.Depth.SetMaterial(_depthMaterial);
            // "flip" (perf's stats load: our triangles pass the clipper whole, 8450 in and out, and no pixel shader runs): the frame's
            // up axis mirrored, which reverses the triangles' winding and moves nothing of a flat plane. Our item draws with the sea's
            // rasterizer state, and editor_plane_high may face the other way from the sea's grid: culled as back faces from above.
            float up = (BattleSettings.RiverWaterNativeTest ?? "").Contains("flip") ? -1f : 1f;
            float[] frame = { size, 0, 0, 0, 0, size, 0, 0, 0, 0, up, 0, x, y, z, 1 };
            Marshal.Copy(frame, 0, p.Frame, 16);
            lock (_planes) _planes.Add(p);
            if (_probe == null)
            {
                string test = BattleSettings.RiverWaterNativeTest ?? "";
                _noDepth = test.Contains("nodepth");
                _dumpWanted = test.Contains("dump");
                _stencil = test.Contains("stencil");
                _buffers = test.Contains("buffers");
                _statsState = test.Contains("stats") ? 1 : 0;
                _statsDepth = test.Contains("dstats");
                _statesWanted = test.Contains("states");
                _greater = test.Contains("greater");
                _seadup = test.Contains("seadup");
                _seamesh = test.Contains("seamesh");
                _depthPrep = test.Contains("depthprep");
                _noSlots = test.Contains("noslots");
                _quadWanted = test.Contains("quad");
                _probe = new[] { x, y, z, size };
                _frame0 = p.Frame;
                _mesh0 = (IntPtr)(long)(ulong)p.Shaded.Pointer;
                if (test.Length > 0) Log.Info($"native river water: test {test} (no depth items {_noDepth}, dump {_dumpWanted}, stencil {_stencil}, buffers {_buffers}, stats {_statsState == 1}, up axis {up}, states {_statesWanted}, greater {_greater}, seadup {_seadup}, seamesh {_seamesh}, depth prep {_depthPrep})");
                TaleWorlds.Library.Vec3 bmin = plane.GetBoundingBoxMin(), bmax = plane.GetBoundingBoxMax();
                Log.Info($"native river water: editor_plane_high's box ({bmin.x:F2},{bmin.y:F2},{bmin.z:F2})..({bmax.x:F2},{bmax.y:F2},{bmax.z:F2}), {plane.GetFaceCount()} faces");
            }
            _scene = sp;
            if (!_armed && !Arm()) return "sites not armed";
            return $"meshes {((IntPtr)(long)(ulong)p.Shaded.Pointer).ToInt64():x} / {((IntPtr)(long)(ulong)p.Depth.Pointer).ToInt64():x}";
        }

        private static Material Copy(IntPtr native, IList<string> removed, out string flags)
        {
            ConstructorInfo ctor = typeof(Material).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(UIntPtr) }, null);
            var m = (Material)ctor.Invoke(new object[] { (UIntPtr)(ulong)native.ToInt64() });
            _held.Add(m);
            ulong before = m.GetShaderFlags();
            Material copy = m.CreateCopy();
            foreach (string f in removed) copy.RemoveMaterialShaderFlag(f);
            flags = $"{m.Name}: {before:x} -> {copy.GetShaderFlags():x}";
            return copy;
        }

        private static bool Arm()
        {
            try
            {
                IntPtr image = EngineMap.Image;
                string why = null;
                if (!EngineMap.Known || !EngineMap.All(out why, SiteP, BackP, SiteR1, SiteR2, DrawRva, PoolRva, MatKindRva, MeshPrepRva, AllocRva,
                        HeapGlobal, CacheCtorRva, ItemRva, ShadersRva, SortARva, SortBRva, BindRva, SetTextureRva, DeviceGlobal)
                    || !EngineMap.Check(SiteP, NativeP) || !CallsDraw(SiteR1) || !CallsDraw(SiteR2))
                {
                    _failed = true;
                    Log.Info("native river water: not armed, " + (!EngineMap.Known ? EngineMap.Status : why ?? "unexpected bytes at the sites"));
                    return false;
                }
                _origR1 = Read(EngineMap.At(SiteR1), NativeR1.Length);   // (each build's own call bytes, for the disarm)
                _origR2 = Read(EngineMap.At(SiteR2), NativeR2.Length);
                _image = image;
                _block = OcclusionLeakPatch.AllocNear(image, BlockSize);
                if (_block == IntPtr.Zero)
                {
                    _failed = true;
                    Log.Info("native river water: no memory near the engine");
                    return false;
                }
                _pool = Fn<PoolFn>(PoolRva);
                _matKind = Fn<MatFn>(MatKindRva);
                _meshPrep = Fn<MeshPrepFn>(MeshPrepRva);
                _alloc = Fn<AllocFn>(AllocRva);
                _cacheCtor = Fn<CtorFn>(CacheCtorRva);
                _item = Fn<ItemFn>(ItemRva);
                _shaders = Fn<ShadersFn>(ShadersRva);
                _sortA = Fn<SortFn>(SortARva);
                _sortB = Fn<SortFn>(SortBRva);
                _bind = Fn<BindFn>(BindRva);
                _setTexture = Fn<SetTextureFn>(SetTextureRva);
                _draw = Fn<DrawFn>(DrawRva);
                // The parameter block 0x1A65F3..0x1A6665 fills before each item (rsp+0x40..+0xC8, r13 = 0).
                _params = Marshal.AllocHGlobal(0x88);
                for (int i = 0; i < 0x88; i++) Marshal.WriteByte(_params + i, 0);
                Marshal.WriteInt32(_params + 0x08, -1);
                Marshal.WriteInt16(_params + 0x0C, unchecked((short)0xFF00));
                Marshal.WriteInt64(_params + 0x18, -1);
                Marshal.WriteInt32(_params + 0x20, -1);
                Marshal.WriteByte(_params + 0x24, 0xFF);
                Marshal.WriteInt32(_params + 0x28, -1);
                Marshal.WriteInt16(_params + 0x3C, 0x400);
                _prep = Prep;
                _shadedHook = DrawShaded;
                _depthHook = DrawDepth;
                Marshal.Copy(CaveP, 0, _block, CaveP.Length);
                Marshal.WriteIntPtr(_block + SlotBuilder, Marshal.GetFunctionPointerForDelegate(_prep));
                Marshal.WriteIntPtr(_block + SlotBack, EngineMap.At(BackP));
                Stub(_block + StubShaded, Marshal.GetFunctionPointerForDelegate(_shadedHook));
                Stub(_block + StubDepth, Marshal.GetFunctionPointerForDelegate(_depthHook));
                FlushInstructionCache(GetCurrentProcess(), _block, (UIntPtr)BlockSize);
                Write(EngineMap.At(SiteR1), Rel32(0xE8, EngineMap.At(SiteR1), _block + StubShaded));
                Write(EngineMap.At(SiteR2), Rel32(0xE8, EngineMap.At(SiteR2), _block + StubDepth));
                var jmp = new byte[NativeP.Length];
                Rel32(0xE9, EngineMap.At(SiteP), _block).CopyTo(jmp, 0);
                jmp[5] = 0x90;
                jmp[6] = 0x90;
                Write(EngineMap.At(SiteP), jmp);
                _armed = true;
                Log.Info("code patch: native river water armed (item build 0x1A6932, shaded draw 0xCC5C4, depth draw 0xCC15F)");
                if (_noSlots)
                    Log.Info("native river water: site Q left out (noslots): our items keep the pool's stale constant slots");
                else if (!EngineMap.All(out _, SiteQA, BackQA, SiteQF, BackQF, SlotRva, FillRva) || !EngineMap.Check(SiteQA, NativeQA) || !EngineMap.Check(SiteQF, NativeQF))
                    Log.Info("native river water: site Q not armed, unexpected bytes at 0xC3738 / 0xC4090");
                else
                {
                    _slot = Fn<SlotFn>(SlotRva);
                    _fill = Fn<FillFn>(FillRva);
                    _qAlloc = QAlloc;
                    _qFill = QFill;
                    Cave(_block + CaveQA, ArgsQA, Marshal.GetFunctionPointerForDelegate(_qAlloc), NativeQA, EngineMap.At(BackQA));
                    Cave(_block + CaveQF, ArgsQF, Marshal.GetFunctionPointerForDelegate(_qFill), NativeQF, EngineMap.At(BackQF));
                    FlushInstructionCache(GetCurrentProcess(), _block, (UIntPtr)BlockSize);
                    var ja = new byte[NativeQA.Length];
                    Rel32(0xE9, EngineMap.At(SiteQA), _block + CaveQA).CopyTo(ja, 0);
                    for (int i = 5; i < ja.Length; i++) ja[i] = 0x90;
                    var jf = new byte[NativeQF.Length];
                    Rel32(0xE9, EngineMap.At(SiteQF), _block + CaveQF).CopyTo(jf, 0);
                    for (int i = 5; i < jf.Length; i++) jf[i] = 0x90;
                    Write(EngineMap.At(SiteQF), jf);   // the fill first: with no allocation yet it finds nothing to do
                    Write(EngineMap.At(SiteQA), ja);
                    _qArmed = true;
                    Log.Info("code patch: native river water site Q armed (our constant slots: allocation 0xC3738, fill 0xC4090)");
                }
                return true;
            }
            catch (Exception e)
            {
                _failed = true;
                Log.Info($"native river water failed to arm: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>Site P, scene render prep (a worker or the main thread): our items for this render context, as the sea's are made.</summary>
        private static void Prep(IntPtr scene, IntPtr ctx)
        {
            try
            {
                _items.TryRemove(ctx.ToInt64(), out _);
                // A set Prep built that Q never reached (state 0: another branch of 0xC3090, or no constants pass for the view).
                if (_q.TryRemove(ctx.ToInt64(), out int was) && was == 0) QUnserved++;
                if (scene != _scene || Marshal.ReadByte(ctx + CtxProbeView) != 0) return;
                PrepThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                Sync(Marshal.ReadIntPtr(scene + SceneMaterial), (IntPtr)(long)(ulong)_shadedMaterial.Pointer);
                Sync(Marshal.ReadIntPtr(scene + SceneDepthMaterial), (IntPtr)(long)(ulong)_depthMaterial.Pointer);
                IntPtr seaMaterial = Marshal.ReadIntPtr(scene + SceneMaterial);
                Plane[] planes;
                lock (_planes) planes = _planes.ToArray();
                var shaded = new List<IntPtr>(planes.Length);
                var depth = new List<IntPtr>(planes.Length);
                // "seamesh" (perf's seadup load: no flood, but the sea item's frame edited at draw time may never reach the GPU, its
                // per-item constants being filled before the draw): our item path with the sea's own mesh (scene+0x650: its projected
                // grid, its material) and our plane's frame, so the grid draws at the plane's height (get_column(g_world, 3).z) over
                // the whole view. A flood: our item path works and editor_plane_high is what fails; none: our item path does.
                // The depth item takes the sea's depth clone (scene+0x658, depth_only_internal), as native builds its pair: perf's quad
                // load showed ours, from +0x650, carrying the shaded item's shader block (+0x88), flags (+0x90), sort words (+0x1F8,
                // +0x200, +0x208) and stencil words (+0x300, +0x308) into the depth pass, where it ran the shaded shader.
                IntPtr seaMesh = _seamesh ? Marshal.ReadIntPtr(scene + SceneSeaMesh) : IntPtr.Zero;
                IntPtr seaDepthMesh = _seamesh ? Marshal.ReadIntPtr(scene + SceneSeaMesh + 8) : IntPtr.Zero;
                foreach (Plane p in planes)
                {
                    IntPtr ms = seaMesh != IntPtr.Zero ? seaMesh : (IntPtr)(long)(ulong)p.Shaded.Pointer;
                    IntPtr md = seaDepthMesh != IntPtr.Zero ? seaDepthMesh : (IntPtr)(long)(ulong)p.Depth.Pointer;
                    IntPtr s = Item(ctx, ms, p.Frame, seaMaterial, false);
                    if (s != IntPtr.Zero) shaded.Add(s);
                    IntPtr d = _noDepth ? IntPtr.Zero : Item(ctx, md, p.Frame, seaMaterial, true);
                    if (d != IntPtr.Zero) depth.Add(d);
                }
                _items[ctx.ToInt64()] = (Marshal.ReadIntPtr(ctx + CtxSeaShaded), Marshal.ReadIntPtr(ctx + CtxSeaDepth), shaded.ToArray(), depth.ToArray());
                if (_qArmed) _q[ctx.ToInt64()] = 0;   // a fresh set for Q
            }
            catch (Exception e)
            {
                Disarm($"prep: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Site QA (0xC3090 branch A, after the sea's two allocations): our items of this context's fresh set get their constant
        /// slots in the sea's bucket. Nothing is written unless the set is fresh (state 0), the context still holds the sea items its
        /// Prep saw, and every item's material (+0x280, the mesh's at the build) is one of ours or the sea's own.</summary>
        private static void QAlloc(IntPtr manager, IntPtr ctx, int bucket)
        {
            try
            {
                if (!_qArmed) return;
                long key = ctx.ToInt64();
                if (!_items.TryGetValue(key, out var e) || !_q.TryGetValue(key, out int st) || st != 0)
                {
                    QSkipped++;
                    return;
                }
                _q[key] = 2;   // whatever happens below, this set gets no second try
                if (Marshal.ReadIntPtr(ctx + CtxSeaShaded) != e.SeaShaded || Marshal.ReadIntPtr(ctx + CtxSeaDepth) != e.SeaDepth || !Ours(e.Shaded) || !Ours(e.Depth))
                {
                    QStale++;
                    return;
                }
                QThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                string before = _qDump == null && e.Shaded.Length > 0 ? Words(e.Shaded[0]) : null;
                foreach (IntPtr it in e.Shaded) _slot(manager, IntPtr.Zero, it, bucket);
                foreach (IntPtr it in e.Depth) _slot(manager, IntPtr.Zero, it, bucket);
                QAllocated += e.Shaded.Length + e.Depth.Length;
                _q[key] = 1;
                if (before != null) _qDump = $"slots of our first shaded item, bucket {bucket}: before {before}; allocated {Words(e.Shaded[0])}; sea's {Words(e.SeaShaded)}";
            }
            catch (Exception ex)
            {
                Disarm($"slots: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Site QF (0xC4090, after the sea's two fills): the items QA allocated in this pass filled (0x31EF90), their origin
        /// first given back the camera (ctx+0x158..+0x160), as 0xC3FC3..0xC4078 do for the sea's: 0x320CD0 built it camera-relative.</summary>
        private static void QFill(IntPtr ctx)
        {
            try
            {
                if (!_qArmed) return;
                long key = ctx.ToInt64();
                if (!_q.TryGetValue(key, out int st) || st != 1 || !_items.TryGetValue(key, out var e)) return;
                _q[key] = 2;
                float cx = Float(ctx + CtxCamera), cy = Float(ctx + CtxCamera + 4), cz = Float(ctx + CtxCamera + 8);
                foreach (IntPtr it in e.Shaded) Give(it, ctx, cx, cy, cz);
                foreach (IntPtr it in e.Depth) Give(it, ctx, cx, cy, cz);
                QFilled += e.Shaded.Length + e.Depth.Length;
                string d = _qDump;
                if (d != null && !d.Contains("filled") && e.Shaded.Length > 0)
                    _qDump = d + $"; filled {Words(e.Shaded[0])}, origin ({Float(e.Shaded[0] + ItemOrigin):F1}, {Float(e.Shaded[0] + ItemOrigin + 4):F1}, {Float(e.Shaded[0] + ItemOrigin + 8):F2}); camera ({cx:F1}, {cy:F1}, {cz:F1})";
            }
            catch (Exception ex)
            {
                Disarm($"slot fill: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void Give(IntPtr item, IntPtr ctx, float cx, float cy, float cz)
        {
            WriteFloat(item + ItemOrigin, Float(item + ItemOrigin) + cx);
            WriteFloat(item + ItemOrigin + 4, Float(item + ItemOrigin + 4) + cy);
            WriteFloat(item + ItemOrigin + 8, Float(item + ItemOrigin + 8) + cz);
            _fill(item, ctx);
        }

        /// <summary>Every item's material is one of our two copies or the sea's own (seamesh): the items are still ours.</summary>
        private static bool Ours(IntPtr[] items)
        {
            Material ms = _shadedMaterial, md = _depthMaterial;   // (Clear may drop them while a frame is in flight)
            if (ms == null || md == null) return false;
            IntPtr a = (IntPtr)(long)(ulong)ms.Pointer, b = (IntPtr)(long)(ulong)md.Pointer;
            IntPtr c = _scene != IntPtr.Zero ? Marshal.ReadIntPtr(_scene + SceneMaterial) : IntPtr.Zero;
            IntPtr d = _scene != IntPtr.Zero ? Marshal.ReadIntPtr(_scene + SceneDepthMaterial) : IntPtr.Zero;
            foreach (IntPtr it in items)
            {
                IntPtr m = Marshal.ReadIntPtr(it + ItemMaterial);
                if (m == IntPtr.Zero || (m != a && m != b && m != c && m != d)) return false;
            }
            return true;
        }

        private static string Words(IntPtr item) =>
            $"+214 {Marshal.ReadInt32(item + 0x214):x} +218 {Marshal.ReadInt32(item + 0x218):x} +288 {Marshal.ReadIntPtr(item + 0x288).ToInt64():x} +290 {Marshal.ReadIntPtr(item + 0x290).ToInt64():x}";

        private static void WriteFloat(IntPtr at, float v) => Marshal.WriteInt32(at, BitConverter.ToInt32(BitConverter.GetBytes(v), 0));

        /// <summary>The sea material's per-frame texture slots onto our copy, only where they differ (as 0x1A639A..0x1A65CB do).</summary>
        private static void Sync(IntPtr sea, IntPtr ours)
        {
            if (sea == IntPtr.Zero || ours == IntPtr.Zero) return;
            foreach (int slot in SyncedSlots)
            {
                IntPtr t = Marshal.ReadIntPtr(sea + MaterialSlots + slot * 8);
                if (t != IntPtr.Zero && Marshal.ReadIntPtr(ours + MaterialSlots + slot * 8) != t) _setTexture(ours, slot, t);
            }
        }

        /// <summary>One item, 0x1A6671..0x1A683B with our mesh: none when its shaders aren't ready yet.</summary>
        private static IntPtr Item(IntPtr ctx, IntPtr mesh, IntPtr frame, IntPtr seaMaterial, bool depth)
        {
            IntPtr item = _pool(IntPtr.Zero);
            // Native's depth item (0x1A6844..0x1A6932, mesh scene+0x658) skips the material kind, the mesh prep (0x65970) and the
            // shaded material's +0x290/+0x2A0 params: only the cache, the build, 0x88000 and the shader resolve. Ours ran all three
            // on its depth mesh, and perf's quad (r5d_Y, seamesh) showed our depth item on the sea's SHADED program (+0x1C0, +0x228)
            // and the shaded word at +0x220 (0x50 where the sea's depth item has 0x21). Test "depthprep" runs them again, as before.
            if (!depth || _depthPrep)
            {
                IntPtr mat = Marshal.ReadIntPtr(mesh + MeshMaterial);
                byte kind = Marshal.ReadByte(mat + MaterialKind);
                if (kind == 9)
                {
                    kind = _matKind(mat);
                    Marshal.WriteByte(mat + MaterialKind, kind);
                }
                if (_meshPrep(mesh, mesh + 0x1E8, kind, 1) == 0) Marshal.WriteByte(mesh + MeshFlags, (byte)(Marshal.ReadByte(mesh + MeshFlags) & 0xF7));
                for (int i = 0; i < 16; i += 8)
                {
                    Marshal.WriteInt64(mesh + MeshParamA + i, Marshal.ReadInt64(seaMaterial + MaterialParamA + i));
                    Marshal.WriteInt64(mesh + MeshParamB + i, Marshal.ReadInt64(seaMaterial + MaterialParamB + i));
                }
            }
            if (Marshal.ReadByte(mesh + MeshCacheMade) == 0)
            {
                Marshal.WriteIntPtr(mesh + MeshCache, _cacheCtor(_alloc(Marshal.ReadIntPtr(EngineMap.At(HeapGlobal)), 0xC0, 8, 9)));
                Marshal.WriteByte(mesh + MeshCacheMade, 1);
            }
            _item(item, ctx, mesh, frame, _params);
            // The item's state bytes (0x31E930, inside the build) are the only render state where the sea's item and ours differ
            // (dump v3): +0x97, the depth-stencil state's stencil reference (0x2C6E10 passes it to OMSetDepthStencilState unless
            // +0x99 picks +0x98), is 0x20 on the sea's and 0 on ours. 0x31EB46 sets that bit only for an item with flag 2, the sea's
            // per-frame grid (0x32171D), so a later pass keyed on stencil 0x20 would skip our pixels. The draw doesn't rebuild it.
            if (_stencil) Marshal.WriteByte(item + 0x97, (byte)(Marshal.ReadByte(item + 0x97) | 0x20));
            if (depth) Marshal.WriteInt32(item + ItemFlags, Marshal.ReadInt32(item + ItemFlags) | 0x88000);
            int mask = Marshal.ReadInt32(item + ItemMask);
            Marshal.WriteInt32(item + ItemMask, mask & Marshal.ReadInt32(ctx + CtxMask));
            IntPtr cache = Marshal.ReadIntPtr(mesh + MeshCache);
            if (_shaders(cache, ctx, item, IntPtr.Zero, Marshal.ReadIntPtr(mesh + MeshMaterial), cache, 0) != 0)
            {
                Marshal.WriteInt32(item + ItemMask, mask);
                Rejected++;
                return IntPtr.Zero;
            }
            if ((Marshal.ReadInt32(item + ItemFlags) & 0x10000) != 0) _sortA(IntPtr.Zero, item, ctx);
            else _sortB(IntPtr.Zero, item, ctx);
            Built++;
            return item;
        }

        /// <summary>Site R1, render thread: the sea, then ours with its refraction, depth, wake foam and pass settings (0xCC50E..0xCC5B4).</summary>
        private static void DrawShaded(IntPtr view, IntPtr sea, IntPtr ctx)
        {
            IntPtr d3d = IntPtr.Zero;
            bool query = false;
            if (!_statsDepth && (_statsState == 1 || _statsState == 2))
            {
                try
                {
                    d3d = Marshal.ReadIntPtr(Marshal.ReadIntPtr(Marshal.ReadIntPtr(EngineMap.At(DeviceGlobal)) + DeviceContext) + D3DContext);
                    if (_statsState == 2) PollStats(d3d);
                    query = _statsState == 1 && _items.TryGetValue(ctx.ToInt64(), out var it0) && it0.SeaShaded == sea && it0.Shaded.Length > 0 && MakeQueries(d3d);
                }
                catch (Exception e)
                {
                    _statsState = 3;
                    _stats = $"stats failed: {e.GetType().Name}: {e.Message}";
                }
            }
            if (query) Call<CtxQueryFn>(d3d, CtxBegin)(d3d, _qSea);
            _draw(view, sea, ctx);
            if (query) Call<CtxQueryFn>(d3d, CtxEnd)(d3d, _qSea);
            if (_seadup) SeaAgain(view, sea, ctx);
            bool states = _statesWanted && _stateText[0] == null && _items.TryGetValue(ctx.ToInt64(), out var it1) && it1.SeaShaded == sea && it1.Shaded.Length > 0;
            if (states) _stateText[0] = States();
            try
            {
                if (!_items.TryGetValue(ctx.ToInt64(), out var items) || items.SeaShaded != sea) return;
                RenderThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                IntPtr device = Marshal.ReadIntPtr(Marshal.ReadIntPtr(EngineMap.At(DeviceGlobal)) + DeviceContext);
                if (query) Call<CtxQueryFn>(d3d, CtxBegin)(d3d, _qOurs);
                foreach (IntPtr item in items.Shaded)
                {
                    foreach (int o in new[] { 0x48, 0x50, 0x58 }) Marshal.WriteIntPtr(item + o, Marshal.ReadIntPtr(sea + o));
                    Marshal.WriteByte(item + 0x90, Marshal.ReadByte(sea + 0x90));
                    Marshal.WriteInt16(item + 0x91, Marshal.ReadInt16(sea + 0x91));
                    foreach (int o in new[] { 0xA0, 0xA4, 0xC4 }) Marshal.WriteInt32(item + o, Marshal.ReadInt32(sea + o));
                    // "greater" (perf's states load: the shaded pass tests depth EQUAL, no write; the depth pass GREATER, reverse-Z, and
                    // writes; cull none, stencil never rejects): our shaded item takes the depth pass's depth-stencil bytes (+0x90..+0x96,
                    // the index 0x2C6E10 looks the state up by) from the sea's depth item this frame, so it tests GREATER against the
                    // scene and writes. With nodepth (no depth item of ours to meet itself), water here means depth-equal is the gate.
                    if (_greater && items.SeaDepth != IntPtr.Zero)
                        for (int o = 0x90; o <= 0x96; o++) Marshal.WriteByte(item + o, Marshal.ReadByte(items.SeaDepth + o));
                    _bind(device, 0xE, Marshal.ReadIntPtr(ctx + CtxSdfAtlas), 0x12, -1);
                    _draw(view, item, ctx);
                    DrawnShaded++;
                    if (states && _stateText[1] == null) _stateText[1] = (_greater ? "[the depth pass's bytes copied in] " : "") + States();
                    if (_quadWanted && items.Depth.Length > 0)
                    {
                        _quadWanted = false;
                        System.Threading.Interlocked.Exchange(ref _quad, Quad(sea, item, items.SeaDepth, items.Depth[0]));
                    }
                    if (_dumpWanted)
                    {
                        _dumpWanted = false;
                        System.Threading.Interlocked.Exchange(ref _dump, Dump(sea, item, _mesh0));
                    }
                }
                if (query)
                {
                    Call<CtxQueryFn>(d3d, CtxEnd)(d3d, _qOurs);
                    _statsState = 2;
                }
            }
            catch (Exception e)
            {
                Disarm($"shaded draw: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>Site R2, render thread: the sea's depth item, then ours with its hull atlas (t14) and pass settings (0xCC107..0xCC14D).</summary>
        /// <summary>"seadup" (perf's greater load: our shaded item with the depth pass's GREATER test still ran no pixel): the sea's own
        /// item drawn a second time in its pass with its frame's height (+0x100, absolute in the item: the dumps) set to our plane's and
        /// put back, in the depth pass and the shaded pass alike, so depth-equal meets the sea's own depth. Its projected grid takes only
        /// that height (get_column(g_world, 3).z), so if the sea's path draws at 128.4 the valley floods to the horizon; if it does not,
        /// the fault is in the pass, not in our item.</summary>
        private static void SeaAgain(IntPtr view, IntPtr sea, IntPtr ctx)
        {
            try
            {
                if (_probe == null || !_items.TryGetValue(ctx.ToInt64(), out var items) || (items.SeaShaded != sea && items.SeaDepth != sea)) return;
                int z0 = Marshal.ReadInt32(sea + 0x100);
                Marshal.WriteInt32(sea + 0x100, BitConverter.ToInt32(BitConverter.GetBytes(_probe[2]), 0));
                try { _draw(view, sea, ctx); }
                finally { Marshal.WriteInt32(sea + 0x100, z0); }
                SeaDrawnAgain++;
            }
            catch (Exception e)
            {
                Disarm($"sea again: {e.GetType().Name}: {e.Message}");
            }
        }

        public static int SeaDrawnAgain { get; private set; }

        private static void DrawDepth(IntPtr view, IntPtr sea, IntPtr ctx)
        {
            // "dstats" (perf's seamesh load: our item from the sea's own mesh, every state the sea's, tessellated, 9272 triangles out of
            // the clipper, and still no pixel in the shaded pass, which tests depth EQUAL against what the depth pass wrote): one frame's
            // statistics around the sea's depth draw and around ours, so the line says whether our depth item writes any pixel at all.
            IntPtr d3d = IntPtr.Zero;
            bool query = false;
            if (_statsDepth && (_statsState == 1 || _statsState == 2))
            {
                try
                {
                    d3d = Marshal.ReadIntPtr(Marshal.ReadIntPtr(Marshal.ReadIntPtr(EngineMap.At(DeviceGlobal)) + DeviceContext) + D3DContext);
                    if (_statsState == 2) PollStats(d3d);
                    query = _statsState == 1 && _items.TryGetValue(ctx.ToInt64(), out var it0) && it0.SeaDepth == sea && it0.Depth.Length > 0 && MakeQueries(d3d);
                }
                catch (Exception e)
                {
                    _statsState = 3;
                    _stats = $"stats failed: {e.GetType().Name}: {e.Message}";
                }
            }
            if (query) Call<CtxQueryFn>(d3d, CtxBegin)(d3d, _qSea);
            _draw(view, sea, ctx);
            if (query) Call<CtxQueryFn>(d3d, CtxEnd)(d3d, _qSea);
            if (_seadup) SeaAgain(view, sea, ctx);
            try
            {
                if (!_items.TryGetValue(ctx.ToInt64(), out var items) || items.SeaDepth != sea) return;
                if (query) Call<CtxQueryFn>(d3d, CtxBegin)(d3d, _qOurs);
                bool states = _statesWanted && _stateText[2] == null && items.Depth.Length > 0;
                if (states) _stateText[2] = States();
                IntPtr device = Marshal.ReadIntPtr(Marshal.ReadIntPtr(EngineMap.At(DeviceGlobal)) + DeviceContext);
                foreach (IntPtr item in items.Depth)
                {
                    Marshal.WriteIntPtr(item + 0x70, Marshal.ReadIntPtr(sea + 0x70));
                    Marshal.WriteByte(item + 0x92, Marshal.ReadByte(sea + 0x92));
                    Marshal.WriteInt32(item + 0xA0, Marshal.ReadInt32(sea + 0xA0));
                    _bind(device, 0xE, Marshal.ReadIntPtr(ctx + CtxSdfAtlas), 0x12, -1);
                    _draw(view, item, ctx);
                    DrawnDepth++;
                    if (states && _stateText[3] == null) _stateText[3] = States();
                }
                if (query)
                {
                    Call<CtxQueryFn>(d3d, CtxEnd)(d3d, _qOurs);
                    _statsState = 2;
                }
                if (_statesWanted && _stateText[0] != null && _stateText[1] != null && (items.Depth.Length == 0 || (_stateText[2] != null && _stateText[3] != null)))
                {
                    // (with nodepth there is no depth item of ours: the line goes once the shaded pair is read; perf's greater load had none)
                    _statesWanted = false;
                    System.Threading.Interlocked.Exchange(ref _states, $"D3D state after each draw: sea shaded {_stateText[0]} | ours shaded {_stateText[1]} | sea depth {_stateText[2] ?? "-"} | ours depth {_stateText[3] ?? "-"}");
                }
            }
            catch (Exception e)
            {
                Disarm($"depth draw: {e.GetType().Name}: {e.Message}");
            }
        }

        // "stats" (perf's dump v4: our item's vertex and index buffers are real, the same 4-stream layout, sizes and bind flags as the
        // sea's; state, shader and buffers all match and still nothing shows): one frame's D3D11 pipeline statistics around the sea's
        // shaded draw and around ours, so the line says where our draw stops -- input assembly, vertex, hull / domain (the material
        // draws 3-point patches: +0x9F = 6), clipping, or pixels. ID3D11DeviceContext (device wrapper +0x8420, the one 0xD44E0 draws
        // on): GetDevice +0x18, Begin +0xD8, End +0xE0, GetData +0xE8, GetType +0x380 (only an immediate context is read back);
        // ID3D11Device::CreateQuery +0xC0 (D3D11_QUERY_PIPELINE_STATISTICS = 4). Read without flushing on later frames.
        private const int D3DContext = 0x8420, CtxGetDevice = 0x18, CtxBegin = 0xD8, CtxEnd = 0xE0, CtxGetData = 0xE8, CtxGetType = 0x380, DevCreateQuery = 0xC0;
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void CtxQueryFn(IntPtr ctx, IntPtr query);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CtxGetDataFn(IntPtr ctx, IntPtr query, IntPtr data, int size, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CtxTypeFn(IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void CtxDeviceFn(IntPtr ctx, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int DevQueryFn(IntPtr device, IntPtr desc, out IntPtr query);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint ReleaseFn(IntPtr unknown);

        private static T Call<T>(IntPtr com, int offset) => Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com) + offset));

        private static bool MakeQueries(IntPtr d3d)
        {
            if (d3d == IntPtr.Zero) return false;
            if (Call<CtxTypeFn>(d3d, CtxGetType)(d3d) != 0)
            {
                _statsState = 3;
                _stats = "stats: the draw's context is deferred; its query data is not read here";
                return false;
            }
            Call<CtxDeviceFn>(d3d, CtxGetDevice)(d3d, out IntPtr dev);
            IntPtr desc = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.WriteInt32(desc, 4);
                Marshal.WriteInt32(desc + 4, 0);
                int a = Call<DevQueryFn>(dev, DevCreateQuery)(dev, desc, out _qSea);
                int b = Call<DevQueryFn>(dev, DevCreateQuery)(dev, desc, out _qOurs);
                if (a < 0 || b < 0 || _qSea == IntPtr.Zero || _qOurs == IntPtr.Zero)
                {
                    _statsState = 3;
                    _stats = $"stats: CreateQuery failed ({a:x}, {b:x})";
                    return false;
                }
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(desc);
                Call<ReleaseFn>(dev, 0x10)(dev);   // GetDevice added a reference
            }
        }

        private static void PollStats(IntPtr d3d)
        {
            IntPtr a = Marshal.AllocHGlobal(88), b = Marshal.AllocHGlobal(88);
            try
            {
                var get = Call<CtxGetDataFn>(d3d, CtxGetData);
                if (get(d3d, _qSea, a, 88, 1) != 0 || get(d3d, _qOurs, b, 88, 1) != 0) return;   // S_FALSE: not ready yet
                string[] names = { "IA vertices", "IA primitives", "VS", "GS", "GS primitives", "clipper in", "clipper out", "PS", "HS", "DS", "CS" };
                string Row(IntPtr p) => string.Join(", ", new[] { 0, 1, 2, 8, 9, 5, 6, 7 }.Select(k => $"{names[k]} {Marshal.ReadInt64(p + 8 * k)}"));
                _stats = $"pipeline statistics, one frame{(_statsDepth ? ", the depth pass" : "")}: sea {Row(a)} | ours {Row(b)}";
                _statsState = 3;
                Call<ReleaseFn>(_qSea, 0x10)(_qSea);
                Call<ReleaseFn>(_qOurs, 0x10)(_qOurs);
                _qSea = _qOurs = IntPtr.Zero;
            }
            finally
            {
                Marshal.FreeHGlobal(a);
                Marshal.FreeHGlobal(b);
            }
        }

        // "states" (perf's flip load: mirrored, our 8450 triangles still pass the clipper whole and no pixel shader runs, so not the
        // winding): what the context holds right after each draw (the sea's and ours, in the shaded and the depth pass): the depth-
        // stencil state's desc (a depth-equal test against the depth pass would pass none of ours unless our depth item wrote the
        // very same depth), the rasterizer's, the first viewport and scissor, the render targets and depth view bound, and whether a
        // pixel / hull / domain shader is bound. ID3D11DeviceContext: PSGetShader +0x250, OMGetRenderTargets +0x2C8, OMGetDepthStencilState
        // +0x2E0, RSGetState +0x2F0, RSGetViewports +0x2F8, RSGetScissorRects +0x300, HSGetShader +0x310, DSGetShader +0x330; each
        // state's GetDesc +0x38; every interface a getter returns is released.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetDssFn(IntPtr ctx, out IntPtr state, out int stencilRef);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetOneFn(IntPtr ctx, out IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetShaderFn(IntPtr ctx, out IntPtr shader, IntPtr classes, IntPtr count);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetRectsFn(IntPtr ctx, ref int count, IntPtr rects);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void GetTargetsFn(IntPtr ctx, int count, IntPtr views, out IntPtr depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void DescFn(IntPtr state, IntPtr desc);

        private static void Release(IntPtr unknown)
        {
            if (unknown != IntPtr.Zero) Call<ReleaseFn>(unknown, 0x10)(unknown);
        }

        private static string States()
        {
            try
            {
                IntPtr d3d = Marshal.ReadIntPtr(Marshal.ReadIntPtr(Marshal.ReadIntPtr(EngineMap.At(DeviceGlobal)) + DeviceContext) + D3DContext);
                IntPtr buf = Marshal.AllocHGlobal(256);
                try
                {
                    var sb = new StringBuilder();
                    Call<GetDssFn>(d3d, 0x2E0)(d3d, out IntPtr dss, out int sref);
                    if (dss == IntPtr.Zero) sb.Append("depth-stencil default");
                    else
                    {
                        Call<DescFn>(dss, 0x38)(dss, buf);
                        sb.Append($"depth enable {Marshal.ReadInt32(buf)} write {Marshal.ReadInt32(buf + 4)} func {Marshal.ReadInt32(buf + 8)} stencil {Marshal.ReadInt32(buf + 12)} " +
                                  $"read {Marshal.ReadByte(buf + 16):x} write {Marshal.ReadByte(buf + 17):x} front {Marshal.ReadInt32(buf + 20)}/{Marshal.ReadInt32(buf + 24)}/{Marshal.ReadInt32(buf + 28)}/{Marshal.ReadInt32(buf + 32)} ref {sref:x}");
                        Release(dss);
                    }
                    Call<GetOneFn>(d3d, 0x2F0)(d3d, out IntPtr rs);
                    if (rs == IntPtr.Zero) sb.Append("; rasterizer default");
                    else
                    {
                        Call<DescFn>(rs, 0x38)(rs, buf);
                        sb.Append($"; fill {Marshal.ReadInt32(buf)} cull {Marshal.ReadInt32(buf + 4)} ccw {Marshal.ReadInt32(buf + 8)} bias {Marshal.ReadInt32(buf + 12)} " +
                                  $"depth clip {Marshal.ReadInt32(buf + 24)} scissor {Marshal.ReadInt32(buf + 28)}");
                        Release(rs);
                    }
                    int n = 1;
                    Call<GetRectsFn>(d3d, 0x2F8)(d3d, ref n, buf);
                    sb.Append(n > 0 ? $"; viewport {Float(buf):F0},{Float(buf + 4):F0} {Float(buf + 8):F0}x{Float(buf + 12):F0} z {Float(buf + 16):G3}..{Float(buf + 20):G3}" : "; no viewport");
                    n = 1;
                    Call<GetRectsFn>(d3d, 0x300)(d3d, ref n, buf);
                    sb.Append(n > 0 ? $"; scissor {Marshal.ReadInt32(buf)},{Marshal.ReadInt32(buf + 4)}..{Marshal.ReadInt32(buf + 8)},{Marshal.ReadInt32(buf + 12)}" : "; no scissor");
                    Call<GetTargetsFn>(d3d, 0x2C8)(d3d, 8, buf, out IntPtr dsv);
                    int rts = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        IntPtr v = Marshal.ReadIntPtr(buf + 8 * k);
                        if (v != IntPtr.Zero) { rts++; Release(v); }
                    }
                    sb.Append($"; targets {rts}, depth view {(dsv != IntPtr.Zero ? "yes" : "none")}");
                    Release(dsv);
                    foreach (var (name, at) in new[] { ("PS", 0x250), ("HS", 0x310), ("DS", 0x330) })
                    {
                        Call<GetShaderFn>(d3d, at)(d3d, out IntPtr sh, IntPtr.Zero, IntPtr.Zero);
                        sb.Append($", {name} {(sh != IntPtr.Zero ? "bound" : "none")}");
                        Release(sh);
                    }
                    return sb.ToString();
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            catch (Exception e)
            {
                return $"unreadable ({e.GetType().Name}: {e.Message})";
            }
        }

        /// <summary>"quad" (perf's dstats load: our depth item tessellates 117665 domain points where our shaded item, from the same mesh
        /// and frame, has 41172, while the sea's are equal in both passes, so depth-equal never meets): the four items of one frame -- the
        /// sea's shaded and depth items and ours -- word by word over the item (0..0x338), only where ours differs from the sea's in the
        /// same pass, each as hex and as two floats. The hooks copy different fields from the sea in the two passes (shaded +0x48 /
        /// +0x50 / +0x58 / +0x90..0x92 / +0xA0 / +0xA4 / +0xC4, depth +0x70 / +0x92 / +0xA0), so a pass's constants may differ.</summary>
        private static string Quad(IntPtr seaS, IntPtr oursS, IntPtr seaD, IntPtr oursD)
        {
            var sb = new StringBuilder("four items, words where ours differs from the sea's in the same pass (sea shaded / ours shaded | sea depth / ours depth):");
            string F2(long v) => $"{BitConverter.ToSingle(BitConverter.GetBytes((int)(v & 0xFFFFFFFF)), 0):G4},{BitConverter.ToSingle(BitConverter.GetBytes((int)(v >> 32)), 0):G4}";
            for (int o = 0; o < 0x338; o += 8)
            {
                long a = Marshal.ReadInt64(seaS + o), b = Marshal.ReadInt64(oursS + o), c = Marshal.ReadInt64(seaD + o), d = Marshal.ReadInt64(oursD + o);
                if (a == b && c == d) continue;
                sb.Append($" +{o:x}: {a:x} / {b:x} | {c:x} / {d:x} [{F2(a)} / {F2(b)} | {F2(c)} / {F2(d)}]");
            }
            return sb.ToString();
        }

        /// <summary>The four items line ("quad"), once; null before it and after.</summary>
        public static string TakeQuad() => System.Threading.Interlocked.Exchange(ref _quad, null);

        /// <summary>The D3D state line ("states"), once all four draws have been read; null before it and after.</summary>
        public static string TakeStates() => System.Threading.Interlocked.Exchange(ref _states, null);

        /// <summary>The pipeline statistics line ("stats"), once it is read; null before it and after.</summary>
        public static string TakeStats() => System.Threading.Interlocked.Exchange(ref _stats, null);

        /// <summary>The dump the render thread made (river_water_native_test=dump), once; null before it and after.</summary>
        public static string TakeDump() => System.Threading.Interlocked.Exchange(ref _dump, null);

        /// <summary>The sea's shaded item and ours after their draws: flags, mask, the first 0x100 bytes as words, and where the plane's
        /// x, y, z, size, the sea's level and a pointer to our frame sit in each (a frame copied in, or kept by pointer).</summary>
        private static string Dump(IntPtr sea, IntPtr ours, IntPtr mesh)
        {
            float level = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(_scene + SceneLevel)), 0);
            var sb = new StringBuilder($"sea level {level:F2}");
            foreach (var (name, item) in new[] { ("sea", sea), ("ours", ours) })
            {
                sb.Append($" | {name} {item.ToInt64():x}: flags {Marshal.ReadInt32(item + ItemFlags):x}, mask {Marshal.ReadInt32(item + ItemMask):x}; numbers at");
                for (int o = 0; o < DumpBytes; o += 4)
                {
                    float v = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(item + o)), 0);
                    foreach (float want in new[] { _probe[0], _probe[1], _probe[2], _probe[3], level })
                    {
                        if (want != 0f && Math.Abs(v - want) <= 1e-4f * Math.Abs(want))
                        {
                            sb.Append($" +{o:x}={v:F2}");
                            break;
                        }
                    }
                    if (o % 8 == 0 && Marshal.ReadIntPtr(item + o) == _frame0) sb.Append($" +{o:x}=&frame");
                }
                sb.Append("; words");
                for (int o = 0; o < 0x100; o += 8) sb.Append($" {Marshal.ReadInt64(item + o):x}");
                // 0x320CD0 copies the frame to +0xC8..+0x107 and the mesh's +0x160..+0x19F to +0x108..+0x147 (its world box? +0x138 is made
                // camera-relative with the origin), both less the camera's position (ctx+0x158) for a material whose +0x1E2 is 0.
                sb.Append("; floats +c8..+148");
                for (int o = 0xC8; o < 0x148; o += 4) sb.Append($" {Float(item + o):G5}");
                // The static path's geometry (0x321A2A..0x321A92): +0x2EC the triangle count the draw (0xD44E0) multiplies by 3, from the
                // mesh's base +0x1FC; +0x1B8 the mesh's +0x118 (its render data?); +0x2B0 / +0x2B8 from the material's kind table.
                sb.Append($"; geometry +1b8 {Marshal.ReadIntPtr(item + 0x1B8).ToInt64():x} +2ec {Marshal.ReadInt32(item + 0x2EC)} " +
                          $"+2b0 {Marshal.ReadIntPtr(item + 0x2B0).ToInt64():x} +2b8 {Marshal.ReadIntPtr(item + 0x2B8).ToInt64():x} +300..+310 " +
                          $"{Marshal.ReadInt32(item + 0x300)} {Marshal.ReadInt32(item + 0x304)} {Marshal.ReadInt32(item + 0x308)} {Marshal.ReadInt32(item + 0x30C)}");
                if (_buffers) sb.Append(Buffers(item));
            }
            sb.Append($" | our mesh {mesh.ToInt64():x} +160..+1a0");
            for (int o = 0x160; o < 0x1A0; o += 4) sb.Append($" {Float(mesh + o):G5}");
            sb.Append(MeshData(mesh));
            IntPtr seaMesh = Marshal.ReadIntPtr(_scene + SceneSeaMesh);
            if (seaMesh != IntPtr.Zero)
            {
                sb.Append($" | sea mesh {seaMesh.ToInt64():x} +160..+1a0");
                for (int o = 0x160; o < 0x1A0; o += 4) sb.Append($" {Float(seaMesh + o):G5}");
                sb.Append(MeshData(seaMesh));
            }
            return sb.ToString();
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void BufferDescFn(IntPtr buffer, IntPtr desc);

        /// <summary>The buffers the draw binds (dump v4; perf's stencil run: our item drawn with the sea's state, and with -none the sea's
        /// shader too, yet nothing). Vertices (0xD490D, 0x2C7BE0): w = [item+0x2B0]+0x18; for layout kind +0xC1 other than 0xA / 0xB
        /// IASetVertexBuffers takes w+0x18C streams, buffers w+0x1A0, strides w+0x260, offsets w+0x220. Indices (0xD493A..0xD499A):
        /// b = [item+0x2B8]+0x18, its D3D buffer [[b+0x18]+0x10], R32 when b+4 bit 0 (else R16), b+8 the start (in indices). Each D3D
        /// buffer's ByteWidth and BindFlags from ID3D11Buffer::GetDesc (vtable +0x50): an empty or never-uploaded copy shows here.</summary>
        private static string Buffers(IntPtr item)
        {
            var sb = new StringBuilder($"; layout {Marshal.ReadByte(item + 0xC1)}");
            IntPtr desc = Marshal.AllocHGlobal(24);
            try
            {
                string Desc(IntPtr buf)
                {
                    if (buf == IntPtr.Zero) return "null";
                    IntPtr vt = Marshal.ReadIntPtr(buf);
                    Marshal.GetDelegateForFunctionPointer<BufferDescFn>(Marshal.ReadIntPtr(vt + 0x50))(buf, desc);
                    return $"{buf.ToInt64():x} {Marshal.ReadInt32(desc)} B bind {Marshal.ReadInt32(desc + 8):x}";
                }
                IntPtr vs = Marshal.ReadIntPtr(item + 0x2B0);
                IntPtr w = vs == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(vs + 0x18);
                if (w == IntPtr.Zero) sb.Append(", vertex set none");
                else
                {
                    int n = Marshal.ReadInt32(w + 0x18C);
                    sb.Append($", vertex set {w.ToInt64():x} streams {n}");
                    for (int k = 0; k < Math.Min(n, 4); k++)
                        sb.Append($" [{Desc(Marshal.ReadIntPtr(w + 0x1A0 + 8 * k))} stride {Marshal.ReadInt32(w + 0x260 + 4 * k)} offset {Marshal.ReadInt32(w + 0x220 + 4 * k)}]");
                }
                IntPtr ix = Marshal.ReadIntPtr(item + 0x2B8);
                IntPtr b = ix == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(ix + 0x18);
                if (b == IntPtr.Zero) sb.Append(", index set none");
                else
                {
                    IntPtr res = Marshal.ReadIntPtr(b + 0x18);
                    sb.Append($", index set {b.ToInt64():x} {((Marshal.ReadByte(b + 4) & 1) != 0 ? "R32" : "R16")} start {Marshal.ReadInt32(b + 8)} " +
                              (res == IntPtr.Zero ? "resource none" : Desc(Marshal.ReadIntPtr(res + 0x10))));
                }
            }
            catch (Exception e)
            {
                sb.Append($", buffers unreadable ({e.GetType().Name})");
            }
            finally
            {
                Marshal.FreeHGlobal(desc);
            }
            return sb.ToString();
        }

        /// <summary>A failure: the sites back to native; the sea draws as before.</summary>
        private static void Disarm(string why)
        {
            if (!_armed) return;
            _armed = false;
            _failed = true;
            try
            {
                if (_qArmed)
                {
                    _qArmed = false;
                    Write(EngineMap.At(SiteQA), NativeQA);
                    Write(EngineMap.At(SiteQF), NativeQF);
                }
                Write(EngineMap.At(SiteP), NativeP);
                if (_origR1 != null) Write(EngineMap.At(SiteR1), _origR1);
                if (_origR2 != null) Write(EngineMap.At(SiteR2), _origR2);
            }
            catch { }
            Log.Info($"native river water: disarmed after a failure ({why})");
        }

        /// <summary>The mission ends: no more items (the scene goes; its pointer may come back for another).</summary>
        public static void Clear()
        {
            lock (_planes) _planes.Clear();
            _scene = IntPtr.Zero;
            _items.Clear();
            _q.Clear();
            _shadedMaterial = _depthMaterial = null;   // the next world copies its own scene's
            _probe = null;
            _dumpWanted = _noDepth = _stencil = _buffers = false;
            _statsState = 0;
        }

        public static string Status => $"items built {Built}, shader rejects {Rejected}, drawn shaded {DrawnShaded}, depth {DrawnDepth}, sea drawn again {SeaDrawnAgain}; prep thread {PrepThread}, render thread {RenderThread}"
            + (_qArmed ? $"; slots: allocated {QAllocated}, filled {QFilled}, skipped {QSkipped} (no fresh set), stale {QStale}, sets Q never reached {QUnserved}, Q thread {QThread}" : "");

        public static string TakeSlots() => System.Threading.Interlocked.Exchange(ref _qDump, null);

        private static T Fn<T>(int rva) => Marshal.GetDelegateForFunctionPointer<T>(EngineMap.Must(rva));

        private static byte[] _origR1, _origR2;

        /// <summary>Sites R1 / R2: a call rel32 to the draw (0xD44E0 canon). Its bytes differ by build (the rel32), so the check is the
        /// decoded target against the draw's mapped RVA.</summary>
        private static bool CallsDraw(int site)
        {
            IntPtr at = EngineMap.At(site);
            if (at == IntPtr.Zero || Marshal.ReadByte(at) != 0xE8) return false;
            long target = (long)at + 5 + Marshal.ReadInt32(at + 1);
            return target == (long)EngineMap.Image + EngineMap.Rva(DrawRva);
        }

        private static byte[] Read(IntPtr at, int n)
        {
            var b = new byte[n];
            Marshal.Copy(at, b, 0, n);
            return b;
        }

        private static void Stub(IntPtr at, IntPtr target)
        {
            Marshal.Copy(new byte[] { 0xFF, 0x25, 0x00, 0x00, 0x00, 0x00 }, 0, at, 6);   // jmp [rip+0]
            Marshal.WriteIntPtr(at + 6, target);
        }

        private static byte[] Rel32(byte op, IntPtr from, IntPtr to)
        {
            var b = new byte[5];
            b[0] = op;
            BitConverter.GetBytes(checked((int)(to.ToInt64() - (from.ToInt64() + 5)))).CopyTo(b, 1);
            return b;
        }

        private static void Write(IntPtr at, byte[] code)
        {
            VirtualProtect(at, (UIntPtr)code.Length, 0x40, out uint old);
            Marshal.Copy(code, 0, at, code.Length);
            VirtualProtect(at, (UIntPtr)code.Length, old, out _);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)code.Length);
        }

        private static bool Same(IntPtr at, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                if (Marshal.ReadByte(at + i) != bytes[i]) return false;
            }
            return true;
        }
    }
}
