using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// A shadow of one PxScene's actor list (NpScene::mRigidActors), swept cheaply (G3's big-battle lane, 2026-11-09; the
    /// census of physx_park_far_statics). NpScene::getActors (0x3BA40) walks the whole array and reads each actor's concrete
    /// type at +8 (5 dynamic, 6 static): a cache miss per actor, ~30 ms over the stepped world's ~630k statics. Actors come from
    /// NpFactory's pools (the static pool's free list at factory+0x8D0, popped at 0x27BB4; the dynamic one at +0x690, 0x27A05),
    /// whose slabs live as long as PhysX, so an address keeps its type for the session: a slot holding the pointer it held at the
    /// last sweep holds an actor of the same type, and only slots whose pointer changed are read. One sequential pass over the
    /// pointers (data NpScene+0x23D8, size +0x23E0) instead of a walk over the actors.
    /// <para>Not thread-safe; the caller decides what it holds while sweeping (FarStaticParking sweeps under the world lock).</para>
    /// </summary>
    internal sealed unsafe class RigidActorShadow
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

        private const int RigidActorsData = 0x23D8, RigidActorsSize = 0x23E0;
        public const int TypeDynamic = 5, TypeStatic = 6;

        private long[] _ptr = new long[0];
        private byte[] _type = new byte[0];
        private int _n;
        private IntPtr _scene;
        private readonly long[] _regionLo = new long[64], _regionHi = new long[64];
        /// <summary>VirtualQuery calls so far (the region cache's misses).</summary>
        public long Queries;
        /// <summary>Addresses found inside PhysX's pool slabs (PhysxPools; no VirtualQuery), when <see cref="UsePools"/> is set.</summary>
        public long PoolHits;
        /// <summary>Check PhysxPools' known slabs before the region cache (the caller refreshes them).</summary>
        public bool UsePools;
        /// <summary>With <see cref="UsePools"/>: addresses outside every known slab (sent on to the region cache / VirtualQuery),
        /// and the first few of them.</summary>
        public long Fallbacks;
        public readonly List<long> FallbackSamples = new List<long>();
        private int _regions;

        /// <summary>The last sweep's dynamics (every one, each sweep).</summary>
        public readonly List<long> Dynamics = new List<long>();
        /// <summary>The last sweep's statics in slots whose pointer changed (new actors, and actors moved between slots).</summary>
        public readonly List<long> ChangedStatics = new List<long>();
        /// <summary>The last sweep: slots, slots read again, slots neither dynamic nor static (unreadable or another type).</summary>
        public int Slots, Changed, Odd;

        public void Reset() { _n = 0; _scene = IntPtr.Zero; }

        /// <summary>Sweeps the scene's actor list. False if the list is not readable or a slot is neither a dynamic nor a static
        /// (then nothing of this sweep is to be trusted).</summary>
        public bool Sweep(IntPtr npScene)
        {
            Dynamics.Clear(); ChangedStatics.Clear();
            Slots = Changed = Odd = 0;
            if (!PhysxStats.Readable(npScene + RigidActorsData, 16)) return false;
            IntPtr data = Marshal.ReadIntPtr(npScene + RigidActorsData);
            int n = Marshal.ReadInt32(npScene + RigidActorsSize);
            if (n < 0 || n > 8_000_000 || (n > 0 && !PhysxStats.Readable(data, n * 8))) return false;
            if (npScene != _scene) { _scene = npScene; _n = 0; }
            if (_ptr.Length < n) { int cap = n + n / 4 + 1024; Array.Resize(ref _ptr, cap); Array.Resize(ref _type, cap); }
            _regions = 0;
            int changed = 0, odd = 0, known = Math.Min(n, _n);
            long* p = (long*)data;
            fixed (long* sp = _ptr)
            fixed (byte* st = _type)
            {
                for (int i = 0; i < n; i++)
                {
                    long a = p[i];
                    bool fresh = i >= known || sp[i] != a;
                    if (fresh)
                    {
                        changed++;
                        bool ok = Readable16(a);
                        st[i] = ok ? (byte)*(ushort*)(a + 8) : (byte)0;
                        sp[i] = ok ? a : 0;   // (an unreadable slot is read again next time)
                    }
                    byte t = st[i];
                    if (t == TypeDynamic) Dynamics.Add(a);
                    else if (t == TypeStatic) { if (fresh) ChangedStatics.Add(a); }
                    else odd++;
                }
            }
            _n = n;
            Slots = n; Changed = changed; Odd = odd;
            return odd == 0;
        }

        /// <summary>The list's tail only (cheap enough for every frame): new actors are pushed at the end, so the slots from the
        /// shadow's last size minus <paramref name="back"/> to the list's size are compared and the changed ones read and taken
        /// into the shadow (a later full sweep does not report them again). Their dynamics and statics are appended to the
        /// lists given. False if the list is not readable or the shadow is empty (a full sweep is due).</summary>
        public bool SweepTail(IntPtr npScene, int back, List<long> newDynamics, List<long> newStatics)
        {
            if (npScene != _scene || _n == 0) return false;
            IntPtr data = Marshal.ReadIntPtr(npScene + RigidActorsData);
            int n = Marshal.ReadInt32(npScene + RigidActorsSize);
            if (n < 0 || n > 8_000_000 || (n > 0 && !PhysxStats.Readable(data, n * 8))) return false;
            if (_ptr.Length < n) { int cap = n + n / 4 + 1024; Array.Resize(ref _ptr, cap); Array.Resize(ref _type, cap); }
            int from = Math.Max(0, Math.Min(n, _n) - back);
            long* p = (long*)data;
            fixed (long* sp = _ptr)
            fixed (byte* st = _type)
            {
                for (int i = from; i < n; i++)
                {
                    long a = p[i];
                    if (i < _n && sp[i] == a) continue;
                    bool ok = Readable16(a);
                    byte t = ok ? (byte)*(ushort*)(a + 8) : (byte)0;
                    st[i] = t;
                    sp[i] = ok ? a : 0;
                    if (t == TypeDynamic) newDynamics.Add(a);
                    else if (t == TypeStatic) newStatics.Add(a);
                }
            }
            if (n > _n) _n = n;   // (a shrink is left to the full sweep: slots past the size are not read)
            return true;
        }

        /// <summary>16 bytes at an address readable, through the regions this sweep has already queried.</summary>
        public bool Readable16(long a)
        {
            if (a < 0x10000) return false;
            if (UsePools)
            {
                if (PhysxPools.Covers(a, 16)) { PoolHits++; return true; }   // inside a PhysX pool slab: readable while PhysX lives
                Fallbacks++;   // outside every known slab: the old path below (the slab model's proof is that this stays ~0)
                if (FallbackSamples.Count < 4) FallbackSamples.Add(a);
            }
            for (int r = 0; r < _regions; r++) if (a >= _regionLo[r] && a + 16 <= _regionHi[r]) return true;
            Queries++;
            if (VirtualQuery(new IntPtr(a), out Mbi mi, (UIntPtr)Marshal.SizeOf(typeof(Mbi))) == UIntPtr.Zero) return false;
            const uint readable = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
            if (mi.State != 0x1000 || (mi.Protect & readable) == 0 || (mi.Protect & 0x100) != 0) return false;
            long lo = (long)mi.BaseAddress, hi = lo + (long)mi.RegionSize.ToUInt64();
            int k = _regions < _regionLo.Length ? _regions++ : (int)((a >> 16) & 63);
            _regionLo[k] = lo; _regionHi[k] = hi;
            return a + 16 <= hi;
        }

        /// <summary>Forget the region cache (memory may have been freed since).</summary>
        public void ForgetRegions() => _regions = 0;
    }
}
