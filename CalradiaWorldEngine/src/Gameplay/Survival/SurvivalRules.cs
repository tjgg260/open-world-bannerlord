using System;

namespace CalradiaWorldEngine.Gameplay.Survival
{
    /// <summary>
    /// The march's toll (Survival's hourly and daily rules, moved here unchanged so tools/tests can check them without the game). Fatigue 0..100: a march fills it in 14 h, half again faster in the dark or without water, 30 %
    /// in mud; a rest takes 12.5 an hour off, standing 4. A message when it climbs into a new quarter. Horses: a grain a day
    /// for each six; short days count up to 3 and back down a day at a time. Foragers: a share per 25 men (at least one), by
    /// season, ground and the Foragers perk. What it costs: up to 25 % speed from fatigue and 5 % a day short of fodder, and up
    /// to 10 morale.
    /// </summary>
    public static class SurvivalRules
    {
        public const float MarchHoursToFull = 14f, RestPerHour = 12.5f, IdlePerHour = 4f;
        public const int HorsesPerGrain = 6, MaxFodderDaysShort = 3;

        /// <summary>Fatigue gained an hour of march.</summary>
        public static float MarchRate(bool dark, bool mud, bool thirsty)
        {
            float rate = 100f / MarchHoursToFull;
            if (dark) rate *= 1.5f;
            if (mud) rate *= 1.3f;
            if (thirsty) rate *= 1.5f;
            return rate;
        }

        /// <summary>Fatigue after <paramref name="hours"/> of march (at <paramref name="marchRate"/>), rest or standing, before the
        /// 0..100 clamp (Survival.Hour clamps after the camp's foraging, which adds its own 3).</summary>
        public static float Step(float fatigue, bool moving, bool resting, float marchRate, float hours)
        {
            if (moving) fatigue += marchRate * hours;
            else if (resting) fatigue -= RestPerHour * hours;
            else fatigue -= IdlePerHour * hours;
            return fatigue;
        }

        /// <summary>Whether the men get the "your men are ..." message: fatigue rose into a new quarter.</summary>
        public static bool WarnOnRise(float before, float after) => (int)(before / 25f) != (int)(after / 25f) && after > before;

        public static string Word(float f) => f < 25f ? "fresh" : f < 50f ? "tiring" : f < 75f ? "tired" : "exhausted";

        /// <summary>Grain a day for this many mounts.</summary>
        public static int GrainNeeded(int mounts) => (mounts + HorsesPerGrain - 1) / HorsesPerGrain;

        /// <summary>Days short of fodder after a day fed (or not).</summary>
        public static int FodderDaysAfter(int daysShort, bool fed) =>
            !fed ? Math.Min(MaxFodderDaysShort, daysShort + 1) : daysShort > 0 ? daysShort - 1 : daysShort;

        /// <summary>The foragers' haul: a share per 25 men (at least 1) by season (winter 0.3, autumn 1.2), ground (forest 1.2,
        /// desert 0.3, snow 0.4) and the Foragers perk (1.5).</summary>
        public static int ForageFood(int men, bool winter, bool autumn, bool forest, bool desert, bool snow, bool foragersPerk)
        {
            float season = winter ? 0.3f : autumn ? 1.2f : 1f;
            float land = forest ? 1.2f : desert ? 0.3f : snow ? 0.4f : 1f;
            float perk = foragersPerk ? 1.5f : 1f;
            return (int)Math.Round(Math.Max(1f, men / 25f) * season * land * perk);
        }

        /// <summary>The campaign speed factor fatigue and hunger take off the main party (0..0.4).</summary>
        public static float SpeedPenalty(float fatigue, int fodderDaysShort) => 0.25f * fatigue / 100f + 0.05f * fodderDaysShort;

        /// <summary>Morale lost to fatigue (0..10).</summary>
        public static float MoralePenalty(float fatigue) => 10f * fatigue / 100f;
    }
}
