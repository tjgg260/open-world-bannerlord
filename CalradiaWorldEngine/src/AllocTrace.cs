using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Test-only leak finder for large native allocations: the import table entries of TaleWorlds.Native.dll
    /// (malloc, _aligned_malloc, calloc, realloc, free, VirtualAlloc, VirtualFree) and PhysXFoundation_64.dll
    /// (malloc, free) are pointed at hooks that record every block of at least <see cref="MinBytes"/> with the native
    /// call stack that asked for it, and forget it when it is freed. <see cref="Dump"/> writes the blocks still alive,
    /// grouped by stack. Opt-in: alloc_trace.txt in the module folder.
    /// </summary>
    internal static class AllocTrace
    {
        [DllImport("kernel32")] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);
        [DllImport("kernel32")] private static extern void GetCurrentThreadStackLimits(out UIntPtr low, out UIntPtr high);
        [DllImport("kernel32")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
        [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();

        /// <summary>An address inside the current stack frame.</summary>
        private static unsafe long GetStackMark()
        {
            long local = 0;
            return (long)&local;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Malloc(UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr AlignedMalloc(UIntPtr size, UIntPtr align);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Calloc(UIntPtr count, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Realloc(IntPtr p, UIntPtr size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Free(IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr VAlloc(IntPtr address, UIntPtr size, uint type, uint protect);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate bool VFree(IntPtr address, UIntPtr size, uint type);

        // The floor: blocks of this size and more are tracked. 1 MB unless the run file alloc_trace.txt holds a number over 1,
        // which is the floor in KB (at least 16): "alloc_trace.txt=64" tracks blocks of 64 KB and more. Every tracked block
        // costs a stack read, so a low floor slows the game: a diagnostic for one ride.
        private static long MinBytes = 1 << 20;
        internal static long FloorFor(string fileText)
        {
            return long.TryParse((fileText ?? "").Trim(), out long kb) && kb > 1 ? Math.Max(16, kb) << 10 : 1L << 20;
        }
        private static readonly ConcurrentDictionary<long, (long Size, string Kind, string Stack)> Live = new ConcurrentDictionary<long, (long, string, string)>();
        private static readonly List<object> Keep = new List<object>();   // hook delegates, kept alive
        private static List<(long Base, long End, string Name)> _modules;

        public static bool Installed { get; private set; }

        // ---- PhysX: an allocation listener registered with its Foundation (PhysX 4.1 broadcasts every allocation
        // with size, type name, source file and line, and every free). Every live PhysX block is kept, keyed by
        // its source location; string pointers are resolved only when dumping.
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetInstanceFn();
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] private delegate void RegisterFn(IntPtr foundation, IntPtr listener);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] private delegate void SetNamesFn(IntPtr foundation, bool value);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] private delegate void OnAllocFn(IntPtr self, UIntPtr size, IntPtr typeName, IntPtr file, int line, IntPtr memory);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] private delegate void OnFreeFn(IntPtr self, IntPtr memory);
        private static readonly ConcurrentDictionary<long, (long Size, long Type, long File, int Line)> PxLive = new ConcurrentDictionary<long, (long, long, long, int)>();
        private static bool _px;

        private static void InstallPhysX()
        {
            IntPtr found = GetModuleHandle("PhysXFoundation_64.dll");
            if (found == IntPtr.Zero) return;
            IntPtr getInstance = GetProcAddress(found, "PxGetFoundation");
            IntPtr register = GetProcAddress(found, "?registerAllocationListener@Foundation@shdfnd@physx@@QEAAXAEAVAllocationListener@23@@Z");
            IntPtr setNames = GetProcAddress(found, "?setReportAllocationNames@Foundation@shdfnd@physx@@UEAAX_N@Z");
            if (getInstance == IntPtr.Zero || register == IntPtr.Zero) return;
            IntPtr foundation = Marshal.GetDelegateForFunctionPointer<GetInstanceFn>(getInstance)();
            if (foundation == IntPtr.Zero) return;
            OnAllocFn onAlloc = (self, size, type, file, line, mem) =>
            {
                if (mem != IntPtr.Zero) PxLive[mem.ToInt64()] = ((long)size.ToUInt64(), type.ToInt64(), file.ToInt64(), line);
            };
            OnFreeFn onFree = (self, mem) => { if (mem != IntPtr.Zero) PxLive.TryRemove(mem.ToInt64(), out _); };
            Keep.Add(onAlloc);
            Keep.Add(onFree);
            IntPtr vtable = Marshal.AllocHGlobal(3 * 8);
            Marshal.WriteIntPtr(vtable, Marshal.GetFunctionPointerForDelegate(onAlloc));
            Marshal.WriteIntPtr(vtable + 8, Marshal.GetFunctionPointerForDelegate(onFree));
            Marshal.WriteIntPtr(vtable + 16, Marshal.GetFunctionPointerForDelegate(onFree));   // destructor slot: never called
            IntPtr listener = Marshal.AllocHGlobal(16);
            Marshal.WriteIntPtr(listener, vtable);
            if (setNames != IntPtr.Zero) Marshal.GetDelegateForFunctionPointer<SetNamesFn>(setNames)(foundation, true);
            Marshal.GetDelegateForFunctionPointer<RegisterFn>(register)(foundation, listener);
            _px = true;
            Log.Info("alloc trace: PhysX allocation listener registered");
        }

        /// <summary>PhysX live allocations and triangle meshes (RTree + BV4) right now, for log lines.</summary>
        public static string PhysXSummary()
        {
            if (!_px) return "";
            long bytes = 0;
            int n = 0, meshes = 0;
            foreach (var v in PxLive.Values)
            {
                n++;
                bytes += v.Size;
                if (v.Line == 115 || v.Line == 119) { string f = Str(v.File); if (f.EndsWith("GuMeshFactory.cpp")) meshes++; }
            }
            return $", physx {bytes >> 20} MB in {n} blocks, {meshes} triangle meshes";
        }

        // ---- Texture arrays (texarray_trace.txt): rglGPU_device_d3d11::create_texture_array (0x97390) is hooked at
        // entry; every call's slice count (r8 vector of 32-byte entries), width/height (texture +0x32c/+0x32e),
        // format (+0x324) and return address go to a ring, which a timer writes to the log.
        private static IntPtr _texRing;
        private static long _texRead;
        private static System.Threading.Timer _texTimer;

        public static void InstallTextureArrayTrace()
        {
            if (!File.Exists(Path.Combine(ModulePaths.Own, "texarray_trace.txt"))) return;
            IntPtr image = GetModuleHandle("TaleWorlds.Native.dll");
            const int Entry = 0x97390, Resume = 0x97396;
            byte[] orig = { 0x40, 0x55, 0x56, 0x57, 0x41, 0x54 }, cur = new byte[6];
            if (!EngineMap.All(out string engineWhy, Entry, Resume)) { Log.Info("texture array trace: " + engineWhy); return; }   // canon, EngineMap
            Marshal.Copy(EngineMap.Must(Entry), cur, 0, 6);
            for (int i = 0; i < 6; i++) if (cur[i] != orig[i]) { Log.Info("texture array trace: unexpected bytes"); return; }
            _texRing = Marshal.AllocHGlobal(8 + 32 * 256);
            Marshal.WriteInt64(_texRing, 0);
            IntPtr stub = IntPtr.Zero;
            long start = image.ToInt64() & ~0xFFFFL;
            for (long a = start - 0x10000; a > start - 0x7FF00000L && stub == IntPtr.Zero; a -= 0x10000) stub = VirtualAllocEx(new IntPtr(a), (UIntPtr)256, 0x3000, 0x40);
            var c = new List<byte>();
            c.AddRange(new byte[] { 0x49, 0x8b, 0x40, 0x10 });          // mov rax, [r8+0x10]
            c.AddRange(new byte[] { 0x49, 0x2b, 0x40, 0x08 });          // sub rax, [r8+8]
            c.AddRange(new byte[] { 0x48, 0xc1, 0xf8, 0x05 });          // sar rax, 5
            c.AddRange(new byte[] { 0x49, 0xba }); c.AddRange(BitConverter.GetBytes(_texRing.ToInt64()));   // mov r10, ring
            c.AddRange(new byte[] { 0x41, 0xbb, 1, 0, 0, 0 });          // mov r11d, 1
            c.AddRange(new byte[] { 0xf0, 0x4d, 0x0f, 0xc1, 0x1a });    // lock xadd [r10], r11
            c.AddRange(new byte[] { 0x41, 0x81, 0xe3, 0xff, 0, 0, 0 }); // and r11d, 255
            c.AddRange(new byte[] { 0x49, 0xc1, 0xe3, 0x05 });          // shl r11, 5
            c.AddRange(new byte[] { 0x4f, 0x8d, 0x5c, 0x1a, 0x08 });    // lea r11, [r10 + r11 + 8]
            c.AddRange(new byte[] { 0x49, 0x89, 0x03 });                // mov [r11], rax        (slices)
            c.AddRange(new byte[] { 0x49, 0x89, 0x53, 0x08 });          // mov [r11+8], rdx      (texture)
            c.AddRange(new byte[] { 0x48, 0x8b, 0x04, 0x24 });          // mov rax, [rsp]        (return address)
            c.AddRange(new byte[] { 0x49, 0x89, 0x43, 0x10 });          // mov [r11+0x10], rax
            c.AddRange(new byte[] { 0x8b, 0x82, 0x2c, 0x03, 0, 0 });    // mov eax, [rdx+0x32c]  (w | h<<16)
            c.AddRange(new byte[] { 0x41, 0x89, 0x43, 0x18 });          // mov [r11+0x18], eax
            c.AddRange(new byte[] { 0x8b, 0x82, 0x24, 0x03, 0, 0 });    // mov eax, [rdx+0x324]  (format)
            c.AddRange(new byte[] { 0x41, 0x89, 0x43, 0x1c });          // mov [r11+0x1c], eax
            c.AddRange(orig);                                           // push rbp; push rsi; push rdi; push r12
            c.AddRange(new byte[] { 0x48, 0xb8 }); c.AddRange(BitConverter.GetBytes(EngineMap.Must(Resume).ToInt64()));   // mov rax, resume
            c.AddRange(new byte[] { 0xff, 0xe0 });                      // jmp rax
            Marshal.Copy(c.ToArray(), 0, stub, c.Count);
            var jmp = new List<byte> { 0xe9 };
            jmp.AddRange(BitConverter.GetBytes((int)(stub.ToInt64() - (EngineMap.Must(Entry).ToInt64() + 5))));
            jmp.Add(0x90);
            VirtualProtect(EngineMap.Must(Entry), (UIntPtr)6, 0x40, out uint old);
            Marshal.Copy(jmp.ToArray(), 0, EngineMap.Must(Entry), 6);
            VirtualProtect(EngineMap.Must(Entry), (UIntPtr)6, old, out _);
            long nbase = image.ToInt64();
            _texTimer = new System.Threading.Timer(_ =>
            {
                long w = Marshal.ReadInt64(_texRing);
                for (; _texRead < w; _texRead++)
                {
                    IntPtr r = _texRing + 8 + 32 * (int)(_texRead & 255);
                    long slices = Marshal.ReadInt64(r), ret = Marshal.ReadInt64(r + 0x10);
                    int wh = Marshal.ReadInt32(r + 0x18), fmt = Marshal.ReadInt32(r + 0x1c);
                    Log.Info($"texture array: {slices} slices of {wh & 0xffff}x{(wh >> 16) & 0xffff}, format {fmt}, from Native+0x{ret - nbase:X}");
                }
            }, null, 100, 100);
            Keep.Add(_texTimer);
            Log.Info("texture array trace installed");
        }

        [DllImport("kernel32", EntryPoint = "VirtualAlloc")] private static extern IntPtr VirtualAllocEx(IntPtr address, UIntPtr size, uint type, uint protect);

        private static string Str(long p)
        {
            try { return p == 0 ? "" : Marshal.PtrToStringAnsi(new IntPtr(p)); } catch { return "?"; }
        }

        public static void Install()
        {
            if (!File.Exists(Path.Combine(ModulePaths.Own, "alloc_trace.txt"))) return;
            try
            {
                MinBytes = FloorFor(File.ReadAllText(Path.Combine(ModulePaths.Own, "alloc_trace.txt")));
                _modules = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
                    .Select(m => (m.BaseAddress.ToInt64(), m.BaseAddress.ToInt64() + m.ModuleMemorySize, m.ModuleName)).ToList();
                int n = 0;
                foreach (string module in new[] { "TaleWorlds.Native.dll", "PhysXFoundation_64.dll" })
                {
                    IntPtr image = GetModuleHandle(module);
                    if (image == IntPtr.Zero) continue;
                    n += Hook<Malloc>(image, "malloc", orig => s => Track(orig(s), (long)s.ToUInt64(), "malloc"));
                    n += Hook<Free>(image, "free", orig => p => { Forget(p); orig(p); });
                    if (module != "TaleWorlds.Native.dll") continue;
                    n += Hook<AlignedMalloc>(image, "_aligned_malloc", orig => (s, a) => Track(orig(s, a), (long)s.ToUInt64(), "aligned"));
                    n += Hook<Calloc>(image, "calloc", orig => (c, s) => Track(orig(c, s), (long)(c.ToUInt64() * s.ToUInt64()), "calloc"));
                    n += Hook<Realloc>(image, "realloc", orig => (p, s) => { Forget(p); return Track(orig(p, s), (long)s.ToUInt64(), "realloc"); });
                    n += Hook<VAlloc>(image, "VirtualAlloc", orig => (a, s, t, pr) =>
                    {
                        IntPtr r = orig(a, s, t, pr);
                        return (t & 0x1000) != 0 ? Track(r, (long)s.ToUInt64(), (t & 0x2000) != 0 ? "virtual" : "commit") : r;
                    });
                    n += Hook<VFree>(image, "VirtualFree", orig => (a, s, t) => { if ((t & 0xC000) != 0) Forget(a); return orig(a, s, t); });
                }
                InstallPhysX();
                Installed = n > 0 || _px;
                Log.Info($"alloc trace: {n} import entries hooked (blocks of {MinBytes >> 10} KB and more are tracked)");
            }
            catch (Exception e)
            {
                Log.Info($"alloc trace failed: {e.GetType().Name}: {e.Message}");
            }
        }

        private static IntPtr Track(IntPtr p, long size, string kind)
        {
            if (p == IntPtr.Zero || size < MinBytes) return p;
            // Return addresses into the engine or PhysX on the raw stack above this hook (the OS stack walk stops at
            // the managed/native boundary): values just after a call instruction.
            var sb = new StringBuilder();
            var stack = new byte[16384];
            var code = new byte[8];
            IntPtr me = GetCurrentProcess();
            long here = GetStackMark();
            GetCurrentThreadStackLimits(out UIntPtr low, out UIntPtr high);
            long len = Math.Min(stack.Length, (long)high.ToUInt64() - here);
            if (len > 0 && ReadProcessMemory(me, new IntPtr(here), stack, new IntPtr(len), out _))
            {
                int named = 0;
                for (int i = 0; i + 8 <= len && named < 10; i += 8)
                {
                    long a = BitConverter.ToInt64(stack, i);
                    foreach (var m in _modules)
                    {
                        if (a < m.Base + 8 || a >= m.End) continue;
                        bool native = m.Name.StartsWith("TaleWorlds.Native", StringComparison.OrdinalIgnoreCase);
                        long rva = a - m.Base;
                        if (native && rva >= 0x715000 && rva < 0x73C000) break;   // the engine allocator's own frames
                        if ((native || m.Name.StartsWith("PhysX", StringComparison.OrdinalIgnoreCase))
                            && ReadProcessMemory(me, new IntPtr(a - 6), code, (IntPtr)6, out _)
                            && (code[1] == 0xE8 || code[0] == 0xFF || code[4] == 0xFF || code[3] == 0xFF))
                        {
                            sb.Append(named++ == 0 ? "" : " <- ").Append(m.Name.Replace("TaleWorlds.Native.dll", "Native").Replace("_64.dll", "")).Append($"+0x{a - m.Base:X}");
                        }
                        break;
                    }
                }
            }
            Live[p.ToInt64()] = (size, kind, sb.ToString());
            return p;
        }

        private static void Forget(IntPtr p)
        {
            if (p != IntPtr.Zero) Live.TryRemove(p.ToInt64(), out _);
        }

        /// <summary>Points the import table entry <paramref name="name"/> of <paramref name="image"/> at a hook built
        /// from the original function; returns 1 if hooked.</summary>
        private static int Hook<T>(IntPtr image, string name, Func<T, T> make) where T : class
        {
            IntPtr slot = ImportSlot(image, name);
            if (slot == IntPtr.Zero) return 0;
            T original = Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(slot));
            T hook = make(original);
            Keep.Add(original);
            Keep.Add(hook);
            IntPtr fn = Marshal.GetFunctionPointerForDelegate(hook);
            VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old);
            Marshal.WriteIntPtr(slot, fn);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
            return 1;
        }

        /// <summary>The import address table slot of a function imported by name (first match in any imported dll).</summary>
        private static IntPtr ImportSlot(IntPtr image, string name)
        {
            int pe = Marshal.ReadInt32(image + 0x3C);
            int dir = Marshal.ReadInt32(image + pe + 24 + 112 + 8);   // data directory 1 = imports
            for (IntPtr d = image + dir; Marshal.ReadInt32(d + 12) != 0; d += 20)
            {
                int names = Marshal.ReadInt32(d), iat = Marshal.ReadInt32(d + 16);
                if (names == 0) names = iat;
                for (int i = 0; ; i++)
                {
                    long entry = Marshal.ReadInt64(image + names + 8 * i);
                    if (entry == 0) break;
                    if (entry < 0) continue;                       // by ordinal
                    string n = Marshal.PtrToStringAnsi(image + (int)entry + 2);
                    if (n == name) return image + iat + 8 * i;
                }
            }
            return IntPtr.Zero;
        }

        /// <summary>The tracked blocks still alive, grouped by allocating stack, largest total first.</summary>
        public static void Dump(string tag, int top = 40)
        {
            if (!Installed) return;
            var groups = Live.Values.GroupBy(v => v.Kind + " " + v.Stack)
                .Select(g => (Key: g.Key, Count: g.Count(), Bytes: g.Sum(v => v.Size)))
                .OrderByDescending(g => g.Bytes).ToList();
            var sb = new StringBuilder();
            sb.AppendLine(MinBytes == 1 << 20 ? $"{Live.Count} live blocks of 1 MB+, {Live.Values.Sum(v => v.Size) >> 20} MB in all"
                : $"{Live.Count} live blocks of {MinBytes >> 10} KB+, {Live.Values.Sum(v => v.Size) >> 20} MB in all");
            foreach (var g in groups.Take(top)) sb.AppendLine($"{g.Bytes >> 20,7} MB {g.Count,6} x  {g.Key}");
            if (_px)
            {
                var px = PxLive.Values.ToList();
                sb.AppendLine($"== PhysX: {px.Count} live allocations, {px.Sum(v => v.Size) >> 20} MB");
                foreach (var g in px.GroupBy(v => (v.Type, v.File, v.Line)).Select(g => (g.Key, Count: g.Count(), Bytes: g.Sum(v => v.Size)))
                             .OrderByDescending(g => g.Bytes).Take(top))
                {
                    sb.AppendLine($"{g.Bytes >> 10,10} KB {g.Count,7} x  {Str(g.Key.Type)}  {Str(g.Key.File)}:{g.Key.Line}");
                }
            }
            File.WriteAllText(Path.Combine(ModulePaths.Own, $"alloc_trace_{tag}.txt"), sb.ToString());
        }
    }
}
