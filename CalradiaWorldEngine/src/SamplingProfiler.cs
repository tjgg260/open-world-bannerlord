using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// A sampling CPU profiler for the running game, no tools needed: a background thread suspends each busy thread
    /// every few milliseconds, reads its instruction pointer and resumes it. Samples are bucketed by function
    /// (TaleWorlds.Native.dll's .pdata gives function bounds) or by module, overall and per thread, and written to
    /// cwe_profile.txt. Opt-in: profile.txt in the module folder ("delay seconds" and "duration seconds" on one line,
    /// default "60 20"): sampling starts that long after the first mission begins.
    /// </summary>
    internal static class SamplingProfiler
    {
        [DllImport("kernel32")] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32")] private static extern uint SuspendThread(IntPtr h);
        [DllImport("kernel32")] private static extern uint ResumeThread(IntPtr h);
        [DllImport("kernel32")] private static extern bool GetThreadContext(IntPtr h, IntPtr ctx);
        [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        private static string Root => ModulePaths.Own;
        private static bool _started;
        /// <summary>Call-chain sampling reads the paused thread's stack from managed code, which can deadlock with the GC
        /// (a paused managed thread blocks the collection the sampler then waits on). Off until done natively.</summary>
        private const bool SampleStacks = false;

        /// <summary>"stacks" as the third word of profile.txt: while the thread is paused, its top 4 KB of stack is
        /// copied raw (ReadProcessMemory into a preallocated buffer: no managed allocation, no fault on an unreadable
        /// page), and after resuming the first return addresses into Native are attributed -- so time in ntdll,
        /// mscorlib or other modules is charged to the Native function that called into them.</summary>
        private static bool _rawStacks;
        private static uint _ipFrom, _ipTo;

        /// <summary>Called when a mission starts; the first call (if profile.txt exists) schedules the sampling.</summary>
        public static void OnMissionStart()
        {
            string cfg = Path.Combine(Root, "profile.txt");
            if (_started || !File.Exists(cfg))
            {
                return;
            }
            _started = true;
            string[] f = File.ReadAllText(cfg).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            _rawStacks = f.Length > 2 && f[2] == "stacks";
            // "ips:<hex rva>-<hex rva>" anywhere on the line: also a histogram of the sampled instructions in that range
            // (16-byte buckets), to find the hot loop inside one function.
            foreach (string w in f.Where(w => w.StartsWith("ips:")))
            {
                string[] r = w.Substring(4).Split('-');
                _ipFrom = Convert.ToUInt32(r[0], 16);
                _ipTo = Convert.ToUInt32(r[1], 16);
            }
            if (f.Length > 0 && f[0] == "slow")
            {
                // "slow <duration> [stacks] [threshold ms] [armed after s]": sampling starts the first time frames turn slow
                // (OnSlowFrames: 15 frames in a row over the threshold, default 70 ms, once the mission is that old).
                _slowDuration = f.Length > 1 && int.TryParse(f[1], out int sd) ? sd : 20;
                if (f.Length > 3 && int.TryParse(f[3], out int th)) SlowThresholdMs = th;
                if (f.Length > 4 && int.TryParse(f[4], out int after)) _slowAfter = DateTime.Now.AddSeconds(after);
                _slowArmed = true;
                Log.Info($"profiler: armed -- sampling for {_slowDuration} s once frames turn slow");
                return;
            }
            int delay = f.Length > 0 && int.TryParse(f[0], out int d) ? d : 60, duration = f.Length > 1 && int.TryParse(f[1], out int u) ? u : 20;
            var t = new Thread(() => Run(delay, duration)) { IsBackground = true, Name = "cwe sampler", Priority = ThreadPriority.Highest };
            t.Start();
            Log.Info($"profiler: sampling for {duration} s starting in {delay} s");
        }

        private static bool _slowArmed;
        private static DateTime _slowAfter = DateTime.MinValue;
        public static int SlowThresholdMs = 70;
        private static int _slowDuration;

        /// <summary>Frames have been slow for a while: starts the "slow" profile (once).</summary>
        public static void OnSlowFrames(string why)
        {
            if (!_slowArmed || DateTime.Now < _slowAfter)
            {
                return;
            }
            _slowArmed = false;
            int duration = _slowDuration;
            new Thread(() => Run(0, duration)) { IsBackground = true, Name = "cwe sampler", Priority = ThreadPriority.Highest }.Start();
            Log.Info($"profiler: frames slow ({why}) -- sampling for {duration} s now");
        }

        private static void Run(int delay, int duration)
        {
            try
            {
                Thread.Sleep(delay * 1000);
                Sampling = true;
                IntPtr native = GetModuleHandle("TaleWorlds.Native.dll");
                long nbase = native.ToInt64();
                int pe0 = Marshal.ReadInt32(native + 0x3C);
                long imageSize = (uint)Marshal.ReadInt32(native + pe0 + 24 + 56);
                var rets = new long[3];
                var chains = new Dictionary<string, int>();
                var funcs = LoadFunctions(native);   // sorted begin RVAs + end RVAs
                var modules = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                    .Select(m => (Base: m.BaseAddress.ToInt64(), End: m.BaseAddress.ToInt64() + m.ModuleMemorySize, Name: m.ModuleName)).ToList();
                uint self = GetCurrentThreadId();
                IntPtr ctx = Marshal.AllocHGlobal(1232 + 16);
                IntPtr aligned = new IntPtr((ctx.ToInt64() + 15) & ~15L);
                var total = new Dictionary<string, int>();
                var perThread = new Dictionary<uint, Dictionary<string, int>>();
                var perChain = new Dictionary<uint, Dictionary<string, int>>();
                var threadSamples = new Dictionary<uint, int>();
                var busy = new Dictionary<uint, TimeSpan>();
                var ips = new Dictionary<long, int>();
                var sw = Stopwatch.StartNew();
                int samples = 0;
                var lastBusyCheck = TimeSpan.Zero;
                List<uint> sampleThreads = new List<uint>();
                var stackCopy = new byte[4096];
                IntPtr me = GetCurrentProcess();
                while (sw.Elapsed.TotalSeconds < duration)
                {
                    if ((sw.Elapsed - lastBusyCheck).TotalMilliseconds > 1000 || sampleThreads.Count == 0)
                    {
                        // Re-pick the threads that used CPU during the last second.
                        lastBusyCheck = sw.Elapsed;
                        sampleThreads.Clear();
                        foreach (ProcessThread pt in Process.GetCurrentProcess().Threads)
                        {
                            uint id = (uint)pt.Id;
                            if (id == self) continue;
                            TimeSpan cpu;
                            try { cpu = pt.TotalProcessorTime; } catch { continue; }
                            busy.TryGetValue(id, out TimeSpan before);
                            busy[id] = cpu;
                            if ((cpu - before).TotalMilliseconds > 20) sampleThreads.Add(id);
                        }
                    }
                    foreach (uint id in sampleThreads)
                    {
                        IntPtr h = OpenThread(0x0002 | 0x0008 | 0x0040, false, id);   // suspend/resume, get context, query
                        if (h == IntPtr.Zero) continue;
                        long rip = 0, rsp = 0;
                        int nret = 0;
                        if (SuspendThread(h) != uint.MaxValue)
                        {
                            Marshal.WriteInt32(aligned + 0x30, 0x100001);   // ContextFlags = CONTEXT_CONTROL
                            if (GetThreadContext(h, aligned))
                            {
                                rip = Marshal.ReadInt64(aligned + 0xF8);
                                rsp = Marshal.ReadInt64(aligned + 0x98);
                                if (_rawStacks && !ReadProcessMemory(me, new IntPtr(rsp), stackCopy, (IntPtr)stackCopy.Length, out _))
                                {
                                    ReadProcessMemory(me, new IntPtr(rsp), stackCopy, (IntPtr)1024, out _);
                                }
                                // Callers: return addresses into Native on the stack (just after a call instruction).
                                for (int q = 0; q < (SampleStacks ? 512 : 0) && nret < 3; q++)
                                {
                                    long v;
                                    try { v = Marshal.ReadInt64(new IntPtr(rsp + 8 * q)); } catch { break; }
                                    long r = v - nbase;
                                    if (r < 0x1000 || r >= imageSize) continue;
                                    if (Marshal.ReadByte(new IntPtr(v - 5)) == 0xE8 || Marshal.ReadByte(new IntPtr(v - 6)) == 0xFF || Marshal.ReadByte(new IntPtr(v - 2)) == 0xFF || Marshal.ReadByte(new IntPtr(v - 3)) == 0xFF)
                                    {
                                        rets[nret++] = v;
                                    }
                                }
                            }
                            ResumeThread(h);
                        }
                        CloseHandle(h);
                        if (rip == 0) continue;
                        if (_rawStacks)
                        {
                            for (int q = 0; q < stackCopy.Length / 8 && nret < 3; q++)
                            {
                                long v = BitConverter.ToInt64(stackCopy, 8 * q);
                                long r = v - nbase;
                                if (r < 0x1000 || r >= imageSize) continue;
                                if (Marshal.ReadByte(new IntPtr(v - 5)) == 0xE8 || Marshal.ReadByte(new IntPtr(v - 6)) == 0xFF || Marshal.ReadByte(new IntPtr(v - 2)) == 0xFF || Marshal.ReadByte(new IntPtr(v - 3)) == 0xFF)
                                {
                                    rets[nret++] = v;
                                }
                            }
                            Array.Clear(stackCopy, 0, stackCopy.Length);
                        }
                        string key = Name(rip, nbase, funcs, modules);
                        long ipr = rip - nbase;
                        if (_ipTo > 0 && ipr >= _ipFrom && ipr < _ipTo) ips[ipr & ~15L] = ips.TryGetValue(ipr & ~15L, out int ic) ? ic + 1 : 1;
                        if (nret > 0 && (_rawStacks || key.StartsWith("Native!")))
                        {
                            string chain = key;
                            for (int q = 0; q < nret; q++) chain += " <- " + Name(rets[q], nbase, funcs, modules);
                            chains[chain] = chains.TryGetValue(chain, out int cc) ? cc + 1 : 1;
                            if (!perChain.TryGetValue(id, out var pcd)) perChain[id] = pcd = new Dictionary<string, int>();
                            pcd[chain] = pcd.TryGetValue(chain, out int cc2) ? cc2 + 1 : 1;
                        }
                        total[key] = total.TryGetValue(key, out int c) ? c + 1 : 1;
                        if (!perThread.TryGetValue(id, out var pd)) perThread[id] = pd = new Dictionary<string, int>();
                        pd[key] = pd.TryGetValue(key, out int c2) ? c2 + 1 : 1;
                        threadSamples[id] = threadSamples.TryGetValue(id, out int c3) ? c3 + 1 : 1;
                        samples++;
                    }
                    Thread.Sleep(4);
                }
                Marshal.FreeHGlobal(ctx);
                var sb = new StringBuilder();
                sb.AppendLine($"{DateTime.Now:HH:mm:ss} profile: {samples} samples over {duration} s, scene {TaleWorlds.MountAndBlade.Mission.Current?.SceneName}");
                sb.AppendLine("== all threads, top functions");
                foreach (var kv in total.OrderByDescending(k => k.Value).Take(60)) sb.AppendLine($"{100.0 * kv.Value / Math.Max(1, samples),6:F1}%  {kv.Key}");
                sb.AppendLine("== hottest call chains (function <- caller <- caller's caller ...)");
                foreach (var kv in chains.OrderByDescending(k => k.Value).Take(40)) sb.AppendLine($"{100.0 * kv.Value / Math.Max(1, samples),6:F2}%  {kv.Key}");
                if (ips.Count > 0)
                {
                    int inRange = ips.Values.Sum();
                    sb.AppendLine($"== instructions 0x{_ipFrom:X}-0x{_ipTo:X}: {inRange} samples (16-byte buckets)");
                    foreach (var kv in ips.OrderByDescending(k => k.Value).Take(40)) sb.AppendLine($"{100.0 * kv.Value / inRange,6:F1}%  0x{kv.Key:X}");
                }
                foreach (var t in threadSamples.OrderByDescending(k => k.Value).Take(6))
                {
                    sb.AppendLine($"== thread {t.Key}: {t.Value} samples");
                    foreach (var kv in perThread[t.Key].OrderByDescending(k => k.Value).Take(15)) sb.AppendLine($"{100.0 * kv.Value / t.Value,6:F1}%  {kv.Key}");
                    if (_rawStacks && perChain.TryGetValue(t.Key, out var pc))
                    {
                        sb.AppendLine("   call chains:");
                        foreach (var kv in pc.OrderByDescending(k => k.Value).Take(25)) sb.AppendLine($"{100.0 * kv.Value / t.Value,6:F1}%  {kv.Key}");
                    }
                }
                File.WriteAllText(Path.Combine(Root, "cwe_profile.txt"), sb.ToString());
                Log.Info("profiler: written cwe_profile.txt");
            }
            catch (Exception ex)
            {
                Log.Info($"profiler failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                Sampling = false;
            }
        }

        /// <summary>While sampling, HangSampler stays off: two samplers suspending the main thread at once deadlocked
        /// the game (a 10k battle froze 15 s into a profile).</summary>
        public static volatile bool Sampling;

        private static string Name(long rip, long nbase, (uint[] Begin, uint[] End) funcs, List<(long Base, long End, string Name)> modules)
        {
            long rva = rip - nbase;
            if (rva >= 0 && rva < uint.MaxValue)
            {
                int i = Array.BinarySearch(funcs.Begin, (uint)rva);
                if (i < 0) i = ~i - 1;
                if (i >= 0 && rva < funcs.End[i]) return $"Native!0x{funcs.Begin[i]:X}";
            }
            foreach (var m in modules)
            {
                if (rip >= m.Base && rip < m.End) return m.Name;
            }
            return "jit/unknown";
        }

        /// <summary>RUNTIME_FUNCTION table (exception directory) of a loaded module: function begin/end RVAs.</summary>
        private static (uint[] Begin, uint[] End) LoadFunctions(IntPtr image)
        {
            int pe = Marshal.ReadInt32(image + 0x3C);
            int dir = pe + 24 + 112 + 3 * 8;   // optional header data directories (PE32+), entry 3 = exception
            uint rva = (uint)Marshal.ReadInt32(image + dir), size = (uint)Marshal.ReadInt32(image + dir + 4);
            int n = (int)(size / 12);
            var begin = new uint[n];
            var end = new uint[n];
            for (int i = 0; i < n; i++)
            {
                begin[i] = (uint)Marshal.ReadInt32(image + (int)rva + 12 * i);
                end[i] = (uint)Marshal.ReadInt32(image + (int)rva + 12 * i + 4);
            }
            Array.Sort(begin, end);
            return (begin, end);
        }
    }
}
