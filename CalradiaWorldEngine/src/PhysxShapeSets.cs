using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TaleWorlds.Engine;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// physx_uncached_sets (12-08, the whole map's memory climb; roadmap/WHOLE_MAP_STREAMING_1207.md "The triangle-mesh leak:
    /// the owner"). The engine keeps a body's PhysX shapes in a "shape set" per physics world. For a body it has cooked data
    /// for, the set is shared and found again by (body, scale, material, flags). For a body without (a per-entity body copy:
    /// a mesh-bent wall or fence, a barrier), 0x363ba0 (this build; canon 0x363430) cooks the body's meshes anew on every
    /// call, never looks the set up again, and still hands it to the world's cache, which frees its sets only when the world
    /// ends. In a mission that is nothing. In a streamed world every settlement reload makes such sets again and none goes:
    /// the PhysX triangle-mesh count that never falls.
    /// Two stubs record what the engine does: the call that hands an un-cached set to the cache (canon 0x363ef9 -> 0x363f20)
    /// and the set's destructor (canon 0x3759c0). <see cref="Sweep"/> then looks at a few tracked sets a frame: a set whose
    /// every shape has only the set's own reference is used by no actor; after PhysxShapeSetRules' grace and confirm times
    /// its shapes are released (PxShape::release, which frees their meshes) and its list is emptied. The emptied set object
    /// stays in the cache until the world ends (about 150 bytes), where the engine destroys it as it would have.
    /// Mode 2 only counts (nothing is released): what would go, and whether any set is used again after being unused.
    /// Only for a build EngineMap knows, only over the bytes read; off (no patch at all) at 0.
    /// </summary>
    internal static class PhysxShapeSets
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate uint RefCountFn(IntPtr shape);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void ReleaseFn(IntPtr shape);

        // Canon RVAs (this build, stamp 0x6af2ff4c: 0x364669, 0x364690, 0x376130, 0xb089a8).
        private const int CallSite = 0x363EF9;      // call 0x363f20 at the end of the set maker: rcx = cache, rdx = set, [rsp+0x30] = "cooked data" byte
        private const int Register = 0x363F20;      // the cache's "own this set" (a tree of set pointers at cache+0x48)
        private const int SetDtor = 0x3759C0;       // the set's destructor: mov [rsp+8], rcx first
        private const int SetVtable = 0xB069A0;
        // The owner probe (12-08 redesign, roadmap/WHOLE_MAP_STREAMING_1207.md): the engine's actor object (this build 0x374E00
        // destructor, vtable 0xB08348; canon by the map 0x374690 / 0xB06340). +0x38 its set, +0x68 a bone's actor. Its
        // vt+0x200 (this build 0xFE880, `mov [rcx+0x38],rdx; ret`, not in the map) gives it the set: read from the vtable.
        private const int ActorDtor = 0x374690;
        private const int ActorVtable = 0xB06340;
        private const int ActorGiveSlot = 0x200, ActorSet = 0x38, ActorBone = 0x68;
        private const int SceneWorld = 0x588, SceneWorldVariable = 0x590, WorldCache = 0x210;
        private const int CacheTree = 0x48, TreeRoot = 0x10, TreeCount = 0x20, NodeRight = 0x0, NodeLeft = 0x8, NodeValue = 0x20;
        private const int SetBegin = 0x8, SetEnd = 0x10;
        private const int ShapeRelease = 0x0, ShapeRefCount = 0x28;   // PxShape (PhysX 4.1): release, ..., getReferenceCount (getGeometryType is +0x38, as the engine calls it)
        private const int Slots = 1 << 19;          // ring slots (an event is four; a world load makes 34,000 cached sets before the first tick)
        private const int LooksPerFrame = 256;

        private static IntPtr _ring;                 // [u64 slot count written][Slots x u64]
        private static long _read, _seen;
        private static PhysxShapeSetRules _rules;
        private static IntPtr _setVtable, _physxLo, _physxHi;
        private static readonly Dictionary<IntPtr, RefCountFn> RefFns = new Dictionary<IntPtr, RefCountFn>();
        private static readonly Dictionary<IntPtr, ReleaseFn> RelFns = new Dictionary<IntPtr, ReleaseFn>();
        private static long _lost, _cached1, _cached2;
        private static int _oddRefs;
        private static bool _stopped;

        public static bool Applied { get; private set; }
        private static int Mode;

        public static void Apply()
        {
            try
            {
                Mode = BattleSettings.PhysxUncachedSets;
                if (Mode == 0) return;
                if (!EngineMap.All(out string why, CallSite, Register, SetDtor, SetVtable)) { Log.Info("physx shape sets: off, " + why); return; }
                IntPtr site = EngineMap.At(CallSite), register = EngineMap.At(Register), dtor = EngineMap.At(SetDtor);
                if (Marshal.ReadByte(site) != 0xE8 || site.ToInt64() + 5 + Marshal.ReadInt32(site + 1) != register.ToInt64())
                { Log.Info("physx shape sets: off, the call site is not the call it was read as"); return; }
                if (!EngineMap.Check(SetDtor, new byte[] { 0x48, 0x89, 0x4C, 0x24, 0x08 }))
                { Log.Info("physx shape sets: off, the set destructor does not begin as read"); return; }
                IntPtr physx = GetModuleHandle("PhysX_64.dll");
                if (physx == IntPtr.Zero) { Log.Info("physx shape sets: off, PhysX_64.dll is not loaded"); return; }
                _physxLo = physx;
                _physxHi = physx + Marshal.ReadInt32(physx + Marshal.ReadInt32(physx + 0x3C) + 24 + 56);
                _setVtable = EngineMap.At(SetVtable);
                IntPtr stub = OcclusionLeakPatch.AllocNear(EngineMap.Image, 512);
                if (stub == IntPtr.Zero) { Log.Info("physx shape sets: off, no memory near the engine for the stubs"); return; }
                _ring = Marshal.AllocHGlobal(8 + 8 * Slots);
                for (int i = 0; i < 8 + 8 * Slots; i += 8) Marshal.WriteInt64(_ring, i, 0);

                // Stub A, in place of the call's target: an un-cached set (the byte is 0) is noted, then the cache's own function runs.
                var a = new List<byte>();
                a.AddRange(new byte[] { 0x49, 0xBA }); a.AddRange(BitConverter.GetBytes(_ring.ToInt64()));   // mov r10, ring
                a.AddRange(new byte[] { 0x41, 0xBB, 4, 0, 0, 0 });                       // mov r11d, 4
                a.AddRange(new byte[] { 0xF0, 0x4D, 0x0F, 0xC1, 0x1A });                 // lock xadd [r10], r11
                a.AddRange(new byte[] { 0x41, 0x81, 0xE3 }); a.AddRange(BitConverter.GetBytes(Slots - 1));   // and r11d, Slots - 1
                a.AddRange(new byte[] { 0x4B, 0x89, 0x54, 0xDA, 0x08 });                 // mov [r10 + r11*8 + 8], rdx   (the set)
                a.AddRange(new byte[] { 0x4B, 0x89, 0x4C, 0xDA, 0x10 });                 // mov [r10 + r11*8 + 0x10], rcx (the cache)
                a.AddRange(new byte[] { 0x49, 0x8B, 0x06 });                             // mov rax, [r14]               (the body: r14 is the maker's description on every path here)
                a.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x18 });                 // mov [r10 + r11*8 + 0x18], rax
                a.AddRange(new byte[] { 0x0F, 0xB6, 0x44, 0x24, 0x38 });                 // movzx eax, byte ptr [rsp+0x38] (the caller's [rsp+0x30]: the body's cooked-data byte)
                a.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x20 });                 // mov [r10 + r11*8 + 0x20], rax
                a.AddRange(new byte[] { 0x48, 0xB8 }); a.AddRange(BitConverter.GetBytes(register.ToInt64()));   // tail: mov rax, register
                a.AddRange(new byte[] { 0xFF, 0xE0 });                                   // jmp rax

                // Stub B, at the destructor's entry: the set's address | 1 is noted, then the destructor runs on.
                var b = new List<byte>();
                b.AddRange(new byte[] { 0x48, 0x89, 0x4C, 0x24, 0x08 });                 // mov [rsp+8], rcx   (the five bytes replaced)
                b.AddRange(new byte[] { 0x49, 0xBA }); b.AddRange(BitConverter.GetBytes(_ring.ToInt64()));   // mov r10, ring
                b.AddRange(new byte[] { 0x41, 0xBB, 4, 0, 0, 0 });                       // mov r11d, 4
                b.AddRange(new byte[] { 0xF0, 0x4D, 0x0F, 0xC1, 0x1A });                 // lock xadd [r10], r11
                b.AddRange(new byte[] { 0x41, 0x81, 0xE3 }); b.AddRange(BitConverter.GetBytes(Slots - 1));   // and r11d, Slots - 1
                b.AddRange(new byte[] { 0x48, 0x8D, 0x41, 0x01 });                       // lea rax, [rcx + 1]
                b.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x08 });                 // mov [r10 + r11*8 + 8], rax
                b.AddRange(new byte[] { 0x48, 0xB8 }); b.AddRange(BitConverter.GetBytes((dtor + 5).ToInt64()));   // mov rax, dtor + 5
                b.AddRange(new byte[] { 0xFF, 0xE0 });                                   // jmp rax

                IntPtr stubB = stub + 128;
                Marshal.Copy(a.ToArray(), 0, stub, a.Count);
                Marshal.Copy(b.ToArray(), 0, stubB, b.Count);
                FlushInstructionCache(GetCurrentProcess(), stub, (UIntPtr)256);
                _rules = new PhysxShapeSetRules(Mode == 2);
                if (Mode == 2) _rules.OnCookedMade = (cache, body) => { if (Asked.Count < 4096) Asked.Enqueue(new KeyValuePair<long, long>(cache, body)); };

                VirtualProtect(site + 1, (UIntPtr)4, 0x40, out uint old);
                Marshal.WriteInt32(site + 1, (int)(stub.ToInt64() - (site.ToInt64() + 5)));
                VirtualProtect(site + 1, (UIntPtr)4, old, out _);
                FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)5);

                byte[] jump = new byte[5];
                jump[0] = 0xE9;
                BitConverter.GetBytes((int)(stubB.ToInt64() - (dtor.ToInt64() + 5))).CopyTo(jump, 1);
                VirtualProtect(dtor, (UIntPtr)5, 0x40, out old);
                Marshal.Copy(jump, 0, dtor, 5);
                VirtualProtect(dtor, (UIntPtr)5, old, out _);
                FlushInstructionCache(GetCurrentProcess(), dtor, (UIntPtr)5);

                if (Mode >= 2) _owners = InstallOwnerProbe(stub + 256);   // (mode 3 too: the release log names each set's owner)

                Applied = true;
                Log.Info("code patch: un-cached physics shape sets are tracked" + (Mode == 2 ? " (observe only: nothing is released)" : " and released when no actor uses them"));
            }
            catch (Exception e)
            {
                Log.Info($"physx shape sets patch failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool _owners;

        /// <summary>The ring's event prologue: r11 = the event's first slot index (r10 = the ring). Clobbers r10, r11 only.</summary>
        private static void RingPrologue(List<byte> c)
        {
            c.AddRange(new byte[] { 0x49, 0xBA }); c.AddRange(BitConverter.GetBytes(_ring.ToInt64()));   // mov r10, ring
            c.AddRange(new byte[] { 0x41, 0xBB, 4, 0, 0, 0 });                       // mov r11d, 4
            c.AddRange(new byte[] { 0xF0, 0x4D, 0x0F, 0xC1, 0x1A });                 // lock xadd [r10], r11
            c.AddRange(new byte[] { 0x41, 0x81, 0xE3 }); c.AddRange(BitConverter.GetBytes(Slots - 1));   // and r11d, Slots - 1
        }

        /// <summary>Mode 2's owner probe (counts only, nothing released): stub C at the actor object's destructor notes
        /// (actor | 2, its set, its bone's actor); stub D in place of the actor's "give it a set" (vt+0x200) does the
        /// engine's one store, then notes (actor | 3, the set). Both only add ring events. False (and nothing patched) when
        /// either site's bytes are not as read.</summary>
        private static bool InstallOwnerProbe(IntPtr at)
        {
            if (!EngineMap.All(out string why, ActorDtor, ActorVtable)) { Log.Info("physx shape sets: owner probe off, " + why); return false; }
            IntPtr dtor = EngineMap.At(ActorDtor);
            if (!EngineMap.Check(ActorDtor, new byte[] { 0x48, 0x89, 0x4C, 0x24, 0x08 }))
            { Log.Info("physx shape sets: owner probe off, the actor destructor does not begin as read"); return false; }
            IntPtr give = Marshal.ReadIntPtr(EngineMap.At(ActorVtable) + ActorGiveSlot);
            byte[] g = new byte[6];
            Marshal.Copy(give, g, 0, 6);
            if (g[0] != 0x48 || g[1] != 0x89 || g[2] != 0x51 || g[3] != 0x38 || g[4] != 0xC3 || g[5] != 0xCC)
            { Log.Info("physx shape sets: owner probe off, the actor's give-a-set is not `mov [rcx+0x38],rdx; ret`"); return false; }

            // Stub C, at the destructor's entry.
            var c = new List<byte>();
            c.AddRange(new byte[] { 0x48, 0x89, 0x4C, 0x24, 0x08 });                 // mov [rsp+8], rcx   (the five bytes replaced)
            RingPrologue(c);
            c.AddRange(new byte[] { 0x48, 0x8D, 0x41, 0x02 });                       // lea rax, [rcx + 2]
            c.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x08 });                 // mov [r10 + r11*8 + 8], rax
            c.AddRange(new byte[] { 0x48, 0x8B, 0x41, (byte)ActorSet });             // mov rax, [rcx + 0x38]
            c.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x10 });                 // mov [r10 + r11*8 + 0x10], rax
            c.AddRange(new byte[] { 0x48, 0x8B, 0x41, (byte)ActorBone });            // mov rax, [rcx + 0x68]
            c.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x18 });                 // mov [r10 + r11*8 + 0x18], rax
            c.AddRange(new byte[] { 0x48, 0xB8 }); c.AddRange(BitConverter.GetBytes((dtor + 5).ToInt64()));   // mov rax, dtor + 5
            c.AddRange(new byte[] { 0xFF, 0xE0 });                                   // jmp rax

            // Stub D, in place of the give function (5 bytes, int3 padding after).
            var d = new List<byte>();
            d.AddRange(new byte[] { 0x48, 0x89, 0x51, (byte)ActorSet });             // mov [rcx + 0x38], rdx   (the engine's own store)
            RingPrologue(d);
            d.AddRange(new byte[] { 0x48, 0x8D, 0x41, 0x03 });                       // lea rax, [rcx + 3]
            d.AddRange(new byte[] { 0x4B, 0x89, 0x44, 0xDA, 0x08 });                 // mov [r10 + r11*8 + 8], rax
            d.AddRange(new byte[] { 0x4B, 0x89, 0x54, 0xDA, 0x10 });                 // mov [r10 + r11*8 + 0x10], rdx
            d.Add(0xC3);                                                             // ret
            if (c.Count > 128 || d.Count > 128) { Log.Info("physx shape sets: owner probe off, a stub is too long"); return false; }

            IntPtr stubC = at, stubD = at + 128;
            Marshal.Copy(c.ToArray(), 0, stubC, c.Count);
            Marshal.Copy(d.ToArray(), 0, stubD, d.Count);
            FlushInstructionCache(GetCurrentProcess(), at, (UIntPtr)256);
            JumpAt(dtor, stubC);
            JumpAt(give, stubD);
            Log.Info("physx shape sets: owner probe on (actor deaths and set hand-overs counted)");
            return true;
        }

        private static void JumpAt(IntPtr site, IntPtr to)
        {
            byte[] jump = new byte[5];
            jump[0] = 0xE9;
            BitConverter.GetBytes((int)(to.ToInt64() - (site.ToInt64() + 5))).CopyTo(jump, 1);
            VirtualProtect(site, (UIntPtr)5, 0x40, out uint old);
            Marshal.Copy(jump, 0, site, 5);
            VirtualProtect(site, (UIntPtr)5, old, out _);
            FlushInstructionCache(GetCurrentProcess(), site, (UIntPtr)5);
        }

        /// <summary>Every application tick: the stubs' new events into the table. An event is read one tick after its
        /// counter moved, so its two slots are surely written.</summary>
        public static void Tick()
        {
            if (!Applied) return;
            long count = Marshal.ReadInt64(_ring);
            if (_seen > _read)
            {
                _read = _rules.Drain(ReadSlot, _read, _seen, Slots, Environment.TickCount, out long lost);
                _lost += lost;
            }
            _seen = count;
        }

        private static readonly Func<long, long> ReadSlot = i => Marshal.ReadInt64(_ring, 8 + 8 * (int)i);

        /// <summary>Every tick of the streamed world: a few tracked sets are looked at; the ones PhysxShapeSetRules says
        /// to release are (mode 1).</summary>
        public static void Sweep(Scene scene)
        {
            if (!Applied || _stopped || scene == null) return;
            IntPtr sp = TerrainLod.ScenePointer(scene);
            if (sp == IntPtr.Zero) return;
            long c1 = CacheOf(Marshal.ReadIntPtr(sp + SceneWorld)), c2 = CacheOf(Marshal.ReadIntPtr(sp + SceneWorldVariable));
            _cached1 = c1 == 0 ? 0 : Marshal.ReadInt64(new IntPtr(c1) + CacheTree + TreeCount);
            _cached2 = c2 == 0 ? 0 : Marshal.ReadInt64(new IntPtr(c2) + CacheTree + TreeCount);
            int now = Environment.TickCount;
            for (int k = 0; k < 64 && Asked.Count > 0; k++)
            {
                KeyValuePair<long, long> q = Asked.Dequeue();
                if (q.Key != 0 && (q.Key == c1 || q.Key == c2)) CountRecords(new IntPtr(q.Key), q.Value);
            }
            for (int k = 0; k < LooksPerFrame; k++)
            {
                long set = _rules.NextDue(now, out long cache);
                if (set == 0) break;
                ShapeSetLook look = cache != 0 && (cache == c1 || cache == c2) ? Probe(new IntPtr(set), new IntPtr(cache)) : ShapeSetLook.Gone;
                _lookCache = cache;
                if (_rules.Look(set, look, now)) Release(new IntPtr(set));
                if (_stopped) return;
            }
        }

        private static long CacheOf(IntPtr world) => world == IntPtr.Zero ? 0 : Marshal.ReadInt64(world + WorldCache);

        /// <summary>Read-only: is this still a set of that cache, and does any actor hold one of its shapes?</summary>
        private static ShapeSetLook Probe(IntPtr set, IntPtr cache)
        {
            if (!InTree(cache + CacheTree, set.ToInt64())) return ShapeSetLook.Gone;
            if (Marshal.ReadIntPtr(set) != _setVtable) return ShapeSetLook.Gone;
            long begin = Marshal.ReadInt64(set + SetBegin), end = Marshal.ReadInt64(set + SetEnd);
            long n = (end - begin) / 8;
            if (begin == 0 || n <= 0 || n > 4096 || ((end - begin) & 7) != 0) return ShapeSetLook.Gone;   // (an empty set holds nothing to release)
            for (long i = 0; i < n; i++)
            {
                IntPtr shape = Marshal.ReadIntPtr(new IntPtr(begin + 8 * i));
                if (shape == IntPtr.Zero) return ShapeSetLook.Gone;
                IntPtr vt = Marshal.ReadIntPtr(shape);
                if (vt.ToInt64() < _physxLo.ToInt64() || vt.ToInt64() >= _physxHi.ToInt64()) return ShapeSetLook.Gone;
                IntPtr fn = Marshal.ReadIntPtr(vt + ShapeRefCount);
                if (!RefFns.TryGetValue(fn, out RefCountFn refs)) RefFns[fn] = refs = Marshal.GetDelegateForFunctionPointer<RefCountFn>(fn);
                uint rc = refs(shape);
                if (rc == 0 || rc > 1u << 20)
                {
                    // Not a reference count: the reading of PxShape's table is wrong for this PhysX. Nothing more is touched.
                    if (++_oddRefs >= 8) { _stopped = true; Log.Info($"physx shape sets: stopped, a shape answered {rc} for its reference count"); }
                    return ShapeSetLook.Gone;
                }
                if (rc >= 2) return ShapeSetLook.InUse;
            }
            return ShapeSetLook.Unused;
        }

        // Mode 2's question about the cached kind: when a cached set is made, how many records does its body already have in the
        // cache's look-up (hash by body at cache+0x20 / +0x28; a node: body +0, records +8 .. +0x10, next +0x28; a record, 0x38
        // bytes: set +0, scale +8, material +0x18, flags +0x20 .. +0x2c, +0x30, +0x34)? One = a body the cache never saw (a new
        // body object at each reload); more = the same body missed the look-up, and the first samples are logged field by field.
        private static readonly Queue<KeyValuePair<long, long>> Asked = new Queue<KeyValuePair<long, long>>();
        private static long _bodiesNew, _bodiesAgain, _bodiesNotFound;
        private static int _samples;

        private static long _lookCache;

        /// <summary>The look-up record of a cached set (the hash's node for its body, then the record whose set it is), or zero.</summary>
        private static IntPtr RecordOf(IntPtr cache, long body, long set)
        {
            long buckets = Marshal.ReadInt64(cache + 0x20);
            uint count = (uint)Marshal.ReadInt32(cache + 0x28);
            if (buckets == 0 || count == 0) return IntPtr.Zero;
            long node = Marshal.ReadInt64(new IntPtr(buckets + 8 * (long)((ulong)body % count)));
            for (int depth = 0; node != 0 && depth < 256; depth++, node = Marshal.ReadInt64(new IntPtr(node + 0x28)))
            {
                if (Marshal.ReadInt64(new IntPtr(node)) != body) continue;
                long begin = Marshal.ReadInt64(new IntPtr(node + 8)), end = Marshal.ReadInt64(new IntPtr(node + 0x10));
                if (begin == 0 || end < begin || (end - begin) / 0x38 > 1 << 20) return IntPtr.Zero;
                for (long r = begin; r + 0x38 <= end; r += 0x38)
                    if (Marshal.ReadInt64(new IntPtr(r)) == set) return new IntPtr(r);
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        private static void CountRecords(IntPtr cache, long body)
        {
            if (body == 0) return;
            long buckets = Marshal.ReadInt64(cache + 0x20);
            uint count = (uint)Marshal.ReadInt32(cache + 0x28);
            if (buckets == 0 || count == 0) return;
            long node = Marshal.ReadInt64(new IntPtr(buckets + 8 * (long)((ulong)body % count)));
            for (int depth = 0; node != 0 && depth < 256; depth++, node = Marshal.ReadInt64(new IntPtr(node + 0x28)))
            {
                if (Marshal.ReadInt64(new IntPtr(node)) != body) continue;
                long begin = Marshal.ReadInt64(new IntPtr(node + 8)), end = Marshal.ReadInt64(new IntPtr(node + 0x10));
                long n = (end - begin) / 0x38;
                if (n <= 1) { _bodiesNew++; return; }
                _bodiesAgain++;
                if (_samples++ < 16 && n < 4096)
                {
                    IntPtr name = Marshal.ReadIntPtr(new IntPtr(body + 0x18));
                    var sb = new System.Text.StringBuilder($"physx shape sets: body {(name == IntPtr.Zero ? "?" : Marshal.PtrToStringAnsi(name))} has {n} records:");
                    for (long i = Math.Max(0, n - 3); i < n; i++)
                    {
                        IntPtr r = new IntPtr(begin + 0x38 * i);
                        float f(int o) => BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(r + o)), 0);
                        sb.Append($" [scale {f(8):R} {f(0xC):R} {f(0x10):R} material {Marshal.ReadInt64(r + 0x18):X} flags {Marshal.ReadInt32(r + 0x20):X} {Marshal.ReadInt32(r + 0x24):X} {Marshal.ReadInt32(r + 0x28):X} {Marshal.ReadInt32(r + 0x2C):X} +30 {Marshal.ReadInt32(r + 0x30):X} +34 {f(0x34):R}]");
                    }
                    Log.Info(sb.ToString());
                }
                return;
            }
            _bodiesNotFound++;
        }

        /// <summary>The cache's tree of sets (nodes: right +0, left +8, value +0x20; the anchor's +0x10 is the root).</summary>
        private static bool InTree(IntPtr anchor, long value)
        {
            long node = Marshal.ReadInt64(anchor + TreeRoot);
            for (int depth = 0; node != 0 && depth < 64; depth++)
            {
                long v = Marshal.ReadInt64(new IntPtr(node) + NodeValue);
                if (v == value) return true;
                node = Marshal.ReadInt64(new IntPtr(node) + ((ulong)value < (ulong)v ? NodeLeft : NodeRight));
            }
            return false;
        }

        /// <summary>The set's shapes lose the set's reference (each had no other: PhysX frees it and its mesh), and the
        /// set's list is emptied, so the engine's own destructor at the world's end finds nothing to release twice.</summary>
        private static void Release(IntPtr set)
        {
            // A cached set first loses its look-up record (the record's material becomes a value no material has: one
            // 8-byte write), so the engine can never hand the emptied set to a new actor; without the record, hands off.
            // Mode 3 (a test level, 12-08): the cached kind is left alone; only un-cached sets are released. Run 20261208_112734
            // (mode 1) broke the rider's mesh into shards; 20261208_113749 (the terrain switches alone) did not.
            if (Mode == 3 && _rules.IsCooked(set.ToInt64())) { _rules.OnNoRecord(set.ToInt64()); return; }
            if (_rules.IsCooked(set.ToInt64()))
            {
                long cache = _lookCache, body = _rules.BodyOf(set.ToInt64());
                IntPtr record = cache == 0 || body == 0 ? IntPtr.Zero : RecordOf(new IntPtr(cache), body, set.ToInt64());
                if (record == IntPtr.Zero) { _rules.OnNoRecord(set.ToInt64()); return; }
                Marshal.WriteInt64(record + 0x18, 1);
            }
            long begin = Marshal.ReadInt64(set + SetBegin), end = Marshal.ReadInt64(set + SetEnd);
            int n = (int)((end - begin) / 8);
            if (Mode == 3 && _releaseLines < 4000) LogRelease(set, begin, n);
            Marshal.WriteInt64(set + SetEnd, begin);
            for (int i = 0; i < n; i++)
            {
                IntPtr shape = Marshal.ReadIntPtr(new IntPtr(begin + 8 * i));
                Marshal.WriteInt64(new IntPtr(begin + 8 * i), 0);
                IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(shape) + ShapeRelease);
                if (!RelFns.TryGetValue(fn, out ReleaseFn release)) RelFns[fn] = release = Marshal.GetDelegateForFunctionPointer<ReleaseFn>(fn);
                release(shape);
            }
            _rules.OnReleased(set.ToInt64(), n);
        }

        private static int _releaseLines;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GeomTypeFn(IntPtr shape);
        private static readonly Dictionary<IntPtr, GeomTypeFn> TypeFns = new Dictionary<IntPtr, GeomTypeFn>();

        /// <summary>Mode 3's shard hunt (12-08): one line a released set, before its shapes go: the set, its owner (dead how long,
        /// bone or not), and per shape (up to 4) its pointer, PhysX reference count, geometry type (vtable +0x38) and userData
        /// (+0x10), so the last sets released before a shot shows shards can be named.</summary>
        private static void LogRelease(IntPtr set, long begin, int n)
        {
            _releaseLines++;
            var sb = new System.Text.StringBuilder(256);
            sb.Append("physx shape sets: release ").Append(_releaseLines).Append(" set ").Append(set.ToInt64().ToString("X"))
              .Append(" (").Append(_rules.Describe(set.ToInt64(), Environment.TickCount)).Append("), ").Append(n).Append(" shapes:");
            for (int i = 0; i < n && i < 4; i++)
            {
                IntPtr shape = Marshal.ReadIntPtr(new IntPtr(begin + 8 * i));
                IntPtr vt = Marshal.ReadIntPtr(shape);
                IntPtr rf = Marshal.ReadIntPtr(vt + ShapeRefCount), tf = Marshal.ReadIntPtr(vt + 0x38);
                if (!RefFns.TryGetValue(rf, out RefCountFn refs)) RefFns[rf] = refs = Marshal.GetDelegateForFunctionPointer<RefCountFn>(rf);
                if (!TypeFns.TryGetValue(tf, out GeomTypeFn type)) TypeFns[tf] = type = Marshal.GetDelegateForFunctionPointer<GeomTypeFn>(tf);
                sb.Append(' ').Append(shape.ToInt64().ToString("X")).Append(" rc ").Append(refs(shape)).Append(" geom ").Append(type(shape))
                  .Append(" ud ").Append(Marshal.ReadInt64(shape + 0x10).ToString("X"));
            }
            Log.Info(sb.ToString());
        }

        /// <summary>For the ride's memory lines and the settlement lines: what was made, what went, what is tracked.</summary>
        public static string Summary()
        {
            if (!Applied) return "";
            PhysxShapeSetRules r = _rules;
            return $", un-cached shape sets: {r.Made} made, {r.Tracked} tracked ({r.UnusedNow()} unused), " +
                   (Mode == 2 ? $"{r.Released} would be released" : $"{r.Released} released ({r.ReleasedShapes} shapes)") +
                   $", {r.BackInUse} back in use (longest {r.BackInUseLongestMs} ms unused), {r.EngineFreed} freed by the engine, {r.Dropped} dropped" +
                   (_lost > 0 ? $", {_lost} events lost" : "") + (_stopped ? ", STOPPED" : "") +
                   $"; the caches hold {_cached1} + {_cached2} sets; cached kind: {r.CookedMade} made, {r.CookedHits} look-up hits, " +
                   (Mode == 2 ? $"{r.CookedUnused} unused 30 s, {r.CookedBackInUse} of them used again" : $"{r.CookedReleased} released, {r.CookedNoRecord} without a record") +
                   (Mode == 2 ? $"; a cached set's body had one record {_bodiesNew} times, more {_bodiesAgain}, none {_bodiesNotFound}" : "") +
                   (_owners ? $"; owners: {r.Given} hand-overs ({r.GivenTracked} of tracked sets), most actors for one set {r.MostGiven} " +
                              $"(cached kind {r.MostGivenCooked}), {r.ActorDeaths} actor deaths ({r.BoneDeaths} with a bone, {r.DeathsOwnerUnseen} of an unseen owner); " +
                              $"new rule {r.NewRuleCandidates} candidates; old rule's sets by owner: alive {r.OldRuleOwnerAlive}, dead {r.OldRuleOwnerDead}, never seen {r.OldRuleOwnerUnseen}" : "");
        }
    }
}
