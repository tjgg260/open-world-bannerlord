using System;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The rules of the march (R-89; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.12 and 4.13), with no game types, so the offline
    /// tests (tools/tests, MarchRulesTests) run them. Callers: PartyPresence.Gait.cs (march_gait_world: the walk you see) and
    /// MarchPaces.cs (march_paces: walk, quick march, all-out, and what they cost).
    /// <list type="bullet">
    /// <item><b>The gait.</b> Men walk at their kind's gait whatever the host's size. A host the campaign moves slower than
    /// that walks and halts (<see cref="Spell"/>): its head never leads the campaign position and never trails it by more
    /// than <see cref="Leash"/> m, and no halt is shorter than <see cref="MinHalt"/> s.</item>
    /// <item><b>The accordion.</b> A halt closes the ranks up from the head; a start opens them from the head
    /// (<see cref="BackNow"/>).</item>
    /// <item><b>The paces.</b> <see cref="PaceSpeeds"/>, <see cref="Tired"/> (tiredness, stragglers, lame horses, all-out and
    /// exhaustion) and <see cref="Choose"/> (what an AI party does).</item>
    /// </list>
    /// </summary>
    public static class MarchRules
    {
        // ------------------------------------------------------------------ the gait (4.12)

        public enum Kind : byte { Foot, Mounted, Carts, Camels }

        public const float FootGait = 1.3f, HorseGait = 1.7f, CartGait = 1.0f, CamelGait = 1.2f;
        /// <summary>A brisk walk: the most a man does to keep his place before he is counted out of it.</summary>
        public const float BriskWalk = 1.8f;
        /// <summary>The head trails the campaign position by this much at the most (m). Small against the shown tier (350 m)
        /// and a fight's adopt range (200 m).</summary>
        public const float Leash = 50f;
        /// <summary>A halt starts its walk when the head is this far behind: under the leash by what a change of speed between
        /// two updates can add.</summary>
        public const float HaltDepth = 45f;
        /// <summary>A halt lasts at least this many real seconds: a shorter one looks like a stumble.</summary>
        public const float MinHalt = 45f;
        /// <summary>Halt spacing against march spacing (ranks 1.5 m for 2.2 m).</summary>
        public const float HaltSpacing = 1.5f / 2.2f;

        /// <summary>A host with more than a tenth of its men on foot keeps together at the foot's pace; carts set the pace of
        /// a host that has them; a camel caravan its camels'.</summary>
        public static Kind KindOf(int men, int riders, bool carts, bool camels)
        {
            if (carts) return Kind.Carts;
            if (camels) return Kind.Camels;
            if (men <= 0) return Kind.Foot;
            return (men - riders) * 10 > men ? Kind.Foot : Kind.Mounted;
        }

        public static float Gait(Kind k) => k == Kind.Mounted ? HorseGait : k == Kind.Carts ? CartGait : k == Kind.Camels ? CamelGait : FootGait;

        /// <summary>Tobler's hiking function as a share of the walk on the flat (1 on level ground and gentle descents, 0.45 at
        /// the least): grade is rise over run, positive uphill.</summary>
        public static float Tobler(float grade)
        {
            if (float.IsNaN(grade)) return 1f;
            double share = Math.Exp(-3.5 * Math.Abs(grade + 0.05)) / Math.Exp(-3.5 * 0.05);
            return (float)Math.Max(0.45, Math.Min(1.0, share));
        }

        /// <summary>Below this campaign speed (m/s) a host walks and halts; at or above it the men simply walk at the campaign's
        /// speed. Two bounds: a walk within 15 % of the gait is still that gait, and a halt of <see cref="HaltDepth"/> m must
        /// last <see cref="MinHalt"/> s.</summary>
        public static float SpellsBelow(float gait) => Math.Min(gait * 0.85f, HaltDepth / MinHalt);

        /// <summary>A shown party's head against its campaign position. Lead is metres ahead of it along its way: never above
        /// 0 (no ground is known ahead of the campaign position). Moving: at the faster of the two speeds (the walk of a
        /// walk-and-halt host, the jog of a quick march).</summary>
        public struct Spell
        {
            public float Lead;
            public bool Moving;
        }

        /// <summary>0-1 from a party's seed: where in its cycle it starts, so hosts in view do not stop in step.</summary>
        public static float Phase(int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFFFF) / (float)0x1000000;
            }
        }

        public static Spell Start(int seed)
        {
            float phase = Phase(seed);
            return new Spell { Lead = -phase * HaltDepth, Moving = phase >= 0.5f };
        }

        /// <summary>One update of a walk-and-halt host: returns the head's speed over dt. campaign: the campaign's speed for
        /// the party in m/s; gait: what its men walk at here (the kind's gait, less for a climb).</summary>
        public static float StepWalk(ref Spell s, float dt, float campaign, float gait) =>
            Step(ref s, dt, campaign, 0f, gait, HaltDepth, campaign >= SpellsBelow(gait));

        /// <summary>One update of any two-speed march (a halt and a walk; a fast walk and a jog): the head goes at lo until it
        /// is depth m behind the campaign position, then at hi until it is level. steady: no spells, the head keeps the
        /// campaign's speed and closes what gap there is.</summary>
        public static float Step(ref Spell s, float dt, float campaign, float lo, float hi, float depth, bool steady)
        {
            if (dt <= 0f) return 0f;
            campaign = Math.Max(0f, campaign);
            float lead = Math.Min(0f, s.Lead) - campaign * dt;
            float reach = -lead / dt;   // (the speed that brings the head level in this update: the campaign's own, with no gap)
            float v;
            if (steady || campaign <= lo || campaign >= hi)
            {
                v = Math.Min(reach, Math.Max(hi, campaign * 1.25f));
                s.Moving = true;
            }
            else if (s.Moving)
            {
                v = Math.Min(reach, hi);
                if (lead + v * dt >= -0.001f && campaign > 0.01f) s.Moving = false;
            }
            else
            {
                v = Math.Min(reach, lo);
                float after = lead + v * dt;
                if (after <= -depth || (campaign <= 0.01f && after < -0.5f)) s.Moving = true;
            }
            s.Lead = Math.Min(0f, lead + v * dt);
            return v;
        }

        /// <summary>A man's place, metres behind the head, as the column closes up and opens out. back: his place at march
        /// spacing. Head standing: he walks on (his place nears the head at the gait) until he is at halt spacing, so the
        /// front ranks stop first and the tail last. Head walking: his place stays on the ground (it falls back from the head
        /// at the head's speed) until march spacing is back, so the head steps off first and the tail last.</summary>
        public static float BackNow(float backNow, float back, bool headWalking, float headSpeed, float gait, float dt)
        {
            float closed = back * HaltSpacing;
            if (float.IsNaN(backNow) || backNow > back) backNow = back;
            if (backNow < closed) backNow = closed;
            return headWalking ? Math.Min(back, backNow + headSpeed * dt) : Math.Max(closed, backNow - gait * dt);
        }

        /// <summary>A man's own share of the gait, 0.95-1.05, from his seed: a column does not move like a block.</summary>
        public static float Vary(int seed) => 0.95f + 0.1f * Phase(seed * 31 + 7);

        /// <summary>How fast a man in (or near) his place may go. pace: what his place moves at, or the party's walk if it
        /// stands; behind: metres he is behind his place along the way (negative: ahead). In a moving place he keeps station:
        /// a little faster behind it, a little slower ahead, never under 60 % of the pace and never above a brisk walk (or
        /// 25 % over a pace that is itself faster).</summary>
        /// <summary>A foot column's catch-up (m/s): within <see cref="InPlace"/> m of his place the march pace; beyond it the speed rises
        /// evenly from a brisk walk to a jog at <see cref="FullJogAt"/> m, and never past the jog (D169, party_column_even: the step from a
        /// walk to a jog at 8 m, and a free sprint past 40 m, made the column break into runs and bunch up).</summary>
        public const float InPlace = 8f, FullJogAt = 40f, CatchJog = 3.2f;

        public static float FootColumnLimit(float pace, float behind)
        {
            if (behind <= InPlace) return pace;
            float brisk = Math.Max(BriskWalk, pace * 1.25f);
            float jog = Math.Max(brisk, Math.Max(CatchJog, pace * 1.6f));
            if (behind >= FullJogAt) return jog;
            return brisk + (jog - brisk) * (behind - InPlace) / (FullJogAt - InPlace);
        }

        /// <summary>The radius a rider takes as arrived at a place that stands, and the radius within which one who has passed it stays put
        /// (m): a horse cannot turn on the spot to reach a point a few metres behind it, so asking it to makes it circle (D170).</summary>
        public const float RiderHoldRadius = 3.5f, RiderPassedRadius = 10f;

        /// <summary>D170 (party_rider_hold): whether a rider should halt where he is rather than steer for his place:
        /// <paramref name="placeMoves"/> false, and he is within <see cref="RiderHoldRadius"/> of it, or he has passed it
        /// (<paramref name="aheadOfPlace"/> above 0, along the party's heading) and is within <see cref="RiderPassedRadius"/>.
        /// A place that moves is never held: the aim point is ahead of it.</summary>
        public static bool RiderHolds(bool placeMoves, float behind, float aheadOfPlace) =>
            !placeMoves && (behind <= RiderHoldRadius || (aheadOfPlace > 0f && behind <= RiderPassedRadius));

        public static float ManLimit(float pace, float vary, float behind, bool placeMoves)
        {
            if (!placeMoves) return pace * vary;
            float top = Math.Max(BriskWalk, pace * 1.25f);
            return Math.Max(pace * 0.6f, Math.Min(top, pace * vary + 0.12f * behind));
        }

        // ------------------------------------------------------------------ the paces (4.13)

        public enum Pace : byte { Walk, Quick, AllOut }

        public const float FootRun = 4.4f, HorseGallop = 9f;
        /// <summary>Quick march on foot: a fast walk with a jog one minute in five; mounted: walk and trot, half and half.</summary>
        public const float FootFastWalk = 1.8f, FootJog = 2.8f, FootJogShare = 0.2f, HorseTrot = 3.5f, HorseTrotShare = 0.5f;
        public const float CartQuick = 1.2f, CamelQuick = 1.6f;
        /// <summary>Real seconds of one fast-walk-and-jog (walk-and-trot) round as it is shown.</summary>
        public const float FootQuickRound = 100f, HorseQuickRound = 80f;

        /// <summary>What a pace is in m/s for a kind: the two speeds it alternates between, their average (what the campaign
        /// moves the party at, before its burden), and how far the head falls behind in the slower spell.</summary>
        public static void PaceSpeeds(Pace pace, Kind kind, float footRun, float horseGallop, out float lo, out float hi, out float average, out float depth)
        {
            depth = 0f;
            if (pace == Pace.Walk)
            {
                lo = hi = average = Gait(kind);
                return;
            }
            if (kind == Kind.Carts || (kind == Kind.Camels && pace == Pace.AllOut))
            {
                lo = hi = average = kind == Kind.Carts ? CartQuick : CamelQuick;   // (carts cannot keep up; camels never run)
                return;
            }
            if (pace == Pace.AllOut)
            {
                lo = hi = average = kind == Kind.Mounted ? horseGallop : footRun;
                return;
            }
            if (kind == Kind.Camels)
            {
                lo = hi = average = CamelQuick;
                return;
            }
            bool horse = kind == Kind.Mounted;
            lo = horse ? HorseGait : FootFastWalk;
            hi = horse ? HorseTrot : FootJog;
            float share = horse ? HorseTrotShare : FootJogShare;
            average = lo + (hi - lo) * share;
            depth = (average - lo) * (horse ? HorseQuickRound : FootQuickRound) * (1f - share);
        }

        public static float PaceSpeed(Pace pace, Kind kind, float footRun = FootRun, float horseGallop = HorseGallop)
        {
            PaceSpeeds(pace, kind, footRun, horseGallop, out _, out _, out float average, out _);
            return average;
        }

        /// <summary>What everything but a host's size and its riders does to its speed (cargo, wounded, herd, prisoners,
        /// morale, ground, night, roads, weather): native's final speed against native's own size and cavalry terms, 0.4-1.15.
        /// A pace's speed is multiplied by it.</summary>
        public static float Burden(float nativeSpeed, int men, float riderShare, float baseSpeed)
        {
            double size = baseSpeed * Math.Pow(200.0 / (200.0 + Math.Max(0, men)), 0.4) * (1.0 + 0.3 * Math.Max(0f, Math.Min(1f, riderShare)));
            if (size <= 0.0) return 1f;
            return (float)Math.Max(0.4, Math.Min(1.15, nativeSpeed / size));
        }

        /// <summary>The factor on native's speed that makes the party move at metres m/s (never a slowing: a small band the
        /// campaign already moves faster keeps its speed). unitsPerMetre: native speed units for 1 m/s on the walking clock.</summary>
        public static float SpeedFactor(float nativeSpeed, float metres, float unitsPerMetre) =>
            nativeSpeed <= 0f ? 1f : Math.Max(1f, metres * unitsPerMetre / nativeSpeed);

        /// <summary>Game hours in a stretch of real seconds, for a game day of daySeconds real seconds.</summary>
        public static float GameHours(float realSeconds, float daySeconds) => daySeconds <= 0f ? 0f : realSeconds * 24f / daySeconds;

        public const float QuickHoursADay = 6f, QuickFreeHours = 2f, FootAllOutHours = 1.5f, HorseAllOutHours = 1f;
        public const float ExhaustedHours = 1f, BlownHours = 2f, RepeatWithinHours = 6f, SleepHours = 6f;
        public const float StragglerShare = 0.005f, LameShare = 0.005f, LameRepeatShare = 0.02f;
        public const byte CostsFromLevel = 3, AiQuickBelowLevel = 3, WalkOnlyFromLevel = 4, MaxLevel = 6;
        public const float AiQuickAboveMorale = 30f;

        /// <summary>A party's tiredness. All hours are game hours.</summary>
        public struct Tired
        {
            /// <summary>0 fresh; one level an hour of quick march after the second hour of a day.</summary>
            public byte Level;
            /// <summary>Days running with more than two hours of quick march, 2 at the most: the next day's walk is slower.</summary>
            public byte HardDays;
            public float QuickToday, Rest;
            /// <summary>All-out: hours used of this burst; hours left exhausted (men) and blown (horses); hours since the last burst ended.</summary>
            public float AllOut, Exhausted, Blown, SinceAllOut;
            public bool Running;

            public bool Fresh => Level == 0 && HardDays == 0 && QuickToday <= 0f && AllOut <= 0f && Exhausted <= 0f && Blown <= 0f && !Running && SinceAllOut >= RepeatWithinHours;

            public static Tired None => new Tired { SinceAllOut = 99f };
        }

        /// <summary>What an hour cost, as shares: of the men on foot who fall out (wounded: they rejoin as they heal), and of
        /// the mounts gone lame (lost).</summary>
        public struct Costs
        {
            public float Stragglers, Lame;
        }

        /// <summary>One game hour of a party at a pace. moving: it marched this hour. dawn: this hour is the day's first.</summary>
        public static Costs Hour(ref Tired t, Pace pace, bool moving, bool dawn)
        {
            var costs = new Costs();
            if (t.Exhausted > 0f) t.Exhausted = Math.Max(0f, t.Exhausted - 1f);
            if (t.Blown > 0f) t.Blown = Math.Max(0f, t.Blown - 1f);
            if (!t.Running) t.SinceAllOut = Math.Min(99f, t.SinceAllOut + 1f);
            if (pace == Pace.Quick && moving)
            {
                t.QuickToday += 1f;
                t.Rest = 0f;
                if (t.QuickToday > QuickFreeHours && t.Level < MaxLevel) t.Level++;
                if (t.Level >= CostsFromLevel)
                {
                    costs.Stragglers = StragglerShare;
                    costs.Lame = LameShare;
                }
            }
            else if (pace == Pace.AllOut && moving) t.Rest = 0f;
            else
            {
                float before = t.Rest;
                t.Rest = Math.Min(SleepHours, t.Rest + (moving ? 0.5f : 1f));
                if (t.Level > 0 && (int)(t.Rest / 2f) > (int)(before / 2f)) t.Level--;
                if (t.Rest >= SleepHours && before < SleepHours)
                {
                    t.Level = 0;
                    t.HardDays = 0;
                }
                t.AllOut = Math.Max(0f, t.AllOut - 0.5f);
            }
            if (dawn)
            {
                if (t.QuickToday > QuickFreeHours)
                {
                    if (t.HardDays < 2) t.HardDays++;
                    t.Rest = 0f;   // (yesterday's march is paid for by a night's sleep to come, not the one before it)
                }
                t.QuickToday = 0f;
            }
            return costs;
        }

        public static float AllOutHours(Kind kind) => kind == Kind.Mounted ? HorseAllOutHours : FootAllOutHours;

        /// <summary>A stretch of all-out. Returns true when it ends in exhaustion (the party walks from now).
        /// lameRepeat: this burst began within six hours of the last: horses go lame (<see cref="LameRepeatShare"/>).</summary>
        public static bool Run(ref Tired t, float gameHours, Kind kind, out bool lameRepeat)
        {
            lameRepeat = false;
            if (!t.Running)
            {
                t.Running = true;
                lameRepeat = t.SinceAllOut < RepeatWithinHours;
            }
            t.AllOut += Math.Max(0f, gameHours);
            if (t.AllOut < AllOutHours(kind)) return false;
            t.Exhausted = ExhaustedHours;
            t.Blown = BlownHours;
            StopRun(ref t);
            return true;
        }

        /// <summary>The burst is over (caught, got away, exhausted, called off).</summary>
        public static void StopRun(ref Tired t)
        {
            if (!t.Running) return;
            t.Running = false;
            t.SinceAllOut = 0f;
            if (t.Exhausted > 0f) t.AllOut = 0f;
        }

        public static bool IsExhausted(Tired t) => t.Exhausted > 0f;

        /// <summary>The share of its walk a tired party keeps: exhausted 0.7; the day after a hard day 0.85, after two 0.7.</summary>
        public static float WalkFactor(Tired t)
        {
            float f = t.HardDays >= 2 ? 0.7f : t.HardDays == 1 ? 0.85f : 1f;
            return t.Exhausted > 0f ? Math.Min(f, 0.7f) : f;
        }

        /// <summary>Quick march allowed: not exhausted, under the day's six hours; an AI party also only while its tiredness is
        /// under 3 and its morale over 30.</summary>
        public static bool MayQuick(Tired t, float morale, bool ai) =>
            t.Exhausted <= 0f && t.QuickToday < QuickHoursADay && t.Level < (ai ? AiQuickBelowLevel : MaxLevel) && (!ai || morale > AiQuickAboveMorale);

        public static bool MayAllOut(Tired t, Kind kind) =>
            t.Exhausted <= 0f && t.Level < WalkOnlyFromLevel && (kind == Kind.Foot || kind == Kind.Mounted);

        public enum Who : byte { Lord, Bandit, Caravan, Villager, Other }

        /// <summary>What an AI party is about (MarchPaces reads it from native's own behaviour; nothing here decides whom to
        /// chase or flee).</summary>
        public struct Situation
        {
            /// <summary>After a party that is moving away; running from a stronger one.</summary>
            public bool Chasing, Fleeing;
            /// <summary>The other party is within the pursuit radius (4.5 joining radii).</summary>
            public bool InReach;
            /// <summary>On its way to a besieged friendly settlement; late for its army's muster; racing an enemy army to a crossing.</summary>
            public bool Relieving, LateForMuster, RacingToCrossing;
            public bool Day;
        }

        /// <summary>The AI's pace table (4.13). Exhaustion and tiredness 4 override everything.</summary>
        public static Pace Choose(Situation s, Tired t, float morale, Kind kind, Who who)
        {
            if (t.Exhausted > 0f || t.Level >= WalkOnlyFromLevel) return Pace.Walk;
            bool quick = MayQuick(t, morale, true);
            bool allOut = MayAllOut(t, kind) && who != Who.Caravan;
            if (s.Fleeing)
            {
                if (s.InReach && allOut) return Pace.AllOut;
                return quick ? Pace.Quick : Pace.Walk;
            }
            if (s.Chasing)
            {
                if (s.InReach && allOut) return Pace.AllOut;   // (bandits too: springing on their prey)
                if (who == Who.Bandit || who == Who.Caravan || who == Who.Villager) return Pace.Walk;
                return quick ? Pace.Quick : Pace.Walk;
            }
            if (who == Who.Lord && quick && ((s.Relieving && s.Day) || s.LateForMuster || s.RacingToCrossing)) return Pace.Quick;
            return Pace.Walk;
        }

        /// <summary>The player's key: walk, quick, all-out, walk; a pace the party cannot hold is passed over.</summary>
        public static Pace NextPlayerPace(Pace now, Tired t, Kind kind)
        {
            if (now == Pace.Walk) return MayQuick(t, 100f, false) ? Pace.Quick : MayAllOut(t, kind) ? Pace.AllOut : Pace.Walk;
            if (now == Pace.Quick) return MayAllOut(t, kind) ? Pace.AllOut : Pace.Walk;
            return Pace.Walk;
        }

        /// <summary>PartyBurden with paces: the share of his own speed the party leaves the player. At a walk as it was; at
        /// quick march lifted by the quick pace over the walk, never above 1; all-out none taken.</summary>
        public static float BurdenAtPace(float walkFactor, Pace pace, Kind kind)
        {
            if (pace == Pace.AllOut) return 1f;
            if (pace == Pace.Walk) return walkFactor;
            return Math.Min(1f, walkFactor * PaceSpeed(Pace.Quick, kind) / Gait(kind));
        }

        /// <summary>How many of n a share takes this hour: its whole part, and one more with the chance of its fraction
        /// (roll: 0-1).</summary>
        public static int Take(float share, int n, double roll)
        {
            if (share <= 0f || n <= 0) return 0;
            double expected = (double)share * n;
            int whole = (int)Math.Floor(expected);
            return Math.Min(n, whole + (roll < expected - whole ? 1 : 0));
        }

        // ------------------------------------------------------------------ the save

        /// <summary>A party's pace and tiredness as one short string (the save's value for its id).</summary>
        public static string Pack(Pace pace, Tired t)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            return string.Join(",", ((int)pace).ToString(c), t.Level.ToString(c), t.HardDays.ToString(c), t.QuickToday.ToString("0.##", c), t.Rest.ToString("0.##", c),
                t.AllOut.ToString("0.###", c), t.Exhausted.ToString("0.##", c), t.Blown.ToString("0.##", c), t.SinceAllOut.ToString("0.##", c), t.Running ? "1" : "0");
        }

        public static bool Unpack(string text, out Pace pace, out Tired t)
        {
            pace = Pace.Walk;
            t = Tired.None;
            if (string.IsNullOrEmpty(text)) return false;
            string[] p = text.Split(',');
            if (p.Length != 10) return false;
            CultureInfo c = CultureInfo.InvariantCulture;
            const NumberStyles n = NumberStyles.Float;
            if (!int.TryParse(p[0], NumberStyles.Integer, c, out int pc) || pc < 0 || pc > 2) return false;
            if (!byte.TryParse(p[1], NumberStyles.Integer, c, out t.Level) || !byte.TryParse(p[2], NumberStyles.Integer, c, out t.HardDays)) return false;
            if (!float.TryParse(p[3], n, c, out t.QuickToday) || !float.TryParse(p[4], n, c, out t.Rest) || !float.TryParse(p[5], n, c, out t.AllOut) ||
                !float.TryParse(p[6], n, c, out t.Exhausted) || !float.TryParse(p[7], n, c, out t.Blown) || !float.TryParse(p[8], n, c, out t.SinceAllOut)) return false;
            t.Level = Math.Min(t.Level, MaxLevel);
            t.HardDays = Math.Min(t.HardDays, (byte)2);
            t.Running = p[9] == "1";
            pace = (Pace)pc;
            return true;
        }
    }
}
