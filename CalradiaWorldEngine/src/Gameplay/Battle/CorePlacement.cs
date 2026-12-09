using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// Which cores the engine's job threads run on (battle_core_placement, default 0; G3's big-battle lane, 2026-11-08). The user
    /// asked whether engine work can force certain things onto different cores; the CPU here is hybrid (i9-13900HX: 8 P-cores with
    /// two threads each, 16 E-cores). The PhysX step is a serial chain of PhysX tasks hopping between the engine's job threads
    /// (S2's battle walk: ~12 workers 8-11 % busy each while the main thread waits ~18 ms of a 43 ms frame), so a link that lands on
    /// an E-core runs slower, and the engine itself gives some workers THREAD_PRIORITY_LOWEST (the thread setup 0x228F80: kind
    /// [+0x148] 0/1 highest, 5 normal, 3/4 lowest), which Windows' hybrid scheduling tends to place on E-cores.
    /// <list type="bullet">
    /// <item>Always (once a mission): the job threads and what they are -- the scheduler (canon global 0xD9A130, its worker vector at
    /// +8/+0x10; each worker holds its thread id at +0x38 and again at +0x48, both written by the thread itself, so a worker is
    /// taken only when the two agree and the thread exists), each worker's kind, priority and ideal processor, and the P-core set
    /// (GetLogicalProcessorInformationEx: the cores of the highest EfficiencyClass). One log line, nothing changed.</item>
    /// <item>1: the main thread and every job thread get an ideal processor on a P-core (SetThreadIdealProcessorEx, spread round the
    /// P logical processors): a hint, Windows may still run them elsewhere.</item>
    /// <item>2: the main thread and every job thread get the P-cores as their affinity mask (SetThreadAffinityMask): they never run
    /// on an E-core. The engine's other threads (render, audio, the CLR's) are left as they are.</item>
    /// </list>
    /// What is changed is put back at the mission's end. Scheduling only: no simulation result changes.
    /// </summary>
    public class CorePlacement : MissionLogic
    {
        [DllImport("kernel32", SetLastError = true)] private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);
        [DllImport("kernel32", SetLastError = true)] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32")] private static extern int GetThreadPriority(IntPtr h);
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32", SetLastError = true)] private static extern UIntPtr SetThreadAffinityMask(IntPtr h, UIntPtr mask);
        [DllImport("kernel32", SetLastError = true)] private static extern bool SetThreadIdealProcessorEx(IntPtr h, ref ProcNumber ideal, out ProcNumber previous);
        [DllImport("kernel32", SetLastError = true)] private static extern bool GetThreadIdealProcessorEx(IntPtr h, out ProcNumber ideal);

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcNumber { public ushort Group; public byte Number, Reserved; }

        private const uint ThreadSetInformation = 0x0020, ThreadQueryInformation = 0x0040;
        private const int SchedulerGlobal = 0xD9A130;   // canon

        private readonly List<(IntPtr Handle, UIntPtr OldMask, ProcNumber OldIdeal, bool Ideal, bool Mask)> _changed = new List<(IntPtr, UIntPtr, ProcNumber, bool, bool)>();

        /// <summary>Logical processors of the P-cores (group 0), best EfficiencyClass first; empty on a non-hybrid CPU or a failure.</summary>
        internal static List<int> PCores(out string why)
        {
            var list = new List<int>();
            why = null;
            uint len = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
            if (len == 0) { why = "GetLogicalProcessorInformationEx gave no size"; return list; }
            IntPtr buf = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buf, ref len)) { why = $"GetLogicalProcessorInformationEx failed ({Marshal.GetLastWin32Error()})"; return list; }
                var cores = new List<(byte Eff, ushort Group, ulong Mask)>();
                for (int off = 0; off < len;)
                {
                    int rel = Marshal.ReadInt32(buf + off), size = Marshal.ReadInt32(buf + off + 4);
                    if (size <= 0) break;
                    if (rel == 0)   // RelationProcessorCore: Flags +8, EfficiencyClass +9, GroupCount +30, GROUP_AFFINITY[] +32 (Mask 8, Group 2)
                    {
                        byte eff = Marshal.ReadByte(buf + off + 9);
                        int groups = Marshal.ReadInt16(buf + off + 30);
                        for (int g = 0; g < groups; g++)
                            cores.Add((eff, (ushort)Marshal.ReadInt16(buf + off + 32 + g * 16 + 8), (ulong)Marshal.ReadInt64(buf + off + 32 + g * 16)));
                    }
                    off += size;
                }
                if (cores.Count == 0) { why = "no processor cores listed"; return list; }
                byte best = cores.Max(c => c.Eff);
                if (cores.All(c => c.Eff == best)) { why = $"not a hybrid CPU ({cores.Count} cores, one efficiency class)"; return list; }
                foreach (var c in cores.Where(c => c.Eff == best && c.Group == 0))
                    for (int b = 0; b < 64; b++) if ((c.Mask & (1UL << b)) != 0) list.Add(b);
                list.Sort();
            }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }

        /// <summary>The engine scheduler's job threads: (thread id, kind at +0x148), or empty (and why) when the layout is not the one read.</summary>
        internal static List<(uint Tid, long Kind)> JobThreads(out string why)
        {
            var list = new List<(uint, long)>();
            why = null;
            IntPtr g = EngineMap.At(SchedulerGlobal);
            if (g == IntPtr.Zero) { why = EngineMap.Why(SchedulerGlobal); return list; }
            if (!PhysxStats.Readable(g, 8)) { why = "the scheduler global not readable"; return list; }
            IntPtr sched = Marshal.ReadIntPtr(g);
            if (!PhysxStats.Readable(sched, 0x18)) { why = "no scheduler"; return list; }
            long begin = Marshal.ReadInt64(sched + 8), end = Marshal.ReadInt64(sched + 0x10);
            long n = (end - begin) / 8;
            if (begin == 0 || n <= 0 || n > 256 || (end - begin) % 8 != 0 || !PhysxStats.Readable(new IntPtr(begin), (int)(end - begin)))
            { why = $"the worker vector does not look like one ({n} entries)"; return list; }
            var ids = new HashSet<uint>(Process.GetCurrentProcess().Threads.Cast<ProcessThread>().Select(t => (uint)t.Id));
            for (long i = 0; i < n; i++)
            {
                IntPtr w = Marshal.ReadIntPtr(new IntPtr(begin + i * 8));
                if (!PhysxStats.Readable(w, 0x150)) continue;
                uint a = (uint)Marshal.ReadInt32(w + 0x38), b = (uint)Marshal.ReadInt32(w + 0x48);
                if (a != 0 && a == b && ids.Contains(a)) list.Add((a, Marshal.ReadInt64(w + 0x148)));
            }
            if (list.Count == 0) why = $"none of the {n} workers holds a live thread id at +0x38/+0x48";
            return list;
        }

        public override void AfterStart()
        {
            try { Apply(); }
            catch (Exception e) { Log.Info($"core placement: failed: {e.GetType().Name}: {e.Message}"); }
            if (BattleSettings.PhysxStaticPoseSkip)   // (the static no-op pose lever, physx_static_pose_skip)
            {
                PhysxPoseSkip.Install(skip: true, record: false);
                Log.Info($"physx static pose skip: {PhysxPoseSkip.Status}");
            }
        }

        private void Apply()
        {
            int mode = BattleSettings.BattleCorePlacement;
            List<int> p = PCores(out string whyP);
            List<(uint Tid, long Kind)> jobs = JobThreads(out string whyJ);
            uint main = GetCurrentThreadId();
            var parts = new List<string>();
            foreach (var j in jobs)
            {
                IntPtr h = OpenThread(ThreadQueryInformation, false, j.Tid);
                if (h == IntPtr.Zero) continue;
                int pri = GetThreadPriority(h);
                string ideal = GetThreadIdealProcessorEx(h, out ProcNumber pn) ? pn.Number.ToString() : "?";
                CloseHandle(h);
                parts.Add($"{j.Tid} kind {j.Kind} pri {pri} ideal {ideal}");
            }
            var kinds = jobs.GroupBy(j => j.Kind).OrderBy(x => x.Key).Select(x => $"{x.Count()} of kind {x.Key}");
            Log.Info($"core placement: battle_core_placement={mode}; P logical processors {(p.Count > 0 ? string.Join(",", p) : "none (" + whyP + ")")}; " +
                     $"{jobs.Count} job threads{(jobs.Count == 0 ? " (" + whyJ + ")" : ": " + string.Join(", ", kinds))}; main thread {main}; {string.Join("; ", parts)}");
            if (mode == 0 || p.Count == 0 || jobs.Count == 0) return;
            ulong pMask = p.Aggregate(0UL, (m, b) => m | (1UL << b));
            int next = 0;
            foreach (uint tid in new[] { main }.Concat(jobs.Select(j => j.Tid)).Distinct())
            {
                IntPtr h = OpenThread(ThreadSetInformation | ThreadQueryInformation, false, tid);
                if (h == IntPtr.Zero) continue;
                if (mode == 1)
                {
                    var want = new ProcNumber { Group = 0, Number = (byte)p[next++ % p.Count] };
                    if (SetThreadIdealProcessorEx(h, ref want, out ProcNumber old)) _changed.Add((h, UIntPtr.Zero, old, true, false));
                    else CloseHandle(h);
                }
                else
                {
                    UIntPtr old = SetThreadAffinityMask(h, new UIntPtr(pMask));
                    if (old != UIntPtr.Zero) _changed.Add((h, old, default, false, true));
                    else CloseHandle(h);
                }
            }
            Log.Info($"core placement: {(mode == 1 ? "ideal processors on P-cores" : "affinity to the P-cores")} for {_changed.Count} threads (the main thread and the job threads)");
        }

        protected override void OnEndMission()
        {
            if (PhysxPoseSkip.Active)
            {
                var n = PhysxPoseSkip.Counts;
                PhysxPoseSkip.Remove();
                Log.Info($"physx static pose skip: {n.Skipped} of {n.Calls} static setGlobalPose calls skipped this mission; removed");
            }
            foreach (var c in _changed)
            {
                try
                {
                    if (c.Mask) SetThreadAffinityMask(c.Handle, c.OldMask);
                    if (c.Ideal) { ProcNumber old = c.OldIdeal; SetThreadIdealProcessorEx(c.Handle, ref old, out _); }
                }
                catch { }
                CloseHandle(c.Handle);
            }
            if (_changed.Count > 0) Log.Info($"core placement: {_changed.Count} threads put back");
            _changed.Clear();
        }
    }
}
