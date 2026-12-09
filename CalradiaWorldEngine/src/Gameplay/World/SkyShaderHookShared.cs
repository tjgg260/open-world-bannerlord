using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using File = System.IO.File;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Route A of tools/design/OWN_SKY.md: a sky shader of our own, compiled by the engine itself. When a shader permutation
    /// is missing from the shader cache (.sack), the engine compiles its source at run time ("Missing shader from sack",
    /// 0x2C3CE0 -> 0x1DD920 -> 0x934C0 -> D3DCompileFromFile("$BASE/Shaders/Sources/&lt;name&gt;.rs", the material's flags as
    /// defines)). Our sky material carries a flag pair native never uses together (use_cubemap + use_360_panaroma), so its
    /// permutation is always missing (or, with the vanilla pack present, SkyCreateHook fails its pack bytecode once); the
    /// sky's entry in the shared <see cref="ShaderCompileHook"/> sees that compile and hands the compiler our source
    /// (Shaders/cwe_sky.rs in this module) under native's own skybox.rs path, so its #includes resolve to the game's headers.
    /// Every other compile goes straight through. Registered when sky_own=5 first applies, logged, unregistered when the
    /// world closes. The log lines ("sky shader hook: ...", "our sky compiled") are as before the shared hook (2026-11-12).
    /// </summary>
    internal static class SkyShaderHookShared
    {
        private const string Name = "sky";
        private static readonly ShaderCompileHook.Entry Entry = new ShaderCompileHook.Entry
        {
            Name = Name,
            Prefix = "sky shader hook",
            Noun = "our sky",
            Match = (file, defines) => ShaderCompileHook.On(defines, "USE_CUBEMAP") && ShaderCompileHook.On(defines, "USE_360_PANAROMA")
                                       && file.EndsWith("skybox.rs", StringComparison.OrdinalIgnoreCase),
            LogsUnclaimed = true,
            // (the release audit 2026-11-13, b554aa10 / 5bc407fa, ported onto the shared hook: a run-time skybox pixel shader is
            // ours, or native's compiled in ours' place, so it goes by its signature too, list or not; and the fail-safe's tests)
            AlsoForget = f => f.EndsWith("p.sacx", StringComparison.OrdinalIgnoreCase) && IsSkyboxPixelShader(File.ReadAllBytes(f)),
            TestMode = () => BattleSettings.SkyOwnFailsafeTest,
            ForgetFileText = "a skybox pixel shader (not on our list)",
            ForgetCountText = "by the skybox's signature",
            TestName = "sky_own_failsafe_test",
            BeforeOurCompile = defines =>
            {
                // The main pass compiles without a failed create: the engine's shader_mapping.bin already lists this
                // permutation (from an earlier own-sky world; its .sacx was taken out at that world's close), so the
                // engine went to its run-time cache, found no file and compiles -- the pack's bytecode is never created
                // and the create hook has nothing left to fail. Put its slot back now (12-12 proof 2: armed 20 s, 0 hits).
                if (SkyCreateHook.Armed && defines.ContainsKey("USE_DEPTH_BUFFER_FLIPPING"))
                    SkyCreateHook.Disarm("our main-pass compile came first: the engine compiles from source, no pack bytecode to fail");
            },
        };

        /// <summary>Compiles seen since the sky registered (the shared hook also sees the water's, before the sky's registration).</summary>
        public static int Compiles => Entry.CompilesSeen;
        public static int Redirects => Entry.Redirects;
        public static int Failures => Entry.Failures;
        public static bool Installed => ShaderCompileHook.IsRegistered(Name);
        /// <summary>Lines from the compile thread, written to the log by the main thread (OwnSky.Frame): the shared hook's queue.</summary>
        public static ConcurrentQueue<string> Messages => ShaderCompileHook.Messages;

        /// <summary>Queues a line with the time and thread it happened on (the shared hook's queue).</summary>
        public static void Note(string line) => ShaderCompileHook.Note(line);

        public static string SourcePath => Path.Combine(ModulePaths.Own, "Shaders", "cwe_sky.rs");

        /// <summary>The engine keeps run-time compiled bytecode in its own cache (ProgramData ... Shaders\CoreShaders\D3D11\
        /// &lt;n&gt;&lt;stage&gt;.sacx: raw DXBC, indexed by permutation in shader_mapping.bin, no source hash), so an edited cwe_sky.rs
        /// would never be compiled again. Each of our compiles records its DXBC checksum here; at the next install the cache
        /// files carrying those checksums (ours only) are deleted, and the engine compiles our current source.</summary>
        private static string ChecksumList => Path.Combine(ModulePaths.Own, "sky_shader_cache.txt");

        public static bool Install(out string why)
        {
            if (BattleSettings.SkyOwnFailsafeTest == 1) { why = "test: sky_own_failsafe_test=1 (the install forced to fail)"; return false; }
            Entry.SourcePath = SourcePath;
            Entry.ChecksumList = ChecksumList;
            return ShaderCompileHook.Register(Entry, out why);
        }

        /// <summary>Unregisters the sky (its counts logged, the queue written, its cached bytecode cleared with the list kept:
        /// at world close, 2026-11-12, the coordinator: no cwe_sky .sacx left for the user's game). The import slot goes back
        /// only when no other entry is registered.</summary>
        public static void Remove() => ShaderCompileHook.Unregister(Name);

        /// <summary>World close after OwnSky's fail-safe took the hook off mid-world: the engine may have written its cache
        /// file for a compile of that world since (ours, or native's compiled in ours' place), so the list is gone through
        /// once more (the files go, the list stays for the next install).</summary>
        public static void ForgetCachedAtClose()
        {
            Entry.SourcePath = SourcePath;
            Entry.ChecksumList = ChecksumList;
            ShaderCompileHook.ForgetCached(Entry, keepList: true);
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
    }
}
