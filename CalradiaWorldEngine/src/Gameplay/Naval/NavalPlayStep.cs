using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// play:navalplay: the "navalplay" sequence (NavalPlayTest: steering view, the port's moored ships, boarding with the
    /// party, sailing out, the sea-party mirror) as one step of a play: run, so it shares a game session with the other
    /// naval checks. Its lines go into the run's result; it fails when the boarding or the sailing did not happen.
    /// </summary>
    public static class NavalPlayStep
    {
        public static IEnumerable<float> Run(Mission world, Action<bool, string> check, Action<string> record)
        {
            if (world.GetMissionBehavior<NavalPlayTest>() != null) { check(false, "navalplay already running (mode has navalplay as well)"); yield break; }
            var test = new NavalPlayTest();
            world.AddMissionBehavior(test);
            test.OnBehaviorInitialize();
            float waited = 0f;
            while (!test.Done && waited < 180f) { yield return 1f; waited += 1f; }
            foreach (string line in test.Results) record("  navalplay: " + line);
            check(test.Done, $"the sequence finished ({waited:F0} s)");
            check(test.Results.Any(l => l.StartsWith("steering view:") && !l.Contains("MISSING")), "the ship steering view on the screen");
            check(test.Boarded, "boarded the party's moored ship");
            check(test.SailedMetres > 30f, $"sailed out {test.SailedMetres:F0} m");
            world.RemoveMissionBehavior(test);
        }
    }
}
