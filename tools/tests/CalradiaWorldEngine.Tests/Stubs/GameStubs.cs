using System;
using System.Collections.Concurrent;
using System.IO;

// Stand-ins for the three mod types the linked sources touch (Log.cs needs TaleWorlds.Library; ModulePaths would point at the
// test's bin folder; AutoTest reads autotest.txt). Same names and namespace, so the mod's files compile here unchanged.
namespace CalradiaWorldEngine
{
    internal static class Log
    {
        /// <summary>Every line logged during the tests (for asserts on what the code reported).</summary>
        public static readonly ConcurrentQueue<string> Lines = new ConcurrentQueue<string>();

        public static void Info(string message, bool onScreen = false) => Lines.Enqueue(message);
    }

    internal static class ModulePaths
    {
        /// <summary>A throwaway module folder for this test process (BattleSettings writes battle_settings.txt here).</summary>
        public static readonly string Own = MakeOwn();
        public static readonly string Data = Own;

        private static string MakeOwn()
        {
            string dir = Path.Combine(Path.GetTempPath(), "cwe_unit_tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    internal static class AutoTest
    {
        public static bool Enabled => false;
        public static string Mode => "";
    }
}
