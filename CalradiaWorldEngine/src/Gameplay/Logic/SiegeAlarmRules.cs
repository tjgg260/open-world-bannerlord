using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-146 Phase 1, the alarm (switch siege_alarm), game-free (tests: SiegeAlarmRulesTests). A town or castle sees a hostile
    /// party from its walls, or hears of it from one of its own parties, and weighs it against its garrison:
    /// <list type="bullet">
    /// <item><b>Alarm</b> (a host worth shutting the gates for): the bell, the field hands run for the gate, the gates shut a
    /// little after (behind the last of them), men on the walls.</item>
    /// <item><b>Watch</b> (a small band): men on the walls only.</item>
    /// <item>It stands down <see cref="StandDownHours"/> game hours after the last threat went out of sight; the gates open by
    /// day only (the curfew's at night).</item>
    /// </list>
    /// A campaign siege is the siege's own (CampaignSiegeSync / SiegeTransition): the alarm lets go of the gates and stands down.
    /// </summary>
    public static class SiegeAlarmRules
    {
        /// <summary>How far the walls see a host: by day, at night (metres).</summary>
        public const float DaySight = 2500f, NightSight = 800f;
        /// <summary>Once alarmed, a threat is kept in mind out to this many times the sight (hysteresis).</summary>
        public const float HoldFactor = 1.3f;
        /// <summary>A party of the settlement's own realm within this of it reports what it sees (metres).</summary>
        public const float ScoutReach = 6000f;
        /// <summary>A host this big, or this share of the garrison's strength, is an alarm.</summary>
        public const int ThreatMen = 60;
        public const float ThreatShare = 0.5f;
        /// <summary>Bandits under this many only set the watch; any band of this many or more sets it.</summary>
        public const int BanditAlarmMen = 40, WatchMen = 10;
        /// <summary>Game hours with no threat before the alarm or the watch stands down.</summary>
        public const float StandDownHours = 2f;
        /// <summary>Real seconds: the gates never swing twice within this; the gates wait this long after the bell for the field
        /// hands (or less, once none is still out).</summary>
        public const float GateCooldown = 30f, GateGrace = 45f;
        /// <summary>The bell: strokes, seconds apart.</summary>
        public const int BellStrokes = 3;
        public const float BellEvery = 7f;

        public enum Level { None, Watch, Alarm }
        public enum State { Calm, Watch, Alarm, Besieged }

        /// <summary>How far the walls see: night or day, a little further from a height over the land round it (+20 % per
        /// 50 m, at most +60 %).</summary>
        public static float Sight(bool night, float heightOverLand)
        {
            float bonus = Math.Min(0.6f, 0.2f * Math.Max(0f, heightOverLand) / 50f);
            return (night ? NightSight : DaySight) * (1f + bonus);
        }

        /// <summary>Whether the walls see a party this far off (a threat already in mind is kept out to <see cref="HoldFactor"/>).</summary>
        public static bool Sees(float distance, float sight, bool alreadyAlarmed) =>
            distance >= 0f && distance <= sight * (alreadyAlarmed ? HoldFactor : 1f);

        /// <summary>Whether one of the settlement's own parties reports the party: it is within <see cref="ScoutReach"/> of
        /// the settlement and sees the party by day's sight.</summary>
        public static bool Reported(float friendToSettlement, float friendToThreat, bool night) =>
            friendToSettlement >= 0f && friendToSettlement <= ScoutReach && friendToThreat >= 0f && friendToThreat <= Sight(night, 0f);

        /// <summary>Whether a party outranks the threat the town names so far: a worse level, or of the same level the bigger
        /// host (vc16 20261202_164253: 40 deserters were named over a lord's 119 because they came first in the party list).</summary>
        public static bool Outranks(Level lvl, int men, Level worst, int worstMen) =>
            lvl != Level.None && (lvl > worst || (lvl == worst && men > worstMen));

        /// <summary>A stand-down: the alarm over (to the watch while a band or ships stay in sight, or to calm), or the watch
        /// over (vc16: Sargot went from the alarm to the watch, ships still off its coast, and the word counted no stand-down).</summary>
        public static bool StoodDown(State was, State now) =>
            (was == State.Alarm && (now == State.Watch || now == State.Calm)) || (was == State.Watch && now == State.Calm);

        /// <summary>What a seen hostile party means to the settlement. A host still at sea (<paramref name="atSea"/>) is a watch
        /// at most: men on the walls, gates open, until it lands (vc16 run 20261202_143732: corsairs off Sargot's coast kept
        /// it shut for 22 minutes).</summary>
        public static Level Weigh(int men, float strength, float garrisonStrength, bool bandit, bool atSea = false)
        {
            if (men < WatchMen) return Level.None;
            if (atSea) return Level.Watch;
            if (bandit) return men >= BanditAlarmMen ? Level.Alarm : Level.Watch;
            bool big = men >= ThreatMen || (garrisonStrength > 0f ? strength >= ThreatShare * garrisonStrength : true);
            return big ? Level.Alarm : Level.Watch;
        }

        /// <summary>The worse of two.</summary>
        public static Level Max(Level a, Level b) => a >= b ? a : b;

        /// <summary>One settlement's alarm over time.</summary>
        public sealed class Track
        {
            public State State = State.Calm;
            /// <summary>Game hours when the last threat went (-1 while one is in sight).</summary>
            public double ClearSince = -1;
            /// <summary>Real seconds: the alarm began; the gates last swung.</summary>
            public float AlarmAt = -1e9f, GatesAt = -1e9f;
            /// <summary>The gates are shut by the alarm (only these are opened by it again).</summary>
            public bool GatesShut;
            /// <summary>Bell strokes still to ring this alarm, and when the next is.</summary>
            public int BellLeft;
            public float BellNext;
            public int Alarms;
        }

        /// <summary>What the world should do now.</summary>
        public struct Wants
        {
            public bool Bell;          // ring a stroke now
            public bool ShutGates;     // swing the gates shut now
            public bool OpenGates;     // swing the gates open now
            public bool Walls;         // men on the walls
            public bool HandsIn;       // field hands make for the gate
            public bool Changed;       // the state changed this step
        }

        /// <summary>One step. <paramref name="seen"/>: the worst level in sight or reported now; <paramref name="handsOut"/>: field
        /// hands still making for the gate; <paramref name="hasGates"/>: whether the settlement has gates to swing.</summary>
        public static Wants Step(Track t, Level seen, double gameHours, float realNow, bool night, bool besieged, bool handsOut, bool hasGates)
        {
            var w = new Wants();
            State was = t.State;
            if (besieged)
            {
                // The siege's: it shuts and opens the gates itself; the alarm only forgets its own hold.
                t.State = State.Besieged;
                t.GatesShut = false;
                t.BellLeft = 0;
                t.ClearSince = -1;
                w.Changed = was != t.State;
                return w;
            }
            if (t.State == State.Besieged) { t.State = State.Calm; t.ClearSince = -1; }

            if (seen == Level.Alarm)
            {
                t.ClearSince = -1;
                if (t.State != State.Alarm)
                {
                    t.State = State.Alarm;
                    t.AlarmAt = realNow;
                    t.BellLeft = BellStrokes;
                    t.BellNext = realNow;
                    t.Alarms++;
                }
            }
            else if (seen == Level.Watch && t.State == State.Calm)
            {
                t.State = State.Watch;
                t.ClearSince = -1;
            }
            else if (t.State == State.Alarm || t.State == State.Watch)
            {
                // Under the state's level now: the clock to standing down runs (a watch under an alarm keeps the clock too).
                if (seen == Level.Watch && t.State == State.Watch) t.ClearSince = -1;
                else
                {
                    if (t.ClearSince < 0) t.ClearSince = gameHours;
                    if (gameHours - t.ClearSince >= StandDownHours)
                    {
                        t.State = seen == Level.Watch ? State.Watch : State.Calm;
                        t.ClearSince = seen == Level.Watch ? -1 : t.ClearSince;
                        t.BellLeft = 0;
                    }
                }
            }

            if (t.BellLeft > 0 && realNow >= t.BellNext)
            {
                w.Bell = true;
                t.BellLeft--;
                t.BellNext = realNow + BellEvery;
            }

            bool alarm = t.State == State.Alarm;
            w.Walls = alarm || t.State == State.Watch;
            w.HandsIn = alarm;
            if (hasGates)
            {
                bool cooled = realNow - t.GatesAt >= GateCooldown;
                // Shut once the field hands are in or the grace is up; once shut by the alarm, they stay shut through the
                // night (the curfew would have them shut) and open by day after the stand-down.
                bool wantShut = alarm ? (!handsOut || realNow - t.AlarmAt >= GateGrace) || t.GatesShut : t.GatesShut && night;
                if (wantShut && !t.GatesShut && cooled) { w.ShutGates = true; t.GatesShut = true; t.GatesAt = realNow; }
                else if (!wantShut && t.GatesShut && cooled) { w.OpenGates = true; t.GatesShut = false; t.GatesAt = realNow; }
            }
            w.Changed = was != t.State;
            return w;
        }
    }
}
