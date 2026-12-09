using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>vc13 run 1 (2026-11-30): ModuleHelper.GetModuleFullPath throws KeyNotFoundException for a module that is not
    /// in the load; PbMusic.OnGameInitializationFinished called it for the PB companion with pb_music=1 and no companion.
    /// Every call of ours sits on a line that opens a try, so a missing module reads as "not there" instead of throwing
    /// (PbMusic.CompanionDir).</summary>
    public class ModulePathGuardTests
    {
        [Fact]
        public void Every_GetModuleFullPath_call_is_inside_a_try_line()
        {
            string src = FindSrc();
            var bare = new List<string>();
            int calls = 0;
            foreach (string path in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i];
                    int at = l.IndexOf("GetModuleFullPath(", StringComparison.Ordinal);
                    if (at < 0) continue;
                    string head = l.TrimStart();
                    if (head.StartsWith("//", StringComparison.Ordinal) || head.StartsWith("///", StringComparison.Ordinal)) continue;
                    calls++;
                    int t = l.IndexOf("try {", StringComparison.Ordinal);
                    if (t < 0 || t > at) bare.Add(Path.GetFileName(path) + ":" + (i + 1) + ": " + head);
                }
            }
            Assert.True(calls > 0, "no GetModuleFullPath call found: the scan is looking in the wrong place");
            Assert.True(bare.Count == 0, "GetModuleFullPath outside a try line (throws for an unloaded module):\n" + string.Join("\n", bare));
        }

        /// <summary>vc14 run 20261201_161229: a caught throw still lands in cwe_crash.txt (CrashProbe logs first-chance
        /// exceptions), so PbMusic asks the module list before GetModuleFullPath.</summary>
        [Fact]
        public void PbMusic_asks_the_module_list_before_GetModuleFullPath()
        {
            string[] lines = File.ReadAllLines(Path.Combine(FindSrc(), "Gameplay", "Pb", "PbMusic.cs"));
            int call = Array.FindIndex(lines, l => l.Contains("GetModuleFullPath(Companion)"));
            Assert.True(call > 0, "PbMusic's GetModuleFullPath call not found");
            Assert.Contains("if (!CompanionLoaded) return null;", lines[call - 1]);
        }

        private static string FindSrc()
        {
            for (DirectoryInfo d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string src = Path.Combine(d.FullName, "CalradiaWorldEngine", "src");
                if (File.Exists(Path.Combine(src, "BattleSettings.cs"))) return src;
            }
            throw new DirectoryNotFoundException("CalradiaWorldEngine/src not found above " + AppContext.BaseDirectory);
        }
    }
}
