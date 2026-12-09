using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CalradiaWorldEngine
{
    /// <summary>The process's private bytes for our log lines, read with one call on our own handle
    /// (GetProcessMemoryInfo, PrivateUsage). System.Diagnostics.Process.PrivateMemorySize64 gives the same counter, but
    /// to get it the Process class first takes a snapshot of every process and every thread on the machine: 11.5-16 ms
    /// a read on the test laptop (2026-11-10, 497 processes, 6,486 threads; 30 reads, mean 13.6 ms, ~140 KB of managed
    /// garbage each) against 0.001 ms for the one call. The settlement loader's and the interiors' lines read it on the
    /// main thread once per unit loading, in the world and removed: ~300 reads inside a ring ride's measured window
    /// (runs 20261110_084507 / _085509: 304 and 293), in frames that are already the ride's long ones.
    /// The first read of a game does both, times both and logs them; if the two numbers disagree the old read stays.
    /// process_mem_fast=0 keeps the old read throughout.</summary>
    internal static class ProcessMem
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Counters
        {
            public uint Size;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
                           QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage;
        }

        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
        [DllImport("psapi")] private static extern bool GetProcessMemoryInfo(IntPtr process, out Counters counters, uint size);

        /// <summary>Megabytes the two reads may differ by at the first read (the old one takes ~14 ms, and the game
        /// allocates meanwhile) before the one call is distrusted.</summary>
        private const long Agree = 256;

        private static int _checked;        // 0 = the first read is still to come
        private static volatile bool _fast;  // the one call agreed with the Process class and process_mem_fast is on
        private static long _reads, _ticks;

        /// <summary>Private bytes of this process in MB.</summary>
        public static long PrivateMb()
        {
            long t0 = Stopwatch.GetTimestamp();
            long mb;
            if (Interlocked.CompareExchange(ref _checked, 1, 0) == 0) mb = First();
            else mb = _fast ? ByOneCall() : ByProcessClass();
            if (mb < 0) mb = ByProcessClass();
            long ticks = Interlocked.Add(ref _ticks, Stopwatch.GetTimestamp() - t0);
            long n = Interlocked.Increment(ref _reads);
            if (n % 100 == 0)
                Log.Info($"process memory: {n} reads so far took {ticks * 1000.0 / Stopwatch.Frequency:F1} ms in all ({(_fast ? "one call each" : "the Process class")})");
            return mb;
        }

        private static long First()
        {
            bool want = BattleSettings.ProcessMemFast;
            long t0 = Stopwatch.GetTimestamp();
            long old = ByProcessClass();
            long t1 = Stopwatch.GetTimestamp();
            long one = ByOneCall();
            long t2 = Stopwatch.GetTimestamp();
            bool agree = one >= 0 && Math.Abs(one - old) <= Agree;
            _fast = want && agree;
            Log.Info($"process memory: private bytes by the Process class {old} MB in {(t1 - t0) * 1000.0 / Stopwatch.Frequency:F2} ms, " +
                     $"by one GetProcessMemoryInfo call {(one >= 0 ? one + " MB" : "FAILED")} in {(t2 - t1) * 1000.0 / Stopwatch.Frequency:F3} ms; " +
                     (_fast ? "the one call is used from here (process_mem_fast=1)"
                      : !want ? "the Process class stays (process_mem_fast=0)"
                      : "the two DISAGREE -- the Process class stays"));
            return old;
        }

        private static long ByOneCall()
        {
            try
            {
                Counters c;
                uint size = (uint)Marshal.SizeOf(typeof(Counters));
                c.Size = size;
                return GetProcessMemoryInfo(GetCurrentProcess(), out c, size) ? (long)(c.PrivateUsage.ToUInt64() >> 20) : -1;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>Private bytes and working set (MB) by one GetProcessMemoryInfo call on our own handle; false if it failed.
        /// For the streamed arrival line (arrival_mem_one_call), which read both through two Process snapshots.</summary>
        public static bool Read(out long privateMb, out long workingSetMb)
        {
            privateMb = workingSetMb = -1;
            try
            {
                Counters c;
                uint size = (uint)Marshal.SizeOf(typeof(Counters));
                c.Size = size;
                if (!GetProcessMemoryInfo(GetCurrentProcess(), out c, size)) return false;
                privateMb = (long)(c.PrivateUsage.ToUInt64() >> 20);
                workingSetMb = (long)(c.WorkingSetSize.ToUInt64() >> 20);
                return true;
            }
            catch (Exception) { return false; }
        }

        private static long ByProcessClass()
        {
            using (var p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 >> 20;
        }
    }
}
