using System;
using System.Linq;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Poor man's debugger for engine hangs. Arm() on the main thread, Beat() every frame; if no beat arrives for
    /// StallMs, a background thread suspends the main thread a few times (and, in the first two samples, every other
    /// thread that is inside TaleWorlds.Native, identical stacks merged), unwinds them with the OS unwinder and
    /// logs every frame as module+RVA (map RVAs with tools/re/disfn.py). Nothing is allocated while the thread is
    /// suspended, so a main thread holding the heap lock cannot deadlock the sampler.
    /// </summary>
    internal static class HangSampler
    {
        [DllImport("kernel32")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32")] private static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32")] private static extern uint SuspendThread(IntPtr thread);
        [DllImport("kernel32")] private static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32")] private static extern bool GetThreadContext(IntPtr thread, IntPtr context);
        [DllImport("kernel32")] private static extern IntPtr RtlLookupFunctionEntry(ulong pc, out ulong imageBase, IntPtr history);
        [DllImport("kernel32")]
        private static extern IntPtr RtlVirtualUnwind(uint type, ulong imageBase, ulong pc, IntPtr function, IntPtr context,
            out IntPtr handlerData, out ulong establisherFrame, IntPtr pointers);

        private const int Samples = 4, MaxFrames = 48;
        public static int StallMs = 12000;   // tests looking for shorter freezes lower it
        /// <summary>Tests ("hangduring:text|text"): only stalls whose label contains one of these are sampled.</summary>
        public static string OnlyDuring;
        /// <summary>Tests ("hangmax:N"): at most N samples in the whole run (0 = no limit).</summary>
        public static int MaxSamples;
        private static int _sampledTotal;
        private const int ContextSize = 1232, ContextFlagsOffset = 0x30, RspOffset = 0x98, RipOffset = 0xF8;
        private const uint ContextFull = 0x10000B; // CONTEXT_AMD64 | CONTROL | INTEGER | FLOATING_POINT

        private static IntPtr _thread, _context;
        private static uint _threadId;
        private static long _lastBeat;
        private static readonly ulong[] Frames = new ulong[MaxFrames];
        private static string _label = "";
        public static string Label => _label;
        private static Thread _managed;

        public static void Arm()
        {
            if (_thread != IntPtr.Zero)
            {
                return;
            }
            _threadId = GetCurrentThreadId();
            _managed = Thread.CurrentThread;
            _thread = OpenThread(0x0002 | 0x0008 | 0x0040, false, _threadId); // SUSPEND_RESUME | GET_CONTEXT | QUERY_INFORMATION
            IntPtr raw = Marshal.AllocHGlobal(ContextSize + 16);
            _context = new IntPtr((raw.ToInt64() + 15) & ~15L);
            RuntimeHelpers.PrepareMethod(typeof(HangSampler).GetMethod(nameof(Walk), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).MethodHandle);
            Marshal.PrelinkAll(typeof(HangSampler));
            ReadModules();
            Beat();
            // "hangms:N" / "hangduring:a|b" (probes, any test): a lower stall threshold, sampled only under a matching label.
            // (Scoped to a phase -- "hangduring:" -- a stall from 50 ms is sampled: the profiling mode below, for the engine-patch
            // work's piece reads, which stall 100-375 ms, tools/re/ENGINE_PIECE_LOADS.md. Unscoped, 300 ms stays the floor.)
            bool scoped = AutoTest.Arguments.Any(x => x.StartsWith("hangduring:"));
            foreach (string a in AutoTest.Arguments)
            {
                if (a.StartsWith("hangms:") && int.TryParse(a.Substring(7), out int ms) && ms >= (scoped ? 20 : 300)) StallMs = ms;
                else if (a.StartsWith("hangduring:")) OnlyDuring = a.Substring(11).Replace('_', ' ');
                else if (a.StartsWith("hangmax:") && int.TryParse(a.Substring(8), out int mx)) MaxSamples = mx;
            }
            new Thread(Watch) { IsBackground = true, Name = "CWE hang sampler" }.Start();
            Log.Info($"hang sampler armed (stall {StallMs} ms{(OnlyDuring != null ? ", only during: " + OnlyDuring : "")}{(MaxSamples > 0 ? $", at most {MaxSamples} samples" : "")})");
        }

        /// <summary>Marks progress; label says what the main thread is about to do (logged with a stall).</summary>
        public static void Beat(string label)
        {
            _label = label;
            Beat();
        }

        public static void Beat() => Interlocked.Exchange(ref _lastBeat, Environment.TickCount);

        /// <summary>One unwind of the armed (main) thread into <paramref name="into"/> (return addresses); 0 when not armed.
        /// For short profiles from a background thread (Gameplay/Naval/SpawnProfiler).</summary>
        /// <paramref name="imagesOnly"/>: the walk stops at the first frame outside a loaded image (JIT code). A JIT frame's
        /// lookup calls back into the CLR, which takes its code-heap lock: when the paused main thread held it (JIT-compiling),
        /// the walk deadlocked the game -- a frequent sampler hit that within a minute (spotwalk, 2026-10-19).
        public static int SampleMainThread(ulong[] into, bool imagesOnly = false)
        {
            if (_thread == IntPtr.Zero) return 0;
            if (imagesOnly) EnsureImages();
            lock (Frames)
            {
                int n = Math.Min(Walk(_thread, imagesOnly), into.Length);
                Array.Copy(Frames, into, n);
                return n;
            }
        }

        public static int MainThreadId => (int)_threadId;
        public static int CurrentThreadId => (int)GetCurrentThreadId();
        public static IntPtr OpenForSampling(uint id) => OpenThread(0x0002 | 0x0008 | 0x0040, false, id);
        public static void CloseForSampling(IntPtr h) => CloseHandle(h);

        /// <summary>One images-only unwind of another thread (a handle from <see cref="OpenForSampling"/>), never the
        /// calling thread. See <see cref="SampleMainThread"/> for why JIT frames are not unwound.</summary>
        public static int SampleThread(IntPtr thread, ulong[] into)
        {
            EnsureImages();
            lock (Frames)
            {
                int n = Math.Min(Walk(thread, true), into.Length);
                Array.Copy(Frames, into, n);
                return n;
            }
        }

        /// <summary>The loaded modules (base, end, name), read once when armed and again only when a pc falls outside
        /// them: Process.Modules during a stall threw Win32Exception ("Access is denied" / "The operation completed
        /// successfully") and lost the sample (2026-10-25, runs 182044 and 183534).</summary>
        private static (ulong B, ulong E, string N)[] _modules = new (ulong, ulong, string)[0];

        private static int _modulesRead;

        private static void ReadModules()
        {
            _modulesRead = Environment.TickCount;
            try
            {
                var list = new System.Collections.Generic.List<(ulong, ulong, string)>();
                foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
                {
                    ulong b = (ulong)m.BaseAddress.ToInt64();
                    list.Add((b, b + (ulong)m.ModuleMemorySize, m.ModuleName));
                }
                _modules = list.ToArray();
            }
            catch (Exception)
            {
                // Keep the last good table.
            }
        }

        private static void EnsureImages()
        {
            if (_images != null) return;
            if (_modules.Length == 0) ReadModules();
            var list = new System.Collections.Generic.List<ulong>();
            var managed = new System.Collections.Generic.List<ulong>();
            foreach (var (b, e, name) in _modules)
            {
                string n = name.ToLowerInvariant();
                // Code that runs in the CLR's cooperative mode: the runtime itself and NGen'd assemblies (.ni.dll).
                if (n == "clr.dll" || n == "clrjit.dll" || n.EndsWith(".ni.dll")) { managed.Add(b); managed.Add(e); continue; }
                list.Add(b);
                list.Add(e);
            }
            _managedImages = managed.ToArray();
            _images = list.ToArray();
        }

        /// <summary>Loaded images that run managed (cooperative-mode) code: clr, clrjit, NGen'd assemblies.</summary>
        private static ulong[] _managedImages = new ulong[0];

        private static bool InManaged(ulong pc)
        {
            ulong[] im = _managedImages;
            for (int i = 0; i + 1 < im.Length; i += 2) if (pc >= im[i] && pc < im[i + 1]) return true;
            return false;
        }

        private static volatile string _snapshot;

        /// <summary>An all-thread snapshot taken by the watcher thread at its next wake (within a second), logged with this
        /// label -- for normal frames as well as hangs (RenderAllocPatch asks for two).</summary>
        public static void RequestSnapshot(string label) => _snapshot = label;

        /// <summary>Every thread but the watcher, identical stacks merged (the engine's workers and the driver's threads too:
        /// a stall with idle workers is a wait on something else, e.g. the GPU).</summary>
        private static string AllThreads(uint self)
        {
            var stacks = new System.Collections.Generic.Dictionary<string, int>();
            foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
            {
                if ((uint)t.Id == self) continue;
                IntPtr h = OpenThread(0x0002 | 0x0008 | 0x0040, false, (uint)t.Id);
                if (h == IntPtr.Zero) continue;
                string stack = ((uint)t.Id == _threadId ? " (main)" : "") + WalkText(h);
                CloseHandle(h);
                stacks[stack] = stacks.TryGetValue(stack, out int c) ? c + 1 : 1;
            }
            var text = new System.Text.StringBuilder();
            foreach (var kv in stacks) text.Append($"\n  thread x{kv.Value}:").Append(kv.Key);
            return text.ToString();
        }

        private static void Watch()
        {
            int taken = 0;
            uint self = GetCurrentThreadId();
            while (true)
            {
                // A stall sampled Samples times: wait for it to end, then watch on. (The loop used to end here, so a long
                // start-up stall -- R1C_fla's 6 s "living tick" -- left a hangms:300 ride with no samples of its later spikes.)
                if (taken >= Samples)
                {
                    while (Environment.TickCount - Interlocked.Read(ref _lastBeat) >= StallMs) Thread.Sleep(50);
                    taken = 0;
                }
                Thread.Sleep(Math.Min(1000, StallMs / 5));
                string snap = _snapshot;
                if (snap != null && _thread != IntPtr.Zero)
                {
                    _snapshot = null;
                    try { Log.Info($"THREADS snapshot ({snap}):" + AllThreads(self)); } catch (Exception ex) { Log.Info($"thread snapshot failed: {ex.Message}"); }
                }
                if (MaxSamples > 0 && _sampledTotal >= MaxSamples) { taken = 0; continue; }
                if (SamplingProfiler.Sampling || Environment.TickCount - Interlocked.Read(ref _lastBeat) < StallMs ||
                    (OnlyDuring != null && (_label == null || !OnlyDuring.Split('|').Any(x => _label.Contains(x)))))
                {
                    taken = 0;
                    continue;
                }
                // Straight to its own file first (cwe_hang.txt), not through the log writer's queue: in the 1.5x freeze of
                // run 20261025_112112 nothing reached cwe_log.txt -- this line shows whether this thread still runs at all.
                // Profiling mode (under 300 ms, scoped): the main thread's stack only, one a stall, and ready again 250 ms later --
                // many short stalls are the data, and an all-threads dump would lengthen the very stall it measures.
                if (StallMs < 300)
                {
                    try
                    {
                        long stalled = Environment.TickCount - Interlocked.Read(ref _lastBeat);
                        Direct($"PROFILE sample {_sampledTotal + 1} (main thread stalled {stalled} ms, during: {_label}; {NativeSettlementLoader.Step}):" + WalkText(_thread));
                    }
                    catch (Exception ex) { Direct($"hang sampler failed: {ex.GetType().Name}: {ex.Message}"); }
                    _sampledTotal++;
                    while (Environment.TickCount - Interlocked.Read(ref _lastBeat) >= StallMs) Thread.Sleep(5);   // (this stall once)
                    Thread.Sleep(StallMs < 100 ? 30 : 250);
                    continue;
                }
                Direct($"{DateTime.Now:HH:mm:ss.fff} stall {(Environment.TickCount - Interlocked.Read(ref _lastBeat)) / 1000}s, during: {_label}; sample {taken + 1}");
                try
                {
                    var text = new System.Text.StringBuilder($"HANG sample {taken + 1}/{Samples} (main thread stalled {(Environment.TickCount - Interlocked.Read(ref _lastBeat)) / 1000}s, during: {_label}):");
                    text.Append(WalkText(_thread));
                    if (taken == 0) text.Append("\n  managed frames:").Append(ManagedStack());
                    if (taken == 0)
                    {
                        text.Append("\n  all threads:").Append(AllThreads(self));   // (the workers and driver threads too)
                    }
                    else if (taken < 2)
                    {
                        // Other threads that are inside the engine, identical stacks merged.
                        var stacks = new System.Collections.Generic.Dictionary<string, int>();
                        foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
                        {
                            if ((uint)t.Id == self || (uint)t.Id == _threadId)
                            {
                                continue;
                            }
                            IntPtr h = OpenThread(0x0002 | 0x0008 | 0x0040, false, (uint)t.Id);
                            if (h == IntPtr.Zero)
                            {
                                continue;
                            }
                            string stack = WalkText(h);
                            CloseHandle(h);
                            if (stack.Contains("TaleWorlds.Native"))
                            {
                                stacks[stack] = stacks.TryGetValue(stack, out int c) ? c + 1 : 1;
                            }
                        }
                        foreach (var kv in stacks)
                        {
                            text.Append($"\n  other thread x{kv.Value}:").Append(kv.Key);
                        }
                    }
                    Direct(text.ToString());
                    Log.Info(text.ToString());
                }
                catch (Exception ex)
                {
                    Direct($"hang sampler failed: {ex.GetType().Name}: {ex.Message}");
                    Log.Info($"hang sampler failed: {ex.GetType().Name}: {ex.Message}");
                }
                taken++;
                _sampledTotal++;
                Thread.Sleep(2000);
            }
        }

        /// <summary>Appends to cwe_hang.txt in the module folder at once (no log queue).</summary>
        private static void Direct(string line)
        {
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(ModulePaths.Own, "cwe_hang.txt"), line + Environment.NewLine); }
            catch (Exception) { }
        }

        /// <summary>The main thread's managed frames (the native unwind shows JIT code only as addresses). Uses the
        /// obsolete Thread.Suspend + StackTrace(Thread): diagnostics only, once per stall.</summary>
        private static string ManagedStack()
        {
            if (_managed == null) return " (no thread)";
            try
            {
#pragma warning disable 618
                // Suspend only requests: a thread in native code stays SuspendRequested until it returns to managed code,
                // and StackTrace(Thread) on it threw ThreadStateException (2026-10-25 18:39, live module). Wait up to
                // 100 ms for the suspension to land, else report the thread as in native code.
                _managed.Suspend();
                System.Diagnostics.StackTrace st = null;
                try
                {
                    for (int i = 0; i < 20 && (_managed.ThreadState & System.Threading.ThreadState.Suspended) == 0; i++) Thread.Sleep(5);
                    if ((_managed.ThreadState & System.Threading.ThreadState.Suspended) != 0) st = new System.Diagnostics.StackTrace(_managed, false);
                }
                finally { _managed.Resume(); }
                if (st == null) return " (in native code: no managed frames to take)";
#pragma warning restore 618
                var text = new System.Text.StringBuilder();
                for (int i = 0; i < Math.Min(st.FrameCount, 30); i++)
                {
                    var m = st.GetFrame(i).GetMethod();
                    text.Append("\n    ").Append(m == null ? "?" : $"{m.DeclaringType?.FullName}.{m.Name}");
                }
                return text.ToString();
            }
            catch (Exception ex)
            {
                return " (failed: " + ex.GetType().Name + ")";
            }
        }

        private static string Format(int n)
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++)
            {
                text.Append("\n    ").Append(Describe(Frames[i]));
            }
            return text.ToString();
        }

        /// <summary>Loaded images' [begin, end) pairs, for the images-only walk (taken before any thread is paused).</summary>
        private static ulong[] _images;

        private static bool InImage(ulong pc)
        {
            ulong[] im = _images;
            for (int i = 0; i + 1 < im.Length; i += 2) if (pc >= im[i] && pc < im[i + 1]) return true;
            return false;
        }

        // The snapshot runs in native code (one call: SuspendThread, GetThreadContext, copy the stack from rsp up to the
        // stack base, ResumeThread), and the unwind walks the copy with the thread already running. Before (2026-11-08) the
        // walk unwound the live stack with the thread suspended, through ~2 P/Invokes a frame: when the paused thread sat in
        // cooperative mode (clr.dll code: an allocation, a transition) and another managed thread started a GC, the GC waited
        // for the paused thread while this one blocked returning from a P/Invoke (a pending GC traps returning threads) and
        // never reached ResumeThread -- the main thread stayed Suspended (PROF_sr1 11:51 and the twin PROF: 900 s silences
        // during frameab removals). In native code throughout, this thread is in preemptive mode while the target is paused.
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int SnapFn(IntPtr args);
        [DllImport("kernel32")] private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetModuleHandleA(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("ntdll")] private static extern int NtQueryInformationThread(IntPtr thread, int infoClass, IntPtr info, int length, IntPtr returned);
        private const int StackCopy = 256 * 1024;
        private static SnapFn _snap;
        private static IntPtr _args, _stack, _tbi;
        private static bool _snapTried;
        // (tools: the scratchpad's snap_asm.py assembles and disassembles it) args: +0 thread, +8 context, +0x10 copy buffer,
        // +0x18 its size, +0x20 stack base, out +0x28 bytes copied, out +0x30 rsp; +0x38 / +0x40 / +0x48 SuspendThread,
        // GetThreadContext, ResumeThread. Returns 1 when the stack was copied (the thread is always resumed when suspended).
        private static readonly byte[] SnapCode =
        {
            0x53, 0x56, 0x57, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x89, 0xCB, 0x48, 0x8B, 0x0B, 0x48, 0x8B, 0x43, 0x38, 0xFF, 0xD0, 0x83,
            0xF8, 0xFF, 0x74, 0x61, 0x48, 0x8B, 0x0B, 0x48, 0x8B, 0x53, 0x08, 0x48, 0x8B, 0x43, 0x40, 0xFF, 0xD0, 0x85, 0xC0, 0x74,
            0x3F, 0x48, 0x8B, 0x53, 0x08, 0x48, 0x8B, 0xB2, 0x98, 0x00, 0x00, 0x00, 0x48, 0x89, 0x73, 0x30, 0x48, 0x8B, 0x4B, 0x20,
            0x48, 0x39, 0xF1, 0x76, 0x27, 0x48, 0x29, 0xF1, 0x48, 0x3B, 0x4B, 0x18, 0x76, 0x04, 0x48, 0x8B, 0x4B, 0x18, 0x48, 0x89,
            0x4B, 0x28, 0x48, 0x8B, 0x7B, 0x10, 0xF3, 0xA4, 0x48, 0x8B, 0x0B, 0x48, 0x8B, 0x43, 0x48, 0xFF, 0xD0, 0xB8, 0x01, 0x00,
            0x00, 0x00, 0xEB, 0x13, 0x48, 0xC7, 0x43, 0x28, 0x00, 0x00, 0x00, 0x00, 0x48, 0x8B, 0x0B, 0x48, 0x8B, 0x43, 0x48, 0xFF,
            0xD0, 0x31, 0xC0, 0x48, 0x83, 0xC4, 0x20, 0x5F, 0x5E, 0x5B, 0xC3,
        };
        // CONTEXT's nonvolatile integer registers besides rsp (rbx, rbp, rsi, rdi, r12-r15): a frame register or a saved one
        // pointing into the copied range is moved onto the copy.
        private static readonly int[] RebaseOffsets = { 0x90, 0xA0, 0xA8, 0xB0, 0xD8, 0xE0, 0xE8, 0xF0 };

        private static bool EnsureSnap()
        {
            if (_snap != null) return true;
            if (_snapTried) return false;
            _snapTried = true;
            try
            {
                IntPtr code = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x40);   // MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE
                if (code == IntPtr.Zero) return false;
                Marshal.Copy(SnapCode, 0, code, SnapCode.Length);
                IntPtr k32 = GetModuleHandleA("kernel32.dll");
                IntPtr sus = GetProcAddress(k32, "SuspendThread"), ctx = GetProcAddress(k32, "GetThreadContext"), res = GetProcAddress(k32, "ResumeThread");
                if (sus == IntPtr.Zero || ctx == IntPtr.Zero || res == IntPtr.Zero) return false;
                _args = Marshal.AllocHGlobal(0x60);
                _stack = Marshal.AllocHGlobal(StackCopy);
                _tbi = Marshal.AllocHGlobal(64);
                Marshal.WriteIntPtr(_args + 0x38, sus);
                Marshal.WriteIntPtr(_args + 0x40, ctx);
                Marshal.WriteIntPtr(_args + 0x48, res);
                _snap = (SnapFn)Marshal.GetDelegateForFunctionPointer(code, typeof(SnapFn));
                RuntimeHelpers.PrepareDelegate(_snap);
                return true;
            }
            catch (Exception ex)
            {
                Log.Info("hang sampler: no native snapshot (" + ex.GetType().Name + ": " + ex.Message + ")");
                _snap = null;
                return false;
            }
        }

        /// <summary>A thread's stack base (its TEB's NT_TIB.StackBase), via ThreadBasicInformation; 0 when unknown.</summary>
        private static long StackBase(IntPtr thread)
        {
            if (NtQueryInformationThread(thread, 0, _tbi, 48, IntPtr.Zero) != 0) return 0;
            IntPtr teb = Marshal.ReadIntPtr(_tbi + 8);
            return teb == IntPtr.Zero ? 0 : Marshal.ReadInt64(teb + 8);
        }

        // One walk at a time: _args (the handle the stub suspends and resumes), _context, _stack and Frames are shared. The
        // watcher's all-thread snapshot walked unlocked while SpawnProfiler's thread walked under lock (Frames): one call
        // rewrote _args' thread while the other's stub had its thread suspended, so the stub resumed the wrong thread and
        // the main thread stayed suspended -- the game froze at the "THREADS snapshot" and died (INTW entrywalk, 2026-11-08
        // 15:27:48). Monitor is re-entrant, so the samplers' own lock (Frames) around a walk still works.
        private static int Walk(IntPtr thread, bool imagesOnly = false)
        {
            lock (Frames) return WalkCore(thread, imagesOnly);
        }

        /// <summary>A walk and its frames as text, in one hold of the lock (Format reads the shared Frames).</summary>
        private static string WalkText(IntPtr thread)
        {
            lock (Frames) return Format(WalkCore(thread, false));
        }

        /// <summary>Snapshots a thread in native code (see SnapCode) and unwinds the copy into Frames, the thread running.
        /// Callers hold lock (Frames).</summary>
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        private static int WalkCore(IntPtr thread, bool imagesOnly = false)
        {
            int n = 0;
            if (!EnsureSnap()) return 0;
            long stackBase = StackBase(thread);
            if (stackBase == 0) return 0;
            Marshal.WriteInt32(_context + ContextFlagsOffset, (int)ContextFull);
            Marshal.WriteIntPtr(_args + 0x00, thread);
            Marshal.WriteIntPtr(_args + 0x08, _context);
            Marshal.WriteIntPtr(_args + 0x10, _stack);
            Marshal.WriteInt64(_args + 0x18, StackCopy);
            Marshal.WriteInt64(_args + 0x20, stackBase);
            Marshal.WriteInt64(_args + 0x28, 0);
            Marshal.WriteInt64(_args + 0x30, 0);
            if (_snap(_args) == 0) return 0;
            long copied = Marshal.ReadInt64(_args + 0x28);
            long lo = Marshal.ReadInt64(_args + 0x30), hi = lo + copied;
            long copyLo = _stack.ToInt64(), copyHi = copyLo + copied, delta = copyLo - lo;
            void Rebase()
            {
                foreach (int off in RebaseOffsets)
                {
                    long v = Marshal.ReadInt64(_context + off);
                    if (v >= lo && v < hi) Marshal.WriteInt64(_context + off, v + delta);
                }
            }
            try
            {
                Marshal.WriteInt64(_context + RspOffset, copyLo);
                Rebase();
                // Images-only walks (the frequent samplers) never keep a thread paused in managed code: a garbage
                // collection starting then waits for that thread to reach a safe point while it stops this one, which
                // would resume it -- the game froze twice that way (spotwalk 17:54, frameab_walk 23:42, 2026-10-19).
                // Such a sample is one frame (its pc), taken and resumed at once.
                if (imagesOnly)
                {
                    ulong top = (ulong)Marshal.ReadInt64(_context + RipOffset);
                    if (!InImage(top) || InManaged(top))
                    {
                        Frames[n++] = top;
                        return n;
                    }
                }
                while (n < MaxFrames)
                {
                    ulong pc = (ulong)Marshal.ReadInt64(_context + RipOffset);
                    if (pc == 0)
                    {
                        break;
                    }
                    Frames[n++] = pc;
                    if (imagesOnly && !InImage(pc)) break;   // JIT code: no lookup while the thread is paused (see SampleMainThread)
                    long sp = Marshal.ReadInt64(_context + RspOffset);
                    if (sp < copyLo || sp + 8 > copyHi) break;   // past the copied part of the stack
                    IntPtr function = RtlLookupFunctionEntry(pc, out ulong imageBase, IntPtr.Zero);
                    if (function == IntPtr.Zero)
                    {
                        Marshal.WriteInt64(_context + RipOffset, Marshal.ReadInt64(new IntPtr(sp)));   // leaf: return address on top
                        Marshal.WriteInt64(_context + RspOffset, sp + 8);
                    }
                    else
                    {
                        RtlVirtualUnwind(0, imageBase, pc, function, _context, out _, out _, IntPtr.Zero);
                        Rebase();
                    }
                }
            }
            catch (Exception)
            {
                // A bad stack read ends the walk; the frames so far are still useful.
            }
            return n;
        }

        private static string Describe(ulong pc)
        {
            string hit = Find(pc);
            // A module loaded after arming: re-read at most every 30 s (JIT code is in no module, and every managed frame
            // re-reading Process.Modules mid-stall threw again -- ride 20261025_201625).
            if (hit == null && Environment.TickCount - _modulesRead > 30000)
            {
                ReadModules();
                hit = Find(pc);
            }
            return hit ?? $"0x{pc:X} (managed/JIT)";
        }

        private static string Find(ulong pc)
        {
            foreach (var (b, e, n) in _modules)
            {
                if (pc >= b && pc < e)
                {
                    return $"{n}+0x{pc - b:X}";
                }
            }
            return null;
        }
    }
}
