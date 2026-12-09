using System;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The War Sails world gate's rule (NavalWorld.Resolve), with no game types so tools/tests can hold it
    /// (NavalGateRulesTests). War Sails ships come into the open world when:
    /// <list type="number">
    /// <item>the NavalDLC module is loaded, and</item>
    /// <item>the world is a War Sails world (its scene name starts with cwe_naval), and</item>
    /// <item>naval_world is on (the shipping profile, 1 since the user's "Ships on", 2026-11-15; a player's off line is
    /// naval_world=0). Until then the gate was an empty naval_world.txt in the module folder, which is no longer read.</item>
    /// </list>
    /// With naval_world=0 only a test opens it, as before: a sail_* word or one of <see cref="TestFileWords"/> through
    /// <see cref="TestGateFile"/> in a module copy (never in the live module, never by the word alone), or one of the older
    /// naval words (naval*, play:...embark / portage / rivership...).
    /// </summary>
    internal static class NavalGateRules
    {
        /// <summary>The file that opens the gate for a run of the sail_* test words: in a module copy's folder for that run
        /// only (run_autotest -RunFiles "sail_gate.txt=1", which removes it when the run ends).</summary>
        internal const string TestGateFile = "sail_gate.txt";

        /// <summary>The live module's folder name: the sail_* words never open the gate there.</summary>
        internal const string LiveModule = "CalradiaWorldEngine";

        /// <summary>The older test words with no other way in: "naval*" and "embark" never matched "play:setsail" and these.</summary>
        internal static readonly string[] TestFileWords = { "setsail", "ferry", "blockade", "navalplay" };

        /// <summary>Whether the gate is open, and how (<paramref name="how"/>, the tests' first line).</summary>
        /// <param name="navalLoaded">The NavalDLC module is loaded.</param>
        /// <param name="scene">The open world's scene name; asked only when War Sails is loaded.</param>
        /// <param name="profileOn">naval_world.</param>
        /// <param name="autoTest">An autotest run.</param>
        /// <param name="args">The autotest's words (read only in an autotest run).</param>
        /// <param name="moduleFolder">The module's own folder name.</param>
        /// <param name="testFileThere">Whether <see cref="TestGateFile"/> is in that folder; asked only for a sail_* word.</param>
        internal static bool Decide(bool navalLoaded, Func<string> scene, bool profileOn, bool autoTest, Func<string[]> args,
                                    string moduleFolder, Func<bool> testFileThere, out string how)
        {
            how = "War Sails not loaded";
            if (!navalLoaded) return false;
            how = "not a War Sails world";
            string name = scene?.Invoke();
            if (name == null || !name.StartsWith("cwe_naval", StringComparison.Ordinal)) return false;
            how = "the profile (naval_world=1)";
            if (profileOn) return true;
            how = "shut (naval_world=0)";
            if (!autoTest) return false;
            string[] words = args?.Invoke() ?? new string[0];
            if (words.Any(a => a != null && a.StartsWith("play:", StringComparison.Ordinal) &&
                               a.Substring(5).Split(',').Any(f => f.StartsWith("sail_", StringComparison.Ordinal) || TestFileWords.Contains(f))))
            {
                // A word that goes through the file (never the word alone: "sail_embark" must not pass the old "embark" rule below), and a module copy.
                bool copy = !string.Equals(moduleFolder, LiveModule, StringComparison.OrdinalIgnoreCase);
                bool file = copy && (testFileThere?.Invoke() ?? false);
                how = copy && file ? TestGateFile + " in " + moduleFolder : !copy ? "shut: the sail_* words do not open it in the live module" : "shut: no " + TestGateFile + " in this module copy";
                return copy && file;
            }
            // navalspike, navalspawn, play:navalbattle / embark / portage / riverships, play:rivership (RiverShipShot) ...
            bool word = words.Any(a => a != null && (a.StartsWith("naval", StringComparison.Ordinal) || a.Contains("navalbattle") ||
                                                      a.Contains("play:") && (a.Contains("embark") || a.Contains("portage") || a.Contains("rivership"))));
            if (word) how = "a naval test word";
            return word;
        }
    }
}
