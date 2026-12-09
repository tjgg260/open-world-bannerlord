using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// season_gpu_log=1: what a season switch does to the video memory (tools/design/FLORA_ENTITY_STREAMING.md). This process's use of the
    /// card's own memory from DXGI (IDXGIAdapter3::QueryVideoMemoryInfo), on each stage's line and on a thread of its own every 100 ms, as
    /// the native call blocks the main thread for its whole length. One line when the switch has been over for 15 s: the most in each 0.5 s.
    /// </summary>
    internal static class SeasonGpuLog
    {
        [DllImport("dxgi")] private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumFn(IntPtr self, uint index, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QiFn(IntPtr self, ref Guid iid, out IntPtr other);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int DescFn(IntPtr self, IntPtr desc);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QueryFn(IntPtr self, uint node, int group, out MemoryInfo info);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryInfo
        {
            public ulong Budget, Usage, Available, Reservation;
        }

        private const int SlotQi = 0, SlotRelease = 2, SlotEnumAdapters1 = 12, SlotGetDesc1 = 10, SlotQuery = 14;
        private const int DescSize = 320, DescDedicated = 272;
        private const int PeriodMs = 100, BucketMs = 500, AfterMs = 15000, MostMs = 120000;
        private static readonly Guid Factory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), Adapter3 = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");
        private static IntPtr _adapter;
        private static QueryFn _query;
        private static bool _tried;
        private static readonly object Gate = new object();

        private static T Slot<T>(IntPtr com, int slot) where T : class =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(com) + slot * IntPtr.Size));

        /// <summary>The adapter with the most memory of its own: the laptop's discrete card, whatever order they come in.</summary>
        private static void Open()
        {
            lock (Gate)
            {
                if (_tried) return;
                _tried = true;
                try
                {
                    Guid factoryId = Factory1, adapterId = Adapter3;
                    if (CreateDXGIFactory1(ref factoryId, out IntPtr factory) < 0) throw new InvalidOperationException("no factory");
                    var enumFn = Slot<EnumFn>(factory, SlotEnumAdapters1);
                    IntPtr desc = Marshal.AllocHGlobal(DescSize);
                    long most = -1;
                    for (uint i = 0; enumFn(factory, i, out IntPtr adapter) >= 0; i++)
                    {
                        long own = Slot<DescFn>(adapter, SlotGetDesc1)(adapter, desc) >= 0 ? Marshal.ReadInt64(desc + DescDedicated) : 0;
                        if (own > most && Slot<QiFn>(adapter, SlotQi)(adapter, ref adapterId, out IntPtr third) >= 0)
                        {
                            if (_adapter != IntPtr.Zero) Slot<ReleaseFn>(_adapter, SlotRelease)(_adapter);
                            _adapter = third;
                            most = own;
                        }
                        Slot<ReleaseFn>(adapter, SlotRelease)(adapter);
                    }
                    Marshal.FreeHGlobal(desc);
                    Slot<ReleaseFn>(factory, SlotRelease)(factory);
                    if (_adapter == IntPtr.Zero) throw new InvalidOperationException("no adapter with IDXGIAdapter3");
                    _query = Slot<QueryFn>(_adapter, SlotQuery);
                    Log.Info($"season gpu log: adapter with {most / 1048576} MB of its own");
                }
                catch (Exception e)
                {
                    _query = null;
                    Log.Info($"season gpu log: no DXGI reading: {e.GetType().Name}: {e.Message}");
                }
            }
        }

        private static bool Read(out long usageMb, out long budgetMb)
        {
            usageMb = budgetMb = 0;
            if (_query == null || _query(_adapter, 0, 0, out MemoryInfo info) < 0) return false;
            usageMb = (long)(info.Usage / 1048576);
            budgetMb = (long)(info.Budget / 1048576);
            return true;
        }

        /// <summary>For a stage's line.</summary>
        public static string Now()
        {
            Open();
            return Read(out long usage, out long budget) ? $"gpu {usage} of {budget} MB" : "gpu unknown";
        }

        /// <summary>Samples until the switch has been over for 15 s, then logs the line.</summary>
        public static void Watch(SeasonSwitch running)
        {
            Open();
            if (_query == null) return;
            var thread = new Thread(() =>
            {
                try
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var buckets = new List<long>();
                    long first = -1, most = 0, over = -1;
                    int mostAt = 0;
                    while (clock.ElapsedMilliseconds < MostMs && (over < 0 || clock.ElapsedMilliseconds - over < AfterMs))
                    {
                        if (over < 0 && running.Done) over = clock.ElapsedMilliseconds;
                        int at = (int)clock.ElapsedMilliseconds;
                        if (Read(out long usage, out _))
                        {
                            if (first < 0) first = usage;
                            if (usage > most) { most = usage; mostAt = at; }
                            int bucket = at / BucketMs;
                            while (buckets.Count <= bucket) buckets.Add(0);
                            if (usage > buckets[bucket]) buckets[bucket] = usage;
                        }
                        Thread.Sleep(PeriodMs);
                    }
                    var line = new StringBuilder();
                    foreach (long b in buckets) line.Append(' ').Append(b);
                    Log.Info($"season gpu log: {running.Old} -> {running.Target}: {first} MB at the start, most {most} MB at +{mostAt} ms, switch over at +{over} ms; the most per {BucketMs} ms:{line}");
                }
                catch (Exception e)
                {
                    Log.Info($"season gpu log: stopped: {e.GetType().Name}: {e.Message}");
                }
            });
            thread.IsBackground = true;
            thread.Name = "season gpu log";
            thread.Start();
        }
    }
}
