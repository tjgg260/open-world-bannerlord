using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// The besiegers' works by day (R-133, BRIEF_SIEGE_WORKS: "soldiers you can see building the siege"): how many men work, which job
    /// each does, and which stage of the works and engines a progress figure is at. Game-free, so the rules are tested without the game.
    /// The numbers are SiegeCampVisible's own (the crew of one per 40 besiegers, at most 8; one man in three a woodcutter; the works in
    /// four stages of 12 barricades; an engine's scaffold in four stages), kept here so the engine and its tests read one copy.
    /// </summary>
    public static class SiegeCrew
    {
        /// <summary>The barricades of the works, in all.</summary>
        public const int Works = 12;
        /// <summary>One worker per this many besiegers.</summary>
        public const int MenPerWorker = 40;
        /// <summary>At most this many workers in the camp (a frame guard until the cost per worker is measured in a game run).</summary>
        public const int MaxWorkers = 8;

        /// <summary>What a worker does: digging at the works, or cutting timber in the yard.</summary>
        public enum Job { Digger, Woodcutter }

        /// <summary>The works' stage (0 to 4) at a preparations progress (0 to 1): a quarter of the works per quarter of the preparations.</summary>
        public static int WorksStage(float progress) => Math.Min(4, (int)(progress * 4f + 1e-3f));

        /// <summary>An unfinished engine's scaffold stage (0 to 3) at its construction progress (0 to 1): native's four building stages.</summary>
        public static int EngineStage(float progress) => Math.Max(0, Math.Min(3, (int)(progress * 4f)));

        /// <summary>The barricades to place when the works go from stage <paramref name="fromStage"/> (-1: none yet) to <paramref name="toStage"/>:
        /// the half-open range [From, To) of barricade indices.</summary>
        public static (int From, int To) Barricades(int fromStage, int toStage)
        {
            int from = fromStage < 0 ? 0 : fromStage * Works / 4;
            int to = toStage * Works / 4;
            return (from, Math.Max(from, to));
        }

        /// <summary>How many workers the camp keeps, for <paramref name="men"/> besiegers (never more than <paramref name="max"/>).</summary>
        public static int WorkersWanted(int men, int max = MaxWorkers) => men <= 0 ? 0 : Math.Min(max, men / MenPerWorker);

        /// <summary>The job of worker <paramref name="i"/> (0-based): two diggers, then a woodcutter, and so on.</summary>
        public static Job JobOf(int i) => i % 3 != 2 ? Job.Digger : Job.Woodcutter;

        /// <summary>Whether the men work this moment: not in a fight, in daylight, and while the works or an engine are unfinished.</summary>
        public static bool WorkDay(bool fightRunning, bool daytime, bool worksUnfinished, bool engineUnfinished) =>
            !fightRunning && daytime && (worksUnfinished || engineUnfinished);
    }
}
