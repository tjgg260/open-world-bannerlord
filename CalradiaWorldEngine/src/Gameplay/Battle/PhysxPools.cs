using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// The memory pages of PhysX's actor pools (G3's big-battle lane, 2026-11-09; the upkeep of physx_park_far_statics). Every
    /// NpRigidStatic and NpRigidDynamic comes from NpFactory's pools (PhysX 4.1.2 PsPool Pool2&lt;T, 4096&gt;: slabs of 4096 bytes
    /// holding 4096 / sizeof(T) elements, pushed to the pool's slab array as it grows and freed only by the pool's destructor,
    /// i.e. with PhysX at game exit). A page holding part of a live slab is committed and readable, so the lever's liveness
    /// reads need no VirtualQuery for an address on a known slab page (the 11-09 rides made ~260 VirtualQuery calls a frame).
    /// Anything else still goes through VirtualQuery.
    /// <list type="bullet">
    /// <item>NpFactory::mInstance at PhysX_64+0x1A22C0 (loaded at 0x2F7DB, NpPhysics::createRigidStatic's call into
    /// NpFactory::createRigidStatic 0x27A90).</item>
    /// <item>The static pool: slab array data at factory+0x8B0, size +0x8B8 (pushed at 0x27B64 through factory+0x6A8+0x208),
    /// elementsPerSlab +0x8C0, used +0x8C4, slab bytes +0x8C8, free list +0x8D0, mutex +0x8D8; element 0xB0 (0x27B7C).</item>
    /// <item>The dynamic pool: slab array data at factory+0x670, size +0x678, elementsPerSlab +0x680, slab bytes +0x688,
    /// free list +0x690; element 0x180 (0x279D4).</item>
    /// </list>
    /// The model's proof, every refresh: the slab array only grows by appending (its earlier entries are compared with the
    /// copy kept, the last one always and a rolling sample of the rest). A shrink or a changed entry means slabs are not what
    /// this assumes: the page set is dropped and never used again this mission (<see cref="Broken"/>), and the report says so.
    /// The array is read without the pool's mutex: each read checks the buffer readable and its pointer and size unchanged
    /// after the copy; a failed read keeps what is known and tries again at the next refresh.
    /// <para>Only for PhysX_64.dll stamp 0x68710503 (PhysxStats checks the build before anything here is used).</para>
    /// </summary>
    internal static unsafe class PhysxPools
    {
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

        private const int FactoryInstance = 0x1A22C0, SampleChecks = 16;
        public const int StaticSize = 0xB0, DynamicSize = 0x180;

        private sealed class Pool
        {
            public readonly int Array, ElementSize;
            public long[] Order = new long[0];   // the slab array as read, in its order
            public int N;
            public long SlabBytes;
            public long SeenData;
            public int Roll;
            public Pool(int array, int elementSize) { Array = array; ElementSize = elementSize; }
        }

        private static readonly Pool _static = new Pool(0x8B0, StaticSize), _dynamic = new Pool(0x670, DynamicSize);
        private static readonly HashSet<long> _pages = new HashSet<long>();
        private static long _factory;
        private static bool _factoryOk;

        /// <summary>Reads that failed a check (kept what was known), slabs found unreadable, entries compared with the copy.</summary>
        public static long ReadFails, SlabsRefused, PrefixChecks;
        /// <summary>VirtualQuery calls made by the refreshes.</summary>
        public static long Queries;
        /// <summary>The slab model failed its proof this mission (an entry changed or the array shrank): the pages are not used.</summary>
        public static bool Broken;
        /// <summary>Why the last read failed or the model broke (for the report).</summary>
        public static string Why = "";

        public static int StaticSlabs => _static.N;
        public static int DynamicSlabs => _dynamic.N;
        public static int Pages => _pages.Count;

        /// <summary>Forget everything (a new mission: the factory is the same, but nothing is assumed).</summary>
        public static void Reset()
        {
            _factory = 0; _factoryOk = false; Broken = false; Why = "";
            _pages.Clear();
            foreach (var p in new[] { _static, _dynamic }) { p.N = 0; p.SlabBytes = 0; p.SeenData = 0; p.Roll = 0; }
        }

        /// <summary>Picks up slabs added since the last refresh. Cheap when nothing changed (two reads a pool).</summary>
        public static void Refresh(IntPtr physx)
        {
            if (physx == IntPtr.Zero || Broken) return;
            _rLo = _rHi = 0;   // (regions are trusted within one refresh only)
            long* inst = (long*)(physx.ToInt64() + FactoryInstance);
            if (!_factoryOk)
            {
                long f = *inst;
                if (f == 0 || !Readable(f, 0x900)) { ReadFails++; Why = "factory not readable"; return; }
                _factory = f; _factoryOk = true;
            }
            else if (*inst != _factory) { Break("the factory moved"); return; }
            RefreshPool(_static);
            if (!Broken) RefreshPool(_dynamic);
        }

        private static void Break(string why)
        {
            Broken = true; Why = why;
            _pages.Clear();
        }

        private static void RefreshPool(Pool p)
        {
            byte* f = (byte*)_factory;
            long data = *(long*)(f + p.Array);
            int size = *(int*)(f + p.Array + 8);
            if (size == p.N && data == p.SeenData) return;
            uint perSlab = *(uint*)(f + p.Array + 0x10), bytes = *(uint*)(f + p.Array + 0x18);
            // Pool2<T, slabBytes>: elementsPerSlab = slabBytes / sizeof(T) (4096 / 0xB0 = 23: the slab's tail is unused)
            if (perSlab == 0 || bytes == 0 || perSlab != bytes / (uint)p.ElementSize || size < 0 || size > 1 << 22)
            {
                ReadFails++; Why = $"pool +0x{p.Array:x}: {size} slabs, {perSlab} a slab, {bytes} bytes (element 0x{p.ElementSize:x})";
                return;
            }
            if (p.SlabBytes != 0 && p.SlabBytes != bytes) { Break($"pool +0x{p.Array:x}: slab bytes {p.SlabBytes} -> {bytes}"); return; }
            if (size < p.N) { Break($"pool +0x{p.Array:x}: slab array shrank {p.N} -> {size}"); return; }
            if (size > 0 && !Readable(data, (long)size * 8)) { ReadFails++; Why = $"pool +0x{p.Array:x}: slab array not readable"; return; }
            long* e = (long*)data;
            // the proof: what was read before is still there, in place (the last entry always, and a rolling sample)
            if (p.N > 0)
            {
                PrefixChecks++;
                if (e[p.N - 1] != p.Order[p.N - 1]) { Break($"pool +0x{p.Array:x}: slab {p.N - 1} changed"); return; }
                for (int k = 0; k < SampleChecks && k < p.N; k++)
                {
                    int i = p.Roll = (p.Roll + 1) % p.N;
                    PrefixChecks++;
                    if (e[i] != p.Order[i]) { Break($"pool +0x{p.Array:x}: slab {i} changed"); return; }
                }
            }
            int from = p.N;
            var add = new long[size - from];
            for (int i = from; i < size; i++) add[i - from] = e[i];
            if (*(long*)(f + p.Array) != data || *(int*)(f + p.Array + 8) != size) { ReadFails++; Why = $"pool +0x{p.Array:x}: grew while read"; return; }
            if (p.Order.Length < size) Array.Resize(ref p.Order, Math.Max(size, p.Order.Length * 2 + 64));
            for (int i = 0; i < add.Length; i++)
            {
                long s = add[i];
                p.Order[from + i] = s;
                if (s == 0 || (s & 0xF) != 0 || !Readable(s, bytes)) { SlabsRefused++; continue; }   // (kept in Order, no pages)
                for (long pg = s >> 12; pg <= (s + bytes - 1) >> 12; pg++) _pages.Add(pg);
            }
            p.N = size; p.SlabBytes = bytes; p.SeenData = data;
        }

        /// <summary>True if [a, a+len) lies on pages of known live slabs (readable while PhysX lives).</summary>
        public static bool Covers(long a, int len)
        {
            if (Broken || _pages.Count == 0) return false;
            long p0 = a >> 12, p1 = (a + len - 1) >> 12;
            return _pages.Contains(p0) && (p1 == p0 || _pages.Contains(p1));
        }

        private static long _rLo, _rHi;   // the last readable region found (within one refresh)

        /// <summary>[a, a+len) committed and readable, region by region (the last region found is reused within a refresh).</summary>
        private static bool Readable(long a, long len)
        {
            const uint readable = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
            long end = a + len;
            if (a >= _rLo && end <= _rHi) return true;
            while (a < end)
            {
                Queries++;
                if (VirtualQuery(new IntPtr(a), out Mbi mi, (UIntPtr)Marshal.SizeOf(typeof(Mbi))) == UIntPtr.Zero) return false;
                if (mi.State != 0x1000 || (mi.Protect & readable) == 0 || (mi.Protect & 0x100) != 0) return false;
                long lo = (long)mi.BaseAddress, hi = lo + (long)mi.RegionSize.ToUInt64();
                if (hi <= a) return false;
                _rLo = lo; _rHi = hi;
                a = hi;
            }
            return true;
        }
    }
}
