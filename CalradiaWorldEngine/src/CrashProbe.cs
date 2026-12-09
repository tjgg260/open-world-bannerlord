using System;
using System.Linq;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Diagnostics for native crashes: a first-chance vectored exception handler that, on the first access violation
    /// inside TaleWorlds.Native.dll, writes the fault address, the registers, return addresses found on the stack and
    /// the memory around every register that points into the heap to cwe_crash.txt -- before the watchdog's dialog.
    /// On with battle_settings crash_probe (1 since 2026-10-24: the playtests are the only runs, so their crashes must leave a
    /// stack), or crash_probe.txt in the module folder. It never handles the exception (the crash proceeds as usual).
    /// </summary>
    internal static class CrashProbe
    {
        [DllImport("kernel32")]
        private static extern IntPtr AddVectoredExceptionHandler(uint first, Handler handler);

        [DllImport("kernel32")]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Unicode)]
        private static extern bool GetModuleHandleExW(uint flags, IntPtr address, out IntPtr module);

        [DllImport("kernel32", CharSet = CharSet.Unicode)]
        private static extern uint GetModuleFileNameW(IntPtr module, System.Text.StringBuilder name, uint size);

        /// <summary>"Module.dll+0xRVA" for a fault outside TaleWorlds.Native.dll.</summary>
        private static string ModuleOf(long address)
        {
            if (!GetModuleHandleExW(6, new IntPtr(address), out IntPtr m)) return "no module";   // FROM_ADDRESS | UNCHANGED_REFCOUNT
            var sb = new System.Text.StringBuilder(260);
            GetModuleFileNameW(m, sb, 260);
            return $"{System.IO.Path.GetFileName(sb.ToString())}+0x{address - m.ToInt64():X}";
        }


        [DllImport("kernel32")]
        private static extern bool IsBadReadPtr(IntPtr p, UIntPtr size);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Handler(IntPtr exceptionPointers);

        private static Handler _handler;   // kept alive: the native side holds a pointer to it
        private static IntPtr _base;
        private static long _size;
        private static int _fired;

        private static string Root => ModulePaths.Own;

        public static void Install()
        {
            if (!File.Exists(Path.Combine(Root, "crash_probe.txt")) && !BattleSettings.CrashProbe)
            {
                return;
            }
            _base = GetModuleHandle("TaleWorlds.Native.dll");
            if (_base == IntPtr.Zero) return;
            int pe = Marshal.ReadInt32(_base + 0x3C);
            _size = (uint)Marshal.ReadInt32(_base + pe + 24 + 56);
            _handler = OnException;
            AddVectoredExceptionHandler(1, _handler);
            TrailExtras();
            // Managed exceptions too, as they are thrown (a script's null reference inside an engine callback kills
            // the game before anything else can log it). First 40 only.
            int managed = 0;
            AppDomain.CurrentDomain.FirstChanceException += (s, e) =>
            {
                if (managed++ >= 40) return;
                try
                {
                    File.AppendAllText(Path.Combine(Root, "cwe_crash.txt"),
                        $"{DateTime.Now:HH:mm:ss.fff} managed {e.Exception.GetType().Name}: {e.Exception.Message}{Environment.NewLine}{Environment.StackTrace}{Environment.NewLine}");
                }
                catch
                {
                }
            };
            Log.Info("crash probe installed");
        }

        // ---------------------------------------------------------------- crash_trail: the deaths the handler above cannot see
        //
        // HOTFIX_0_1_1 row 36: the game died with no EXCEPTION line and no managed exception. A fast-fail (the C runtime's
        // abort, its invalid-parameter path, a pure virtual call) never reaches a vectored handler, and on a stack overflow
        // a managed handler has no stack to run on. With crash_trail on:
        // - the main thread gets a stack guarantee, so the handler above can log 0xC00000FD;
        // - the C runtime's SIGABRT, invalid-parameter and pure-call handlers are ours: each writes where it was called
        //   from (cwe_crash.txt and the trail). abort and a pure call then end the game as before; an invalid parameter
        //   returns to its caller, as the C runtime does with any handler set;
        // - every exception code that is not routine leaves a step in the trail, and C++ throws and other 0xC... codes a
        //   stack in cwe_crash.txt (the first 30).

        [DllImport("kernel32", SetLastError = true)]
        private static extern bool SetThreadStackGuarantee(ref uint stackSizeInBytes);
        [DllImport("kernel32")]
        private static extern ushort RtlCaptureStackBackTrace(uint framesToSkip, uint framesToCapture, [Out] IntPtr[] backTrace, IntPtr backTraceHash);
        [DllImport("ucrtbase", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr signal(int sig, IntPtr handler);
        [DllImport("ucrtbase", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr _set_invalid_parameter_handler(IntPtr handler);
        [DllImport("vcruntime140", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr _set_purecall_handler(IntPtr handler);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void AbortHandler(int sig);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void InvalidParameterHandler(IntPtr expression, IntPtr function, IntPtr file, uint line, UIntPtr reserved);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void PurecallHandler();

        private static AbortHandler _onAbort;   // kept alive: the C runtime holds pointers to them
        private static InvalidParameterHandler _onInvalidParameter;
        private static PurecallHandler _onPurecall;
        private static bool _trailExtras;
        private static int _otherLogged, _fatalLogged;

        /// <summary>The crash_trail extras, once, when the switch is on and the probe is installed. Called at start-up and again
        /// at the first open-world mission (Gameplay/World/PerfAll, on the main thread): a set: word on the mode line is
        /// only in force by then.</summary>
        internal static void TrailExtras()
        {
            if (_trailExtras || _handler == null || !BattleSettings.CrashTrail) return;
            InstallTrailExtras();
        }

        private static void InstallTrailExtras()
        {
            var done = new System.Collections.Generic.List<string>();
            try
            {
                uint bytes = 512 * 1024;
                done.Add(SetThreadStackGuarantee(ref bytes) ? $"stack guarantee 512 KB on thread {System.Threading.Thread.CurrentThread.ManagedThreadId}" : $"stack guarantee FAILED ({Marshal.GetLastWin32Error()})");
            }
            catch (Exception e) { done.Add($"stack guarantee: {e.GetType().Name}"); }
            try
            {
                _onAbort = sig => Fatal("C runtime abort (SIGABRT)");
                signal(22, Marshal.GetFunctionPointerForDelegate(_onAbort));
                done.Add("SIGABRT");
            }
            catch (Exception e) { done.Add($"SIGABRT: {e.GetType().Name}"); }
            try
            {
                _onInvalidParameter = (expression, function, file, line, reserved) => Fatal("C runtime invalid parameter (returns to its caller with crash_trail on)");
                _set_invalid_parameter_handler(Marshal.GetFunctionPointerForDelegate(_onInvalidParameter));
                done.Add("invalid parameter");
            }
            catch (Exception e) { done.Add($"invalid parameter: {e.GetType().Name}"); }
            try
            {
                _onPurecall = () => Fatal("pure virtual call");
                _set_purecall_handler(Marshal.GetFunctionPointerForDelegate(_onPurecall));
                done.Add("pure call");
            }
            catch (Exception e) { done.Add($"pure call: {e.GetType().Name}"); }
            _trailExtras = true;
            CrashTrail.Step("crash probe extras: " + string.Join(", ", done));
            Log.Info("crash probe: crash_trail extras -- " + string.Join(", ", done));
        }

        /// <summary>Return addresses above the caller, by the system's unwinder (native and JIT frames).</summary>
        private static string Frames(int skip)
        {
            var sb = new StringBuilder();
            try
            {
                var frames = new IntPtr[62];
                int n = RtlCaptureStackBackTrace((uint)skip, 62, frames, IntPtr.Zero);
                for (int i = 0; i < n; i++)
                {
                    long a = frames[i].ToInt64();
                    sb.AppendLine($"  {Where(a) ?? ModuleOf(a)}");
                }
            }
            catch (Exception e) { sb.AppendLine($"  frames failed: {e.GetType().Name}"); }
            return sb.ToString();
        }

        private static void Fatal(string what)
        {
            try
            {
                CrashTrail.Step("FATAL: " + what);
                if (System.Threading.Interlocked.Increment(ref _fatalLogged) > 10) return;
                File.AppendAllText(Path.Combine(Root, "cwe_crash.txt"),
                    $"{DateTime.Now:HH:mm:ss.fff} FATAL {what}, thread {System.Threading.Thread.CurrentThread.ManagedThreadId}{Environment.NewLine}" +
                    $"frames (the system's unwinder):{Environment.NewLine}{Frames(1)}managed frames:{Environment.NewLine}{new System.Diagnostics.StackTrace(false)}{Environment.NewLine}");
            }
            catch
            {
            }
        }

        /// <summary>crash_trail: a step for every exception code that is not routine; a stack for C++ throws and the 0xC...
        /// codes other than an access violation (which the handler below logs in full, once).</summary>
        private static void TrailException(uint code, long address)
        {
            // Routine: CLR managed exceptions, a thread's name, debugger output.
            if (code == 0xE0434352u || code == 0x406D1388u || code == 0x40010006u || code == 0x4001000Au) return;
            try
            {
                CrashTrail.Step($"SEH 0x{code:X8} at {Where(address) ?? ModuleOf(address)}");
                bool stack = code == 0xE06D7363u || (code >= 0xC0000000u && code != 0xC0000005u);
                if (!stack || System.Threading.Interlocked.Increment(ref _otherLogged) > 30) return;
                // (A stack overflow: the frames only -- thousands of managed frames would not fit what is left.)
                string managed = code == 0xC00000FDu ? "" : $"managed frames:{Environment.NewLine}{new System.Diagnostics.StackTrace(false)}{Environment.NewLine}";
                File.AppendAllText(Path.Combine(Root, "cwe_crash.txt"),
                    $"{DateTime.Now:HH:mm:ss.fff} SEH 0x{code:X8} at {Where(address) ?? ModuleOf(address)}, thread {System.Threading.Thread.CurrentThread.ManagedThreadId}{Environment.NewLine}" +
                    $"frames (the system's unwinder):{Environment.NewLine}{Frames(2)}{managed}");
            }
            catch
            {
            }
        }

        private static string Where(long v)
        {
            long b = _base.ToInt64();
            return v >= b && v < b + _size ? $"Native+0x{v - b:X}" : null;
        }

        /// <summary>Looks like one of the overflowing records: a heap pointer, then a key whose top byte is 0x82.</summary>
        private static bool IsRecord(long at)
        {
            if (at <= 0x10000 || IsBadReadPtr(new IntPtr(at), (UIntPtr)24)) return false;
            long ptr = Marshal.ReadInt64(new IntPtr(at)), key = Marshal.ReadInt64(new IntPtr(at + 8));
            return ptr > 0x10000000000L && ptr < 0x7FF000000000L && ((ulong)key >> 60 == 8 || (ulong)key >> 60 == 9);
        }

        /// <summary>MSVC RTTI: object -> vtable -> complete object locator (vtable[-1]) -> type descriptor name.</summary>
        private static string ClassOf(long obj)
        {
            try
            {
                if (obj < 0x10000 || IsBadReadPtr(new IntPtr(obj), (UIntPtr)8)) return "unreadable";
                long vtable = Marshal.ReadInt64(new IntPtr(obj));
                if (Where(vtable) == null) return $"no-vtable({(Where(vtable) ?? $"0x{vtable:X}")})";
                long col = Marshal.ReadInt64(new IntPtr(vtable - 8));
                if (IsBadReadPtr(new IntPtr(col), (UIntPtr)0x18)) return $"vtable {Where(vtable)}";
                long td = _base.ToInt64() + (uint)Marshal.ReadInt32(new IntPtr(col + 12));
                return $"{Marshal.PtrToStringAnsi(new IntPtr(td + 16))} (vtable {Where(vtable)})";
            }
            catch
            {
                return "error";
            }
        }

        private static System.Collections.Generic.IEnumerable<string> Boundaries(long s, long e)
        {
            for (long b = (s + 0xFFFF) & ~0xFFFFL; b < e; b += 0x10000) yield return $"0x{b:X}";
        }

        /// <summary>A native agent: +0x560 (1 = AI controller), +0x8F0, +0xAD8 (its mission), +0x888 (AI component); the
        /// managed Agent whose native pointer it is (state, controller, health, origin, team) and the worker marshal's
        /// queued calls for it.</summary>
        private static string DescribeAgent(long p)
        {
            var sb = new StringBuilder();
            sb.Append($"native 0x{p:X}: +0x560 {Marshal.ReadInt32(new IntPtr(p + 0x560))}, +0x8F0 {Marshal.ReadInt32(new IntPtr(p + 0x8F0))}, " +
                      $"+0xAD8 0x{Marshal.ReadInt64(new IntPtr(p + 0xAD8)):X}, +0x888 0x{Marshal.ReadInt64(new IntPtr(p + 0x888)):X}");
            var mission = TaleWorlds.MountAndBlade.Mission.Current;
            var pf = typeof(TaleWorlds.MountAndBlade.Agent).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                .FirstOrDefault(f => f.FieldType == typeof(UIntPtr));
            if (mission == null || pf == null) return sb.Append("; no mission or pointer field").ToString();
            TaleWorlds.MountAndBlade.Agent found = null;
            foreach (var a in mission.AllAgents.ToArray())
            {
                if (a != null && (long)(ulong)(UIntPtr)pf.GetValue(a) == p) { found = a; break; }
            }
            if (found == null) return sb.Append("; no managed agent in Mission.AllAgents has this pointer").ToString();
            var a2 = found;
            sb.Append($"; managed #{a2.Index} {a2.Name} ({(a2.IsHuman ? "human" : "mount")}), state {a2.State}, controller {a2.Controller}, health {a2.Health:F0}, " +
                      $"origin {a2.Origin?.GetType().Name}, team {a2.Team?.Side}, formation {a2.Formation?.FormationIndex}, in Mission.Agents {mission.Agents.Contains(a2)}");
            // The worker marshal's ring (Gameplay/WorkerMarshal, by reflection): calls for this agent not yet replayed.
            try
            {
                Type wm = typeof(CrashProbe).Assembly.GetType("CalradiaWorldEngine.Gameplay.WorkerMarshal");
                var cellsF = wm?.GetField("Cells", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                var deqF = wm?.GetField("_dequeue", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                var enqF = wm?.GetField("_enqueue", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                if (cellsF?.GetValue(null) is Array cells && deqF != null && enqF != null)
                {
                    long deq = Convert.ToInt64(deqF.GetValue(null)), enq = Convert.ToInt64(enqF.GetValue(null));
                    var pending = new System.Collections.Generic.List<string>();
                    for (long q = deq; q < enq && pending.Count < 8; q++)
                    {
                        object c = cells.GetValue((int)(q & (cells.Length - 1)));
                        Type ct = c.GetType();
                        if (ct.GetField("A")?.GetValue(c) == a2 || ct.GetField("B")?.GetValue(c) == a2)
                        {
                            var m = ct.GetField("Method")?.GetValue(c) as System.Reflection.MethodBase;
                            pending.Add($"{m?.DeclaringType?.Name}.{m?.Name}");
                        }
                    }
                    sb.Append($"; marshal ring {enq - deq} queued, for this agent: {(pending.Count == 0 ? "none" : string.Join(", ", pending))}");
                }
            }
            catch (Exception ex) { sb.Append($"; marshal read failed ({ex.GetType().Name})"); }
            return sb.ToString();
        }

        private static int OnException(IntPtr pointers)
        {
            try
            {
                IntPtr record = Marshal.ReadIntPtr(pointers);
                IntPtr context = Marshal.ReadIntPtr(pointers + 8);
                uint code = (uint)Marshal.ReadInt32(record);
                long address = Marshal.ReadInt64(record + 16);
                if (_trailExtras) TrailException(code, address);
                // Fatal-class exceptions only (access violation, heap corruption, stack buffer overrun, illegal
                // instruction, ...): not CLR/C++ exceptions or debugger notifications, which are routine.
                bool fatal = code == 0xC0000005 || code == 0xC0000374 || code == 0xC0000409 || code == 0xC000001D || code == 0xC0000096 || code == 0xC00000FD;
                // An access violation in JIT-compiled code (no module) on the null page is a managed NullReferenceException
                // the CLR handles: not the crash we are after. Above the null page it is an AccessViolationException, which
                // the game does not survive and no first-chance handler is shown (HOTFIX_0_1_1 row 36: Agent.IsActive on an
                // agent of an ended mission, three runs with no word of it): logged, with the thread's managed frames.
                if (fatal && code == 0xC0000005 && Marshal.ReadInt64(record + 32) != 8 && ModuleOf(address) == "no module" &&
                    (ulong)Marshal.ReadInt64(record + 40) < 0x10000UL) fatal = false;
                if (fatal && ModuleOf(address).StartsWith("KERNELBASE", StringComparison.OrdinalIgnoreCase)) fatal = false;   // raised in software (RaiseException), handled
                if (!fatal || System.Threading.Interlocked.Exchange(ref _fired, 1) != 0)
                {
                    return 0;
                }
                var sb = new StringBuilder();
                long access = Marshal.ReadInt64(record + 32), target = Marshal.ReadInt64(record + 40);
                sb.AppendLine($"{DateTime.Now:HH:mm:ss.fff} EXCEPTION 0x{code:X8} at {Where(address) ?? $"0x{address:X} ({ModuleOf(address)})"} ({(access == 1 ? "write" : access == 0 ? "read" : "exec")} 0x{target:X}), thread {System.Threading.Thread.CurrentThread.ManagedThreadId}");
                string[] names = "rax rcx rdx rbx rsp rbp rsi rdi r8 r9 r10 r11 r12 r13 r14 r15".Split(' ');
                var regs = new long[16];
                for (int i = 0; i < 16; i++)
                {
                    regs[i] = Marshal.ReadInt64(context + 0x78 + 8 * i);
                    sb.Append($"{names[i]}=0x{regs[i]:X} ");
                }
                sb.AppendLine();
                // RIP outside every module (an exec fault from JIT code, the big-battle crashes of 2026-10-25): the caller's
                // return address at [rsp], and the managed frames this thread can still walk (best effort -- the CLR's
                // walker may stop at the last managed-to-native transition).
                if (ModuleOf(address) == "no module")
                {
                    try
                    {
                        long ret = IsBadReadPtr(new IntPtr(regs[4]), (UIntPtr)8) ? 0 : Marshal.ReadInt64(new IntPtr(regs[4]));
                        sb.AppendLine($"  [rsp] = 0x{ret:X} ({Where(ret) ?? ModuleOf(ret)})");
                        sb.AppendLine("  managed frames on the faulting thread:");
                        sb.AppendLine(new System.Diagnostics.StackTrace(false).ToString());
                    }
                    catch (Exception ex) { sb.AppendLine($"  managed stack failed: {ex.GetType().Name}"); }
                }
                else if (BattleSettings.CrashManagedFrames)
                {
                    // (crash_managed_frames; R-125, run 20261124_163320: an access violation inside Native, reached by a P/Invoke on a deleted agent, named no
                    // caller. The managed frames above the transition, best effort.)
                    try
                    {
                        sb.AppendLine("  managed frames on the faulting thread:");
                        sb.AppendLine(new System.Diagnostics.StackTrace(false).ToString());
                    }
                    catch (Exception ex) { sb.AppendLine($"  managed stack failed: {ex.GetType().Name}"); }
                }
                // The class (RTTI) of every register that points at an object with a Native vtable.
                for (int i = 0; i < 16; i++)
                {
                    if (i == 4 || regs[i] < 0x10000 || Where(regs[i]) != null || IsBadReadPtr(new IntPtr(regs[i]), (UIntPtr)8)) continue;
                    string c = ClassOf(regs[i]);
                    if (!c.StartsWith("no-vtable") && c != "unreadable") sb.AppendLine($"{names[i]} -> {c}");
                }
                // Agents (the 0x6A5305 crash: the AI movement update of an agent whose mission pointer +0xAD8 is null): the
                // native fields the parallel stage gates on and the managed agent with that pointer, with any of its
                // callbacks still waiting in the worker marshal.
                for (int i = 0; i < 16; i++)
                {
                    if (i == 4 || regs[i] < 0x10000 || Where(regs[i]) != null || IsBadReadPtr(new IntPtr(regs[i]), (UIntPtr)0xB00)) continue;
                    if (!ClassOf(regs[i]).Contains("AVAgent@@")) continue;
                    try { sb.AppendLine($"agent in {names[i]}: {DescribeAgent(regs[i])}"); }
                    catch (Exception ex) { sb.AppendLine($"agent in {names[i]}: describe failed ({ex.GetType().Name})"); }
                }
                // Terrain loading (node cap work): for every register holding an rglScene, the terrain object
                // (scene+0x994f0) and its node dimensions (+0x14/+0x18), and the scene's parsed dimensions (+0x99360/4).
                for (int i = 0; i < 16; i++)
                {
                    if (i == 4 || regs[i] < 0x10000 || Where(regs[i]) != null || IsBadReadPtr(new IntPtr(regs[i]), (UIntPtr)8)) continue;
                    if (!ClassOf(regs[i]).Contains("rglScene@@")) continue;
                    long sc = regs[i];
                    if (IsBadReadPtr(new IntPtr(sc + 0x994f0), (UIntPtr)8)) continue;
                    long ter = Marshal.ReadInt64(new IntPtr(sc + 0x994f0));
                    string dims = ter > 0x10000 && !IsBadReadPtr(new IntPtr(ter), (UIntPtr)0x20)
                        ? $"{Marshal.ReadInt32(new IntPtr(ter + 0x14))}x{Marshal.ReadInt32(new IntPtr(ter + 0x18))}" : "unreadable";
                    sb.AppendLine($"scene in {names[i]}: terrain 0x{ter:X} {ClassOf(ter)} nodes {dims}; scene+0x99360 {Marshal.ReadInt32(new IntPtr(sc + 0x99360))}x{Marshal.ReadInt32(new IntPtr(sc + 0x99364))}");
                }
                // Objects referenced from the stack (classes by RTTI); scenes and terrains get their node dimensions.
                if (true)
                {
                    var seen = new System.Collections.Generic.HashSet<long>();
                    long sp0 = regs[4];
                    for (int q = 0; q < 0x800; q++)
                    {
                        IntPtr at = new IntPtr(sp0 + 8 * q);
                        if (IsBadReadPtr(at, (UIntPtr)8)) break;
                        long v = Marshal.ReadInt64(at);
                        if (v < 0x10000 || Where(v) != null || !seen.Add(v) || IsBadReadPtr(new IntPtr(v), (UIntPtr)0x20)) continue;
                        string c = ClassOf(v);
                        if (c.StartsWith("no-vtable") || c == "unreadable" || c == "error") continue;
                        string extra = "";
                        if (c.Contains("rglScene@@") && !IsBadReadPtr(new IntPtr(v + 0x994f0), (UIntPtr)8))
                        {
                            long ter = Marshal.ReadInt64(new IntPtr(v + 0x994f0));
                            extra = $" terrain 0x{ter:X} nodes {(ter > 0x10000 && !IsBadReadPtr(new IntPtr(ter), (UIntPtr)0x20) ? $"{Marshal.ReadInt32(new IntPtr(ter + 0x14))}x{Marshal.ReadInt32(new IntPtr(ter + 0x18))}" : "?")}" +
                                    $", scene+0x99360 {Marshal.ReadInt32(new IntPtr(v + 0x99360))}x{Marshal.ReadInt32(new IntPtr(v + 0x99364))}";
                        }
                        if (c.Contains("errain")) extra = $" +0x14/+0x18 {Marshal.ReadInt32(new IntPtr(v + 0x14))}x{Marshal.ReadInt32(new IntPtr(v + 0x18))}";
                        sb.AppendLine($"  stack [rsp+0x{8 * q:X}] 0x{v:X} {c}{extra}");
                    }
                }
                // A script pass over a removed entity (Native+0x3BE6E9: component rdi, owner entity [rdi+0x18], its
                // scene [entity+0x20] null): the owner and what it holds.
                if (Where(address) == "Native+0x3BE6E9")
                {
                    long comp = regs[7];
                    long owner = Marshal.ReadInt64(new IntPtr(comp + 0x18));
                    sb.AppendLine($"component 0x{comp:X} {ClassOf(comp)}, owner entity 0x{owner:X} {ClassOf(owner)}");
                    if (owner > 0x10000 && !IsBadReadPtr(new IntPtr(owner), (UIntPtr)0x300))
                    {
                        for (int off = 0; off < 0x300; off += 0x20)
                        {
                            sb.Append($"  owner+{off:X3}: ");
                            for (int k = 0; k < 4; k++) sb.Append($"{Marshal.ReadInt64(new IntPtr(owner + off + 8 * k)):X16} ");
                            sb.AppendLine();
                        }
                        long cb = Marshal.ReadInt64(new IntPtr(owner + 0x218)), ce = Marshal.ReadInt64(new IntPtr(owner + 0x220));
                        for (long q = cb; q < ce && q < cb + 8 * 16; q += 8)
                        {
                            long c = Marshal.ReadInt64(new IntPtr(q));
                            sb.AppendLine($"  owner component 0x{c:X} {ClassOf(c)} owner 0x{Marshal.ReadInt64(new IntPtr(c + 0x18)):X}");
                        }
                    }
                }
                long rsp = regs[4];
                sb.AppendLine("stack (return addresses into Native):");
                for (int i = 0; i < 1024; i++)
                {
                    IntPtr at = new IntPtr(rsp + 8 * i);
                    if (IsBadReadPtr(at, (UIntPtr)8)) break;
                    string w = Where(Marshal.ReadInt64(at));
                    if (w != null) sb.AppendLine($"  [rsp+0x{8 * i:X}] {w}");
                }
                // Memory around heap pointers held in registers (a corrupted block header: what lies before it).
                for (int i = 0; i < 16; i++)
                {
                    if (i == 4) continue;
                    long v = regs[i];
                    if (v < 0x10000 || Where(v) != null || IsBadReadPtr(new IntPtr(v - 0x100), (UIntPtr)0x180)) continue;
                    sb.AppendLine($"memory around {names[i]}=0x{v:X} (-0x100 .. +0x80):");
                    for (int off = -0x100; off < 0x80; off += 0x20)
                    {
                        sb.Append($"  {off,6:+0;-0}: ");
                        for (int k = 0; k < 4; k++) sb.Append($"{Marshal.ReadInt64(new IntPtr(v + off + 8 * k)):X16} ");
                        sb.AppendLine();
                    }
                }
                // An overflowing array of 24-byte records (pointer, 0x82.. sort key, flags) running into a block
                // header: measure the run around each heap register -- where it starts and ends.
                for (int i = 0; i < 16; i++)
                {
                    long v = regs[i];
                    if (i == 4 || v < 0x10000 || Where(v) != null) continue;
                    foreach (long phase in new long[] { 0, 8, 16 })
                    {
                        long p0 = (v & ~7L) - phase;
                        if (!IsRecord(p0) && !IsRecord(p0 - 24)) continue;
                        long s = p0, e = p0;
                        while (IsRecord(s - 24)) s -= 24;
                        while (IsRecord(e + 24)) e += 24;
                        sb.AppendLine($"record run near {names[i]}: 0x{s:X} .. 0x{e + 24:X} = {(e + 24 - s) / 24} records of 24 bytes; " +
                                      $"64K boundaries inside: {string.Join(",", Boundaries(s, e + 24))}");
                        for (long q = s - 0x60; q < s + 0x30; q += 0x18)
                        {
                            if (IsBadReadPtr(new IntPtr(q), (UIntPtr)24)) continue;
                            sb.AppendLine($"    0x{q:X}: {Marshal.ReadInt64(new IntPtr(q)):X16} {Marshal.ReadInt64(new IntPtr(q + 8)):X16} {Marshal.ReadInt64(new IntPtr(q + 16)):X16}");
                        }
                        // What the records point at: the object's class name from its vtable's RTTI.
                        var classes = new System.Collections.Generic.Dictionary<string, int>();
                        for (long q = s; q < e + 24 && q < s + 24 * 64; q += 24)
                        {
                            string c = ClassOf(Marshal.ReadInt64(new IntPtr(q)));
                            classes[c] = classes.TryGetValue(c, out int n) ? n + 1 : 1;
                        }
                        foreach (var kv in classes) sb.AppendLine($"    records point at {kv.Value} x {kv.Key}");
                        long blockStart = s & ~0xFFFFL;
                        if (!IsBadReadPtr(new IntPtr(blockStart), (UIntPtr)0x50))
                        {
                            sb.Append($"    64K block 0x{blockStart:X} first bytes:");
                            for (int k = 0; k < 10; k++) sb.Append($" {Marshal.ReadInt64(new IntPtr(blockStart + 8 * k)):X16}");
                            sb.AppendLine();
                        }
                        break;
                    }
                }
                File.AppendAllText(Path.Combine(Root, "cwe_crash.txt"), sb.ToString());
            }
            catch
            {
            }
            return 0;   // EXCEPTION_CONTINUE_SEARCH
        }
    }
}
