// Stand-ins for game-typed mod classes that a few pure files name (RoutineClock reads CampaignTicker.Hour and WorldClock.Now().Dark;
// SiegeOutcome returns SiegeAssault.Result). Only the members those files use, with the same names and namespaces. StubShapeTests
// checks each stand-in against the real declaration in the source, so a renamed or reordered member fails here, not in a game run.
namespace CalradiaWorldEngine
{
    public class CampaignTicker
    {
        /// <summary>The campaign hour the mod reads (LivingWorld.cs: forced test hour, else the campaign's).</summary>
        public static float Hour;
    }
}

namespace CalradiaWorldEngine.Gameplay.World
{
    public static class WorldClock
    {
        public struct Sky
        {
            public bool Dark;
        }

        /// <summary>Tests: the sky's dark flag Now() reports.</summary>
        public static bool StubDark;

        public static Sky Now() => new Sky { Dark = StubDark };
    }
}

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    public sealed class SiegeAssault
    {
        // the same members in the same order as SiegeAssault.cs (StubShapeTests)
        public enum Result { Undecided, AttackersWon, DefendersWon, DefendersPulledBack, AttackersRepulsed }
    }
}
