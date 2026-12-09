using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Route A of tools/design/OWN_SKY.md: a sky shader of our own, compiled by the engine itself. When a shader permutation
    /// is missing from the shader cache (.sack), the engine compiles its source at run time ("Missing shader from sack",
    /// 0x2C3CE0 -> 0x1DD920 -> 0x934C0 -> D3DCompileFromFile("$BASE/Shaders/Sources/&lt;name&gt;.rs", the material's flags as
    /// defines)). Our sky material carries a flag pair native never uses together (use_cubemap + use_360_panaroma), so its
    /// permutation is always missing; this hook, on TaleWorlds.Native.dll's import slot for D3DCompileFromFile (the IAT: data,
    /// not code), sees that compile and hands the compiler our source (Shaders/cwe_sky.rs in this module) under native's own
    /// skybox.rs path, so its #includes resolve to the game's headers. Every other compile goes straight through. Installed
    /// when sky_own=5 first applies, logged, removed when the world closes.
    /// </summary>
    internal static class SkyShaderHookV1
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CompileFromFileFn(IntPtr fileName, IntPtr defines, IntPtr include, IntPtr entry, IntPtr target, uint flags1, uint flags2, IntPtr code, IntPtr errors);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int CompileFn(IntPtr src, UIntPtr size, IntPtr sourceName, IntPtr defines, IntPtr include, IntPtr entry, IntPtr target, uint flags1, uint flags2, IntPtr code, IntPtr errors);

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32")] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);

        private static IntPtr _slot, _original;
        private static CompileFromFileFn _hook, _passOn;
        private static CompileFn _compile;
        private static byte[] _source;
        private static int _logged;
        public static int Compiles, Redirects, Failures;
        public static bool Installed => _slot != IntPtr.Zero;
        /// <summary>Lines from the compile thread, written to the log by the main thread (OwnSky.Frame).</summary>
        public static readonly ConcurrentQueue<string> Messages = new ConcurrentQueue<string>();

        /// <summary>Queues a line with the time and thread it happened on: the main thread writes the queue a frame or more
        /// later, so the log's own time on these lines is when they were written, not when they happened.</summary>
        public static void Note(string line) =>
            Messages.Enqueue($"{line} [at {DateTime.Now:HH:mm:ss.fff}, thread {System.Threading.Thread.CurrentThread.ManagedThreadId}]");

        public static string SourcePath => Path.Combine(ModulePaths.Own, "Shaders", "cwe_sky.rs");

        /// <summary>The engine keeps run-time compiled bytecode in its own cache (ProgramData ... Shaders\CoreShaders\D3D11        /// &lt;n&gt;&lt;stage&gt;.sacx: raw DXBC, indexed by permutation in shader_mapping.bin, no source hash), so an edited cwe_sky.rs
        /// would never be compiled again. Each of our compiles records its DXBC checksum here; at the next install the cache
        /// files carrying those checksums (ours only) are deleted, and the engine compiles our current source.</summary>
        private static string ChecksumList => Path.Combine(ModulePaths.Own, "sky_shader_cache.txt");
        private static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Mount and Blade II Bannerlord", "Shaders", "CoreShaders", "D3D11");
        private static readonly object ListLock = new object();

        /// <summary>keepList: at world close (2026-11-12, the coordinator: no cwe_sky .sacx left for the user's game) the files go
        /// but the list stays, in case the engine writes a cache file after us; the next install clears both.</summary>
        private static void ForgetOurCachedBytecode(bool keepList = false)
        {
            try
            {
                if (!Directory.Exists(CacheDir)) return;
                bool haveList = File.Exists(ChecksumList);
                var ours = haveList ? new System.Collections.Generic.HashSet<string>(File.ReadAllLines(ChecksumList)) : new System.Collections.Generic.HashSet<string>();
                int gone = 0, bySignature = 0;
                foreach (string f in Directory.GetFiles(CacheDir, "*.sacx"))
                {
                    byte[] head = new byte[20];
                    using (var fs = File.OpenRead(f)) if (fs.Read(head, 0, 20) < 20) continue;
                    if (head[0] != 'D' || head[1] != 'X' || head[2] != 'B' || head[3] != 'C') continue;
                    bool listed = ours.Contains(BitConverter.ToString(head, 4, 16));
                    // (2026-11-13, the release audit: a crash in the world leaves our bytecode here, and a reinstall of the mod
                    // takes this list with it. The engine then loads that old file in every session and nothing of ours is
                    // compiled again -- the old sky for good, and OwnSky's fail-safe, seeing no compile, would put native's sky
                    // back in every session. The pack holds native's skybox permutations, so a RUN-TIME compile of a skybox pixel
                    // shader here is ours, or native's compiled in ours' place: taken out by its signature too, list or not.)
                    bool skybox = !listed && f.EndsWith("p.sacx", StringComparison.OrdinalIgnoreCase) && IsSkyboxPixelShader(File.ReadAllBytes(f));
                    if (!listed && !skybox) continue;
                    File.Delete(f);
                    gone++;
                    if (skybox) bySignature++;
                    Log.Info($"sky shader hook: {(skybox ? "a skybox pixel shader (not on our list)" : "our old bytecode")} {Path.GetFileName(f)} taken out of the engine's shader cache");
                }
                if (!keepList && haveList) File.Delete(ChecksumList);
                Log.Info($"sky shader hook: {gone} cached copies of our sky removed from the engine's shader cache ({bySignature} by the skybox's signature" +
                         (haveList ? "" : ", no list of ours") + ")" + (keepList ? " (world close; the list kept)" : " (the engine compiles the current source)"));
            }
            catch (Exception e) { Log.Info($"sky shader hook: cache clean-up: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A pixel shader whose input signature is the skybox's (sky_own_pack_ps_sig: native's VS_OUTPUT_SKYBOX, the one
        /// our cwe_sky also takes): a run-time compile of the skybox permutation our material asks for.</summary>
        private static bool IsSkyboxPixelShader(byte[] b)
        {
            try
            {
                string want = BattleSettings.SkyOwnPackPsSig;
                if (want.Length == 0 || b.Length < 32 || b[0] != 'D' || b[1] != 'X' || b[2] != 'B' || b[3] != 'C') return false;
                int nch = BitConverter.ToInt32(b, 28);
                if (nch <= 0 || nch > 64 || 32 + nch * 4 > b.Length) return false;
                string sig = null;
                int type = -1;
                for (int c = 0; c < nch; c++)
                {
                    int o = BitConverter.ToInt32(b, 32 + c * 4);
                    if (o < 0 || o + 12 > b.Length) return false;
                    string cc = Encoding.ASCII.GetString(b, o, 4);
                    if (cc == "SHDR" || cc == "SHEX") type = (BitConverter.ToInt32(b, o + 8) >> 16) & 0xFFFF;   // 0 = pixel
                    else if (cc == "ISGN")
                    {
                        int body = o + 8, count = BitConverter.ToInt32(b, body);
                        if (count < 0 || count > 64 || body + 8 + count * 24 > b.Length) return false;
                        var names = new string[count];
                        for (int k = 0; k < count; k++)
                        {
                            int at = body + BitConverter.ToInt32(b, body + 8 + k * 24), idx = BitConverter.ToInt32(b, body + 8 + k * 24 + 4);
                            if (at < 0 || at >= b.Length) return false;
                            int end = at;
                            while (end < b.Length && b[end] != 0) end++;
                            names[k] = Encoding.ASCII.GetString(b, at, end - at) + idx;
                        }
                        sig = string.Join(",", names);
                    }
                }
                return type == 0 && sig != null && string.Equals(sig, want, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        private static void RecordChecksum(IntPtr ppCode)
        {
            try
            {
                IntPtr blob = ppCode == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(ppCode);
                if (blob == IntPtr.Zero) return;
                IntPtr vt = Marshal.ReadIntPtr(blob);
                IntPtr data = Marshal.GetDelegateForFunctionPointer<BlobPtrFn>(Marshal.ReadIntPtr(vt, 3 * 8))(blob);
                byte[] head = new byte[20];
                Marshal.Copy(data, head, 0, 20);
                string sum = BitConverter.ToString(head, 4, 16);
                lock (ListLock) File.AppendAllText(ChecksumList, sum + Environment.NewLine);
                Note("sky shader hook: our bytecode checksum " + sum);
            }
            catch (Exception e) { Note($"sky shader hook: checksum: {e.GetType().Name}: {e.Message}"); }
        }

        public static bool Install(out string why)
        {
            why = "";
            if (Installed) return true;
            if (BattleSettings.SkyOwnFailsafeTest == 1) { why = "test: sky_own_failsafe_test=1 (the install forced to fail)"; return false; }
            if (!File.Exists(SourcePath)) { why = "no " + SourcePath; return false; }
            _source = File.ReadAllBytes(SourcePath);
            ForgetOurCachedBytecode();
            IntPtr native = GetModuleHandle("TaleWorlds.Native.dll");
            IntPtr compiler = GetModuleHandle("d3dcompiler_47.dll");
            if (native == IntPtr.Zero || compiler == IntPtr.Zero) { why = "TaleWorlds.Native.dll or d3dcompiler_47.dll not loaded"; return false; }
            IntPtr compile = GetProcAddress(compiler, "D3DCompile");
            if (compile == IntPtr.Zero) { why = "no D3DCompile in d3dcompiler_47.dll"; return false; }
            IntPtr slot = FindImportSlot(native, "d3dcompiler_47.dll", "D3DCompileFromFile");
            if (slot == IntPtr.Zero) { why = "TaleWorlds.Native.dll imports no D3DCompileFromFile from d3dcompiler_47.dll"; return false; }
            _compile = Marshal.GetDelegateForFunctionPointer<CompileFn>(compile);
            OpenOwnCache(native, compiler);
            _original = Marshal.ReadIntPtr(slot);
            _passOn = Marshal.GetDelegateForFunctionPointer<CompileFromFileFn>(_original);
            _hook = Hook;
            IntPtr mine = Marshal.GetFunctionPointerForDelegate(_hook);
            if (!VirtualProtect(slot, (UIntPtr)8, 0x04, out uint old)) { why = "VirtualProtect refused the import slot"; return false; }
            Marshal.WriteIntPtr(slot, mine);
            VirtualProtect(slot, (UIntPtr)8, old, out _);
            _slot = slot;
            Log.Info($"sky shader hook: installed on TaleWorlds.Native.dll's D3DCompileFromFile import (slot +0x{(slot.ToInt64() - native.ToInt64()):x}), our source {SourcePath} ({_source.Length} bytes)");
            return true;
        }

        /// <summary>World close after OwnSky's fail-safe took the hook off mid-world: the engine may have written its cache
        /// file for a compile of that world since (ours, or native's compiled in ours' place), so the list is gone through
        /// once more (the files go, the list stays for the next install).</summary>
        public static void ForgetCachedAtClose() => ForgetOurCachedBytecode(keepList: true);

        public static void Remove()
        {
            if (!Installed) return;
            if (VirtualProtect(_slot, (UIntPtr)8, 0x04, out uint old))
            {
                Marshal.WriteIntPtr(_slot, _original);
                VirtualProtect(_slot, (UIntPtr)8, old, out _);
            }
            Log.Info($"sky shader hook: removed ({Compiles} compiles seen, {Redirects} ours, {Failures} failed)");
            _slot = IntPtr.Zero;   // the delegates stay referenced: a compile already inside the hook finishes safely
            while (Messages.TryDequeue(out string line)) Log.Info(line);   // (the checksum lines first: the clean-up reads that list)
            ForgetOurCachedBytecode(keepList: true);
        }

        private static int Hook(IntPtr fileName, IntPtr defines, IntPtr include, IntPtr entry, IntPtr target, uint flags1, uint flags2, IntPtr code, IntPtr errors)
        {
            try
            {
                System.Threading.Interlocked.Increment(ref Compiles);
                string file = Marshal.PtrToStringUni(fileName) ?? "";
                string defs = Defines(defines, out bool marked);
                bool ours = marked && file.EndsWith("skybox.rs", StringComparison.OrdinalIgnoreCase);
                if (_logged < 60 || ours)
                {
                    _logged++;
                    Note($"sky shader hook: compile {file} {Marshal.PtrToStringAnsi(entry)} {Marshal.PtrToStringAnsi(target)}{(ours ? " -> OURS" : "")}; defines {defs}");
                }
                if (ours)
                {
                    // The main pass compiles without a failed create: the engine's shader_mapping.bin already lists this
                    // permutation (from an earlier own-sky world; its .sacx was taken out at that world's close), so the
                    // engine went to its run-time cache, found no file and compiles -- the pack's bytecode is never created
                    // and the create hook has nothing left to fail. Put its slot back now (12-12 proof 2: armed 20 s, 0 hits).
                    if (SkyCreateHook.Armed && defs.IndexOf("USE_DEPTH_BUFFER_FLIPPING", StringComparison.Ordinal) >= 0)
                        SkyCreateHook.Disarm("our main-pass compile came first: the engine compiles from source, no pack bytecode to fail");
                    int test = BattleSettings.SkyOwnFailsafeTest;
                    if (test == 2)
                    {
                        // Test: our compile never comes. Native's source is compiled for our permutation; its bytecode is
                        // recorded like ours, so the next install takes it out of the engine's cache (no stale native sky
                        // under our material's permutation in later runs).
                        int hrT = _passOn(fileName, defines, include, entry, target, flags1, flags2, code, errors);
                        if (hrT >= 0) RecordChecksum(code);
                        Note($"sky shader hook: test sky_own_failsafe_test=2 -- not redirected, native's source compiled (0x{hrT:x8})");
                        return hrT;
                    }
                    // sky_own_shader_cache: this permutation's bytecode from our module folder (SkyShaderCacheRules), not a
                    // 1.4 s compile on every load. The engine still files the blob in its own cache as before, and that copy
                    // goes at world close as before (RecordChecksum); nothing of ours is written to the game's cache by us.
                    string cacheFile = null;
                    if (test == 0 && BattleSettings.SkyOwnShaderCache && _cachePrefix != null)
                    {
                        cacheFile = Path.Combine(OwnCacheDir, SkyShaderCacheRules.FileName(_cachePrefix,
                            SkyShaderCacheRules.Perm(FullDefines(defines), Marshal.PtrToStringAnsi(entry), Marshal.PtrToStringAnsi(target), flags1, flags2)));
                        if (FromOwnCache(cacheFile, code, errors))
                        {
                            System.Threading.Interlocked.Increment(ref Redirects);
                            System.Threading.Interlocked.Increment(ref CacheHits);
                            RecordChecksum(code);
                            Note($"sky shader hook: our sky from our module's cache {Path.GetFileName(cacheFile)} ({Marshal.PtrToStringAnsi(entry)}), not compiled");
                            return 0;
                        }
                    }
                    GCHandle pin = GCHandle.Alloc(_source, GCHandleType.Pinned);
                    IntPtr name = Marshal.StringToHGlobalAnsi(file);
                    try
                    {
                        int hr = test == 3 ? unchecked((int)0x80004005) : _compile(pin.AddrOfPinnedObject(), (UIntPtr)_source.Length, name, defines, include, entry, target, flags1, flags2, code, errors);
                        if (hr < 0)
                        {
                            // The engine must not be left without a shader for this pass: native's own source is compiled
                            // in ours' place, and OwnSky's fail-safe (Failures) puts native's material back. Its bytecode is
                            // recorded like ours: the next install takes it out of the engine's cache and ours is tried again.
                            // (test 3: the compiler was not called, so there is no error blob to read.)
                            System.Threading.Interlocked.Increment(ref Failures);
                            Note($"sky shader hook: OUR compile failed 0x{hr:x8}: {(test == 3 ? "test: sky_own_failsafe_test=3" : BlobText(errors))} -- native's source compiled in its place");
                            int hrN = _passOn(fileName, defines, include, entry, target, flags1, flags2, code, errors);
                            if (hrN >= 0) RecordChecksum(code);
                            return hrN;
                        }
                        System.Threading.Interlocked.Increment(ref Redirects);
                        RecordChecksum(code);
                        Note($"sky shader hook: our sky compiled ({Marshal.PtrToStringAnsi(entry)})");
                        if (cacheFile != null)
                        {
                            ToOwnCache(cacheFile, code);
                            CompileTwin(pin.AddrOfPinnedObject(), name, defines, include, entry, target, flags1, flags2);
                        }
                        return hr;
                    }
                    finally { Marshal.FreeHGlobal(name); pin.Free(); }
                }
            }
            catch (Exception e) { Note($"sky shader hook: {e.GetType().Name}: {e.Message}"); }
            return _passOn(fileName, defines, include, entry, target, flags1, flags2, code, errors);
        }

        // ---- sky_own_shader_cache: our bytecode in our module folder (SkyShaderCacheRules) ----
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateBlobFn(UIntPtr size, out IntPtr blob);
        private static CreateBlobFn _createBlob;
        private static string _cachePrefix;
        public static int CacheHits;
        private static string OwnCacheDir => Path.Combine(ModulePaths.Own, "ShaderCache");

        /// <summary>A loaded module's PE link time stamp: the build it is (a game update changes TaleWorlds.Native.dll's).</summary>
        private static uint Stamp(IntPtr module) => module == IntPtr.Zero ? 0u : (uint)Marshal.ReadInt32(module, Marshal.ReadInt32(module, 0x3C) + 8);

        /// <summary>At install: the prefix for this source and build, and the files of ours under any other prefix deleted.</summary>
        private static void OpenOwnCache(IntPtr native, IntPtr compiler)
        {
            _cachePrefix = null;
            if (!BattleSettings.SkyOwnShaderCache) return;
            try
            {
                IntPtr create = GetProcAddress(compiler, "D3DCreateBlob");
                if (create == IntPtr.Zero) { Log.Info("sky shader hook: own cache off -- no D3DCreateBlob in d3dcompiler_47.dll"); return; }
                _createBlob = Marshal.GetDelegateForFunctionPointer<CreateBlobFn>(create);
                _cachePrefix = SkyShaderCacheRules.Prefix(_source, Stamp(native), Stamp(compiler));
                int stale = 0, kept = 0;
                if (Directory.Exists(OwnCacheDir))
                    foreach (string f in Directory.GetFiles(OwnCacheDir, SkyShaderCacheRules.FilePrefix + "*" + SkyShaderCacheRules.FileExt))
                    {
                        if (SkyShaderCacheRules.Stale(Path.GetFileName(f), _cachePrefix)) { File.Delete(f); stale++; }
                        else kept++;
                    }
                Log.Info($"sky shader hook: own cache {OwnCacheDir}, prefix {_cachePrefix} (source + native {Stamp(native):x8} + d3dcompiler {Stamp(compiler):x8}): {kept} ready, {stale} stale removed");
            }
            catch (Exception e) { _cachePrefix = null; Log.Info($"sky shader hook: own cache off -- {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The cached bytecode as a new ID3DBlob in *code (the engine releases it as it would the compiler's).</summary>
        private static bool FromOwnCache(string path, IntPtr code, IntPtr errors)
        {
            try
            {
                if (code == IntPtr.Zero || _createBlob == null || !File.Exists(path)) return false;
                byte[] b = File.ReadAllBytes(path);
                if (!SkyShaderCacheRules.ValidDxbc(b)) { Note($"sky shader hook: own cache {Path.GetFileName(path)} is not whole DXBC ({b.Length} bytes): deleted, compiling"); File.Delete(path); return false; }
                if (_createBlob((UIntPtr)b.Length, out IntPtr blob) < 0 || blob == IntPtr.Zero) return false;
                IntPtr vt = Marshal.ReadIntPtr(blob);
                IntPtr data = Marshal.GetDelegateForFunctionPointer<BlobPtrFn>(Marshal.ReadIntPtr(vt, 3 * 8))(blob);
                Marshal.Copy(b, 0, data, b.Length);
                Marshal.WriteIntPtr(code, blob);
                if (errors != IntPtr.Zero) Marshal.WriteIntPtr(errors, IntPtr.Zero);
                return true;
            }
            catch (Exception e) { Note($"sky shader hook: own cache read: {e.GetType().Name}: {e.Message}"); return false; }
        }

        private static void ToOwnCache(string path, IntPtr code)
        {
            try
            {
                IntPtr blob = code == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(code);
                if (blob == IntPtr.Zero) return;
                IntPtr vt = Marshal.ReadIntPtr(blob);
                IntPtr data = Marshal.GetDelegateForFunctionPointer<BlobPtrFn>(Marshal.ReadIntPtr(vt, 3 * 8))(blob);
                ulong size = (ulong)Marshal.GetDelegateForFunctionPointer<BlobSizeFn>(Marshal.ReadIntPtr(vt, 4 * 8))(blob);
                if (size < 32 || size > 16u << 20) return;
                byte[] b = new byte[size];
                Marshal.Copy(data, b, 0, b.Length);
                if (!SkyShaderCacheRules.ValidDxbc(b)) { Note("sky shader hook: own cache: the compiler's blob is not whole DXBC, not kept"); return; }
                Directory.CreateDirectory(OwnCacheDir);
                string tmp = path + ".tmp";
                File.WriteAllBytes(tmp, b);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                Note($"sky shader hook: own cache: kept {Path.GetFileName(path)} ({b.Length} bytes) for the next load");
            }
            catch (Exception e) { Note($"sky shader hook: own cache write: {e.GetType().Name}: {e.Message}"); }
        }

        private const string FlipDefine = "USE_DEPTH_BUFFER_FLIPPING";

        /// <summary>The engine asks for the main view's pass (with FlipDefine) first and the environment probe's (the same list
        /// without it) 6-13 s later. On a fresh world that second one came after the loading screen was down, a visible
        /// 1.6 s frame (20261127_065429, 06:47:35). So on a miss of the first, the twin is compiled here too, on the same
        /// engine worker thread under the loading screen, and kept: the engine's own ask for it is then a cache hit.</summary>
        private static void CompileTwin(IntPtr src, IntPtr name, IntPtr defines, IntPtr include, IntPtr entry, IntPtr target, uint flags1, uint flags2)
        {
            if (defines == IntPtr.Zero) return;
            IntPtr twin = IntPtr.Zero, blob = IntPtr.Zero, err = IntPtr.Zero, outs = IntPtr.Zero;
            try
            {
                int n = 0; bool flip = false;
                for (; n < 256; n++)
                {
                    IntPtr k = Marshal.ReadIntPtr(defines, n * 16);
                    if (k == IntPtr.Zero) break;
                    if (Marshal.PtrToStringAnsi(k) == FlipDefine) flip = true;
                }
                if (!flip || n >= 256) return;
                // the same D3D_SHADER_MACRO list (the engine's own name and value pointers, alive for this call) minus FlipDefine
                twin = Marshal.AllocHGlobal(n * 16);
                int j = 0;
                for (int i = 0; i <= n; i++)
                {
                    IntPtr k = Marshal.ReadIntPtr(defines, i * 16), v = Marshal.ReadIntPtr(defines, i * 16 + 8);
                    if (k != IntPtr.Zero && Marshal.PtrToStringAnsi(k) == FlipDefine) continue;
                    Marshal.WriteIntPtr(twin, j * 16, k); Marshal.WriteIntPtr(twin, j * 16 + 8, v); j++;
                }
                string twinDefines = FullDefines(twin);
                if (twinDefines != SkyShaderCacheRules.Twin(FullDefines(defines), FlipDefine)) { Note("sky shader hook: own cache twin: the list does not match the rule, not compiled ahead"); return; }
                string file = Path.Combine(OwnCacheDir, SkyShaderCacheRules.FileName(_cachePrefix,
                    SkyShaderCacheRules.Perm(twinDefines, Marshal.PtrToStringAnsi(entry), Marshal.PtrToStringAnsi(target), flags1, flags2)));
                if (File.Exists(file)) return;
                outs = Marshal.AllocHGlobal(16);
                Marshal.WriteIntPtr(outs, 0, IntPtr.Zero); Marshal.WriteIntPtr(outs, 8, IntPtr.Zero);
                var t = System.Diagnostics.Stopwatch.StartNew();
                int hr = _compile(src, (UIntPtr)_source.Length, name, twin, include, entry, target, flags1, flags2, outs, outs + 8);
                blob = Marshal.ReadIntPtr(outs); err = Marshal.ReadIntPtr(outs, 8);
                if (hr < 0 || blob == IntPtr.Zero) { Note($"sky shader hook: own cache: the twin pass did not compile 0x{hr:x8}; the engine compiles it when it asks"); return; }
                ToOwnCache(file, outs);
                Note($"sky shader hook: own cache: twin pass (no {FlipDefine}) compiled ahead in {t.ElapsedMilliseconds} ms, under the loading screen");
            }
            catch (Exception e) { Note($"sky shader hook: own cache twin: {e.GetType().Name}: {e.Message}"); }
            finally
            {
                if (blob != IntPtr.Zero) ReleaseCom(blob);
                if (err != IntPtr.Zero) ReleaseCom(err);
                if (outs != IntPtr.Zero) Marshal.FreeHGlobal(outs);
                if (twin != IntPtr.Zero) Marshal.FreeHGlobal(twin);
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate uint ReleaseFn(IntPtr self);
        private static void ReleaseCom(IntPtr p) => Marshal.GetDelegateForFunctionPointer<ReleaseFn>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(p), 2 * 8))(p);

        /// <summary>Every define, untruncated (the cache key; Defines() cuts its log text at 1500 characters).</summary>
        private static string FullDefines(IntPtr p)
        {
            if (p == IntPtr.Zero) return "(none)";
            var sb = new StringBuilder();
            for (int i = 0; i < 256; i++)
            {
                IntPtr n = Marshal.ReadIntPtr(p, i * 16), v = Marshal.ReadIntPtr(p, i * 16 + 8);
                if (n == IntPtr.Zero) break;
                sb.Append(Marshal.PtrToStringAnsi(n)).Append('=').Append(v == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(v)).Append(';');
            }
            return sb.ToString();
        }

        /// <summary>The D3D_SHADER_MACRO list as text; marked = both of our marker flags are on.</summary>
        private static string Defines(IntPtr p, out bool marked)
        {
            marked = false;
            if (p == IntPtr.Zero) return "(none)";
            var sb = new StringBuilder();
            bool cube = false, pano = false;
            for (int i = 0; i < 256; i++)
            {
                IntPtr n = Marshal.ReadIntPtr(p, i * 16), v = Marshal.ReadIntPtr(p, i * 16 + 8);
                if (n == IntPtr.Zero) break;
                string name = Marshal.PtrToStringAnsi(n), value = v == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(v);
                if (sb.Length < 1500) sb.Append(name).Append('=').Append(value).Append(' ');
                bool on = value != "0" && value != "";
                if (string.Equals(name, "USE_CUBEMAP", StringComparison.OrdinalIgnoreCase)) cube = on;
                if (string.Equals(name, "USE_360_PANAROMA", StringComparison.OrdinalIgnoreCase)) pano = on;
            }
            marked = cube && pano;
            return sb.ToString();
        }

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

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr BlobPtrFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate UIntPtr BlobSizeFn(IntPtr self);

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
