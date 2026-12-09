using System;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Changes one terrain node's resolution (heightmap level) while the game runs: the engine's own editor commit paths
    /// rebuild its GPU height and normal textures at the new size, and its physics heightfield is rebuilt from the new
    /// heights. Static RE of TaleWorlds.Native.dll (stamp 0x6ac88eb2): tools/re/terrain_node_notes.md, sections 1-6.
    /// Main thread only (the engine allocator is thread-local; texture uploads and PhysX changes are not locked).
    /// </summary>
    internal static class TerrainLod
    {
        [DllImport("kernel32")]
        private static extern IntPtr GetModuleHandle(string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr AllocFn(IntPtr heap, UIntPtr size, byte tag);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FreeFn(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CommitHeightsFn(IntPtr ppTerrain);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CommitNormalsFn(IntPtr ctx);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void FillPhysicsFn(IntPtr node, IntPtr scene, IntPtr rec);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void BuildHeightfieldFn(IntPtr node, IntPtr scene, IntPtr rec, int x, int y);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DetachBodiesFn(IntPtr rec);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr CastToVoidFn(IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ScalarDtorFn(IntPtr self, uint flags);

        /// <summary>rglPhysx_physics_engine_heightfield's vtable (RTTI) and its slot 0, the scalar deleting destructor.</summary>
        private const int HeightfieldVtable = 0xb069b0, HeightfieldDtor = 0x362010;
        private const int RecordSize = 0x78;
        private static IntPtr _base;
        private static AllocFn _alloc;
        private static FreeFn _free;
        private static CommitHeightsFn _commitHeights;
        private static CommitNormalsFn _commitNormals;
        private static FillPhysicsFn _fillPhysics;
        private static BuildHeightfieldFn _buildHeightfield;
        private static DetachBodiesFn _detachBodies;
        private static CastToVoidFn _castToVoid;
        private static ScalarDtorFn _heightfieldDtor;

        public static bool Ready => Init();

        private static bool Init()
        {
            if (_alloc != null) return true;
            _base = EngineMap.Image;
            if (_base == IntPtr.Zero || !EngineMap.Known) return false;
            if (!EngineMap.All(out string why, 0x715fe0, 0x73b0c0, 0x431240, 0x41a5a0, 0x418e00, 0x4196e0, 0x41aee0, 0x9dc530, HeightfieldDtor, HeightfieldVtable,
                               0xda22d0, 0xda9df0))
            {
                Log.Info("terrain lod: off, " + why);
                return false;
            }
            T Fn<T>(int rva) => Marshal.GetDelegateForFunctionPointer<T>(EngineMap.At(rva));
            _alloc = Fn<AllocFn>(0x715fe0);
            _free = Fn<FreeFn>(0x73b0c0);
            _commitHeights = Fn<CommitHeightsFn>(0x431240);
            _commitNormals = Fn<CommitNormalsFn>(0x41a5a0);
            _fillPhysics = Fn<FillPhysicsFn>(0x418e00);
            _buildHeightfield = Fn<BuildHeightfieldFn>(0x4196e0);
            _detachBodies = Fn<DetachBodiesFn>(0x41aee0);
            _castToVoid = Fn<CastToVoidFn>(0x9dc530);   // (the import thunk of vcruntime's __RTCastToVoid)
            _heightfieldDtor = Fn<ScalarDtorFn>(HeightfieldDtor);
            return true;
        }

        public static IntPtr ScenePointer(Scene scene)
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            for (Type t = typeof(Scene); t != null; t = t.BaseType)
            {
                object v = t.GetProperty("Pointer", all)?.GetValue(scene) ?? t.GetField("Pointer", all)?.GetValue(scene);
                if (v != null) return (IntPtr)(long)(ulong)(UIntPtr)v;
            }
            return IntPtr.Zero;
        }

        /// <summary>The rglTerrain_node* for node (x, y): the terrain's hash map (key x*1000+y, 0x18-byte entries).</summary>
        public static IntPtr FindNode(IntPtr scene, int x, int y)
        {
            IntPtr terrain = Marshal.ReadIntPtr(scene + 0x994f0);
            if (terrain == IntPtr.Zero) return IntPtr.Zero;
            IntPtr buckets = Marshal.ReadIntPtr(terrain + 0x40);
            uint count = (uint)Marshal.ReadInt32(terrain + 0x48);
            if (buckets == IntPtr.Zero || count == 0) return IntPtr.Zero;
            long key = x * 1000 + y;
            ulong b = (ulong)key % count;
            IntPtr end = Marshal.ReadIntPtr(buckets + (int)(count * 8));
            for (IntPtr e = Marshal.ReadIntPtr(buckets + (int)(b * 8)); e != IntPtr.Zero && e != end; e = Marshal.ReadIntPtr(e + 0x10))
            {
                if (Marshal.ReadInt32(e) == x && Marshal.ReadInt32(e + 4) == y) return Marshal.ReadIntPtr(e + 8);
            }
            return IntPtr.Zero;
        }

        /// <summary>The physics record of node (x, y): scene+0x2bf0 grid, column array at +0x40, 0x78-byte records.</summary>
        public static IntPtr Record(IntPtr scene, int x, int y)
        {
            IntPtr grid = Marshal.ReadIntPtr(scene + 0x2bf0);
            IntPtr cols = Marshal.ReadIntPtr(grid + 0x40);
            return Marshal.ReadIntPtr(cols + x * 8) + y * 0x78;
        }

        /// <summary>Node (x, y)'s physics heights (V*V floats, the layout SetNode takes) read straight from its physics
        /// record (Scene.GetTerrainHeightData crashes on ZGR6 terrain).</summary>
        public static float[] Heights(Scene scene, int x, int y)
        {
            IntPtr rec = Record(ScenePointer(scene), x, y);
            int v = Marshal.ReadInt32(rec + 0xc);
            IntPtr h = Marshal.ReadIntPtr(rec);
            var a = new float[v * v];
            if (h != IntPtr.Zero) Marshal.Copy(h, a, 0, a.Length);
            return a;
        }

        private static float F(IntPtr a) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(a)), 0);

        /// <summary>Diagnostics: the terrain's global range, the node's level/V, its height image size and the physics
        /// record's level, V, quad length and min/max.</summary>
        public static string Describe(Scene scene, int x, int y)
        {
            IntPtr sp = ScenePointer(scene);
            IntPtr terrain = Marshal.ReadIntPtr(sp + 0x994f0);
            IntPtr node = FindNode(sp, x, y);
            IntPtr rec = Record(sp, x, y);
            IntPtr img = node == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(node + 0x828);
            string imgs = img == IntPtr.Zero ? "none" : $"{(ushort)Marshal.ReadInt16(img + 0x5c)}x{(ushort)Marshal.ReadInt16(img + 0x5e)} fmt {Marshal.ReadInt32(img + 0x54)}";
            return $"terrain range {F(terrain + 0x154):F2}..{F(terrain + 0x158):F2} (+0x154 raw {Marshal.ReadInt32(terrain + 0x154):X8}); " +
                   $"node level {Level(node)} V {Vertices(node)} image {imgs}; " +
                   $"record level {Marshal.ReadInt32(rec + 8)} V {Marshal.ReadInt32(rec + 0xc)} quad {F(rec + 0x10):F3} min {F(rec + 0x14):F2} max {F(rec + 0x18):F2} " +
                   $"hf1 {Marshal.ReadIntPtr(rec + 0x58).ToInt64():X} hf2 {Marshal.ReadIntPtr(rec + 0x60).ToInt64():X}";
        }

        /// <summary>Node (x, y)'s heights sampled with height queries, V*V, h[r*V + k] at (x0 + r*quad, y0 + k*quad) when
        /// rowsAreX (else rows along y). After loading, the engine keeps no CPU height copy (+0x828 image freed, physics
        /// record array empty): queries (from the collision heightfield) are the only way to read heights back.</summary>
        public static float[] HeightsByQuery(Scene scene, int x, int y, int v, bool rowsAreX)
        {
            scene.GetTerrainData(out TaleWorlds.Library.Vec2i _, out float ns, out int _, out int _);
            float quad = ns / (v - 1);
            var a = new float[v * v];
            for (int r = 0; r < v; r++)
            {
                for (int k = 0; k < v; k++)
                {
                    float px = x * ns + (rowsAreX ? r : k) * quad, py = y * ns + (rowsAreX ? k : r) * quad;
                    a[r * v + k] = scene.GetTerrainHeight(new TaleWorlds.Library.Vec2(Math.Min(px, x * ns + ns - 0.01f), Math.Min(py, y * ns + ns - 0.01f)), false);
                }
            }
            return a;
        }

        /// <summary>For shots: the level drawn (+0x20) over the node's own (+0x28), for the camera's node, its eight neighbours, and the node sharing its slot in the engine's y*16+x arrays.</summary>
        public static string LevelCensus(Scene scene, float cameraX, float cameraY)
        {
            scene.GetTerrainData(out TaleWorlds.Library.Vec2i dims, out float size, out int _, out int _);
            IntPtr sp = ScenePointer(scene);
            int cx = (int)(cameraX / size), cy = (int)(cameraY / size);
            string At(int x, int y)
            {
                IntPtr n = x < 0 || y < 0 || x >= dims.X || y >= dims.Y ? IntPtr.Zero : FindNode(sp, x, y);
                return n == IntPtr.Zero ? "-" : $"{Marshal.ReadInt32(n + 0x20)}/{Level(n)}";
            }
            var rows = new System.Text.StringBuilder();
            for (int y = cy + 1; y >= cy - 1; y--) rows.Append(' ').Append(At(cx - 1, y)).Append(' ').Append(At(cx, y)).Append(' ').Append(At(cx + 1, y)).Append(y > cy - 1 ? " |" : "");
            int ax = cx >= 16 ? cx - 16 : cx + 16, ay = cx >= 16 ? cy + 1 : cy - 1;
            return $"node ({cx},{cy}) drawn/own, rows north to south:{rows}; slot sharer ({ax},{ay}) {At(ax, ay)}";
        }

        public static int Level(IntPtr node) => Marshal.ReadInt32(node + 0x28);

        /// <summary>15a's probe: the draw level the LOD pass / balance last wrote (+0x20), the draw scale it wrote (+0x3A0) and the
        /// right one, 2^(10 - level) * [[node+0x10]+0x28].</summary>
        public static (int Level, float Scale, float Want) DrawScale(IntPtr node)
        {
            int level = Marshal.ReadInt32(node + 0x20);
            IntPtr parent = Marshal.ReadIntPtr(node + 0x10);
            float want = parent == IntPtr.Zero ? float.NaN : (float)Math.Pow(2.0, 10 - level) * F(parent + 0x28);
            return (level, F(node + 0x3A0), want);
        }

        public static int Vertices(IntPtr node) => Marshal.ReadInt32(node + 0x70);

        /// <summary>The engine's "default" physics material (material manager *(image+0xda22d0), +0x28).</summary>
        public static long DefaultMaterial()
        {
            Init();
            return Marshal.ReadInt64(Marshal.ReadIntPtr(EngineMap.At(0xda22d0)) + 0x28);
        }

        /// <summary>Node (x, y)'s per-vertex physics materials (V*V engine material pointers, the +0x890 layout) rebuilt
        /// from what the engine keeps after load: the physics record's palette (rec+0x38, 8-byte entries) and its
        /// one-byte palette index per vertex (rec+0x20). Unset (0xff) or out-of-range entries get the default material.
        /// (+0x890 itself is freed at the end of loading.) Must be read before the record is rebuilt.</summary>
        public static long[] Materials(Scene scene, int x, int y)
        {
            IntPtr rec = Record(ScenePointer(scene), x, y);
            int v = Marshal.ReadInt32(rec + 0xc);
            IntPtr idx = Marshal.ReadIntPtr(rec + 0x20);
            IntPtr pal = Marshal.ReadIntPtr(rec + 0x38), palEnd = Marshal.ReadIntPtr(rec + 0x40);
            int count = pal == IntPtr.Zero ? 0 : (int)((palEnd.ToInt64() - pal.ToInt64()) / 8);
            long def = DefaultMaterial();
            var m = new long[v * v];
            var raw = new byte[v * v];
            if (idx != IntPtr.Zero) Marshal.Copy(idx, raw, 0, raw.Length);
            for (int i = 0; i < m.Length; i++)
            {
                int k = idx == IntPtr.Zero ? 0xff : raw[i];
                m[i] = k < count ? Marshal.ReadInt64(pal + k * 8) : def;
            }
            return m;
        }

        /// <summary>The physics heightfield's height scale (*(float*)(*(scene+0x588)+0x3c0)): samples are int16, so heights
        /// beyond +-32767 * scale wrap.</summary>
        public static float HeightScale(Scene scene) => F(Marshal.ReadIntPtr(ScenePointer(scene) + 0x588) + 0x3c0);

        /// <summary>
        /// Gives node (x, y) the given level with these heights (V*V floats, V = 2^level + 1, the layout
        /// Scene.GetTerrainHeightData returns) and per-vertex physics materials (V*V pointers). Heights must lie within
        /// the terrain's global min/max (the u16 quantisation range). Returns per-stage milliseconds, or an error.
        /// </summary>
        public static string SetNode(Scene scene, int x, int y, int level, float[] heights, long[] materials)
        {
            if (!Init()) return "TerrainLod: wrong engine build";
            IntPtr sp = ScenePointer(scene);
            IntPtr node = FindNode(sp, x, y);
            if (node == IntPtr.Zero) return $"TerrainLod: node {x},{y} not found";
            int v = (1 << level) + 1;
            if (heights.Length != v * v || materials.Length != v * v) return "TerrainLod: data size does not match level";
            Log.Info($"tswap stage: SetNode start node {node.ToInt64():X} level {Level(node)}");
            var w = System.Diagnostics.Stopwatch.StartNew();
            IntPtr terrain = Marshal.ReadIntPtr(sp + 0x994f0);
            IntPtr heap = Marshal.ReadIntPtr(EngineMap.At(0xda9df0));
            float nodeSize = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(terrain + 0x1c)), 0);
            float quad = nodeSize / (v - 1);
            // 1-2. Level, vertex count, new float heights (+0x888) and material pointers (+0x890) from the engine heap.
            Marshal.WriteInt32(node + 0x28, level);
            Marshal.WriteInt32(node + 0x70, v);
            Log.Info($"tswap stage: allocating {v * v * 4} bytes from heap {heap.ToInt64():X} via {(EngineMap.At(0x715fe0)).ToInt64():X}");
            IntPtr h = _alloc(heap, (UIntPtr)(v * v * 4), 0x23);
            Log.Info($"tswap stage: allocated {h.ToInt64():X}");
            Marshal.Copy(heights, 0, h, heights.Length);
            IntPtr m = _alloc(heap, (UIntPtr)(v * v * 8), 0x23);
            Marshal.Copy(materials, 0, m, materials.Length);
            DeferFree(Marshal.ReadIntPtr(node + 0x888));
            Marshal.WriteIntPtr(node + 0x888, h);
            DeferFree(Marshal.ReadIntPtr(node + 0x890));
            Marshal.WriteIntPtr(node + 0x890, m);
            Log.Info($"tswap stage: buffers in (+0x888 {h.ToInt64():X}, +0x890 {m.ToInt64():X}, heap {heap.ToInt64():X})");
            long tPrep = w.ElapsedMilliseconds;
            // 4. Height texture (+0x1c0) and CPU image (+0x828) rebuilt at the new size, then 5. the normal map.
            IntPtr pp = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(pp, terrain);
            CommitHeights(pp);
            Marshal.FreeHGlobal(pp);
            Log.Info("tswap stage: heights committed");
            // The CPU height image (+0x828, read by height queries) is filled here at once: the engine only fills it
            // (and the GPU texture) once the new texture is resident (state 2), a few frames later -- Pump() redoes that.
            FillHeightImage(terrain, node, v, heights);
            IntPtr tex = Marshal.ReadIntPtr(node + 0x1c0);
            int texState = tex == IntPtr.Zero ? -1 : Marshal.ReadInt32(tex + 0x388);
            long tHeights = w.ElapsedMilliseconds - tPrep;
            CommitNormals(node, v, quad);
            Log.Info("tswap stage: normals committed");
            long tNormals = w.ElapsedMilliseconds - tPrep - tHeights;
            // 7-9. Physics: the record's arrays freed (vfunc[4] reallocates them at the new size), heights copied from
            // +0x888 exactly (+0x828 hidden for the call), heightfields rebuilt.
            IntPtr rec = Record(sp, x, y);
            DeferFree(Marshal.ReadIntPtr(rec));
            Marshal.WriteIntPtr(rec, IntPtr.Zero);
            DeferFree(Marshal.ReadIntPtr(rec + 0x20));
            Marshal.WriteIntPtr(rec + 0x20, IntPtr.Zero);
            Log.Info($"tswap stage: physics record {rec.ToInt64():X} freed");
            IntPtr img = Marshal.ReadIntPtr(node + 0x828);
            Marshal.WriteIntPtr(node + 0x828, IntPtr.Zero);
            _fillPhysics(node, sp, rec);
            Marshal.WriteIntPtr(node + 0x828, img);
            Log.Info("tswap stage: physics filled");
            long tFill = w.ElapsedMilliseconds - tPrep - tHeights - tNormals;
            _buildHeightfield(node, sp, rec, x, y);
            Log.Info("tswap stage: heightfield rebuilt");
            long tField = w.ElapsedMilliseconds - tPrep - tHeights - tNormals - tFill;
            // 10. The float heights stay until the GPU upload has happened (Pump); then they go, and later commits
            // skip this node again.
            if (texState == 2) ReleaseFloats(node);
            else Pending.Add((node, terrain, v, quad, 0));
            return $"node {x},{y} -> level {level} ({v}x{v}): prep {tPrep} ms, heights {tHeights} ms (texture state {texState}), " +
                   $"normals {tNormals} ms, physics fill {tFill} ms, heightfield {tField} ms, total {w.ElapsedMilliseconds} ms";
        }

        /// <summary>A node swap spread over frames (Arch v2 part 2): <see cref="Step"/> once a frame until it returns true.
        /// Frame 1: level, buffers, height texture and CPU image (~10 ms at level 10); frame 2: normals; frame 3: physics --
        /// filled and its heightfield rebuilt at <c>PhysLevel</c> (one level coarser by default: ~4 ms instead of 15),
        /// with the node pointed at the coarser copy for those two calls only and put back in the same frame, so a render
        /// never sees it.</summary>
        public sealed class Swap
        {
            public Scene Scene;
            public int X, Y, Level, PhysLevel, Stage, TexState = -1, TexGate = -1;
            public float[] Heights, PhysHeights;
            public long[] Materials, PhysMaterials;
            public IntPtr Node, Terrain;
            public float Quad;
            public System.Diagnostics.Stopwatch Clock = new System.Diagnostics.Stopwatch();
            public double[] Ms = new double[5];
            /// <summary>Stage 0's engine-heap copies of the heights and materials (and the physics level's, when it differs),
            /// put into the node by stage 1.</summary>
            public IntPtr NewHeights, NewMaterials, NewPhysHeights, NewPhysMaterials;
            /// <summary>The CPU height image made on the prep worker (<see cref="QuantiseImage"/>) with the terrain range it
            /// was made for; stage 1 copies it in instead of quantising 16.8M samples at level 12.</summary>
            public short[] HeightImage;
            public float ImageMin, ImageMax;
            public double CommitMs, ImageMs;
            /// <summary>The copy of the node's physics record the fill and the build work in (terrain_ring_defer_heightfield),
            /// from stage 3 until the build has put it into the live record.</summary>
            public IntPtr Aside;
            public string Error;
            /// <summary>Recommit the node's normal map at the new vertex count. Off for the open world's nodes: their normal
            /// map is far smaller than the height grid (a normalmap_level of its own), and committing V x V normals into it
            /// wrote past the texture (Native+0x41AB79 on a frame-move worker, ring run 20261021_151846). The node keeps
            /// its normal map; the heights still change the shape.</summary>
            public bool Normals;
            public override string ToString() => Error ?? $"node {X},{Y} -> level {Level} (physics {PhysLevel}): {Ms[0]:F1} + {Ms[1]:F1} (commit {CommitMs:F1}, image {ImageMs:F1}; texture +0x388 {TexState}, +0x160 {TexGate}) + {Ms[2]:F1} + {Ms[3]:F1} + {Ms[4]:F1} ms over 5 frames";
        }

        public static Swap Begin(Scene scene, int x, int y, int level, float[] heights, long[] materials, int physLevel = -1, float[] physHeights = null, long[] physMaterials = null)
        {
            var s = new Swap { Scene = scene, X = x, Y = y, Level = level, Heights = heights, Materials = materials };
            s.PhysLevel = physLevel > 0 && physHeights != null && physMaterials != null ? physLevel : level;
            s.PhysHeights = s.PhysLevel == level ? heights : physHeights;
            s.PhysMaterials = s.PhysLevel == level ? materials : physMaterials;
            int v = (1 << level) + 1, vp = (1 << s.PhysLevel) + 1;
            if (!Init()) s.Error = "TerrainLod: wrong engine build";
            else if (heights.Length != v * v || materials.Length != v * v) s.Error = "TerrainLod: data size does not match level";
            else if (s.PhysHeights.Length != vp * vp || s.PhysMaterials.Length != vp * vp) s.Error = "TerrainLod: physics data size does not match its level";
            return s;
        }

        /// <summary>Runs the swap's next frame; true once it is done (or failed: <see cref="Swap.Error"/>).</summary>
        public static bool Step(Swap s)
        {
            if (s.Error != null) return true;
            s.Clock.Restart();
            IntPtr sp = ScenePointer(s.Scene);
            int v = (1 << s.Level) + 1;
            switch (s.Stage)
            {
                case 0:
                {
                    // The engine-heap copies first, on a frame of their own (nothing points at them yet): ~200 MB at level 12.
                    s.Node = FindNode(sp, s.X, s.Y);
                    if (s.Node == IntPtr.Zero) { s.Error = $"TerrainLod: node {s.X},{s.Y} not found"; return true; }
                    s.Terrain = Marshal.ReadIntPtr(sp + 0x994f0);
                    IntPtr heap = Marshal.ReadIntPtr(EngineMap.At(0xda9df0));
                    s.NewHeights = _alloc(heap, (UIntPtr)(v * v * 4), 0x23);
                    Marshal.Copy(s.Heights, 0, s.NewHeights, s.Heights.Length);
                    s.NewMaterials = _alloc(heap, (UIntPtr)(v * v * 8), 0x23);
                    Marshal.Copy(s.Materials, 0, s.NewMaterials, s.Materials.Length);
                    if (s.PhysLevel != s.Level)
                    {
                        int vp0 = (1 << s.PhysLevel) + 1;
                        s.NewPhysHeights = _alloc(heap, (UIntPtr)(vp0 * vp0 * 4), 0x23);
                        Marshal.Copy(s.PhysHeights, 0, s.NewPhysHeights, s.PhysHeights.Length);
                        s.NewPhysMaterials = _alloc(heap, (UIntPtr)(vp0 * vp0 * 8), 0x23);
                        Marshal.Copy(s.PhysMaterials, 0, s.NewPhysMaterials, s.PhysMaterials.Length);
                    }
                    break;
                }
                case 1:
                {
                    // The node takes its new level and buffers, the height texture is committed and the CPU height image
                    // filled -- in one frame, so no height query ever reads an image of the wrong size.
                    float nodeSize = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(s.Terrain + 0x1c)), 0);
                    s.Quad = nodeSize / (v - 1);
                    // A node still waiting for its last upload is done with first (its floats are about to be replaced).
                    for (int i = Pending.Count - 1; i >= 0; i--) if (Pending[i].Node == s.Node) Pending.RemoveAt(i);
                    Marshal.WriteInt32(s.Node + 0x28, s.Level);
                    Marshal.WriteInt32(s.Node + 0x70, v);
                    if (s.Level > 10) LodScale(s.Node, s.Level);
                    DeferFree(Marshal.ReadIntPtr(s.Node + 0x888));
                    Marshal.WriteIntPtr(s.Node + 0x888, s.NewHeights);
                    DeferFree(Marshal.ReadIntPtr(s.Node + 0x890));
                    Marshal.WriteIntPtr(s.Node + 0x890, s.NewMaterials);
                    IntPtr pp = Marshal.AllocHGlobal(IntPtr.Size);
                    Marshal.WriteIntPtr(pp, s.Terrain);
                    s.CommitMs = CommitOne(pp, s.Node);
                    Marshal.FreeHGlobal(pp);
                    double c1 = s.Clock.Elapsed.TotalMilliseconds;
                    FillHeightImage(s.Terrain, s.Node, v, s.Heights, s);
                    s.ImageMs = s.Clock.Elapsed.TotalMilliseconds - c1;
                    IntPtr tex = Marshal.ReadIntPtr(s.Node + 0x1c0);
                    s.TexState = tex == IntPtr.Zero ? -1 : Marshal.ReadInt32(tex + 0x388);
                    s.TexGate = tex == IntPtr.Zero ? -1 : Marshal.ReadInt32(tex + 0x160);
                    if (s.TexState != 2) KeepResident(tex);
                    break;
                }
                case 2:
                    if (s.Normals) CommitNormals(s.Node, v, s.Quad);
                    break;
                case 3:
                {
                    int vp = (1 << s.PhysLevel) + 1;
                    IntPtr rec = Record(sp, s.X, s.Y), target = rec;
                    if (BattleSettings.TerrainRingDeferHeightfield && AsideOk(sp)) target = s.Aside = AsideCopy(rec);
                    else
                    {
                        DeferFree(Marshal.ReadIntPtr(rec));
                        Marshal.WriteIntPtr(rec, IntPtr.Zero);
                        DeferFree(Marshal.ReadIntPtr(rec + 0x20));
                        Marshal.WriteIntPtr(rec + 0x20, IntPtr.Zero);
                    }
                    IntPtr hv = Marshal.ReadIntPtr(s.Node + 0x888), mv = Marshal.ReadIntPtr(s.Node + 0x890);
                    IntPtr hp = s.NewPhysHeights, mp = s.NewPhysMaterials;   // (copied by stage 0)
                    if (s.PhysLevel != s.Level)
                    {
                        Marshal.WriteInt32(s.Node + 0x28, s.PhysLevel);
                        Marshal.WriteInt32(s.Node + 0x70, vp);
                        Marshal.WriteIntPtr(s.Node + 0x888, hp);
                        Marshal.WriteIntPtr(s.Node + 0x890, mp);
                    }
                    IntPtr img = Marshal.ReadIntPtr(s.Node + 0x828);
                    Marshal.WriteIntPtr(s.Node + 0x828, IntPtr.Zero);
                    _fillPhysics(s.Node, sp, target);
                    Marshal.WriteIntPtr(s.Node + 0x828, img);
                    // At the drawn level the node is not touched between the fill and the build, so the build (the PhysX
                    // heightfield, the costly half at level 10) waits for the next frame: each under 12 ms.
                    if (s.PhysLevel == s.Level) break;
                    BuildPhysics(s, sp, rec);
                    {
                        Marshal.WriteInt32(s.Node + 0x28, s.Level);
                        Marshal.WriteInt32(s.Node + 0x70, v);
                        Marshal.WriteIntPtr(s.Node + 0x888, hv);
                        Marshal.WriteIntPtr(s.Node + 0x890, mv);
                        DeferFree(hp);
                        DeferFree(mp);
                    }
                    Finish(s, v);
                    break;
                }
                case 4:
                    if (s.PhysLevel == s.Level)
                    {
                        BuildPhysics(s, sp, Record(sp, s.X, s.Y));
                        Finish(s, v);
                    }
                    break;
            }
            s.Ms[Math.Min(4, s.Stage)] = s.Clock.Elapsed.TotalMilliseconds;
            s.Stage++;
            return s.Stage >= 5;
        }

        // terrain_ring_defer_heightfield (1): a swap's physics is filled and built in a copy of the node's record and put
        // into the live one in one go. Agents' ground queries read the live record on frame-move workers (0x41B3C0: V at
        // +0xC once, then the heightfield at +0x68 for each sample, no lock), and in place they could read
        //  - between stage 3's fill and stage 4's build (a frame or more at the drawn level, the ring's level-10 case) the
        //    fill's new V with the old heightfield: a promotion's indices up to 1024 in a 129-wide field, read far past
        //    its samples -- the heightfield crash of 2026-10-27 (Native+0x361FF6, a sample read in the wrapper's vfunc
        //    0x10, called from 0x41B421);
        //  - during the build, no heightfield at all (0x366490 frees the old wrapper and its PhysX heightfield, then cooks
        //    the new one: +0x68 is null for the whole cook), or one freed under the query.
        // Aside, the live record stays whole and old until the build is done; then the bodies go as the engine's rebuild
        // does (0x41AEE0) and the old heightfields and arrays a terrain_ring_defer_frames later, on the main thread.

        /// <summary>For tests and the ring's log: physics builds done aside, and old heightfields freed after them.</summary>
        public static int AsideBuilds { get; private set; }
        public static int HeightfieldsFreed { get; private set; }
        private static bool _asideRefused;

        /// <summary>The build makes the first world's heightfield itself (+0xBA clear: 0x366490 cooks one) -- a copy with
        /// none would otherwise be read for it.</summary>
        private static bool AsideOk(IntPtr sp)
        {
            IntPtr world = Marshal.ReadIntPtr(sp + 0x588);
            if (world != IntPtr.Zero && Marshal.ReadByte(world + 0xba) == 0) return true;
            if (!_asideRefused) Log.Info($"terrain lod: physics built in place (the first physics world {world.ToInt64():X} reuses heightfields)");
            _asideRefused = true;
            return false;
        }

        /// <summary>The record's pointers: the fill's arrays (+0x00 heights, +0x20 material indices; re-made at the new size
        /// when null, 0x41AFA0), its material palette (a vector at +0x38: the fill clears and refills it, so the copy gets a
        /// buffer of its own), the two physics worlds' bodies (+0x58, +0x60) and heightfields (+0x68, +0x70; the second
        /// borrows the first's PhysX heightfield). The rest is the header: level and V, quad, min/max, scene, the palette's
        /// allocation tag.</summary>
        private static readonly int[] RecordPointers = { 0x00, 0x20, 0x38, 0x40, 0x48, 0x58, 0x60, 0x68, 0x70 };
        private static readonly int[] RecordHeader = { 0x08, 0x10, 0x18, 0x28, 0x30, 0x50 };

        private static IntPtr AsideCopy(IntPtr rec)
        {
            IntPtr a = Marshal.AllocHGlobal(RecordSize);
            foreach (int o in RecordHeader) Marshal.WriteInt64(a + o, Marshal.ReadInt64(rec + o));
            foreach (int o in RecordPointers) Marshal.WriteIntPtr(a + o, IntPtr.Zero);
            return a;
        }

        private static void BuildPhysics(Swap s, IntPtr sp, IntPtr rec)
        {
            if (s.Aside == IntPtr.Zero) { _buildHeightfield(s.Node, sp, rec, s.X, s.Y); return; }
            _buildHeightfield(s.Node, sp, s.Aside, s.X, s.Y);
            IntPtr grave = Marshal.AllocHGlobal(RecordSize);
            for (int o = 0; o < RecordSize; o += 8) Marshal.WriteInt64(grave + o, 0);
            Marshal.WriteIntPtr(grave + 0x28, Marshal.ReadIntPtr(rec + 0x28));
            Marshal.WriteIntPtr(grave + 0x58, Marshal.ReadIntPtr(rec + 0x58));
            Marshal.WriteIntPtr(grave + 0x60, Marshal.ReadIntPtr(rec + 0x60));
            IntPtr heights = Marshal.ReadIntPtr(rec), mats = Marshal.ReadIntPtr(rec + 0x20), palette = Marshal.ReadIntPtr(rec + 0x38);
            IntPtr field = Marshal.ReadIntPtr(rec + 0x68), borrowed = Marshal.ReadIntPtr(rec + 0x70);
            // A query reads V once and the heightfield after it: growing, the new (larger) buffers go in before the new V;
            // shrinking, the new V first -- a query that pairs an old field with a new one stays inside what it reads.
            bool growing = Marshal.ReadInt32(s.Aside + 0xc) >= Marshal.ReadInt32(rec + 0xc);
            foreach (int o in growing ? RecordPointers : RecordHeader) Marshal.WriteInt64(rec + o, Marshal.ReadInt64(s.Aside + o));
            System.Threading.Thread.MemoryBarrier();
            foreach (int o in growing ? RecordHeader : RecordPointers) Marshal.WriteInt64(rec + o, Marshal.ReadInt64(s.Aside + o));
            // The old bodies leave the physics worlds now, as in the engine's rebuild (removed, then released) ...
            _detachBodies(grave);
            Marshal.FreeHGlobal(grave);
            // ... their heightfields and the arrays later.
            Defer(field, DeferKind.Heightfield);
            Defer(borrowed, DeferKind.Heightfield);
            DeferFree(heights);
            DeferFree(mats);
            DeferFree(palette);
            Defer(s.Aside, DeferKind.Local);
            s.Aside = IntPtr.Zero;
            AsideBuilds++;
        }

        /// <summary>An old heightfield wrapper destroyed as 0x366490 does (its most-derived block, the destructor without
        /// the free, then the free); only one with the engine's heightfield vtable and destructor.</summary>
        private static void DestroyHeightfield(IntPtr w)
        {
            IntPtr vt = Marshal.ReadIntPtr(w);
            if (vt != EngineMap.At(HeightfieldVtable) || Marshal.ReadIntPtr(vt) != EngineMap.At(HeightfieldDtor))
            {
                Log.Info($"terrain lod: an old heightfield at {w.ToInt64():X} has vtable {vt.ToInt64():X}, not the engine's: left alone");
                return;
            }
            IntPtr whole = _castToVoid(w);
            _heightfieldDtor(w, 0);
            if (whole != IntPtr.Zero) _free(whole);
            HeightfieldsFreed++;
        }

        /// <summary>Mission end (TerrainRing): the old heightfields and record copies still waiting go now, while their
        /// scene is alive; engine blocks keep their wait (render tasks may still read them).</summary>
        public static void FreeDeferredObjects()
        {
            for (int i = Deferred.Count - 1; i >= 0; i--)
            {
                if (Deferred[i].Kind == DeferKind.Block) continue;
                Release(Deferred[i].P, Deferred[i].Kind);
                Deferred.RemoveAt(i);
            }
        }

        private static void Finish(Swap s, int v)
        {
            // terrain_ring_recommit_ms: the floats stay and the heights go to the GPU texture once more that long after the
            // swap, even when the texture read resident (the see-through ground: physics true, the drawn surface empty).
            int again = BattleSettings.TerrainRingRecommitMs;
            if (again > 0) Pending.Add((s.Node, s.Terrain, s.Normals ? v : 0, s.Quad, Environment.TickCount + again));
            // The stage-1 commit uploaded only if the new texture passed both of its gates then (0x431602: +0x160 <= 2 and
            // +0x388 == 2) -- a skipped commit returns in ~0.1 ms. Reading +0x388 afterwards was not proof (the
            // see-through ground: most nodes read 2 after a commit that had skipped, and their floats were released).
            else if (s.TexState == 2 && s.TexGate <= 2 && s.CommitMs >= UploadMs) { ReleaseFloats(s.Node); StageUploads++; }
            else Pending.Add((s.Node, s.Terrain, s.Normals ? v : 0, s.Quad, 0));
        }

        /// <summary>
        /// The terrain's height commit (0x431240) uploads every node that still holds float heights (+0x888). With the
        /// floats kept for terrain_ring_recommit_ms, each commit re-uploaded every waiting node: 11-43 ms a swap (ring test,
        /// 2026-10-26). terrain_ring_commit_one (1): the other waiting nodes' floats are hidden (+0x888 = 0, which the commit
        /// skips) around the call, so it uploads this node only; put back in the same call, main thread.
        /// </summary>
        private static double CommitOne(IntPtr pp, IntPtr node)
        {
            if (!BattleSettings.TerrainRingCommitOne || Pending.Count == 0) return CommitHeights(pp);
            var hidden = new System.Collections.Generic.List<(IntPtr Node, IntPtr Floats)>(Pending.Count);
            foreach (var e in Pending)
            {
                if (e.Node == node) continue;
                IntPtr f = Marshal.ReadIntPtr(e.Node + 0x888);
                if (f == IntPtr.Zero) continue;
                hidden.Add((e.Node, f));
                Marshal.WriteIntPtr(e.Node + 0x888, IntPtr.Zero);
            }
            try { return CommitHeights(pp); }
            finally { foreach (var h in hidden) Marshal.WriteIntPtr(h.Node + 0x888, h.Floats); }
        }

        /// <summary>
        /// The driver crash (nvwgf2umx+0x17378F, ring on): the height commit Maps and Unmaps the texture on the immediate
        /// context (0x43166F, 0x4319B0), and that context belongs to the render thread, which runs alongside the main
        /// thread's tick. The engine's own updates go through it when called off it (0x2C53C0). terrain_ring_commit_on_render
        /// (1): the commit runs there as a task of ours, in the engine's queue (0x44A70), with the main thread waiting, so
        /// nothing it reads changes under it. Returns the commit's own time; 0 if it didn't finish.
        /// </summary>
        private static double CommitHeights(IntPtr pp)
        {
            if (!RenderTaskReady())
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _commitHeights(pp);
                return sw.Elapsed.TotalMilliseconds;
            }
            Marshal.WriteIntPtr(_renderBlock + 0x30, Marshal.ReadIntPtr(pp));
            Marshal.WriteInt32(_renderBlock + 0x28, 0);
            Marshal.WriteIntPtr(_renderBlock + 0x38, _renderTask);
            _taskAddRef(_renderTask);   // (the send gives up one reference; our own first one keeps the task from ever being freed)
            var wait = System.Diagnostics.Stopwatch.StartNew();
            System.Threading.Thread.MemoryBarrier();
            _renderSend(Marshal.ReadIntPtr(EngineMap.At(RenderQueueGlobal)), _renderBlock + 0x38);
            while (Marshal.ReadInt32(_renderBlock + 0x28) == 0)
            {
                if (wait.ElapsedMilliseconds > RenderWaitMs)
                {
                    _renderTaskFailed = true;
                    Log.Info($"terrain lod: a height commit still hasn't run on the render thread after {RenderWaitMs} ms; later ones run on the main thread");
                    return 0;
                }
                System.Threading.Thread.Yield();
            }
            double ticks = Marshal.ReadInt64(_renderBlock + 0x18) - Marshal.ReadInt64(_renderBlock + 0x10);
            double ms = ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            RenderWaitTotalMs += wait.Elapsed.TotalMilliseconds - ms;
            RenderCommits++;
            return ms;
        }

        private const int RenderQueueGlobal = 0xD9A130, RenderWaitMs = 3000;
        // The task the engine's frame sync uses (0x344A0): reference counts as ever, and the run slot ours.
        private const int TaskVtable = 0xAF1A80, TaskVtableSlots = 24, TaskAddRef = 0x6FC50, TaskRelease = 0x70DD50, TaskRun = 0x178EC0, TaskDone = 0x29540;
        private static IntPtr _renderBlock, _renderTask;
        private static bool _renderTaskFailed, _renderTaskTried;
        private static TaskAddRefFn _taskAddRef;
        private static RenderSendFn _renderSend;
        /// <summary>For the log: commits run on the render thread, and the time the main thread waited beyond the commits.</summary>
        public static int RenderCommits { get; private set; }
        public static double RenderWaitTotalMs { get; private set; }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void TaskAddRefFn(IntPtr task);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void RenderSendFn(IntPtr queue, IntPtr taskSlot);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();

        /// <summary>The queue and the task, once; false off the switch, on a byte that isn't what was read, or on the render thread already.</summary>
        private static bool RenderTaskReady()
        {
            if (!BattleSettings.TerrainRingCommitOnRender || _renderTaskFailed || !Init()) return false;
            IntPtr global = Marshal.ReadIntPtr(EngineMap.At(RenderQueueGlobal));
            if (global == IntPtr.Zero) return false;
            IntPtr queue = Marshal.ReadIntPtr(Marshal.ReadIntPtr(global + 8) + 8);
            if (queue == IntPtr.Zero || (uint)Marshal.ReadInt32(queue + 0x48) == GetCurrentThreadId()) return false;
            if (_renderBlock != IntPtr.Zero) return true;
            if (_renderTaskTried) return false;
            _renderTaskTried = true;
            IntPtr vt = EngineMap.At(TaskVtable);
            if (Marshal.ReadIntPtr(vt + 0x28) != EngineMap.At(TaskAddRef) || Marshal.ReadIntPtr(vt + 0x38) != EngineMap.At(TaskRelease)
                || Marshal.ReadIntPtr(vt + 0x68) != EngineMap.At(TaskRun) || Marshal.ReadIntPtr(vt + 0x78) != EngineMap.At(TaskDone))
            {
                _renderTaskFailed = true;
                Log.Info("terrain lod: the engine's task isn't as read; height commits stay on the main thread");
                return false;
            }
            IntPtr qpc = GetProcAddress(GetModuleHandle("kernel32.dll"), "QueryPerformanceCounter");
            IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x40);
            if (qpc == IntPtr.Zero || page == IntPtr.Zero)
            {
                _renderTaskFailed = true;
                Log.Info("terrain lod: no memory for the render thread's task; height commits stay on the main thread");
                return false;
            }
            IntPtr block = page + 0x300, task = page + 0x80, vtable = page + 0x180;
            // run(task): time the commit, call it, time it, say it's done.
            var code = new System.Collections.Generic.List<byte> { 0x53, 0x48, 0x83, 0xEC, 0x20, 0x48, 0xBB };   // push rbx; sub rsp, 0x20; mov rbx, block
            code.AddRange(BitConverter.GetBytes(block.ToInt64()));
            code.AddRange(new byte[]
            {
                0x48, 0x8D, 0x4B, 0x10,                     // lea rcx, [rbx + 0x10]
                0xFF, 0x53, 0x20,                           // call [rbx + 0x20]    (the clock)
                0x48, 0x8D, 0x4B, 0x30,                     // lea rcx, [rbx + 0x30]  (the terrain pointer's slot)
                0xFF, 0x13,                                 // call [rbx]           (0x431240)
                0x48, 0x8D, 0x4B, 0x18,                     // lea rcx, [rbx + 0x18]
                0xFF, 0x53, 0x20,                           // call [rbx + 0x20]
                0xC7, 0x43, 0x28, 0x01, 0x00, 0x00, 0x00,   // mov dword ptr [rbx + 0x28], 1
                0x48, 0x83, 0xC4, 0x20,                     // add rsp, 0x20
                0x5B, 0xC3                                  // pop rbx; ret
            });
            Marshal.Copy(code.ToArray(), 0, page, code.Count);
            for (int i = 0; i < TaskVtableSlots; i++) Marshal.WriteIntPtr(vtable + 8 * i, Marshal.ReadIntPtr(vt + 8 * i));
            Marshal.WriteIntPtr(vtable + 0x68, page);
            // As the base constructor leaves a task (0x34555): one reference, ours.
            Marshal.WriteIntPtr(task, vtable);
            Marshal.WriteInt32(task + 8, 1);
            Marshal.WriteInt64(task + 0x10, -1);
            Marshal.WriteInt64(task + 0x20, -1);
            Marshal.WriteIntPtr(block, EngineMap.At(0x431240));
            Marshal.WriteIntPtr(block + 0x20, qpc);
            _taskAddRef = Marshal.GetDelegateForFunctionPointer<TaskAddRefFn>(EngineMap.At(TaskAddRef));
            _renderSend = Marshal.GetDelegateForFunctionPointer<RenderSendFn>(EngineMap.At(0x44A70));
            _renderTask = task;
            _renderBlock = block;
            Log.Info($"terrain lod: height commits run on the render thread ({(uint)Marshal.ReadInt32(queue + 0x48)}; this thread {GetCurrentThreadId()})");
            return true;
        }

        /// <summary>A height commit that took less than this did not upload (it returned at the texture gates).</summary>
        private const double UploadMs = 0.5;

        /// <summary>A node's height texture is ready for an upload: both gates the commit checks (0x431602).</summary>
        private static bool TextureReady(IntPtr tex) =>
            tex != IntPtr.Zero && (uint)Marshal.ReadInt32(tex + 0x160) <= 2 && Marshal.ReadInt32(tex + 0x388) == 2;

        private static readonly System.Collections.Generic.List<(IntPtr Node, IntPtr Terrain, int V, float Quad, long Due)> Pending =
            new System.Collections.Generic.List<(IntPtr, IntPtr, int, float, long)>();

        public static int PendingCount => Pending.Count;
        /// <summary>For tests (dn:ringground): nodes uploaded by Pump, and nodes warned as never resident.</summary>
        public static int Uploaded { get; private set; }
        /// <summary>For tests (dn:ringground): swaps whose own stage-1 commit was a real upload (no pump needed).</summary>
        public static int StageUploads { get; private set; }
        public static int NeverResident => PendingWarned.Count;

        // Engine-heap blocks a swap gives up are freed DeferFrames frames later: the engine's height / normal commits and
        // the physics rebuild may still read them on render or upload tasks of the next frames (freeing them at once was
        // a heap corruption: Native+0x716075 on a render worker, 43 ms after a node's upload, ring run 20261021_142406).
        // terrain_ring_defer_frames (120; was 30) and at least DeferMinMs: a big battle's teleport crashed in the allocator
        // (Native+0x716075, run 20261025_121001) a second after two promotions -- 30 frames of a loaded frame-rate is
        // under a second, and a streaming burst can hold uploads longer.
        private const long DeferMinMs = 2000;
        private static readonly System.Collections.Generic.List<(IntPtr P, DeferKind Kind, int Frames, long Due)> Deferred =
            new System.Collections.Generic.List<(IntPtr, DeferKind, int, long)>();

        /// <summary>What a deferred pointer is: an engine heap block, an old heightfield wrapper, a record copy of ours.</summary>
        private enum DeferKind : byte { Block, Heightfield, Local }

        private static void DeferFree(IntPtr p) => Defer(p, DeferKind.Block);

        private static void Defer(IntPtr p, DeferKind kind)
        {
            if (p != IntPtr.Zero) Deferred.Add((p, kind, BattleSettings.TerrainRingDeferFrames, Environment.TickCount + DeferMinMs));
        }

        private static void Release(IntPtr p, DeferKind kind)
        {
            if (kind == DeferKind.Heightfield) DestroyHeightfield(p);
            else if (kind == DeferKind.Local) Marshal.FreeHGlobal(p);
            else _free(p);
        }

        private static void FreeDeferred()
        {
            long now = Environment.TickCount;
            for (int i = Deferred.Count - 1; i >= 0; i--)
            {
                (IntPtr p, DeferKind k, int f, long due) = Deferred[i];
                if (f > 1 || now < due) { Deferred[i] = (p, k, Math.Max(1, f - 1), due); continue; }
                Release(p, k);
                Deferred.RemoveAt(i);
            }
        }

        /// <summary>Every frame: nodes whose new height texture was not resident yet at SetNode get their GPU heights and
        /// normals uploaded once it is (the engine's commit paths skip a texture until its state is 2).</summary>
        public static void Pump()
        {
            if (Deferred.Count > 0) FreeDeferred();
            for (int i = Pending.Count - 1; i >= 0; i--)
            {
                (IntPtr node, IntPtr terrain, int v, float quad, long due) = Pending[i];
                if (due != 0 && Environment.TickCount < due) continue;
                IntPtr tex = Marshal.ReadIntPtr(node + 0x1c0);
                if (!TextureReady(tex))
                {
                    // Still not resident: the node draws an empty height texture (the bottom of the terrain range, under
                    // the water) until it is. Said once per node after 5 s, and the keep-resident call made again (a
                    // later commit may have replaced the texture).
                    if (!PendingSince.TryGetValue(node, out long since)) PendingSince[node] = since = Environment.TickCount;
                    else if (Environment.TickCount - since > 5000 && PendingWarned.Add(node))
                    {
                        Log.Info($"terrain lod: node at {node.ToInt64():X}: its new height texture is still not resident after 5 s " +
                                 $"(+0x388 {(tex == IntPtr.Zero ? -1 : Marshal.ReadInt32(tex + 0x388))}, +0x160 {(tex == IntPtr.Zero ? -1 : Marshal.ReadInt32(tex + 0x160))}): it draws empty heights" +
                                 (BattleSettings.TerrainRingTextureValid ? "; kept resident again" : " (terrain_ring_texture_valid=0)"));
                        KeepResident(tex);
                    }
                    continue;
                }
                PendingSince.Remove(node);
                PendingWarned.Remove(node);
                IntPtr pp = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(pp, terrain);
                double ms = CommitOne(pp, node);
                Marshal.FreeHGlobal(pp);
                if (ms < UploadMs)
                {
                    // Both gates read ready but the commit returned at once: not uploaded (said once a node), tried again.
                    if (SkipWarned.Add(node)) Log.Info($"terrain lod: node at {node.ToInt64():X}: commit returned in {ms:F2} ms with the texture ready (+0x388 2, +0x160 {Marshal.ReadInt32(tex + 0x160)}); not counted, tried again");
                    continue;
                }
                SkipWarned.Remove(node);
                if (v > 0) CommitNormals(node, v, quad);   // (0: the swap keeps the node's normal map)
                ReleaseFloats(node);
                Pending.RemoveAt(i);
                Uploaded++;
                Log.Info($"terrain lod: node at {node.ToInt64():X} uploaded ({v}x{v}) in {ms:F1} ms{(due != 0 ? " -- committed again after the swap (terrain_ring_recommit_ms)" : "")}{(RenderCommits > 0 ? $"; on the render thread, {RenderCommits} commits, main waited {RenderWaitTotalMs / RenderCommits:F1} ms a commit beyond them" : "")}");
            }
        }

        private static readonly System.Collections.Generic.Dictionary<IntPtr, long> PendingSince = new System.Collections.Generic.Dictionary<IntPtr, long>();
        private static readonly System.Collections.Generic.HashSet<IntPtr> PendingWarned = new System.Collections.Generic.HashSet<IntPtr>();
        private static readonly System.Collections.Generic.HashSet<IntPtr> SkipWarned = new System.Collections.Generic.HashSet<IntPtr>();

        // The nodes waiting here belong to one world's terrain. Left through a world end (save, menu, load) the next world's
        // first Pump read a freed node: its +0x1c0 "texture" was whatever lay there, and the read of texture+0x160 (or the
        // keep-resident call on it) ended the game -- mscorlib+0x5B7DCF / +0x5B7DD7 (Marshal.ReadInt32) in runs 20261207_171907
        // and 20261207_175024, Native+0x6FC23 one ms after three "still not resident" lines for nodes of the first world in
        // run 20261207_172655. Let go with the other per-world statics (world_statics_clear). Managed work only; the engine
        // blocks in Deferred stay (they are detached heap blocks, valid in any world).
        internal static readonly bool WorldStatePending = WorldStatics.Register("TerrainLod.Pending", ClearPending, () => Pending.Count);

        private static void ClearPending()
        {
            Pending.Clear();
            PendingSince.Clear();
            PendingWarned.Clear();
            SkipWarned.Clear();
        }
        private static readonly System.Collections.Generic.Dictionary<IntPtr, Texture> Kept = new System.Collections.Generic.Dictionary<IntPtr, Texture>();
        private static System.Reflection.ConstructorInfo _texCtor;

        /// <summary>
        /// The see-through ground (perf bisect 2026-10-26: terrain_ring=1 draws the ground sunk under the water-fill
        /// planes, physics right). A fine node's commit (0x431240) makes a new height texture at the new size and uploads
        /// the heights only when that texture is resident (+0x388 == 2); Pump waits for that. Runtime-made textures are
        /// streamed: in every saved run only the first 0-2 of 9-15 promoted nodes ever became resident and were uploaded
        /// ("terrain lod: node at ... uploaded"), the rest drew an empty texture -- heights at the bottom of the terrain
        /// range (-101 m), under every water plane, kilometres of it (a node is 3.26 km). The engine's own height textures
        /// never leave memory; this marks the new one so too (Texture.SetTextureAsAlwaysValid on a wrapper of the node's
        /// texture, kept for its life). battle_settings terrain_ring_texture_valid (1).
        /// </summary>
        private static void KeepResident(IntPtr tex)
        {
            if (tex == IntPtr.Zero || !BattleSettings.TerrainRingTextureValid || Kept.ContainsKey(tex)) return;
            try
            {
                if (_texCtor == null)
                    _texCtor = typeof(Texture).GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                                                              null, new[] { typeof(UIntPtr) }, null);
                if (_texCtor == null) { Log.Info("terrain lod: no Texture(UIntPtr) constructor; height textures not kept resident"); return; }
                var t = (Texture)_texCtor.Invoke(new object[] { new UIntPtr((ulong)tex.ToInt64()) });
                t.SetTextureAsAlwaysValid();
                Kept[tex] = t;
                if (Kept.Count > 256)
                {
                    // (old wrappers of textures since replaced: the newest 128 kept)
                    var keys = new System.Collections.Generic.List<IntPtr>(Kept.Keys);
                    for (int i = 0; i < keys.Count - 128; i++) Kept.Remove(keys[i]);
                }
            }
            catch (Exception e)
            {
                Log.Info($"terrain lod: keeping a height texture resident failed: {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>
        /// The drawn ground of node (x, y), for tests (dn:ringground): the node's height texture (node+0x1c0) read back
        /// (Texture.GetPixelData on a Texture(UIntPtr) wrapper, a buffer of the texture's MemorySize), its first V*V u16
        /// decoded over the terrain range, against the mean of the heights the node was given (expectedMean). An empty
        /// texture decodes to the range's bottom (-101 m): drawn sunk. Also the texture's two upload gates: +0x160 (the
        /// commit uploads only at &lt;= 2, 0x43160B) and +0x388 (== 2, 0x431618). True when the drawn mean is within
        /// 5 m of the given one.
        /// </summary>
        /// (Opt-in only, "ringreadback": Texture.GetPixelData on these runtime height textures crashed the game at
        /// Native+0x510153, perf run 20261026_144447.)
        public static bool VerifyDrawn(Scene scene, int x, int y, float expectedMean, out string note)
        {
            note = "";
            try
            {
                IntPtr sp = ScenePointer(scene);
                IntPtr node = FindNode(sp, x, y);
                if (node == IntPtr.Zero) { note = "no node"; return false; }
                int v = Vertices(node);
                IntPtr tex = Marshal.ReadIntPtr(node + 0x1c0);
                if (tex == IntPtr.Zero) { note = "no height texture"; return false; }
                int g160 = Marshal.ReadInt32(tex + 0x160), g388 = Marshal.ReadInt32(tex + 0x388);
                if (_texCtor == null)
                    _texCtor = typeof(Texture).GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                                                              null, new[] { typeof(UIntPtr) }, null);
                var t = (Texture)_texCtor.Invoke(new object[] { new UIntPtr((ulong)tex.ToInt64()) });
                int w = t.Width, h = t.Height, mem = t.MemorySize;
                if (w != v || h != v) { note = $"texture {w}x{h} for V {v} (+0x160 {g160}, +0x388 {g388})"; return false; }
                var buf = new byte[Math.Max(mem, v * v * 2) + v * v * 8];   // (generous: the readback's own size is not documented)
                t.GetPixelData(buf);
                (float mn, float mx) = TerrainRange(scene);
                double sum = 0; int zeros = 0, n = v * v;
                for (int i = 0; i < n; i++)
                {
                    int u = buf[2 * i] | (buf[2 * i + 1] << 8);
                    if (u == 0) zeros++;
                    sum += mn + u / 65535.0 * (mx - mn);
                }
                float drawn = (float)(sum / n);
                bool ok = Math.Abs(drawn - expectedMean) < 5f && zeros < n / 2;
                note = $"drawn mean {drawn:F1} m against given {expectedMean:F1} m, {100.0 * zeros / n:F0}% zero texels; gates +0x160 {g160} (upload at <= 2), +0x388 {g388} (at 2)";
                return ok;
            }
            catch (Exception e) { note = $"readback failed: {e.GetType().Name}: {e.Message}"; return false; }
        }

        private static void CommitNormals(IntPtr node, int v, float quad)
        {
            IntPtr ctx = Marshal.AllocHGlobal(24);
            IntPtr pV = Marshal.AllocHGlobal(4);
            IntPtr pQuad = Marshal.AllocHGlobal(4);
            Marshal.WriteInt32(pV, v);
            Marshal.WriteInt32(pQuad, BitConverter.ToInt32(BitConverter.GetBytes(quad), 0));
            Marshal.WriteIntPtr(ctx, pV);
            Marshal.WriteIntPtr(ctx + 8, node);
            Marshal.WriteIntPtr(ctx + 16, pQuad);
            _commitNormals(ctx);
            Marshal.FreeHGlobal(ctx);
            Marshal.FreeHGlobal(pV);
            Marshal.FreeHGlobal(pQuad);
        }

        private static void ReleaseFloats(IntPtr node)
        {
            DeferFree(Marshal.ReadIntPtr(node + 0x888));
            Marshal.WriteIntPtr(node + 0x888, IntPtr.Zero);
            DeferFree(Marshal.ReadIntPtr(node + 0x890));                  // as the engine does at the end of loading
            Marshal.WriteIntPtr(node + 0x890, IntPtr.Zero);
        }

        /// <summary>The node's CPU height image (+0x828: u16, transposed, quantised to the terrain's global min/max at
        /// +0x154/+0x158), written from the float heights exactly as the engine's commit would.</summary>
        /// <summary>
        /// The terrain's LOD pass assumes no node is finer than level 10: when a node's level changes (its cached level at
        /// +0x20 differs from +0x28) it sets +0x388 = 1 &lt;&lt; level and +0x3A0 = (1 &lt;&lt; (10 - level)) * [[node+0x10]+0x28]
        /// (0x426F98 and 0x427BED, the only two "10 - level" sites in the DLL). Above 10 the shift count goes negative and
        /// x86 masks it to 30 / 31: the scale becomes 2^30 or -2^31 -- the level-12 town node drew nothing and the water
        /// below showed (playtest 2026-10-24 23:22). For a level above 10 the three fields are written here, right, with the
        /// cached level matching, so the pass leaves them alone. Data only, no code changed; levels up to 10 untouched.
        /// </summary>
        private static void LodScale(IntPtr node, int level)
        {
            IntPtr parent = Marshal.ReadIntPtr(node + 0x10);
            if (parent == IntPtr.Zero) return;
            float scale = (float)Math.Pow(2.0, 10 - level) * F(parent + 0x28);
            Marshal.WriteInt32(node + 0x388, BitConverter.ToInt32(BitConverter.GetBytes((float)(1 << level)), 0));
            Marshal.WriteInt32(node + 0x3A0, BitConverter.ToInt32(BitConverter.GetBytes(scale), 0));
            Marshal.WriteInt32(node + 0x20, level);
            Log.Info($"terrain lod: node at {node.ToInt64():X} level {level}: LOD scale {scale:G4} written (the engine's 1 << (10 - level) breaks above 10)");
        }

        /// <summary>The terrain's global height range (the u16 quantisation range of the height textures and images).</summary>
        public static (float Min, float Max) TerrainRange(Scene scene)
        {
            IntPtr terrain = Marshal.ReadIntPtr(ScenePointer(scene) + 0x994f0);
            return (F(terrain + 0x154), F(terrain + 0x158));
        }

        /// <summary>The CPU height image of these heights (u16, transposed, quantised to mn..mx) -- pure, for the prep worker.</summary>
        public static short[] QuantiseImage(float[] heights, int v, float mn, float mx)
        {
            var q = new short[v * v];
            float k = 1f / (mx - mn);
            for (int r = 0; r < v; r++)
                for (int c = 0; c < v; c++)
                {
                    float t = Math.Max(0f, Math.Min(1f, (heights[r * v + c] - mn) * k));
                    q[c * v + r] = unchecked((short)(ushort)(int)(t * 65535f));
                }
            return q;
        }

        private static void FillHeightImage(IntPtr terrain, IntPtr node, int v, float[] heights, Swap s = null)
        {
            if (s?.HeightImage != null && s.HeightImage.Length == v * v && s.ImageMin == F(terrain + 0x154) && s.ImageMax == F(terrain + 0x158))
            {
                IntPtr im = Marshal.ReadIntPtr(node + 0x828);
                IntPtr dt = im == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(im);
                if (dt != IntPtr.Zero && (ushort)Marshal.ReadInt16(im + 0x5c) == v && (ushort)Marshal.ReadInt16(im + 0x5e) == v)
                {
                    Marshal.Copy(s.HeightImage, 0, dt, s.HeightImage.Length);   // made on the prep worker
                    return;
                }
            }
            IntPtr img = Marshal.ReadIntPtr(node + 0x828);
            if (img == IntPtr.Zero) return;
            IntPtr data = Marshal.ReadIntPtr(img);
            int w = (ushort)Marshal.ReadInt16(img + 0x5c), hgt = (ushort)Marshal.ReadInt16(img + 0x5e);
            if (data == IntPtr.Zero || w != v || hgt != v) { Log.Info($"terrain lod: height image {w}x{hgt}, expected {v}"); return; }
            float mn = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(terrain + 0x154)), 0);
            float mx = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(terrain + 0x158)), 0);
            var q = new short[v * v];
            for (int r = 0; r < v; r++)
            {
                for (int k = 0; k < v; k++)
                {
                    float t = Math.Max(0f, Math.Min(1f, (heights[r * v + k] - mn) / (mx - mn)));
                    q[k * v + r] = unchecked((short)(ushort)(int)(t * 65535f));
                }
            }
            Marshal.Copy(q, 0, data, q.Length);
        }

        /// <summary>Bilinear resample of a V*V grid to N*N (same layout).</summary>
        public static float[] Resample(float[] src, int v, int n)
        {
            var dst = new float[n * n];
            for (int r = 0; r < n; r++)
            {
                float fr = r * (v - 1f) / (n - 1f);
                int r0 = Math.Min((int)fr, v - 2);
                float tr = fr - r0;
                for (int k = 0; k < n; k++)
                {
                    float fk = k * (v - 1f) / (n - 1f);
                    int k0 = Math.Min((int)fk, v - 2);
                    float tk = fk - k0;
                    float a = src[r0 * v + k0], b = src[r0 * v + k0 + 1], c = src[(r0 + 1) * v + k0], d = src[(r0 + 1) * v + k0 + 1];
                    dst[r * n + k] = (a * (1 - tk) + b * tk) * (1 - tr) + (c * (1 - tk) + d * tk) * tr;
                }
            }
            return dst;
        }

        /// <summary>Nearest-neighbour resample of the per-vertex material pointers.</summary>
        public static long[] ResampleMaterials(long[] src, int v, int n)
        {
            var dst = new long[n * n];
            for (int r = 0; r < n; r++)
            {
                int sr = (int)Math.Round(r * (v - 1f) / (n - 1f));
                for (int k = 0; k < n; k++) dst[r * n + k] = src[sr * v + (int)Math.Round(k * (v - 1f) / (n - 1f))];
            }
            return dst;
        }
    }
}
