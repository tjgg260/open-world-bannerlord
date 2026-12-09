using System;
using System.Security.Cryptography;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// sky_own_shader_cache (light-4, R-121, 2026-11-27): our sky's compiled bytecode kept in OUR module folder
    /// (ShaderCache\cwe_sky_&lt;prefix&gt;_&lt;perm&gt;.dxbc), never in the game's shader cache. The run probes 20261126_224359 /
    /// 20261127_002756 showed the engine compiling cwe_sky.rs twice on every load (1.4-1.7 s frames under the loading screen):
    /// SkyShaderHook takes our .sacx out of the engine's cache at every world close (the 11-12 ruling), so it is never reused.
    ///   prefix = a hash of our source and the game's and the compiler's build stamps: a new cwe_sky.rs or a game update makes a
    ///            new prefix, and files under any other prefix are stale (pruned);
    ///   perm   = a hash of what the engine asked for (every define, entry, target, flags): one file per permutation.
    /// Pure: no game types (offline tests, SkyShaderCacheRulesTests).
    /// </summary>
    internal static class SkyShaderCacheRules
    {
        public const string FilePrefix = "cwe_sky_", FileExt = ".dxbc";

        public static string Prefix(byte[] source, uint nativeStamp, uint compilerStamp)
        {
            using (var sha = SHA256.Create())
            {
                sha.TransformBlock(source, 0, source.Length, null, 0);
                byte[] tail = Encoding.ASCII.GetBytes($"|native {nativeStamp:x8}|d3dcompiler {compilerStamp:x8}");
                sha.TransformFinalBlock(tail, 0, tail.Length);
                return Hex(sha.Hash);
            }
        }

        public static string Perm(string definesFull, string entry, string target, uint flags1, uint flags2)
        {
            using (var sha = SHA256.Create())
                return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes($"{definesFull}|{entry}|{target}|{flags1:x8}|{flags2:x8}")));
        }

        public static string FileName(string prefix, string perm) => FilePrefix + prefix + "_" + perm + FileExt;

        /// <summary>A file of ours under another prefix (old source, old game): to be deleted. Files not named like ours: never.</summary>
        public static bool Stale(string fileName, string prefix)
        {
            if (fileName == null || !fileName.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase) ||
                !fileName.EndsWith(FileExt, StringComparison.OrdinalIgnoreCase)) return false;
            return !fileName.StartsWith(FilePrefix + prefix + "_", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Whole DXBC: the magic, and the container's own total size (offset 24) equal to the file's length.</summary>
        public static bool ValidDxbc(byte[] b)
        {
            if (b == null || b.Length < 32 || b[0] != 'D' || b[1] != 'X' || b[2] != 'B' || b[3] != 'C') return false;
            return BitConverter.ToUInt32(b, 24) == (uint)b.Length;
        }

        /// <summary>The twin pass's define list (FullDefines form, "K=V;" each): the main pass's list without the depth-flip
        /// define, everything else in the same order, as the engine passes it for the environment probe. Null when the list
        /// has no flip define (that pass is already the twin).</summary>
        public static string Twin(string fullDefines, string flipDefine)
        {
            if (fullDefines == null) return null;
            var sb = new StringBuilder(fullDefines.Length);
            bool found = false;
            foreach (string e in fullDefines.Split(';'))
            {
                if (e.Length == 0) continue;
                int eq = e.IndexOf('=');
                if ((eq < 0 ? e : e.Substring(0, eq)) == flipDefine) { found = true; continue; }
                sb.Append(e).Append(';');
            }
            return found ? sb.ToString() : null;
        }

        private static string Hex(byte[] h)
        {
            var sb = new StringBuilder(24);
            for (int i = 0; i < 12; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
