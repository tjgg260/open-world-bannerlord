using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Compat
{
    /// <summary>CalradiaWorldEngine.Compat: loads before other authors' mods and, for the DLLs on <see cref="Allowlist"/>
    /// only, hands the game a 1.5.7 rewrite instead of the original (relay GO 12-06). How: a Harmony prefix on
    /// <c>AssemblyLoader.LoadFrom</c>, which <c>Module.LoadSubModules</c> calls for every module DLL in load order; this
    /// module's SubModule is constructed during that loop, so every later module goes through it. The original files are
    /// never written. Anything that fails loads the original and logs one line; start-up never stops here.
    /// <para>Off switch for players: <c>compat_rewriter=0</c> in a CalradiaWorldEngine module's battle_settings.txt, or
    /// untick this module in the launcher. Not in a release package until each listed mod's licence is checked
    /// (tools/design/MOD_AUDIT.md §9, release gate).</para></summary>
    public class CompatSubModule : MBSubModuleBase
    {
        private const string Tag = "[CWE compat] ";
        private static bool _installed;
        [ThreadStatic] private static bool _busy;
        private static readonly List<string> SearchDirs = new List<string>();
        private static string _shimAssembly;

        public CompatSubModule()
        {
            if (_installed) return;
            _installed = true;
            try
            {
                if (SwitchedOff()) { Print("compat_rewriter=0: stands down; every mod loads as it is"); return; }
                Install();
            }
            catch (Exception e) { Print($"not installed ({e.GetType().Name}: {e.Message}); every mod loads as it is"); }
        }

        private static void Install()
        {
            string harmonyBin = Path.GetDirectoryName(typeof(Harmony).Assembly.Location);
            // Mono.Cecil comes from the Bannerlord.Harmony module (same 0.11.6 the rewriter is built against)
            if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Mono.Cecil"))
                Assembly.LoadFrom(Path.Combine(harmonyBin, "Mono.Cecil.dll"));
            _shimAssembly = typeof(Shims).Assembly.Location;
            string root = Path.GetFullPath(Path.Combine(BasePath.Name, "Modules"));
            SearchDirs.Add(Path.GetDirectoryName(typeof(TaleWorlds.MountAndBlade.Module).Assembly.Location));   // the game's bin
            SearchDirs.Add(harmonyBin);
            foreach (string m in new[] { "Native", "SandBox", "SandBoxCore", "StoryMode", "CustomBattle", "NavalDLC", "Bannerlord.ButterLib", "Bannerlord.UIExtenderEx", "Bannerlord.MBOptionScreen" })
                SearchDirs.Add(Path.Combine(root, m, "bin", "Win64_Shipping_Client"));

            MethodInfo loadFrom = typeof(AssemblyLoader).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(m => m.Name == "LoadFrom" && m.GetParameters().Length == 3 && m.GetParameters()[0].ParameterType == typeof(string));
            new Harmony("cwe.compat157").Patch(loadFrom, prefix: new HarmonyMethod(typeof(CompatSubModule), nameof(LoadFromPrefix)));
            Print($"installed; {Allowlist.Targets.Count} listed DLL(s): " + string.Join(", ", Allowlist.Targets.Select(t => t.DllName)));
        }

        /// <summary>Swaps the path for the rewrite when the file is listed (name and hash). Never throws.</summary>
        public static void LoadFromPrefix(ref string assemblyFile)
        {
            if (_busy || string.IsNullOrEmpty(assemblyFile)) return;
            _busy = true;
            try
            {
                string original = Path.GetFullPath(assemblyFile);
                RewriteCache.Decision d = RewriteCache.Resolve(original, Allowlist.Targets, t =>
                {
                    byte[] bytes = RewriteEngine.Rewrite(original, t, _shimAssembly, SearchDirs, out RewriteEngine.Report r);
                    Print($"{t.Module}: {r}");
                    return bytes;
                });
                if (d.Log != null) Print(d.Log);
                assemblyFile = d.Load;
            }
            catch (Exception e) { Print($"{assemblyFile}: {e.GetType().Name}: {e.Message}; the original loads"); }
            finally { _busy = false; }
        }

        /// <summary>The player's off line, read without the main module (which loads last): compat_rewriter=0 in any
        /// Modules/CalradiaWorldEngine*/battle_settings.txt.</summary>
        private static bool SwitchedOff()
        {
            try
            {
                string root = Path.GetFullPath(Path.Combine(BasePath.Name, "Modules"));
                foreach (string dir in Directory.GetDirectories(root, "CalradiaWorldEngine*"))
                {
                    string f = Path.Combine(dir, "battle_settings.txt");
                    if (!File.Exists(f)) continue;
                    foreach (string line in File.ReadAllLines(f))
                    {
                        string l = line.Trim();
                        if (l.StartsWith("compat_rewriter", StringComparison.Ordinal) && l.Replace(" ", "") == "compat_rewriter=0") return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void Print(string s) => Debug.Print(Tag + s);
    }
}
