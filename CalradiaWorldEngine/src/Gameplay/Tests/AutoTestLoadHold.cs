using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:load_hold (load_hold; the audit's popin 2 / gap4 3, sev 1): was the world round the start in when the loading screen lifted?
        /// Run on any load, e.g. "livingnew town_V1 1 12 play:load_hold set:load_hold=1" (and =0 for the other arm). The word does nothing to the load:
        /// it reads what the world's load gate (Gameplay/World/WorldLoadGate) noted on the frame the screen was seen gone. FAIL when a streamed unit
        /// within 1 km (Sargot, its tiles, flora cells) or the grass round the player was still arriving then. The far shells and the hold's length
        /// and reason are recorded; spawn-to-screen seconds against the other arm are what the hold adds to a load.
        /// </summary>
        private IEnumerable<float> LoadHold()
        {
            Record($"  load_hold {(BattleSettings.LoadHold ? 1 : 0)} as launched (cap {Logic.LoadHoldRules.Cap(BattleSettings.LoadHoldCapSeconds):F0} s, " +
                   $"{Logic.LoadHoldRules.Budget(BattleSettings.LoadHoldBudgetMs):F0} ms a frame while held)");
            yield return 1f;
            Check(World.WorldLoadGate.DownSeen, "the world's load gate saw the loading screen go");
            Record($"  the screen went {World.WorldLoadGate.DownAfterSpawnSeconds:F1} s into the mission; the gate {(World.WorldLoadGate.Released == null ? "held nothing" : $"held {World.WorldLoadGate.HeldSeconds:F1} s -- {World.WorldLoadGate.Released}")}");
            Record($"  at the screen's going: {World.WorldLoadGate.AtDown ?? "(not seen)"}");
            Check(World.WorldLoadGate.UnitsLeftAtDown == 0,
                  $"everything within {Logic.LoadHoldRules.Radius:F0} m was in when the screen lifted: {World.WorldLoadGate.UnitsLeftAtDown} of {World.WorldLoadGate.UnitsWithinAtDown} units still arriving");
            Check(World.WorldLoadGate.GrassInAtDown, $"the grass round the player was built when the screen lifted: {(World.WorldLoadGate.GrassInAtDown ? "yes" : "no")}");
            Record($"  the far shells had {(World.WorldLoadGate.ShellsInAtDown ? "" : "NOT ")}settled when the screen lifted");
            Check(WorldRunning(), "world running");
        }
    }
}
