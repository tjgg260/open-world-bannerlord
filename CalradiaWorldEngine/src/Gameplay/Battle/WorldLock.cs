using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// The native physics world's writer lock, taken the way the engine takes it (G3's big-battle lane, 2026-11-09), so that no
    /// engine body creation or removal runs while FarStaticParking touches actor flags. TaleWorlds.Native 1.5.6: create body
    /// (world vtbl+0xF8, 0x3673A0, through the scoped lock 0xFFEE0) and remove body (world vtbl+0x90, 0x36C3B0, which calls the
    /// PxScene's removeActor and the actor's release) both lock world+0x180:
    /// <list type="bullet">
    /// <item>+0 readers (word); +2 writer (byte): spin until 0, lock cmpxchg 0 -> 1, then spin until readers are 0; +4 the
    /// owner's thread id (_Thrd_id = GetCurrentThreadId); released by +4 = 0, then +2 = 0.</item>
    /// <item>+8 / +0xC: an exclusive mode: a thread whose id is at +8 while +0xC is set skips the lock. Taken here as: our own
    /// thread exclusive = already held; another thread exclusive = busy (it would not see our lock).</item>
    /// </list>
    /// Bounded: a hold that cannot be had within the budget is given up (counted) and retried by the caller next frame.
    /// </summary>
    internal static unsafe class WorldLock
    {
        [DllImport("kernel32")] private static extern int GetCurrentThreadId();

        private const int LockAt = 0x180;
        public static long Enters, Timeouts, OwnExclusive, OtherExclusive;
        public static double WaitWorstUs, WaitSumUs;
        private static long _periodEnters;

        /// <summary>Takes the writer lock of the world (the native physics world object, scene+0x588's). False: not had within
        /// <paramref name="budgetUs"/> (nothing is held then).</summary>
        public static bool TryEnter(IntPtr world, int budgetUs, out bool bypass)
        {
            bypass = false;
            byte* lk = (byte*)(world + LockAt);
            int tid = GetCurrentThreadId();
            long t0 = Stopwatch.GetTimestamp(), limit = budgetUs * Stopwatch.Frequency / 1_000_000;
            if (Volatile.Read(ref lk[0xC]) != 0 && Volatile.Read(ref *(int*)(lk + 8)) == tid) { bypass = true; OwnExclusive++; Enters++; return true; }
            int* w = (int*)lk;
            bool sawOther = false;
            while (true)
            {
                if (Volatile.Read(ref lk[0xC]) != 0 && Volatile.Read(ref *(int*)(lk + 8)) != tid) sawOther = true;
                else
                {
                    int v = Volatile.Read(ref *w);
                    if (((v >> 16) & 0xFF) == 0 && Interlocked.CompareExchange(ref *w, v | 0x10000, v) == v) break;
                }
                if (Stopwatch.GetTimestamp() - t0 > limit) { Timeouts++; if (sawOther) OtherExclusive++; return false; }
                Thread.SpinWait(16);
            }
            // the writer byte is ours: wait for the readers to leave (and for no other thread to be exclusive)
            while (Volatile.Read(ref *(short*)lk) != 0 || (Volatile.Read(ref lk[0xC]) != 0 && Volatile.Read(ref *(int*)(lk + 8)) != tid))
            {
                if (Stopwatch.GetTimestamp() - t0 > limit)
                {
                    Volatile.Write(ref lk[2], (byte)0);
                    Timeouts++;
                    return false;
                }
                Thread.SpinWait(16);
            }
            Volatile.Write(ref *(int*)(lk + 4), tid);
            Enters++;
            double us = (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency;
            WaitSumUs += us; _periodEnters++; if (us > WaitWorstUs) WaitWorstUs = us;
            return true;
        }

        public static void Exit(IntPtr world, bool bypass)
        {
            if (bypass) return;
            byte* lk = (byte*)(world + LockAt);
            Volatile.Write(ref *(int*)(lk + 4), 0);
            Volatile.Write(ref lk[2], (byte)0);
        }

        public static string Report()
        {
            string s = $"world lock: {Enters} holds, {Timeouts} given up, wait mean {(_periodEnters > 0 ? WaitSumUs / _periodEnters : 0):F1} us / worst {WaitWorstUs:F0} us; " +
                       $"exclusive mode: ours {OwnExclusive}, another thread's {OtherExclusive}";
            WaitSumUs = 0; WaitWorstUs = 0; _periodEnters = 0;
            return s;
        }
    }
}
