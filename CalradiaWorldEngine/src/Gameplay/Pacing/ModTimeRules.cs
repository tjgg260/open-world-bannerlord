using System;

namespace CalradiaWorldEngine.Gameplay.Pacing
{
    /// <summary>
    /// R-163 B1, the time adapter (tools/design/MOD_TIME.md): how other authors' mod timers behave at our real-time pace, with no
    /// game types (xUnit: ModTimeRulesTests). PassTime and RealTimePacing read the game for it.
    /// <para>The rule: our world slows only the clock (RealTimePacing: a campaign day in about 47 minutes of walking), so every mod
    /// timer that counts campaign time keeps its native ratio to travel, wages, sieges and every other mod. Nothing is rescaled
    /// per mod. What a player would otherwise wait for in real time (a mod's "come back in 3 days", a pregnancy, a fortnight's
    /// cure) is met by a moment in the world: sleeping at an inn or resting in camp for one, three or seven nights, which runs the
    /// clock at the map's own fast-forward. The one scale is a cap on a mod raising that fast-forward itself.</para>
    /// </summary>
    public static class ModTimeRules
    {
        /// <summary>The kinds of mod timer the 12-06 code scan found (open_world_fit.tsv, assumption A4).</summary>
        public enum Kind { Unknown, HourlyTick, DailyTick, WeeklyTick, HourSpan, DaySpan, YearSpan, Pregnancy, WaitMenu, TimeMode, SpeedUp }

        /// <summary>What the open world does for a kind: nothing (it follows CampaignTime.Now and keeps its ratio), a scale, or a
        /// moment in the world (a rest of some nights).</summary>
        public enum Treatment { Nothing, Scale, Moment }

        /// <summary>A member name as the scan writes it ("CampaignTime::DaysFromNow", "CampaignEvents::get_HourlyTickEvent",
        /// "B:...PregnancyModel", "H:...PregnancyDurationInDays") to its kind.</summary>
        public static Kind Classify(string api)
        {
            if (string.IsNullOrEmpty(api)) return Kind.Unknown;
            string a = api.Trim();
            if (a.IndexOf("Pregnancy", StringComparison.Ordinal) >= 0) return Kind.Pregnancy;
            if (a.IndexOf("AddWaitGameMenu", StringComparison.Ordinal) >= 0) return Kind.WaitMenu;
            if (a.IndexOf("SpeedUpMultiplier", StringComparison.Ordinal) >= 0) return Kind.SpeedUp;
            if (a.IndexOf("TimeControlMode", StringComparison.Ordinal) >= 0 || a.EndsWith("::SetTimeSpeed", StringComparison.Ordinal)) return Kind.TimeMode;
            if (a.IndexOf("WeeklyTick", StringComparison.Ordinal) >= 0) return Kind.WeeklyTick;
            if (a.IndexOf("DailyTick", StringComparison.Ordinal) >= 0) return Kind.DailyTick;
            if (a.IndexOf("HourlyTick", StringComparison.Ordinal) >= 0) return Kind.HourlyTick;
            if (a.StartsWith("CampaignTime::", StringComparison.Ordinal))
            {
                string m = a.Substring("CampaignTime::".Length);
                if (m.IndexOf("Year", StringComparison.Ordinal) >= 0) return Kind.YearSpan;
                if (m.IndexOf("Day", StringComparison.Ordinal) >= 0 || m.IndexOf("Week", StringComparison.Ordinal) >= 0 || m.IndexOf("Season", StringComparison.Ordinal) >= 0) return Kind.DaySpan;
                if (m.IndexOf("Hour", StringComparison.Ordinal) >= 0 || m.IndexOf("Minute", StringComparison.Ordinal) >= 0) return Kind.HourSpan;
            }
            return Kind.Unknown;
        }

        public static Treatment TreatmentOf(Kind k)
        {
            switch (k)
            {
                case Kind.DaySpan:
                case Kind.YearSpan:
                case Kind.Pregnancy: return Treatment.Moment;
                case Kind.SpeedUp: return Treatment.Scale;
                default: return Treatment.Nothing;
            }
        }

