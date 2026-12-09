using System.Collections.Generic;
using System.IO;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// One result list for the tests that share a run (NativeCeiling's frame stats and AutoTestPair's shots): each line
    /// goes to the log and into autotest_result.txt -- unless the living test owns that file (<see cref="FileOwnedElsewhere"/>),
    /// which then copies <see cref="Lines"/> into its own at the end.
    /// </summary>
    public static class TestResults
    {
        public static readonly List<string> Lines = new List<string>();
        public static bool FileOwnedElsewhere;

        public static void Add(string line)
        {
            Lines.Add(line);
            Log.Info("autotest: " + line);
            if (FileOwnedElsewhere) return;
            ResultFileWriter.Write(Lines);   // autotest_result_writer: off the main thread
        }
    }
}
