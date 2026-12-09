using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Where a ship spawn's time goes. Between Begin() and End():
    /// - Harmony timers on the DLC's spawn steps (inclusive ms, nested steps overlap);
    /// - a background thread unwinds the main thread every ~4 ms (HangSampler.SampleMainThread) and counts, per native
    ///   function (module + function start RVA from the unwind tables), the samples it appears in (inclusive) and the
    ///   samples it is the top frame of (exclusive). Map the RVAs with tools/re (engregmap.py / disann.py).
    /// Diagnostics only (navalspawn test).
    /// </summary>
    internal static class SpawnProfiler
    {
        [DllImport("kernel32")] private static extern IntPtr RtlLookupFunctionEntry(ulong pc, out ulong imageBase, IntPtr history);

        private static readonly Dictionary<string, double> StepMs = new Dictionary<string, double>();
        private static readonly Dictionary<MethodBase, string> Names = new Dictionary<MethodBase, string>();
        private static readonly Stopwatch Watch = Stopwatch.StartNew();
        private static volatile bool _active;
        private static bool _applied;
        private static Thread _thread;
        private static readonly List<ulong[]> Samples = new List<ulong[]>();
        private static List<(ulong start, ulong end, string name)> _modules;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null) return;
            _applied = true;
            Type ship = AccessTools.TypeByName("NavalDLC.Missions.Objects.MissionShip");
            var targets = new List<(MethodBase m, string name)>
            {
                (AccessTools.Method(AccessTools.TypeByName("NavalDLC.MissionShipFactory"), "CreateMissionShip"), "CreateMissionShip"),
                (AccessTools.Method(typeof(TaleWorlds.MountAndBlade.Mission), "CreateMissionObjectFromPrefab"), "  CreateMissionObjectFromPrefab"),
                (AccessTools.Method(typeof(TaleWorlds.Engine.GameEntity), "Instantiate", new[] { typeof(TaleWorlds.Engine.Scene), typeof(string), typeof(TaleWorlds.Library.MatrixFrame), typeof(bool) }), "    GameEntity.Instantiate"),
                (AccessTools.Method(typeof(TaleWorlds.Engine.GameEntity), "InstantiateWithRestOffset"), "    GameEntity.InstantiateWithRestOffset (the prefab)"),
                (AccessTools.Method(AccessTools.TypeByName("NavalDLC.MissionShipFactory"), "CleanNonExistingUpgrades"), "    CleanNonExistingUpgrades"),
                (AccessTools.Method(typeof(TaleWorlds.MountAndBlade.Objects.ShipVisual), "Initialize"), "    ShipVisual.Initialize"),
                (AccessTools.Method(typeof(TaleWorlds.Engine.GameEntity), "CallScriptCallbacks"), "    GameEntity.CallScriptCallbacks (OnInit of every script)"),
                (AccessTools.Method(ship, "OnInit"), "      MissionShip.OnInit"),
                (AccessTools.Method(ship, "AttachDynamicNavmeshToEntity"), "        MissionShip.AttachDynamicNavmeshToEntity"),
                (AccessTools.Method(typeof(TaleWorlds.Engine.Scene), "ImportNavigationMeshPrefab", new[] { typeof(string), typeof(int) }), "          Scene.ImportNavigationMeshPrefab"),
                (AccessTools.Method(ship, "InitForMission"), "  MissionShip.InitForMission"),
                (AccessTools.Method(ship, "ValidateShipAndDescendantEntitiesAndBoundingBoxes"), "    ValidateShipAndDescendantEntitiesAndBoundingBoxes"),
                (AccessTools.Method(ship, "InitializeNavalPhysics"), "    InitializeNavalPhysics"),
                (AccessTools.Constructor(AccessTools.TypeByName("NavalDLC.Missions.ShipActuators.ShipActuators"), new[] { ship }), "    ShipActuators()"),
                (AccessTools.Method(ship, "InitializeDetanglingShipInformation"), "    InitializeDetanglingShipInformation"),
                (AccessTools.Method(ship, "InitializeShipBoundingBox"), "    InitializeShipBoundingBox"),
                (AccessTools.Method(ship, "LoadSpawnPoints"), "    LoadSpawnPoints"),
                (AccessTools.Method(ship, "ClearFloaterVolumes"), "    ClearFloaterVolumes"),
                (AccessTools.Method(ship, "FinalizeDeployment"), "FinalizeDeployment"),
            };
            var prefix = new HarmonyMethod(typeof(SpawnProfiler), nameof(Prefix));
            var postfix = new HarmonyMethod(typeof(SpawnProfiler), nameof(Postfix));
            foreach ((MethodBase m, string name) in targets)
            {
                if (m == null) { Log.Info("naval profile: no method for " + name.Trim()); continue; }
                Names[m] = name;
                try { h.Patch(m, prefix, postfix); }
                catch (Exception e) { Log.Info($"naval profile: patching {name.Trim()} failed: {e.Message}"); }
            }
        }

        private static void Prefix(out long __state) => __state = Watch.ElapsedTicks;

        private static void Postfix(MethodBase __originalMethod, long __state)
        {
            if (!_active || !Names.TryGetValue(__originalMethod, out string name)) return;
            double ms = (Watch.ElapsedTicks - __state) * 1000.0 / Stopwatch.Frequency;
            StepMs[name] = (StepMs.TryGetValue(name, out double v) ? v : 0) + ms;
        }

        /// <summary>Every other thread's samples (Begin(true)): thread id -> unwinds, ~25 ms apart.</summary>
        private static readonly Dictionary<int, List<ulong[]>> Others = new Dictionary<int, List<ulong[]>>();
        /// <summary>The pass over all threads each of <see cref="Others"/>' samples was taken in (same thread id, same index):
        /// samples of one pass are from one instant, so threads can be counted together.</summary>
        private static readonly Dictionary<int, List<int>> OtherSweeps = new Dictionary<int, List<int>>();
        private static bool _allThreads;

        /// <param name="allThreads">Also every other thread of the process, images-only, every ~25 ms (the main thread
        /// stays at ~4 ms): which thread a wait of the main thread is waiting for, and what that thread does.</param>
        public static void Begin(bool allThreads = false)
        {
            _allThreads = allThreads;
            lock (Others) { Others.Clear(); OtherSweeps.Clear(); }
            HangSampler.Arm();
            if (_modules == null)
            {
                _modules = new List<(ulong, ulong, string)>();
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                {
                    ulong b = (ulong)m.BaseAddress.ToInt64();
                    _modules.Add((b, b + (ulong)m.ModuleMemorySize, m.ModuleName));
                }
            }
            StepMs.Clear();
            lock (Samples) Samples.Clear();
            _active = true;
            _thread = new Thread(Sample) { IsBackground = true, Name = "CWE spawn profiler" };
            _thread.Start();
        }

        private static void Sample()
        {
            var frames = new ulong[48];
            var handles = new Dictionary<int, IntPtr>();
            int self = HangSampler.CurrentThreadId, main = HangSampler.MainThreadId;
            var refresh = Stopwatch.StartNew();
            var others = Stopwatch.StartNew();
            bool first = true;
            int sweep = 0;
            while (_active)
            {
                int n = HangSampler.SampleMainThread(frames, true);   // (never unwinds JIT frames while the thread is paused)
                if (n > 0)
                {
                    var copy = new ulong[n];
                    Array.Copy(frames, copy, n);
                    lock (Samples) Samples.Add(copy);
                }
                if (_allThreads && (first || others.ElapsedMilliseconds >= 25))
                {
                    others.Restart();
                    if (first || refresh.ElapsedMilliseconds > 2000)
                    {
                        refresh.Restart();
                        var live = new HashSet<int>();
                        foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
                        {
                            live.Add(t.Id);
                            if (t.Id == self || t.Id == main || handles.ContainsKey(t.Id)) continue;
                            IntPtr h = HangSampler.OpenForSampling((uint)t.Id);
                            if (h != IntPtr.Zero) handles[t.Id] = h;
                        }
                        foreach (int id in handles.Keys.Where(k => !live.Contains(k)).ToList())
                        {
                            HangSampler.CloseForSampling(handles[id]);
                            handles.Remove(id);
                        }
                    }
                    foreach (KeyValuePair<int, IntPtr> kv in handles)
                    {
                        int m = HangSampler.SampleThread(kv.Value, frames);
                        if (m <= 0) continue;
                        var copy = new ulong[m];
                        Array.Copy(frames, copy, m);
                        lock (Others)
                        {
                            if (!Others.TryGetValue(kv.Key, out List<ulong[]> list)) Others[kv.Key] = list = new List<ulong[]>();
                            list.Add(copy);
                            if (!OtherSweeps.TryGetValue(kv.Key, out List<int> sw)) OtherSweeps[kv.Key] = sw = new List<int>();
                            sw.Add(sweep);
                        }
                    }
                    sweep++;
                }
                first = false;
                Thread.Sleep(4);
            }
            foreach (IntPtr h in handles.Values) HangSampler.CloseForSampling(h);
        }

        /// <summary>Stops and returns the report lines.</summary>
        public static List<string> End(string label)
        {
            _active = false;
            _thread?.Join(200);
            var lines = new List<string> { $"profile of {label}:" };
            foreach (KeyValuePair<string, double> kv in StepMs.OrderBy(k => Order(k.Key)))
            {
                lines.Add($"  {kv.Key}: {kv.Value:F0} ms");
            }
            List<ulong[]> samples;
            lock (Samples) samples = Samples.ToList();
            Analyse(samples, lines, "~4 ms apart", 28);
            if (_allThreads)
            {
                Dictionary<int, List<ulong[]>> others;
                lock (Others) others = Others.ToDictionary(k => k.Key, k => k.Value.ToList());
                // Each other thread: how much of the time it ran (top frame not a kernel wait), and its top exclusive functions.
                lines.Add($"  other threads ({others.Count}), ~25 ms apart; busy = top frame not in ntdll/KERNELBASE:");
                var busy = others.Select(kv => (Id: kv.Key, S: kv.Value, Busy: kv.Value.Count(x => x.Length > 0 && !IsWait(Function(x[0]))) / (double)Math.Max(1, kv.Value.Count)))
                                 .OrderByDescending(x => x.Busy).ToList();
                foreach (var t in busy.Take(14))
                {
                    var ex = t.S.Where(x => x.Length > 0).GroupBy(x => Function(x[0])).OrderByDescending(g => g.Count()).Take(4)
                                .Select(g => $"{g.Key} {100.0 * g.Count() / t.S.Count:F0}%");
                    bool physics = t.S.Any(x => x.Any(pc => InPhysics(pc)));
                    lines.Add($"    thread {t.Id}{(physics ? " (in physics code)" : "")}: {t.S.Count} samples, busy {100 * t.Busy:F0}%; {string.Join(", ", ex)}");
                }
                // The threads in physics code (PhysX modules, the engine's physics world 0x360000-0x375000, the async
                // simulate task's run 0x4A0E70): what the main thread's 0x5B1036 wait waits for. The two most in it, in full.
                foreach (var kv in others.Select(kv => (Id: kv.Key, S: kv.Value, P: kv.Value.Count(x => x.Any(pc => InPhysics(pc)))))
                                         .Where(t => t.P > 0).OrderByDescending(t => t.P).Take(2))
                {
                    lines.Add($"  thread {kv.Id}: physics code on the stack in {kv.P} of {kv.S.Count} samples; all its samples:");
                    Analyse(kv.S, lines, "~25 ms apart", 16);
                }
                Dictionary<int, List<int>> sweeps;
                lock (Others) sweeps = OtherSweeps.ToDictionary(k => k.Key, k => k.Value.ToList());
                try { AllThreadsTogether(others, sweeps, lines); }
                catch (Exception e) { lines.Add($"  all threads together: failed: {e.GetType().Name}: {e.Message}"); }
            }
            return lines;
        }

        /// <summary>
        /// Every other thread counted together, one pass (sweep) at a time -- a pass samples each thread once, so its samples are
        /// one instant (G3's big-battle scaling, 2026-11-08):
        /// <list type="bullet">
        /// <item>cores in use: busy samples (top frame not in ntdll/KERNELBASE) per pass, all threads and those running PhysX code
        /// (a PhysX module on the stack);</item>
        /// <item>how many threads run PhysX code at once, per pass: 1 most of the time means PhysX's task graph is a serial
        /// chain; then what that lone thread runs (its outermost PhysX frame = the task, its innermost = the work);</item>
        /// <item>all PhysX-busy samples by task and by work; samples in ntdll/KERNELBASE under PhysX code (a lock, a semaphore
        /// release, the heap) with their call sites;</item>
        /// <item>what all busy threads run, summed (worker use).</item>
        /// </list>
        /// </summary>
        private static void AllThreadsTogether(Dictionary<int, List<ulong[]>> others, Dictionary<int, List<int>> sweeps, List<string> lines)
        {
            var px = _modules.Where(m => m.name.StartsWith("PhysX", StringComparison.OrdinalIgnoreCase)).Select(m => (m.start, m.end)).ToList();
            bool InPx(ulong pc)
            {
                foreach ((ulong b, ulong e) in px) if (pc >= b && pc < e) return true;
                return false;
            }
            void Add(Dictionary<string, int> d, string k) => d[k] = (d.TryGetValue(k, out int c) ? c : 0) + 1;
            var physAt = new Dictionary<int, int>();          // pass -> threads running PhysX code
            var loneStack = new Dictionary<int, ulong[]>();    // pass -> the stack of the first thread in PhysX code
            var allBusy = new Dictionary<string, int>();
            var task = new Dictionary<string, int>();
            var work = new Dictionary<string, int>();
            var blocked = new Dictionary<string, int>();
            int busy = 0, phys = 0, block = 0, last = -1, first = int.MaxValue;
            foreach (KeyValuePair<int, List<ulong[]>> kv in others)
            {
                if (!sweeps.TryGetValue(kv.Key, out List<int> sw) || sw.Count != kv.Value.Count) continue;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    ulong[] s = kv.Value[i];
                    if (s.Length == 0) continue;
                    int k = sw[i];
                    last = Math.Max(last, k);
                    first = Math.Min(first, k);
                    string top = Function(s[0]);
                    bool wait = IsWait(top);
                    if (!wait) { busy++; Add(allBusy, top); }
                    int inner = -1, outer = -1;
                    for (int j = 0; j < s.Length; j++) if (InPx(s[j])) { if (inner < 0) inner = j; outer = j; }
                    if (inner < 0) continue;
                    if (wait)
                    {
                        block++;
                        int f = 0;
                        while (f < s.Length && IsSystem(Function(s[f]))) f++;
                        Add(blocked, top + " <- " + string.Join(" <- ", s.Skip(f).Take(3).Select(Exact)));
                        continue;
                    }
                    phys++;
                    physAt[k] = (physAt.TryGetValue(k, out int c) ? c : 0) + 1;
                    if (!loneStack.ContainsKey(k)) loneStack[k] = s;
                    Add(task, Function(s[outer]));
                    Add(work, Function(s[inner]));
                }
            }
            if (last < 0) { lines.Add("  all threads together: no samples"); return; }
            int passes = last - first + 1;
            lines.Add($"  all threads together ({passes} passes): busy threads a pass {busy / (double)passes:F2}, of them in PhysX code {phys / (double)passes:F2}; " +
                      $"PhysX code waiting in ntdll/KERNELBASE {block / (double)passes:F2} a pass");
            var hist = new int[6];   // 0, 1, 2, 3-4, 5-8, 9+
            for (int k = first; k <= last; k++)
            {
                int n = physAt.TryGetValue(k, out int c) ? c : 0;
                hist[n == 0 ? 0 : n == 1 ? 1 : n == 2 ? 2 : n <= 4 ? 3 : n <= 8 ? 4 : 5]++;
            }
            int withPhys = passes - hist[0];
            string Pc(int v, int of) => $"{100.0 * v / Math.Max(1, of):F0}%";
            lines.Add($"    threads in PhysX code at once: none {Pc(hist[0], passes)} of passes; of the {withPhys} passes with any: 1 {Pc(hist[1], withPhys)}, 2 {Pc(hist[2], withPhys)}, " +
                      $"3-4 {Pc(hist[3], withPhys)}, 5-8 {Pc(hist[4], withPhys)}, 9+ {Pc(hist[5], withPhys)}");
            var loneTask = new Dictionary<string, int>();
            var loneWork = new Dictionary<string, int>();
            foreach (KeyValuePair<int, int> kv in physAt.Where(p => p.Value == 1))
            {
                ulong[] s = loneStack[kv.Key];
                int inner = -1, outer = -1;
                for (int j = 0; j < s.Length; j++) if (InPx(s[j])) { if (inner < 0) inner = j; outer = j; }
                Add(loneTask, Function(s[outer]) + " <- " + (outer + 1 < s.Length ? Exact(s[outer + 1]) : "?"));
                Add(loneWork, Function(s[inner]));
            }
            void Top(string title, Dictionary<string, int> d, int of, int take)
            {
                lines.Add($"    {title}:");
                foreach (KeyValuePair<string, int> kv in d.OrderByDescending(x => x.Value).Take(take)) lines.Add($"      {100.0 * kv.Value / Math.Max(1, of),5:F1}%  {kv.Key}");
            }
            int lone = hist[1];
            Top($"when one thread alone runs PhysX ({lone} passes), its task (outermost PhysX frame <- its caller)", loneTask, lone, 10);
            Top("  ... and its work (innermost PhysX frame)", loneWork, lone, 10);
            Top($"all PhysX-busy samples ({phys}) by task (outermost PhysX frame)", task, phys, 12);
            Top("  ... and by work (innermost PhysX frame)", work, phys, 16);
            Top($"PhysX code in ntdll/KERNELBASE ({block} samples): top frame <- call sites", blocked, block, 8);
            Top($"all busy samples ({busy}, every thread but the main one) by top frame", allBusy, busy, 24);
        }

        /// <summary>Stops and returns one line: main-thread samples, and the shares at the known joins (exact return
        /// addresses in TaleWorlds.Native): the physics join 0x5B103C, any kernel wait, the parallel_for spin 0x1D6570 on
        /// top, the allocator lock 0x7377F1 (frameab "frameab_walk": per measured phase).</summary>
        public static string EndSummary()
        {
            _active = false;
            _thread?.Join(200);
            List<ulong[]> samples;
            lock (Samples) samples = Samples.ToList();
            int n = Math.Max(1, samples.Count);
            ulong b = 0;
            foreach ((ulong mb, ulong me, string name) in _modules) if (name == "TaleWorlds.Native.dll") b = mb;
            int phys = samples.Count(s => s.Any(pc => pc == b + (ulong)EngineMap.Rva(0x5B103C)));
            int wait = samples.Count(s => s.Length > 0 && IsWait(Function(s[0])));
            int spin = samples.Count(s => s.Length > 0 && Function(s[0]) == "TaleWorlds.Native.dll+0x1D6570");
            int alloc = samples.Count(s => s.Any(pc => pc == b + (ulong)EngineMap.Rva(0x7377F1)));
            int tick = samples.Count(s => s.Any(pc => pc == b + (ulong)EngineMap.Rva(0x1A2DE2)));
            return $"main thread {samples.Count} samples: physics join {100.0 * phys / n:F1}%, kernel waits {100.0 * wait / n:F1}%, " +
                   $"parallel_for spin {100.0 * spin / n:F1}%, allocator lock {100.0 * alloc / n:F1}%, scene tick {100.0 * tick / n:F1}%";
        }

        private static bool IsWait(string f) => f.StartsWith("ntdll") || f.StartsWith("KERNELBASE");

        /// <summary>Physics code: the PhysX modules, the engine's physics world (0x360000-0x375000) and the async simulate
        /// task's run (0x4A0E70; tools/re/battle_deadlock_notes.md "Physics overlap").</summary>
        private static bool InPhysics(ulong pc)
        {
            ulong b = _nativeBase;
            if (b == 0)
            {
                foreach ((ulong mb, ulong me, string name) in _modules) if (name == "TaleWorlds.Native.dll") b = _nativeBase = mb;
            }
            if (b != 0 && ((pc >= b + 0x360000 && pc < b + 0x375000) || (pc >= b + 0x4A0E70 && pc < b + 0x4A1000))) return true;
            foreach ((ulong mb, ulong me, string name) in _modules)
            {
                if (pc >= mb && pc < me) return name.StartsWith("PhysX", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        private static ulong _nativeBase;

        private static void Analyse(List<ulong[]> samples, List<string> lines, string spacing, int inclTake)
        {
            var incl = new Dictionary<string, int>();
            var excl = new Dictionary<string, int>();
            foreach (ulong[] s in samples)
            {
                var seen = new HashSet<string>();
                for (int i = 0; i < s.Length; i++)
                {
                    string f = Function(s[i]);
                    if (i == 0) excl[f] = (excl.TryGetValue(f, out int e) ? e : 0) + 1;
                    if (seen.Add(f)) incl[f] = (incl.TryGetValue(f, out int c) ? c : 0) + 1;
                }
            }
            lines.Add($"  native samples: {samples.Count} ({spacing}); inclusive (share of samples a function is on the stack):");
            foreach (var kv in incl.Where(k => !k.Key.StartsWith("jit") && !k.Key.StartsWith("?")).OrderByDescending(k => k.Value).Take(inclTake))
            {
                lines.Add($"    {100.0 * kv.Value / Math.Max(1, samples.Count),5:F1}%  {kv.Key}");
            }
            // Samples waiting in the kernel: the first engine (or other non-system) frame under the wait, and the one under that.
            var waits = new Dictionary<string, int>();
            int waiting = 0;
            foreach (ulong[] s in samples)
            {
                if (s.Length == 0) continue;
                string top = Function(s[0]);
                if (!top.StartsWith("ntdll") && !top.StartsWith("KERNELBASE")) continue;
                waiting++;
                int i = 0;
                while (i < s.Length && IsSystem(Function(s[i]))) i++;
                string key = i < s.Length ? Function(s[i]) + (i + 1 < s.Length ? " <- " + Function(s[i + 1]) : "") + (i + 2 < s.Length ? " <- " + Function(s[i + 2]) : "") : "(system only)";
                waits[key] = (waits.TryGetValue(key, out int w) ? w : 0) + 1;
            }
            lines.Add($"  waiting in the kernel: {100.0 * waiting / Math.Max(1, samples.Count):F1}% of samples; called from:");
            foreach (var kv in waits.OrderByDescending(k => k.Value).Take(12))
            {
                lines.Add($"    {100.0 * kv.Value / Math.Max(1, samples.Count),5:F1}%  {kv.Key}");
            }
            lines.Add("  exclusive (top frame):");
            foreach (var kv in excl.OrderByDescending(k => k.Value).Take(12))
            {
                lines.Add($"    {100.0 * kv.Value / Math.Max(1, samples.Count),5:F1}%  {kv.Key}");
            }
            // Where the top exclusive functions and the waits were called from: exact return addresses (call sites), three
            // frames up from the first non-system frame -- which parallel_for a spin belongs to, which job a wait joins.
            var tops = excl.OrderByDescending(k => k.Value).Take(4).Select(k => k.Key).ToList();
            var sites = new Dictionary<string, int>();
            foreach (ulong[] s in samples)
            {
                if (s.Length == 0) continue;
                string top = Function(s[0]);
                bool wait = top.StartsWith("ntdll") || top.StartsWith("KERNELBASE");
                if (!wait && !tops.Contains(top)) continue;
                int i = 0;
                while (i < s.Length && IsSystem(Function(s[i]))) i++;
                string key = (wait ? "wait in " : "") + string.Join(" <- ", s.Skip(i).Take(4).Select(Exact));
                sites[key] = (sites.TryGetValue(key, out int c) ? c : 0) + 1;
            }
            lines.Add("  call sites (exact return addresses) of the waits and the top exclusive functions:");
            foreach (var kv in sites.OrderByDescending(k => k.Value).Take(20))
            {
                lines.Add($"    {100.0 * kv.Value / Math.Max(1, samples.Count),5:F1}%  {kv.Key}");
            }
        }

        private static bool IsSystem(string f) =>
            f.StartsWith("ntdll") || f.StartsWith("KERNELBASE") || f.StartsWith("KERNEL32") || f.StartsWith("MSVCP") || f.StartsWith("VCRUNTIME") || f.StartsWith("ucrtbase");

        private static int Order(string name)
        {
            string[] order = { "CreateMissionShip", "  CreateMissionObjectFromPrefab", "    GameEntity.Instantiate", "    GameEntity.InstantiateWithRestOffset (the prefab)", "    CleanNonExistingUpgrades", "    ShipVisual.Initialize",
                "    GameEntity.CallScriptCallbacks (OnInit of every script)", "      MissionShip.OnInit", "        MissionShip.AttachDynamicNavmeshToEntity",
                "          Scene.ImportNavigationMeshPrefab", "  MissionShip.InitForMission" };
            int i = Array.IndexOf(order, name);
            return i < 0 ? 100 : i;
        }

        private static string Exact(ulong pc)
        {
            foreach ((ulong b, ulong e, string name) in _modules)
            {
                if (pc >= b && pc < e) return $"{name.Replace(".dll", "")}+0x{pc - b:X}";
            }
            return $"0x{pc:X}";
        }

        private static string Function(ulong pc)
        {
            IntPtr fn = RtlLookupFunctionEntry(pc, out ulong imageBase, IntPtr.Zero);
            ulong start = fn != IntPtr.Zero ? imageBase + (uint)Marshal.ReadInt32(fn) : pc;
            foreach ((ulong b, ulong e, string name) in _modules)
            {
                if (start >= b && start < e) return $"{name}+0x{start - b:X}";
            }
            return fn != IntPtr.Zero ? $"jit 0x{start:X}" : $"? 0x{pc:X}";
        }
    }
}