        /// <summary>One line on why, for the doc and the compat report.</summary>
        public static string Why(Kind k)
        {
            switch (k)
            {
                case Kind.HourlyTick: return "fires every campaign hour (about 2 real minutes on foot): same ratio to travel as native";
                case Kind.DailyTick: return "fires every campaign day (about 47 real minutes on foot, 20 s resting): same ratio as native";
                case Kind.WeeklyTick: return "fires every 7 campaign days: same ratio as native; rarely seen unless the player rests";
                case Kind.HourSpan: return "a span of campaign hours: follows CampaignTime.Now";
                case Kind.DaySpan: return "a span of campaign days the player may wait on: met by a rest of some nights";
                case Kind.YearSpan: return "ages and years: only long rests move them in play time";
                case Kind.Pregnancy: return "pregnancy (36 campaign days): met by rests of a week";
                case Kind.WaitMenu: return "a mod's own wait menu: the open world already runs it at the wait's speed";
                case Kind.TimeMode: return "a mod setting the time mode: the world owns the clock (pop-ups hold it, fast-forward only in a wait)";
                case Kind.SpeedUp: return "a mod raising the fast-forward multiplier: held to mod_time_speedup_cap during rests";
                default: return "not a timer kind we know";
            }
        }

        /// <summary>Native's fast-forward multiplier (Campaign.SpeedUpMultiplier's start value).</summary>
        public const float NativeSpeedUp = 4f;

        /// <summary>The time scale a wait runs at: pacing_wait_scale, unless a mod raised the campaign's fast-forward multiplier
        /// above the cap, when the scale is cut so the wait runs no faster than the cap would. cap &lt;= 0: no cap.</summary>
        public static float WaitTimeScale(float waitScale, float speedUp, float cap)
        {
            if (cap <= 0f || speedUp <= cap || speedUp <= 0f) return waitScale;
            return waitScale * (cap / speedUp);
        }

        /// <summary>The hour sleepers wake at (InnRules.WakeAt; CampRest's dawn).</summary>
        public const double DawnHour = 6.0;

        /// <summary>The longest rest offered: a week of nights.</summary>
        public const int MaxNights = 7;

        /// <summary>The rests offered, in nights.</summary>
        public static readonly int[] RestNights = { 1, 3, 7 };

        /// <summary>Campaign hours from this hour of the day to the dawn that ends a rest of so many nights: the next 06:00 for one
        /// night (later than 06:00 now: tomorrow's), and a day more for each night after. Nights are clamped to 1..MaxNights.</summary>
        public static double HoursToDawn(double hourOfDay, int nights)
        {
            double h = hourOfDay % 24.0;
            if (h < 0) h += 24.0;
            double first = h < DawnHour ? DawnHour - h : 24.0 + DawnHour - h;
            int n = Math.Max(1, Math.Min(MaxNights, nights));
            return first + 24.0 * (n - 1);
        }

        /// <summary>A room at a town's inn: 6 denars and one for every 4 men, a night.</summary>
        public static int BedCost(int men, int nights) => Math.Max(1, Math.Min(MaxNights, nights)) * (6 + Math.Max(0, men) / 4);

        /// <summary>The rest is over (the campaign clock in hours).</summary>
        public static bool Due(double nowHours, double untilHours) => nowHours >= untilHours;

        /// <summary>Real minutes a span of campaign days takes in play: walking at the pacing clock (a day in dayMinutes), with a
        /// night's sleep each day (sleepHours of the 24 at the wait's day in waitDaySeconds) when sleeps is true.</summary>
        public static double FeltMinutes(double days, double dayMinutes, double waitDaySeconds, bool sleeps, double sleepHours = 8.0)
        {
            if (days <= 0) return 0;
            if (!sleeps) return days * dayMinutes;
            double awake = (24.0 - sleepHours) / 24.0, asleep = sleepHours / 24.0;
            return days * (awake * dayMinutes + asleep * waitDaySeconds / 60.0);
        }

        /// <summary>Real seconds a rest of so many nights takes at the wait's speed (a day in waitDaySeconds).</summary>
        public static double RestSeconds(double hourOfDay, int nights, double waitDaySeconds) => HoursToDawn(hourOfDay, nights) / 24.0 * waitDaySeconds;

        /// <summary>The eyes-closing blink round falling asleep and waking (ScreenFadeController.BeginFadeOutAndIn).</summary>
        public const float FadeOut = 0.8f, Black = 0.4f, FadeIn = 0.9f;
    }
}
