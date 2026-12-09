using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// Records every caller's change of a static PhysX actor's eDISABLE_SIMULATION flag (physx_park_far_statics' "the engine's
    /// own flag changes win"; G3's big-battle lane, 2026-11-09).
    /// <list type="bullet">
    /// <item>NpRigidStatic's vtable (PhysX_64 4.1.2, stamp 0x68710503: 0x174EC8) slot 10 (+0x50) is setActorFlag 0x33D30 (this,
    /// PxActorFlag::Enum, bool) and slot 11 (+0x58) setActorFlags 0x33F00 (this, const PxActorFlags&amp;: one byte); both take
    /// their special path for flag 8 (eDISABLE_SIMULATION). Each slot points at a leaf cave that records (actor, flag 8 after
    /// the call) into a ring and jumps to the original with the original arguments. setActorFlag records only flag 8 calls;
    /// setActorFlags records every call (bit 1 of the value marks it).</item>
    /// <item>Every caller from outside PhysX calls through the vtable (TaleWorlds.Native reaches PhysX objects only that way:
    /// SetPhysicsState, scripts, MoverBodies' parking). FarStaticParking calls 0x33D30 directly, so its own calls are not
    /// recorded.</item>
    /// <item>The record is written before the original runs (the value first, then the actor, which publishes it: x86 stores
    /// are seen in order), so a drain after a batch sees every engine change that could have landed under it.</item>
    /// <item>Ring: 65536 records of 16 bytes; the index counts every record; a reader that falls a lap behind counts the loss.
    /// Removed at the mission's end (the cave stays: a thread may be inside it).</item>
    /// </list>
    /// </summary>
    internal static unsafe class StaticFlagWatch
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);

        private const uint PhysxStamp = 0x68710503, PhysxSizeOfImage = 0x1BB000;
        private const int StaticVt = 0x174EC8, SetFlag = 0x33D30, SetFlags = 0x33F00;
        public const int RingEntries = 65536;
        private const int Idx = 0x200, Orig10 = 0x208, Orig11 = 0x210, RingAt = 0x1000, CaveBytes = RingAt + RingEntries * 16;

        private static IntPtr _px, _cave, _slot10, _slot11;
        private static long _orig10, _orig11;
        private static uint _read;
        public static long Lost { get; private set; }
        public static long Seen { get; private set; }
        public static bool Active => _slot10 != IntPtr.Zero;
        public static string Status { get; private set; } = "not asked for";

        public static bool Install()
        {
            if (Active) return true;
            try
            {
                _px = GetModuleHandle("PhysX_64.dll");
                if (_px == IntPtr.Zero) { Status = "PhysX_64.dll not loaded"; return false; }
                int pe = Marshal.ReadInt32(_px + 0x3C);
                uint stamp = (uint)Marshal.ReadInt32(_px + pe + 8), size = (uint)Marshal.ReadInt32(_px + pe + 0x50);
                if (stamp != PhysxStamp || size != PhysxSizeOfImage) { Status = $"PhysX_64.dll stamp {stamp:x8} / {size:x}, not the build read"; return false; }
                IntPtr s10 = _px + StaticVt + 0x50, s11 = _px + StaticVt + 0x58;
                if (Marshal.ReadInt64(s10) != _px.ToInt64() + SetFlag) { Status = "setActorFlag slot does not hold 0x33D30 (another hook on it?)"; return false; }
                if (Marshal.ReadInt64(s11) != _px.ToInt64() + SetFlags) { Status = "setActorFlags slot does not hold 0x33F00 (another hook on it?)"; return false; }
                _cave = VirtualAlloc(IntPtr.Zero, (UIntPtr)CaveBytes, 0x3000, 0x40);
                if (_cave == IntPtr.Zero) { Status = "no memory"; return false; }
                long at = _cave.ToInt64();
                Marshal.WriteInt32(_cave + Idx, 0);
                Marshal.WriteInt64(_cave + Orig10, Marshal.ReadInt64(s10));
                Marshal.WriteInt64(_cave + Orig11, Marshal.ReadInt64(s11));
                byte[] c10 = Cave(at, plural: false), c11 = Cave(at + 0x80, plural: true);
                if (c10.Length > 0x80 || c11.Length > 0x80) { Status = "cave too long"; return false; }
                Marshal.Copy(c10, 0, _cave, c10.Length);
                Marshal.Copy(c11, 0, _cave + 0x80, c11.Length);
                _read = 0; Lost = 0; Seen = 0;
                _orig10 = Marshal.ReadInt64(s10); _orig11 = Marshal.ReadInt64(s11);
                Swap(s10, at); _slot10 = s10;
                Swap(s11, at + 0x80); _slot11 = s11;
                Status = "on: static setActorFlag(eDISABLE_SIMULATION) and setActorFlags recorded";
                return true;
            }
            catch (Exception e) { Status = $"failed: {e.GetType().Name}: {e.Message}"; return false; }
        }

        public static void Remove()
        {
            if (!Active) return;
            Swap(_slot10, _orig10); _slot10 = IntPtr.Zero;
            Swap(_slot11, _orig11); _slot11 = IntPtr.Zero;
            Status = "removed";
        }

        /// <summary>The records since the last drain, oldest first: (actor, flag 8 after the call, through setActorFlags).
        /// A record whose actor is not written yet ends the drain (it is read next time).</summary>
        public static void Drain(List<(long Actor, bool Disabled, bool Plural)> into)
        {
            if (_cave == IntPtr.Zero) return;
            uint idx = (uint)Marshal.ReadInt32(_cave + Idx);
            if (idx - _read > RingEntries) { Lost += idx - _read - RingEntries; _read = idx - RingEntries; }
            byte* ring = (byte*)(_cave + RingAt);
            for (; _read != idx; _read++)
            {
                long* rec = (long*)(ring + (_read % RingEntries) * 16);
                long actor = System.Threading.Volatile.Read(ref rec[0]);
                if (actor == 0) break;   // claimed, not written yet
                long v = rec[1];
                rec[0] = 0;
                into.Add((actor, (v & 1) != 0, (v & 2) != 0));
                Seen++;
            }
        }

        private static void Swap(IntPtr slot, long value)
        {
            VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old);
            Marshal.WriteInt64(slot, value);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
        }

        // rcx = the actor; setActorFlag: edx = flag, r8b = value; setActorFlags: rdx = &flags (one byte). Only rax, r10, r11 and
        // the flags are used (volatile at a function's entry); no stack, so no unwind data is needed.
        private static byte[] Cave(long at, bool plural)
        {
            var c = new List<byte>();
            void B(params byte[] b) => c.AddRange(b);
            void Rel(long target) => c.AddRange(BitConverter.GetBytes(checked((int)(target - (at + c.Count + 4)))));
            long cave = _cave.ToInt64();
            int skip = -1;
            if (!plural)
            {
                B(0x83, 0xFA, 0x08);                        // cmp edx, 8
                B(0x75, 0x00); skip = c.Count - 1;          // jne go
                B(0x45, 0x0F, 0xB6, 0xD8);                  // movzx r11d, r8b       (the value)
            }
            else
            {
                B(0x44, 0x0F, 0xB6, 0x1A);                  // movzx r11d, byte [rdx]
                B(0x41, 0xC1, 0xEB, 0x03);                  // shr r11d, 3
                B(0x41, 0x83, 0xE3, 0x01);                  // and r11d, 1           (flag 8 after the call)
                B(0x41, 0x83, 0xCB, 0x02);                  // or r11d, 2            (through setActorFlags)
            }
            B(0xB8, 0x01, 0x00, 0x00, 0x00);                // mov eax, 1
            B(0xF0, 0x0F, 0xC1, 0x05); Rel(cave + Idx);     // lock xadd [idx], eax
            B(0x25, 0xFF, 0xFF, 0x00, 0x00);                // and eax, 0xFFFF
            B(0xC1, 0xE0, 0x04);                            // shl eax, 4
            B(0x4C, 0x8D, 0x15); Rel(cave + RingAt);        // lea r10, [ring]
            B(0x4D, 0x89, 0x5C, 0x02, 0x08);                // mov [r10+rax+8], r11  (the value first)
            B(0x49, 0x89, 0x0C, 0x02);                      // mov [r10+rax], rcx    (then the actor: published)
            if (skip >= 0) c[skip] = (byte)checked((sbyte)(c.Count - (skip + 1)));
            B(0xFF, 0x25); Rel(cave + (plural ? Orig11 : Orig10));   // go: jmp [orig]
            return c.ToArray();
        }
    }
}
