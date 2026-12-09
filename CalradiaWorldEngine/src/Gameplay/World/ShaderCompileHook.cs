using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Route A shared (OWN_SKY.md; s5_region1/OWF_VISIBLE_PLAN.md): ONE hook on TaleWorlds.Native.dll's import slot for
    /// D3DCompileFromFile (the IAT: data, not code), with a registry of redirects. When a shader permutation is missing from
    /// the pack (or its pack bytecode failed to create), the engine compiles the source at run time
    /// (0x2C3CE0 -> 0x1DD920 -> 0x934C0 -> D3DCompileFromFile("$BASE/Shaders/Sources/&lt;name&gt;.rs", the material's flags as
    /// defines)). An entry recognises its compile by the file and the defines and hands the compiler its own source under
    /// native's path, so the #includes resolve to the game's headers. A compile no entry claims goes straight through.
    /// - The slot is patched once, and the true original saved once, when the first entry registers; it is put back only
    ///   when the last entry unregisters. Unregistering one entry never drops another's redirect.
    /// - Each entry has its own checksum list of the bytecode it compiled, so its clean-up of the engine's run-time cache
    ///   (CoreShaders\D3D11\*.sacx: raw DXBC, indexed in shader_mapping.bin, no source hash -- the stale-cache trap) never
    ///   touches another entry's files.
    /// Entries: the own sky (SkyShaderHook, sky_own=5) and the water field's sea shader (later).
    /// </summary>
    internal static class ShaderCompileHook
    {
        internal sealed class Entry
        {
            /// <summary>Registry key ("sky", "water").</summary>
            public string Name;
            /// <summary>Log prefix of this entry's lines ("sky shader hook").</summary>
            public string Prefix;
            /// <summary>What the compiled thing is called in the log ("our sky": "our sky compiled (main_ps)").</summary>
            public string Noun;
            /// <summary>The source handed to the compiler (in this module).</summary>
            public string SourcePath;
            /// <summary>This entry's list of compiled-bytecode checksums (in this module).</summary>
            public string ChecksumList;
            /// <summary>(file name as compiled, defines by upper-case name) -> this compile is ours. Called on the compile thread.</summary>
            public Func<string, IReadOnlyDictionary<string, string>, bool> Match;
            /// <summary>Optional, on the compile thread, before our compile (the defines by upper-case name, uncut).</summary>
            public Action<IReadOnlyDictionary<string, string>> BeforeOurCompile;
            /// <summary>The compiles no entry claims are logged (the first 60) under this entry's prefix while it is registered
            /// (the sky: its "sky shader hook: compile ..." lines as before the shared hook); else "shader compile hook".</summary>
            public bool LogsUnclaimed;
            /// <summary>Optional: a cache file (full path) not on this entry's list that is still this entry's to take out (the sky:
            /// a run-time skybox pixel shader by its input signature -- the release audit 2026-11-13: a crash or a reinstall loses
            /// the list, and the engine then loads that old file in every session).</summary>
            public Func<string, bool> AlsoForget;
            /// <summary>Optional, the fail-safe's test modes (the sky: sky_own_failsafe_test): 2 = not redirected, native's source
            /// compiled (and recorded like ours); 3 = our compile taken as failed without calling the compiler. 0 = none.</summary>
            public Func<int> TestMode;
            /// <summary>The log's words for this entry (the release proofs read the sky's lines as main has them): a file taken out
            /// by AlsoForget, the count's label, and the test setting's name.</summary>
            public string ForgetFileText = "a file of ours by its content (not on our list)";
            public string ForgetCountText = "by content";
            public string TestName = "";
            internal byte[] Source;
            internal int CompilesAtRegister;
            public int Redirects, Failures;
            /// <summary>Compiles seen (claimed or not) since this entry registered.</summary>
            public int CompilesSeen => ShaderCompileHook.Compiles - CompilesAtRegister;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CompileFromFileFn(IntPtr fileName, IntPtr defines, IntPtr include, IntPtr entry, IntPtr target, uint flags1, uint flags2, IntPtr code, IntPtr errors);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CompileFn(IntPtr src, UIntPtr size, IntPtr sourceName, IntPtr defines, IntPtr include, IntPtr entry, IntPtr target, uint flags1, uint flags2, IntPtr code, IntPtr errors);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr BlobPtrFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate UIntPtr BlobSizeFn(IntPtr self);

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);

        private static readonly object RegistryLock = new object();
        private static volatile Entry[] _entries = new Entry[0];   // copy on write: the compile thread reads a snapshot
        private static IntPtr _slot, _original, _native;
        private static CompileFromFileFn _hook, _passOn;          // stay referenced: a compile already inside the hook finishes safely
        private static CompileFn _compile;
        private static int _logged;
        public static int Compiles;
        public static bool Patched => _slot != IntPtr.Zero;

        /// <summary>Lines from the compile thread, written to the log by the main thread (OwnSky.Frame, WaterDraw's frame).</summary>
        public static readonly ConcurrentQueue<string> Messages = new ConcurrentQueue<string>();

        /// <summary>Queues a line with the time and thread it happened on: the main thread writes the queue a frame or more
        /// later, so the log's own time on these lines is when they were written, not when they happened.</summary>
        public static void Note(string line) =>
            Messages.Enqueue($"{line} [at {DateTime.Now:HH:mm:ss.fff}, thread {System.Threading.Thread.CurrentThread.ManagedThreadId}]");

        public static bool IsRegistered(string name) => Find(name) != null;

        public static Entry Find(string name)
        {
            foreach (Entry e in _entries) if (e.Name == name) return e;
            return null;
        }

        private static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Mount and Blade II Bannerlord", "Shaders", "CoreShaders", "D3D11");

        /// <summary>The engine's run-time cache files carrying this entry's checksums, deleted. keepList: at world close the files
        /// go but the list stays, in case the engine writes a cache file after us; the next registration clears both.</summary>
        private static void ForgetCachedBytecode(Entry e, bool keepList = false)
        {
            try
            {
                if (!Directory.Exists(CacheDir)) return;
                bool haveList = File.Exists(e.ChecksumList);
                if (!haveList && e.AlsoForget == null) return;
                var ours = haveList ? new HashSet<string>(File.ReadAllLines(e.ChecksumList)) : new HashSet<string>();
                int gone = 0, byContent = 0;
                foreach (string f in Directory.GetFiles(CacheDir, "*.sacx"))
                {
                    byte[] head = new byte[20];
                    using (var fs = File.OpenRead(f)) if (fs.Read(head, 0, 20) < 20) continue;
                    if (head[0] != 'D' || head[1] != 'X' || head[2] != 'B' || head[3] != 'C') continue;
                    bool listed = ours.Contains(BitConverter.ToString(head, 4, 16));
                    bool other = !listed && e.AlsoForget != null && e.AlsoForget(f);
                    if (!listed && !other) continue;
                    File.Delete(f);
                    gone++;
                    if (other) byContent++;
                    Log.Info($"{e.Prefix}: {(other ? e.ForgetFileText : "our old bytecode")} {Path.GetFileName(f)} taken out of the engine's shader cache");
                }
                if (!keepList && haveList) File.Delete(e.ChecksumList);
                Log.Info($"{e.Prefix}: {gone} cached copies of {e.Noun} removed from the engine's shader cache" + (e.AlsoForget != null ? $" ({byContent} {e.ForgetCountText}" + (haveList ? "" : ", no list of ours") + ")" : "") +
                         (keepList ? " (world close; the list kept)" : " (the engine compiles the current source)"));
            }
            catch (Exception x) { Log.Info($"{e.Prefix}: cache clean-up: {x.GetType().Name}: {x.Message}"); }
        }

        /// <summary>Every bytecode checksum compiled at run time this process while an entry is registered, ours or native's (32
        /// lower-case hex digits): ShaderCreateFail's signature targets pass these through (S5 12-01: our water has the sea pack's
        /// input signature, and a failed create of a run-time compile has no fallback).</summary>
        internal static readonly ConcurrentDictionary<string, byte> OurSums = new ConcurrentDictionary<string, byte>();
        internal sealed class OurSumSet : ICollection<string>
        {
            public bool Contains(string k) => OurSums.ContainsKey(k);
            public int Count => OurSums.Count;
            public bool IsReadOnly => true;
            public void Add(string k) => throw new NotSupportedException();
            public void Clear() => throw new NotSupportedException();
            public bool Remove(string k) => throw new NotSupportedException();
            public void CopyTo(string[] a, int i) => OurSums.Keys.CopyTo(a, i);
            public IEnumerator<string> GetEnumerator() => OurSums.Keys.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
        internal static readonly OurSumSet Ours = new OurSumSet();

        /// <summary>The DXBC checksum ("AB-CD-...") of a compile's output blob (ID3DBlob**), or null.</summary>
        private static string BlobSum(IntPtr ppCode)
        {
            try
            {
                IntPtr blob = ppCode == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(ppCode);
                if (blob == IntPtr.Zero) return null;
                IntPtr vt = Marshal.ReadIntPtr(blob);
                IntPtr data = Marshal.GetDelegateForFunctionPointer<BlobPtrFn>(Marshal.ReadIntPtr(vt, 3 * 8))(blob);
                byte[] head = new byte[20];
                Marshal.Copy(data, head, 0, 20);
                return BitConverter.ToString(head, 4, 16);
            }
            catch (Exception) { return null; }
        }

        private static void RecordChecksum(Entry e, IntPtr ppCode)
        {
            try
            {
                string sum = BlobSum(ppCode);
                if (sum == null) return;
                lock (e) File.AppendAllText(e.ChecksumList, sum + Environment.NewLine);
                OurSums[WaterDryPackRules.Normal(sum)] = 0;   // (before the engine creates it: a signature target never fails ours)
                Note($"{e.Prefix}: our bytecode checksum " + sum);
            }
            catch (Exception x) { Note($"{e.Prefix}: checksum: {x.GetType().Name}: {x.Message}"); }
        }

        /// <summary>The entry's cached bytecode taken out now, registered or not (the sky: at world close after its fail-safe took
        /// the hook off mid-world, the engine may have written a file for a compile of that world since). Main thread.</summary>
        public static void ForgetCached(Entry e, bool keepList) { lock (RegistryLock) ForgetCachedBytecode(e, keepList); }

        /// <summary>Registers an entry, patching the import slot if no entry has yet. False and why when anything does not check out
        /// (nothing changed then). Main thread.</summary>
        public static bool Register(Entry e, out string why)
        {
            why = "";
            lock (RegistryLock)
            {
                if (Find(e.Name) != null) return true;
                if (!File.Exists(e.SourcePath)) { why = "no " + e.SourcePath; return false; }
                e.Source = File.ReadAllBytes(e.SourcePath);
                ForgetCachedBytecode(e);
                if (!Patched && !Patch(out why)) return false;
                e.CompilesAtRegister = Compiles;
                var list = new List<Entry>(_entries) { e };
                string others = string.Join(", ", Array.ConvertAll(_entries, x => x.Name));
                _entries = list.ToArray();
                Log.Info($"{e.Prefix}: installed on TaleWorlds.Native.dll's D3DCompileFromFile import (slot +0x{(_slot.ToInt64() - _native.ToInt64()):x}" +
                         (others.Length > 0 ? $", shared with {others}" : "") + $"), our source {e.SourcePath} ({e.Source.Length} bytes)");
                return true;
            }
        }

        /// <summary>Unregisters an entry (its counts logged, its queued lines written, its cached bytecode cleared, the list kept);
        /// the slot goes back only when no entry is left. Main thread.</summary>
        public static void Unregister(string name)
        {
            lock (RegistryLock)
            {
                Entry e = Find(name);
                if (e == null) return;
                _entries = Array.FindAll(_entries, x => x.Name != name);
                bool last = _entries.Length == 0;
                if (last) Unpatch();
                Log.Info($"{e.Prefix}: removed ({e.CompilesSeen} compiles seen, {e.Redirects} ours, {e.Failures} failed)" + (last ? "" : " -- the import slot stays for " + string.Join(", ", Array.ConvertAll(_entries, x => x.Name))));
                while (Messages.TryDequeue(out string line)) Log.Info(line);   // (the checksum lines first: the clean-up reads that list)
                ForgetCachedBytecode(e, keepList: true);
            }
        }

        private static bool Patch(out string why)
        {
            why = "";
            IntPtr native = GetModuleHandle("TaleWorlds.Native.dll");
            IntPtr compiler = GetModuleHandle("d3dcompiler_47.dll");
            if (native == IntPtr.Zero || compiler == IntPtr.Zero) { why = "TaleWorlds.Native.dll or d3dcompiler_47.dll not loaded"; return false; }
            IntPtr compile = GetProcAddress(compiler, "D3DCompile");
            if (compile == IntPtr.Zero) { why = "no D3DCompile in d3dcompiler_47.dll"; return false; }
            IntPtr slot = FindImportSlot(native, "d3dcompiler_47.dll", "D3DCompileFromFile");
            if (slot == IntPtr.Zero) { why = "TaleWorlds.Native.dll imports no D3DCompileFromFile from d3dcompiler_47.dll"; return false; }
            _compile = Marshal.GetDelegateForFunctionPointer<CompileFn>(compile);
            _original = Marshal.ReadIntPtr(slot);
            _passOn = Marshal.GetDelegateForFunctionPointer<CompileFromFileFn>(_original);
            if (_hook == null) _hook = Hook;
            IntPtr mine = Marshal.GetFunctionPointerForDelegate(_hook);
            if (!VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old)) { why = "VirtualProtect refused the import slot"; return false; }
            Marshal.WriteIntPtr(slot, mine);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
            _slot = slot;
            _native = native;
            return true;
        }

        private static void Unpatch()
        {
            if (!Patched) return;
            if (VirtualProtect(_slot, (UIntPtr)8, 0x04, out uint old))
            {
                Marshal.WriteIntPtr(_slot, _original);
                VirtualProtect(_slot, (UIntPtr)8, old, out _);
            }
            _slot = IntPtr.Zero;
        }

        private static int Hook(IntPtr fileName, IntPtr defines, IntPtr include, IntPtr entryPoint, IntPtr target, uint flags1, uint flags2, IntPtr code, IntPtr errors)
        {
            try
            {
                System.Threading.Interlocked.Increment(ref Compiles);
                Entry[] entries = _entries;
                if (entries.Length > 0)
                {
                    string file = Marshal.PtrToStringUni(fileName) ?? "";
                    string defs = Defines(defines, out Dictionary<string, string> map);
                    Entry ours = null;
                    foreach (Entry e in entries)
                    {
                        // Each entry's match on its own: one entry's bug must not hand another's compile to native.
                        bool hit;
                        try { hit = e.Match(file, map); }
                        catch (Exception x) { Note($"{e.Prefix}: match: {x.GetType().Name}: {x.Message} -- not ours"); hit = false; }
                        if (hit) { ours = e; break; }
                    }
                    if (_logged < 60 || ours != null)
                    {
                        _logged++;
                        Entry unclaimed = Array.Find(entries, x => x.LogsUnclaimed);
                        Note($"{(ours ?? unclaimed)?.Prefix ?? "shader compile hook"}: compile {file} {Marshal.PtrToStringAnsi(entryPoint)} {Marshal.PtrToStringAnsi(target)}{(ours != null ? " -> OURS" : "")}; defines {defs}");
                    }
                    if (ours != null)
                    {
                        ours.BeforeOurCompile?.Invoke(map);
                        int test = 0;
                        try { test = ours.TestMode?.Invoke() ?? 0; } catch (Exception) { test = 0; }
                        if (test == 2)
                        {
                            // Test: our compile never comes. Native's source is compiled for our permutation and recorded like
                            // ours, so the next registration takes it out of the engine's cache.
                            int hrT = _passOn(fileName, defines, include, entryPoint, target, flags1, flags2, code, errors);
                            if (hrT >= 0) RecordChecksum(ours, code);
                            Note($"{ours.Prefix}: test {(ours.TestName.Length > 0 ? ours.TestName + "=2" : "mode 2")} -- not redirected, native's source compiled (0x{hrT:x8})");
                            return hrT;
                        }
                        GCHandle pin = GCHandle.Alloc(ours.Source, GCHandleType.Pinned);
                        IntPtr name = Marshal.StringToHGlobalAnsi(file);
                        try
                        {
                            int hr = test == 3 ? unchecked((int)0x80004005) : _compile(pin.AddrOfPinnedObject(), (UIntPtr)ours.Source.Length, name, defines, include, entryPoint, target, flags1, flags2, code, errors);
                            if (hr < 0)
                            {
                                // The engine must not be left without a shader for this pass (the own sky's fail-safe, b554aa10):
                                // native's own source is compiled in ours' place and recorded like ours, so the next registration
                                // takes it out of the engine's cache and ours is tried again. (test 3: no error blob to read.)
                                System.Threading.Interlocked.Increment(ref ours.Failures);
                                Note($"{ours.Prefix}: OUR compile failed 0x{hr:x8}: {(test == 3 ? (ours.TestName.Length > 0 ? $"test: {ours.TestName}=3" : "test mode 3") : BlobText(errors))} -- native's source compiled in its place");
                                int hrN = _passOn(fileName, defines, include, entryPoint, target, flags1, flags2, code, errors);
                                if (hrN >= 0) RecordChecksum(ours, code);
                                return hrN;
                            }
                            System.Threading.Interlocked.Increment(ref ours.Redirects);
                            RecordChecksum(ours, code);
                            Note($"{ours.Prefix}: {ours.Noun} compiled ({Marshal.PtrToStringAnsi(entryPoint)})");
                            return hr;
                        }
                        finally { Marshal.FreeHGlobal(name); pin.Free(); }
                    }
                }
            }
            catch (Exception x)
            {
                Entry[] now = _entries;
                Note($"{(now.Length > 0 ? now[0].Prefix : "shader compile hook")}: {x.GetType().Name}: {x.Message}");
            }
            int hrP = _passOn(fileName, defines, include, entryPoint, target, flags1, flags2, code, errors);
            // (S5 12-01) a native run-time compile is never a create a signature target fails: failing it would leave the engine
            // with nothing to fall back to
            if (hrP >= 0 && _entries.Length > 0) { string k = BlobSum(code); if (k != null) OurSums[WaterDryPackRules.Normal(k)] = 0; }
            return hrP;
        }

        /// <summary>The D3D_SHADER_MACRO list as text, and by upper-case name.</summary>
        private static string Defines(IntPtr p, out Dictionary<string, string> map)
        {
            map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (p == IntPtr.Zero) return "(none)";
            var sb = new StringBuilder();
            for (int i = 0; i < 256; i++)
            {
                IntPtr n = Marshal.ReadIntPtr(p, i * 16), v = Marshal.ReadIntPtr(p, i * 16 + 8);
                if (n == IntPtr.Zero) break;
                string name = Marshal.PtrToStringAnsi(n), value = v == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(v);
                if (sb.Length < 1500) sb.Append(name).Append('=').Append(value).Append(' ');
                map[name] = value;
            }
            return sb.ToString();
        }

        /// <summary>A define is on: present with a value other than "" or "0".</summary>
        public static bool On(IReadOnlyDictionary<string, string> defines, string name) =>
            defines.TryGetValue(name, out string v) && v != "0" && v != "";

        private static string BlobText(IntPtr pp)
        {
            try
            {
                if (pp == IntPtr.Zero) return "";
                IntPtr blob = Marshal.ReadIntPtr(pp);
                if (blob == IntPtr.Zero) return "";
                IntPtr vt = Marshal.ReadIntPtr(blob);
                var ptr = Marshal.GetDelegateForFunctionPointer<BlobPtrFn>(Marshal.ReadIntPtr(vt, 3 * 8));
                var size = Marshal.GetDelegateForFunctionPointer<BlobSizeFn>(Marshal.ReadIntPtr(vt, 4 * 8));
                return Marshal.PtrToStringAnsi(ptr(blob), (int)Math.Min(4000UL, (ulong)size(blob)));
            }
            catch (Exception) { return "(no error text)"; }
        }

        /// <summary>The IAT slot of an import (by DLL and function name) in a loaded module's PE image.</summary>
        private static IntPtr FindImportSlot(IntPtr module, string dll, string function)
        {
            int pe = Marshal.ReadInt32(module, 0x3C);
            int importRva = Marshal.ReadInt32(module, pe + 0x18 + 0x78);   // PE32+ data directory 1
            if (importRva == 0) return IntPtr.Zero;
            for (IntPtr d = module + importRva; ; d += 20)
            {
                int nameRva = Marshal.ReadInt32(d, 12), thunks = Marshal.ReadInt32(d, 16), names = Marshal.ReadInt32(d, 0);
                if (nameRva == 0 && thunks == 0) return IntPtr.Zero;
                if (!string.Equals(Marshal.PtrToStringAnsi(module + nameRva), dll, StringComparison.OrdinalIgnoreCase)) continue;
                if (names == 0) names = thunks;
                for (int i = 0; ; i++)
                {
                    long entry = Marshal.ReadInt64(module + names + i * 8);
                    if (entry == 0) break;
                    if (entry < 0) continue;   // by ordinal
                    if (Marshal.PtrToStringAnsi(module + (int)entry + 2) == function) return module + thunks + i * 8;
                }
            }
        }
    }
}
