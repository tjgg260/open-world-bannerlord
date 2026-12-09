using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// What PhysX's scene holds and did in its last step, in a battle (test word "physxstats", G3's big-battle lane 2026-11-08).
    /// In a 2x100 fight the main thread waits ~18 ms of a 43 ms frame for the PhysX step while its workers are ~10 % busy each
    /// (S2's battle walk, run 20261108_105815); which stage is serial depends on what the scene holds, which nothing logged.
    /// <list type="bullet">
    /// <item>The PxScene: the mission's native scene + 0x588 is the physics world (Mission::Tick kicks it through vtbl+0xD0 and
    /// waits through +0xD8, running 0x5B0A3E / 0x5B1EE6); the world holds the PxScene (the step 0x371050 calls simulate through
    /// [[world+0x190]]+0x188). The world's first 0x800 bytes are searched for pointers to an object whose vtable is NpScene's.</item>
    /// <item>Only PhysX 4.1.2's PhysX_64.dll with PE stamp 0x68710503 / SizeOfImage 0x1BB000 is used: NpScene's vtable at
    /// +0x175F00 (found from its PxScene::simulate and getSimulationStatistics error strings; simulate is slot 49 = +0x188, as the
    /// engine calls it), getNbActors slot 18, getSimulationStatistics slot 73. Every pointer is checked readable first.</item>
    /// <item>Called from the main thread after the mission tick (the step has been waited for): getSimulationStatistics ignores a
    /// call while a step runs, so a call at the wrong time reads zeros, never a torn struct.</item>
    /// </list>
    /// Diagnostics only: reads, and calls two const getters.
    /// </summary>
    internal static class PhysxStats
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern UIntPtr VirtualQuery(IntPtr address, out Mbi info, UIntPtr length);

        [StructLayout(LayoutKind.Sequential)]
        private struct Mbi
        {
            public IntPtr BaseAddress, AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public UIntPtr RegionSize;
            public uint State, Protect, Type;
        }

        private const uint PhysxStamp = 0x68710503, PhysxSizeOfImage = 0x1BB000;
        private const int NpSceneVtbl = 0x175F00, SlotGetNbActors = 18, SlotGetStats = 73;
        private const int SceneWorld = 0x588, WorldScan = 0x800, StatsBytes = 4096;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint GetNbActorsFn(IntPtr self, IntPtr flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void GetStatsFn(IntPtr self, IntPtr stats);

        private static readonly string[] Geo = { "sphere", "plane", "capsule", "box", "convex", "trimesh", "heightfield" };
        private static IntPtr _vtbl;
        private static string _why;
        private static IntPtr _buf, _flags;

        /// <summary>NpScene's vtable in the running PhysX, or zero (and why) when it is not the build read.</summary>
        private static IntPtr Vtbl()
        {
            if (_vtbl != IntPtr.Zero || _why != null) return _vtbl;
            IntPtr px = GetModuleHandle("PhysX_64.dll");
            if (px == IntPtr.Zero) { _why = "PhysX_64.dll not loaded"; return IntPtr.Zero; }
            int pe = Marshal.ReadInt32(px + 0x3C);
            uint stamp = (uint)Marshal.ReadInt32(px + pe + 8), size = (uint)Marshal.ReadInt32(px + pe + 24 + 56);
            if (stamp != PhysxStamp || size != PhysxSizeOfImage) { _why = $"PhysX_64.dll stamp {stamp:x8} / {size:x}, not {PhysxStamp:x8} / {PhysxSizeOfImage:x}"; return IntPtr.Zero; }
            _vtbl = px + NpSceneVtbl;
            return _vtbl;
        }

        internal static bool Readable(IntPtr p, int bytes)
        {
            if (p == IntPtr.Zero || (long)p < 0x10000) return false;
            if (VirtualQuery(p, out Mbi m, (UIntPtr)Marshal.SizeOf(typeof(Mbi))) == UIntPtr.Zero) return false;
            const uint readable = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
            if (m.State != 0x1000 || (m.Protect & readable) == 0 || (m.Protect & 0x100) != 0) return false;
            long end = (long)m.BaseAddress + (long)m.RegionSize.ToUInt64();
            return (long)p + bytes <= end;
        }

        /// <summary>The PxScenes the mission's physics worlds hold: (the world's offset in the native scene, offset in the world,
        /// pointer). Both worlds: scene+0x588 (the stepped one) and scene+0x590 (the canon notes' second world, for variable-rate
        /// bodies, which agents collide with).</summary>
        private static List<(int World, int Off, IntPtr Scene)> Scenes(Mission m, out string why)
        {
            var list = new List<(int, int, IntPtr)>();
            why = null;
            IntPtr vt = Vtbl();
            if (vt == IntPtr.Zero) { why = _why; return list; }
            if (m?.Scene == null) { why = "no mission scene"; return list; }
            IntPtr scene = new IntPtr((long)m.Scene.Pointer.ToUInt64());
            var notes = new List<string>();
            foreach (int w in new[] { SceneWorld, SceneWorld + 8 })
            {
                if (!Readable(scene + w, 8)) { notes.Add($"scene+0x{w:x} not readable"); continue; }
                IntPtr world = Marshal.ReadIntPtr(scene + w);
                if (!Readable(world, WorldScan)) { notes.Add($"no physics world at scene+0x{w:x}"); continue; }
                for (int off = 0; off < WorldScan; off += 8)
                {
                    IntPtr p = Marshal.ReadIntPtr(world + off);
                    if (!Readable(p, 8)) continue;
                    if (Marshal.ReadIntPtr(p) == vt && list.All(x => x.Item3 != p)) list.Add((w, off, p));
                }
            }
            if (list.Count == 0) why = "no PxScene in either physics world's first 0x800 bytes" + (notes.Count > 0 ? " (" + string.Join("; ", notes) + ")" : "");
            return list;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint GetActorsFn(IntPtr self, IntPtr flags, IntPtr buffer, uint size, uint start);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetPoseFn(IntPtr actor, IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint GetNbShapesFn(IntPtr actor);
        private const int SlotGetActors = 19, ActorGetPose = 18, ActorGetNbShapes = 22;   // NpScene getActors; PxRigidActor getGlobalPose / getNbShapes

        /// <summary>
        /// Where each scene's static actors are ("physxcensus", once a fight): every static actor's position (getGlobalPose) binned
        /// by its distance from <paramref name="at"/> in the ground plane, with its shapes (getNbShapes). Answers whether the
        /// ~630k statics of the stepped world are map-wide trees or near the fight. Const getters only, read after the step.
        /// </summary>
        public static IEnumerable<string> Census(Mission m, TaleWorlds.Library.Vec3 at)
        {
            var scenes = Scenes(m, out string why);
            if (scenes.Count == 0) { yield return $"physx census: {why}"; yield break; }
            IntPtr vt = Vtbl();
            var getActors = (GetActorsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt + SlotGetActors * 8), typeof(GetActorsFn));
            float[] edges = { 250f, 1000f, 4000f, 16000f, float.MaxValue };
            string[] names = { "<250 m", "250 m-1 km", "1-4 km", "4-16 km", "beyond 16 km" };
            const int Chunk = 4096;
            IntPtr flags = Marshal.AllocHGlobal(16), buf = Marshal.AllocHGlobal(Chunk * 8), pose = Marshal.AllocHGlobal(32);
            try
            {
                foreach ((int w, int off, IntPtr s) in scenes)
                {
                    var actors = new int[edges.Length];
                    var shapes = new long[edges.Length];
                    var multi = new int[edges.Length];
                    int seen = 0, odd = 0;
                    GetPoseFn getPose = null;
                    GetNbShapesFn getNb = null;
                    IntPtr actorVt = IntPtr.Zero;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    Marshal.WriteInt64(flags, 1);   // eRIGID_STATIC
                    for (uint start = 0; ; start += Chunk)
                    {
                        uint n = getActors(s, flags, buf, Chunk, start);
                        if (n == 0) break;
                        for (int i = 0; i < n; i++)
                        {
                            IntPtr a = Marshal.ReadIntPtr(buf + i * 8);
                            if (!Readable(a, 16)) { odd++; continue; }
                            IntPtr avt = Marshal.ReadIntPtr(a);
                            if (getPose == null)
                            {
                                actorVt = avt;
                                getPose = (GetPoseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(avt + ActorGetPose * 8), typeof(GetPoseFn));
                                getNb = (GetNbShapesFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(avt + ActorGetNbShapes * 8), typeof(GetNbShapesFn));
                            }
                            if (avt != actorVt) { odd++; continue; }
                            getPose(a, pose);
                            float x = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(pose + 16)), 0);
                            float y = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(pose + 20)), 0);
                            float d = (float)Math.Sqrt((x - at.x) * (x - at.x) + (y - at.y) * (y - at.y));
                            int b = 0;
                            while (b < edges.Length - 1 && d >= edges[b]) b++;
                            uint ns = getNb(a);
                            actors[b]++; shapes[b] += ns; if (ns > 1) multi[b]++;
                            seen++;
                        }
                        if (n < Chunk) break;
                    }
                    var parts = Enumerable.Range(0, edges.Length).Where(b => actors[b] > 0)
                        .Select(b => $"{names[b]} {actors[b]} actors / {shapes[b]} shapes ({multi[b]} with more than one)");
                    yield return $"physx census, scene+0x{w:x} -> world+0x{off:x}: {seen} static actors in {watch.ElapsedMilliseconds} ms ({odd} unreadable or another class), " +
                                 $"from ({at.x:F0},{at.y:F0}): {string.Join("; ", parts)}";
                }
            }
            finally { Marshal.FreeHGlobal(flags); Marshal.FreeHGlobal(buf); Marshal.FreeHGlobal(pose); }
        }

        private static IntPtr _dynPose;

        // The stepped world's actor list, shadowed (MoverBodies' reach). NpScene::getActors (0x3BA40) walks NpScene::mRigidActors
        // (Ps::Array<PxRigidActor*>: data +0x23D8, size +0x23E0) reading each actor's concrete type (+8: 5 dynamic, 6 static) -- a
        // cache miss per actor, ~30 ms a call over the stepped world's ~630k statics (MoverBodies 20-49 ms in long frames, runs
        // 20261109_041334 / _044637 / _050311). Actors come from NpFactory's pools (0x27BB4 pops the static pool's free list under
        // its lock; statics and dynamics have separate Ps::Pools whose slabs live as long as PhysX), so an address keeps its type for
        // the session: a slot holding the pointer it held at the last sweep holds an actor of the same type, and only slots whose
        // pointer changed are read. The same set getActors(eRIGID_DYNAMIC) gives, for one sequential pass over the pointers.
        private const int RigidActorsData = 0x23D8, RigidActorsSize = 0x23E0, TypeDynamic = 5, TypeStatic = 6, DynamicVt = 0x174868;
        private static long[] _slotPtr = new long[0];
        private static byte[] _slotType = new byte[0];
        private static int _slotN;
        private static IntPtr _slotScene;
        private static readonly List<long> _dynActors = new List<long>();
        private static readonly long[] _regionLo = new long[8], _regionHi = new long[8];
        private static int _regions;
        /// <summary>The last sweep: slots, slots read again (pointer changed), dynamics found, slots neither dynamic nor static.</summary>
        internal static int SweepSlots, SweepChanged, SweepDynamics, SweepOdd;

        /// <summary>Forget the shadow (a new mission).</summary>
        internal static void ResetSweep() { _slotN = 0; _slotScene = IntPtr.Zero; }

        /// <summary>The stepped world's (scene+0x588 -> +0x190) dynamic and kinematic actors' positions, appended to
        /// <paramref name="into"/> (MoverBodies' reach). False when the scene or PhysX build is not the one read, or a slot of the
        /// actor list is neither a dynamic nor a static (then nothing is trusted).</summary>
        public static unsafe bool DynamicPositions(Mission m, List<TaleWorlds.Library.Vec3> into)
        {
            IntPtr vt = Vtbl();
            if (vt == IntPtr.Zero || m?.Scene == null) return false;
            IntPtr scene = new IntPtr((long)m.Scene.Pointer.ToUInt64());
            if (!Readable(scene + SceneWorld, 8)) return false;
            IntPtr world = Marshal.ReadIntPtr(scene + SceneWorld);
            if (!Readable(world + 0x190, 8)) return false;
            IntPtr s = Marshal.ReadIntPtr(world + 0x190);
            if (!Readable(s, 8) || Marshal.ReadIntPtr(s) != vt || !Readable(s + RigidActorsData, 16)) return false;
            IntPtr data = Marshal.ReadIntPtr(s + RigidActorsData);
            int n = Marshal.ReadInt32(s + RigidActorsSize);
            if (n < 0 || n > 8_000_000 || (n > 0 && !Readable(data, n * 8))) return false;
            if (s != _slotScene) { _slotScene = s; _slotN = 0; }
            if (_slotPtr.Length < n) { int cap = n + n / 4 + 1024; Array.Resize(ref _slotPtr, cap); Array.Resize(ref _slotType, cap); }
            _dynActors.Clear();
            _regions = 0;
            int changed = 0, odd = 0, known = Math.Min(n, _slotN);
            long* p = (long*)data;
            fixed (long* sp = _slotPtr)
            fixed (byte* st = _slotType)
            {
                for (int i = 0; i < n; i++)
                {
                    long a = p[i];
                    if (i >= known || sp[i] != a)
                    {
                        changed++;
                        bool ok = ActorReadable(a);
                        st[i] = ok ? (byte)*(ushort*)(a + 8) : (byte)0;
                        sp[i] = ok ? a : 0;   // (an unreadable slot is read again next time)
                    }
                    byte t = st[i];
                    if (t == TypeDynamic) _dynActors.Add(a);
                    else if (t != TypeStatic) odd++;
                }
            }
            _slotN = n;
            SweepSlots = n; SweepChanged = changed; SweepDynamics = _dynActors.Count; SweepOdd = odd;
            if (odd > 0) return false;
            if (_dynPose == IntPtr.Zero) _dynPose = Marshal.AllocHGlobal(32);
            IntPtr dynVt = GetModuleHandle("PhysX_64.dll") + DynamicVt;
            var getPose = (GetPoseFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(dynVt + ActorGetPose * 8), typeof(GetPoseFn));
            foreach (long a in _dynActors)
            {
                if (Marshal.ReadIntPtr(new IntPtr(a)) != dynVt) continue;   // (as before: only NpRigidDynamic's)
                getPose(new IntPtr(a), _dynPose);
                float* f = (float*)_dynPose;
                into.Add(new TaleWorlds.Library.Vec3(f[4], f[5], f[6]));
            }
            return true;
        }

        /// <summary>16 bytes at an actor readable, through the regions this sweep has already queried.</summary>
        private static bool ActorReadable(long a)
        {
            if (a < 0x10000) return false;
            for (int r = 0; r < _regions; r++) if (a >= _regionLo[r] && a + 16 <= _regionHi[r]) return true;
            if (VirtualQuery(new IntPtr(a), out Mbi mi, (UIntPtr)Marshal.SizeOf(typeof(Mbi))) == UIntPtr.Zero) return false;
            const uint readable = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
            if (mi.State != 0x1000 || (mi.Protect & readable) == 0 || (mi.Protect & 0x100) != 0) return false;
            long lo = (long)mi.BaseAddress, hi = lo + (long)mi.RegionSize.ToUInt64();
            int k = _regions < _regionLo.Length ? _regions++ : (int)((a >> 12) & 7);
            _regionLo[k] = lo; _regionHi[k] = hi;
            return a + 16 <= hi;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr WorldBoundsFn(IntPtr actor, IntPtr result, float inflation);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr ActorFlagsFn(IntPtr actor, IntPtr result);
        private const int StaticVtRva = 0x174EC8;

        /// <summary>TEST ONLY (play:treeproof): the stepped world's statics whose bounds' centre lies within
        /// <paramref name="radius"/> of <paramref name="at"/> in the ground plane, nearest first, with their bounds. A walk over
        /// every static (getActors, then getWorldBounds 0x15E70 on each): about a second.</summary>
        public static unsafe List<(long Actor, TaleWorlds.Library.Vec3 Lo, TaleWorlds.Library.Vec3 Hi)> SteppedStaticsNear(Mission m, TaleWorlds.Library.Vec2 at, float radius)
        {
            var list = new List<(long, TaleWorlds.Library.Vec3, TaleWorlds.Library.Vec3)>();
            IntPtr vt = Vtbl();
            if (vt == IntPtr.Zero || m?.Scene == null) return list;
            IntPtr scene = new IntPtr((long)m.Scene.Pointer.ToUInt64());
            IntPtr world = Marshal.ReadIntPtr(scene + SceneWorld);
            IntPtr s = Marshal.ReadIntPtr(world + 0x190);
            if (!Readable(s, 8) || Marshal.ReadIntPtr(s) != vt) return list;
            IntPtr px = GetModuleHandle("PhysX_64.dll");
            long staticVt = px.ToInt64() + StaticVtRva;
            var getActors = (GetActorsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt + SlotGetActors * 8), typeof(GetActorsFn));
            var bounds = (WorldBoundsFn)Marshal.GetDelegateForFunctionPointer(px + 0x15E70, typeof(WorldBoundsFn));
            const int Chunk = 4096;
            IntPtr flags = Marshal.AllocHGlobal(16), buf = Marshal.AllocHGlobal(Chunk * 8), box = Marshal.AllocHGlobal(32);
            try
            {
                Marshal.WriteInt64(flags, 1);   // eRIGID_STATIC
                float r2 = radius * radius;
                for (uint start = 0; ; start += Chunk)
                {
                    uint n = getActors(s, flags, buf, Chunk, start);
                    for (int i = 0; i < n; i++)
                    {
                        long a = Marshal.ReadInt64(buf + i * 8);
                        if (Marshal.ReadInt64(new IntPtr(a)) != staticVt) continue;
                        bounds(new IntPtr(a), box, 1.0f);
                        float* b = (float*)box;
                        float cx = (b[0] + b[3]) * 0.5f - at.x, cy = (b[1] + b[4]) * 0.5f - at.y;
                        if (cx * cx + cy * cy > r2) continue;
                        list.Add((a, new TaleWorlds.Library.Vec3(b[0], b[1], b[2]), new TaleWorlds.Library.Vec3(b[3], b[4], b[5])));
                    }
                    if (n < Chunk) break;
                }
            }
            finally { Marshal.FreeHGlobal(flags); Marshal.FreeHGlobal(buf); Marshal.FreeHGlobal(box); }
            return list.OrderBy(x => ((x.Item2 + x.Item3) * 0.5f).AsVec2.DistanceSquared(at)).ToList();
        }

        /// <summary>TEST ONLY: a static actor's PxActorFlags (getActorFlags 0x15310); bit 3 (8) is eDISABLE_SIMULATION. -1 if it is
        /// not a live NpRigidStatic.</summary>
        public static int StaticActorFlags(long actor)
        {
            IntPtr px = GetModuleHandle("PhysX_64.dll");
            if (px == IntPtr.Zero || !Readable(new IntPtr(actor), 16) || Marshal.ReadInt64(new IntPtr(actor)) != px.ToInt64() + StaticVtRva) return -1;
            var get = (ActorFlagsFn)Marshal.GetDelegateForFunctionPointer(px + 0x15310, typeof(ActorFlagsFn));
            IntPtr buf = Marshal.AllocHGlobal(16);
            try { Marshal.WriteInt64(buf, 0); get(new IntPtr(actor), buf); return Marshal.ReadByte(buf); }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>One line per PxScene of the mission's physics world: actors, its last step's pairs and broadphase work.</summary>
        public static IEnumerable<string> Report(Mission m)
        {
            var scenes = Scenes(m, out string why);
            if (scenes.Count == 0) { yield return $"physx: {why}"; yield break; }
            if (_buf == IntPtr.Zero) { _buf = Marshal.AllocHGlobal(StatsBytes); _flags = Marshal.AllocHGlobal(16); }
            IntPtr vt = Vtbl();
            var nbActors = (GetNbActorsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt + SlotGetNbActors * 8), typeof(GetNbActorsFn));
            var stats = (GetStatsFn)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vt + SlotGetStats * 8), typeof(GetStatsFn));
            foreach ((int w, int off, IntPtr s) in scenes)
            {
                Marshal.WriteInt64(_flags, 1);   // PxActorTypeFlag::eRIGID_STATIC
                uint statics = nbActors(s, _flags);
                Marshal.WriteInt64(_flags, 2);   // eRIGID_DYNAMIC
                uint dynamics = nbActors(s, _flags);
                for (int i = 0; i < StatsBytes; i += 8) Marshal.WriteInt64(_buf + i, 0);
                stats(s, _buf);
                uint F(int i) => (uint)Marshal.ReadInt32(_buf + i * 4);
                // PxSimulationStatistics (4.1): 0 activeConstraints, 1 activeDynamic, 2 activeKinematic, 3 static, 4 dynamic, 5 kinematic,
                // 6-12 shapes by geometry, 13 aggregates, 14 articulations, 15 axisSolverConstraints, 16 compressedContactSize,
                // 17 requiredContactConstraintMemory, 18 peakConstraintMemory, 19 discretePairs, 20 withCacheHits, 21 withContacts,
                // 22 newPairs, 23 lostPairs, 24 newTouches, 25 lostTouches, 26 partitions, 27 bpAdds, 28 bpRemoves, then 7x7 tables:
                // 29 discrete contact pairs, 78 CCD pairs, 127 modified pairs, 176 trigger pairs.
                string shapes = string.Join(", ", Enumerable.Range(0, 7).Where(i => F(6 + i) > 0).Select(i => $"{F(6 + i)} {Geo[i]}"));
                var pairs = new List<(uint N, string What)>();
                for (int a = 0; a < 7; a++)
                    for (int b = 0; b < 7; b++)
                        if (F(29 + a * 7 + b) > 0) pairs.Add((F(29 + a * 7 + b), $"{Geo[a]}-{Geo[b]}"));
                string top = string.Join(", ", pairs.OrderByDescending(x => x.N).Take(6).Select(x => $"{x.N} {x.What}"));
                yield return $"physx scene at scene+0x{w:x} -> world+0x{off:x}: actors {statics} static, {dynamics} dynamic (stats: {F(3)} static, {F(4)} dynamic, {F(5)} kinematic; " +
                             $"active {F(1)} dynamic, {F(2)} kinematic); {F(14)} articulations, {F(13)} aggregates; shapes {shapes}; last step: " +
                             $"{F(19)} contact pairs ({F(21)} touching, {F(20)} cache hits), {F(0)} active constraints, {F(15)} solver rows, {F(26)} partitions, " +
                             $"pairs new {F(22)} / lost {F(23)}, touches new {F(24)} / lost {F(25)}, broadphase adds {F(27)} / removes {F(28)}; " +
                             $"contact memory {F(17) / 1024} KB (peak {F(18) / 1024} KB); pairs by geometry: {top}";
            }
        }
    }
}
