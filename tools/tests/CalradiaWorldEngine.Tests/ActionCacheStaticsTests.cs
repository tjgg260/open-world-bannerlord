using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>HOTFIX row 51: no static field of ours is initialised from ActionIndexCache (Create or a native act_* field).
    /// A type initialiser of ours that runs at load (Harmony patching in OnSubModuleLoad can run it) reads -1 for every name,
    /// and reading a native act_* field there runs native ActionIndexCache's own initialiser before the engine has its
    /// actions: every native action stays -1 for the session and characters lie sideways in the bind pose in character
    /// creation and the inventory. Resolve at first use instead (CombatAnims.Late, WildlifeLogic.LateAct).</summary>
    public class ActionCacheStaticsTests
    {
        // A static field declaration (not a method: only whole (...) groups, as in a tuple type, before the name and its '=';
        // not an expression-bodied '=>') whose initialiser, up to its ';' and across lines, names ActionIndexCache.Create( or
        // ActionIndexCache.act_.
        private static readonly Regex StaticInit = new Regex(
            @"^[ \t]*(?:(?:private|public|internal|protected|readonly|new)\s+)*static\s+(?:readonly\s+)?(?:[^=;(){}]|\([^()]*\))*?\s\w+\s*=(?!>)[^;]*?ActionIndexCache\.(?:Create\s*\(|act_)",
            RegexOptions.Multiline);

        [Fact]
        public void No_static_field_is_initialised_from_ActionIndexCache()
        {
            string src = FindSrc();
            var found = new List<string>();
            foreach (string path in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(path);
                foreach (Match m in StaticInit.Matches(text))
                {
                    int line = 1;
                    for (int i = 0; i < m.Index; i++) if (text[i] == '\n') line++;
                    found.Add(path.Substring(src.Length + 1).Replace('\\', '/') + ":" + line + ": " + m.Value.Trim().Split('\n')[0]);
                }
            }
            Assert.True(found.Count == 0, "static ActionIndexCache initialisers (resolve at first use, CombatAnims.Late):\n" + string.Join("\n", found));
        }

        [Theory]
        [InlineData("        private static readonly ActionIndexCache ActKneel = ActionIndexCache.Create(\"act_kneel\");", true)]
        [InlineData("        private static readonly ActionIndexCache[] DeathPoses = { ActionIndexCache.act_wreckage_death_01 };", true)]
        [InlineData("        static readonly (int, ActionIndexCache)[] Tries =\n        {\n            (0, ActionIndexCache.Create(\"a\")),\n        };", true)]
        [InlineData("        private static ActionIndexCache ActKneel => CombatAnims.Late(ref _actKneel, \"act_kneel\");", false)]
        [InlineData("        private static ActionIndexCache[] ReadDeathPoses() => new[] { ActionIndexCache.act_wreckage_death_01 };", false)]
        [InlineData("        private static ActionIndexCache? _actKneel;", false)]
        [InlineData("            ActionIndexCache act = ActionIndexCache.Create(name);", false)]
        public void The_rule_tells_eager_from_lazy(string code, bool eager)
        {
            Assert.Equal(eager, StaticInit.IsMatch(code));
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
