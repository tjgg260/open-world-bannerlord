using System;
using CalradiaWorldEngine.Gameplay.World;

namespace CalradiaWorldEngine.Gameplay.Routines
{
    /// <summary>The parts of a settlement's day (<see cref="RoutineClock"/>).</summary>
    public enum DayPhase { Night, Dawn, Morning, Afternoon, Evening }

    /// <summary>
    /// The routines' clock (WISHLIST_WORLD F1): the hour, the shared "dark" flag and the part of the day, with events
    /// when they change. One definition of dark for every routine (D1): WorldClock's, the sun below civil twilight --
    /// the same sky the player sees, and the same night CampaignNight gives the campaign rules (night_follows_sun).
    /// The hour is CampaignTicker.Hour, so a test's forced hour moves the routines too.
    ///   Night      dark (after dusk, before dawn)
    ///   Dawn       light, before 08:00
    ///   Morning    08:00-12:00 (the market)
    ///   Afternoon  12:00-18:00
    ///   Evening    18:00 until dark (the taverns fill)
    /// Shift changes at 06:00, 14:00 and 22:00. Ticked by <see cref="RoutineDirector"/> (once a second).
    /// </summary>
    public static class RoutineClock
    {
        public static readonly int[] ShiftHours = { 6, 14, 22 };

        public static float Hour { get; private set; } = -1f;
        public static bool Dark { get; private set; }
        public static DayPhase Phase { get; private set; } = DayPhase.Afternoon;
        public static bool Known { get; private set; }

        /// <summary>The phase changed (old, new): the cast of the visited settlement is redone at Dawn and Night.</summary>
        public static event Action<DayPhase, DayPhase> PhaseChanged;
        /// <summary>A guard shift starts (06, 14 or 22).</summary>
        public static event Action<int> ShiftChange;
        /// <summary>Dark began (true) or ended (false).</summary>
        public static event Action<bool> DarkChanged;

        public static int PhaseChanges { get; private set; }
        public static int Shifts { get; private set; }

        /// <summary>The phase an hour and darkness make (tests call it directly).</summary>
        public static DayPhase PhaseOf(float hour, bool dark)
        {
            if (dark) return DayPhase.Night;
            if (hour < 8f) return DayPhase.Dawn;
            if (hour < 12f) return DayPhase.Morning;
            if (hour < 18f) return DayPhase.Afternoon;
            return DayPhase.Evening;
        }

        /// <summary>Reads the clock; fires the events for whatever changed since the last update.</summary>
        public static void Update()
        {
            float hour = CampaignTicker.Hour;
            bool dark = WorldClock.Now().Dark;
            DayPhase phase = PhaseOf(hour, dark);
            if (!Known)
            {
                Known = true;
                Hour = hour;
                Dark = dark;
                Phase = phase;
                return;
            }
            float was = Hour;
            Hour = hour;
            if (dark != Dark)
            {
                Dark = dark;
                DarkChanged?.Invoke(dark);
            }
            if (phase != Phase)
            {
                DayPhase old = Phase;
                Phase = phase;
                PhaseChanges++;
                PhaseChanged?.Invoke(old, phase);
            }
            foreach (int h in ShiftHours)
            {
                if (Crossed(was, hour, h))
                {
                    Shifts++;
                    ShiftChange?.Invoke(h);
                }
            }
        }

        /// <summary>Whether the clock went from <paramref name="from"/> past <paramref name="mark"/> to
        /// <paramref name="to"/> (forwards, across midnight too; a jump back -- a forced test hour -- crosses nothing).</summary>
        public static bool Crossed(float from, float to, float mark)
        {
            if (from < 0f || to == from) return false;
            float span = to - from;
            if (span < 0f) span += 24f;
            if (span > 12f) return false;
            float d = mark - from;
            if (d <= 0f) d += 24f;
            return d <= span;
        }

        /// <summary>A mission ended: the next one starts from its own clock without firing old changes.</summary>
        public static void Reset()
        {
            Known = false;
            Hour = -1f;
        }
    }
}
