using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CalradiaWorldEngine.Compat
{
    /// <summary>Which file the game should load for one module DLL. Game-free; never throws.
    /// <para>Not on the allowlist: the original, untouched and unhashed. Listed name, other hash: the original (the rewriter
    /// stands down) and any old sibling is deleted. Listed name and hash: the generated sibling <c>X.cwe157.dll</c> beside
    /// it, made once and reused while its stamp (source hash + rules) matches. A failed rewrite: the original, one log
    /// line. The original file is never written.</para></summary>
    public static class RewriteCache
    {
        public const string Suffix = ".cwe157.dll";

        public sealed class Decision
        {
            public string Load;   // path to hand the game
            public string Log;    // one line, or null when the file is not ours to look at
            public bool Rewrote;  // a new sibling was made this time
        }

        public static string SiblingOf(string original) => Path.Combine(Path.GetDirectoryName(original), Path.GetFileNameWithoutExtension(original) + Suffix);
        public static string StampOf(string original) => SiblingOf(original) + ".stamp";

        public static Decision Resolve(string original, IReadOnlyList<RewriteTarget> allow, Func<RewriteTarget, byte[]> rewrite)
        {
            var keep = new Decision { Load = original };
            try
            {
                string name = Path.GetFileName(original);
                var named = new List<RewriteTarget>();
                foreach (RewriteTarget t in allow) if (string.Equals(t.DllName, name, StringComparison.OrdinalIgnoreCase)) named.Add(t);
                if (named.Count == 0 || name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) return keep;
                if (!File.Exists(original)) return keep;

                string hash = Sha256(original);
                RewriteTarget target = named.Find(t => string.Equals(t.Sha256, hash, StringComparison.OrdinalIgnoreCase));
                if (target == null)
                {
                    DeleteSibling(original);
                    keep.Log = $"{name}: hash {hash.Substring(0, 12)} is not the listed version; loads as it is (rewriter stands down)";
                    return keep;
                }

                string sibling = SiblingOf(original), stamp = StampOf(original), want = StampText(target);
                if (File.Exists(sibling) && File.Exists(stamp) && File.ReadAllText(stamp) == want)
                    return new Decision { Load = sibling, Log = $"{target.Module}: {name} uses its 1.5.7 rewrite (cached)" };

                DeleteSibling(original);
                byte[] bytes = rewrite(target);
                string tmp = sibling + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, sibling);
                File.WriteAllText(stamp, want);
                return new Decision { Load = sibling, Log = $"{target.Module}: {name} rewritten for 1.5.7", Rewrote = true };
            }
            catch (Exception e)
            {
                try { DeleteSibling(original); File.Delete(SiblingOf(original) + ".tmp"); } catch { }
                keep.Log = $"{Path.GetFileName(original)}: rewrite failed ({e.GetType().Name}: {e.Message}); the original loads";
                return keep;
            }
        }

        /// <summary>What the stamp must hold for a cached sibling to count: the rules (with the source hash in them).</summary>
        public static string StampText(RewriteTarget t) => Sha256Text(t.RulesKey());

        private static void DeleteSibling(string original)
        {
            if (File.Exists(SiblingOf(original))) File.Delete(SiblingOf(original));
            if (File.Exists(StampOf(original))) File.Delete(StampOf(original));
        }

        public static string Sha256(string path)
        {
            using (var s = File.OpenRead(path)) using (var h = SHA256.Create()) return Hex(h.ComputeHash(s));
        }

        private static string Sha256Text(string s) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }

        private static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }
}
