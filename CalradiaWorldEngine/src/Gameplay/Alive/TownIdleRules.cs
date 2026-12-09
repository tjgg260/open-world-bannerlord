using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>Who a townsperson is, for the idles they may play.</summary>
    public enum IdleRole { None, Townsman, Townswoman, Guard, Beggar, TavernGoer }

    /// <summary>The part of the day.</summary>
    public enum IdleHour { Dawn, Day, Evening, Night }

    /// <summary>What an idle needs round it: one person alone, two facing each other, a seat on the ground, a crowd's cheer, the
    /// tavern's one dancer.</summary>
    public enum IdleKind { Solo, Pair, Floor, Cheer, Dance }

    /// <summary>One action held for a time. Seconds below 0: the clip's own length (a sit-down or a stand-up played once).</summary>
    public readonly struct IdleStep
    {
        public readonly string Action;
        public readonly float Seconds;
        public IdleStep(string action, float seconds) { Action = action; Seconds = seconds; }
        public bool ClipLength => Seconds < 0f;
        public override string ToString() => $"{Action} {(ClipLength ? "clip" : Seconds.ToString("F0") + " s")}";
    }

    /// <summary>A chosen idle: the steps of the one who plays it, and of the partner for a pair (else empty).</summary>
    public sealed class IdlePlan
    {
        public string Name;
        public IdleKind Kind;
        public readonly List<IdleStep> Steps = new List<IdleStep>();
        public readonly List<IdleStep> PartnerSteps = new List<IdleStep>();

        /// <summary>The plan's held seconds (clip-length steps count as ClipGuess each).</summary>
        public float Seconds
        {
            get
            {
                float t = 0f;
                foreach (IdleStep s in Steps) t += s.ClipLength ? TownIdleRules.ClipGuess : s.Seconds;
                return t;
            }
        }
    }

    /// <summary>
    /// The town's idles by person, place and hour (town_idles, R-94; the clips Persistent Bannerlord's animation menu maps, with their
    /// permission, native clips only: tools/design/TOWN_IDLES.md). Pure rules, no game types: TownIdles.cs plays them on the
    /// visit's people who stand about with nothing to do; xUnit (TownIdleRulesTests) checks them.
    /// </summary>
    public static class TownIdleRules
    {
        /// <summary>At most this many people posed at once, within Radius metres of the player (a pose nobody sees costs for nothing).</summary>
        public const int MaxPosed = 8;
        public const float Radius = 45f;
        /// <summary>Stood still this long, on no point, before an idle may begin.</summary>
        public const float StillSeconds = 3f;
        /// <summary>After an idle, this long before the same person has another.</summary>
        public const float Cooldown = 20f;
        /// <summary>A partner for a pair stands within this of the one who begins it.</summary>
        public const float PairMetres = 3f;
        /// <summary>A tavern's dance needs this many standing patrons within DanceMetres of the dancer.</summary>
        public const int DanceCrowd = 3;
        public const float DanceMetres = 7f;
        /// <summary>A sit-down or stand-up clip's length when the game cannot say (seconds).</summary>
        public const float ClipGuess = 2.5f;

        // Native action sets whose people are at work, carry things in their arms, or are posed by their own scenes: never idled.
        private static readonly string[] Busy =
        {
            "seller", "merchant", "weaponsmith", "artisan", "tavern_keeper", "barmaid", "musician", "dancer", "preacher",
            "facegen", "poses", "_map", "carry", "with_staff", "child", "lord", "notary", "ruralnotable", "gangleader",
            "villain", "worker",
        };

        /// <summary>The role from the person's native action set (LocationCharacter.ActionSetCode) and location id.</summary>
        public static IdleRole RoleOf(string actionSet, string location, bool female)
        {
            if (string.IsNullOrEmpty(actionSet)) return IdleRole.None;
            string s = actionSet.ToLowerInvariant();
            if (s.Contains("bodyguard")) return IdleRole.Guard;   // (before "gangleader")
            foreach (string b in Busy) if (s.Contains(b)) return IdleRole.None;
            if (s.Contains("guard")) return IdleRole.Guard;
            if (s.Contains("beggar")) return IdleRole.Beggar;
            if (s.Contains("in_tavern") || s.Contains("in_aserai_tavern")) return IdleRole.TavernGoer;
            // (A plain as_human_warrior -- a soldier, a companion -- has no talk clips: native gives them from as_human_hideout_bandit on.)
            if (s.Contains("villager")) return location == "tavern" ? IdleRole.TavernGoer : female ? IdleRole.Townswoman : IdleRole.Townsman;
            return IdleRole.None;
        }

        /// <summary>Dawn 5-8, day 8-17, evening 17-22, night 22-5 (the campaign's hour of the day, 0-24).</summary>
        public static IdleHour HourOf(float hour)
        {
            hour = ((hour % 24f) + 24f) % 24f;
            if (hour >= 5f && hour < 8f) return IdleHour.Dawn;
            if (hour >= 8f && hour < 17f) return IdleHour.Day;
            if (hour >= 17f && hour < 22f) return IdleHour.Evening;
            return IdleHour.Night;
        }

        /// <summary>Whether someone may begin an idle now (the game side fills in the facts).</summary>
        public static bool Eligible(IdleRole role, float stillFor, bool onPoint, bool mounted, bool actionNone, bool scripted, float metresToPlayer, float sinceLast, int posedNow) =>
            role != IdleRole.None && !onPoint && !mounted && actionNone && !scripted && stillFor >= StillSeconds &&
            metresToPlayer <= Radius && sinceLast >= Cooldown && posedNow < MaxPosed;

        /// <summary>Why someone was not idled (the first fact that refused him), or null when he may be: the test word tallies these
        /// so a quiet leg says what kept people out (run 20261130_223601: 1 begun in 90 s at 10:00, cause unknown).</summary>
        public static string WhyNot(IdleRole role, float stillFor, bool onPoint, bool mounted, bool actionNone, bool scripted, float metresToPlayer, float sinceLast, int posedNow) =>
            role == IdleRole.None ? "role" : posedNow >= MaxPosed ? "full" : metresToPlayer > Radius ? "far" : mounted ? "mounted" :
            onPoint ? "point" : scripted ? "scripted" : !actionNone ? "action" : stillFor < StillSeconds ? "walking" :
            sinceLast < Cooldown ? "rested" : null;

        /// <summary>The most times one step puts its own action back on before a foreign one is taken as a scene.</summary>
        public const int MaxReloops = 30;

        /// <summary>What to do when a posed person's action is no longer ours.</summary>
        public enum OnForeign { Reloop, Next, Cut }

        /// <summary>
        /// A posed person's action is not one of ours. Native's lord idles and sits are not looping clips: when one runs out before
        /// the step's time, the engine hands him to the clip's continue-to action or his own stand, and run 20261130_223601 cut
        /// 4 of 4 idles at 19:00 as "scene" for it. So: held by something else (scripted, on a point) is a real scene, cut.
        /// Otherwise, if our clip has run out (or the action is the one our clip continues to), a clip-length step (a sit-down,
        /// a stand-up) goes on to its next step and a timed step puts its action back on, up to MaxReloops. Anything else
        /// (a foreign action while our clip still plays) is a scene: cut.
        /// </summary>
        public static OnForeign Foreign(bool heldElsewhere, bool handedOn, float clipRan, float clipLength, bool clipStep, int reloops)
        {
            if (heldElsewhere) return OnForeign.Cut;
            bool ranOut = handedOn || (clipLength > 0.2f && clipRan >= clipLength - 0.3f);
            if (!ranOut) return OnForeign.Cut;
            if (clipStep) return OnForeign.Next;
            return reloops < MaxReloops ? OnForeign.Reloop : OnForeign.Cut;
        }

        /// <summary>A playing idle ends at once when the person is moved (his walking picked a place, a scene took him) or the
        /// player is far; else at its time.</summary>
        public static bool ShouldEnd(float playedFor, float planSeconds, float speed, bool onPoint, bool scripted, float metresToPlayer) =>
            playedFor >= planSeconds || speed > 0.3f || onPoint || scripted || metresToPlayer > Radius + 15f;

        /// <summary>Someone posed may be drawn into a talk by a neighbour only from a plain stand or watch of his own (alone):
        /// never from a pair, a floor sit, a cheer, a dance or the beggar's idles.</summary>
        public static bool CanJoinTalk(IdleKind kind, string name, bool hasPartner) =>
            kind == IdleKind.Solo && !hasPartner && (name == "stand" || name == "watch");

        /// <summary>Level enough to sit on: every ground height (his feet's spot and 0.6 m round) within 0.2 m of his feet and
        /// within 0.15 m of each other (about 7 degrees over 1.2 m; a step or kerb edge fails).</summary>
        public static bool Level(float feet, float[] grounds)
        {
            if (grounds == null || grounds.Length == 0) return false;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (float z in grounds)
            {
                if (float.IsNaN(z) || Math.Abs(z - feet) > 0.2f) return false;
                lo = Math.Min(lo, z);
                hi = Math.Max(hi, z);
            }
            return hi - lo <= 0.15f;
        }

        // -- The menu ---------------------------------------------------------------------------------------------------------

        private sealed class Entry
        {
            public string Name;
            public IdleKind Kind;
            public IdleRole[] Roles;
            public IdleHour[] Hours;
            public int Weight;
            public Func<Random, bool, bool, IdlePlan> Make;   // (random, female, Persistent Bannerlord's clips)
        }

        private static readonly IdleHour[] Waking = { IdleHour.Dawn, IdleHour.Day, IdleHour.Evening };
        private static readonly IdleHour[] AllHours = { IdleHour.Dawn, IdleHour.Day, IdleHour.Evening, IdleHour.Night };
        private static readonly IdleHour[] Late = { IdleHour.Evening, IdleHour.Night };

        /// <summary>The men's standing idles (act_cwe_idle_m_1-6: the lord's anim_lord_idle_1-6 -- hands behind the back, a second
        /// stance, arms at the sides, arms crossed, hands on hips, in thought). Women: native's act_stand_5-10, which their sets map
        /// to stand_female_5-10.</summary>
        public static string StandAction(bool female, int k) =>
            female ? "act_stand_" + new[] { 5, 6, 7, 10 }[k % 4] : "act_cwe_idle_m_" + (1 + k % 6);

        /// <summary>A guard's standing idles: hands behind the back, arms crossed, in thought (the calm watch).</summary>
        public static string GuardAction(int k) => "act_cwe_idle_m_" + new[] { 1, 4, 6, 3 }[k % 4];

        /// <summary>Persistent Bannerlord's nine guard idles (town_idles_pb, R-144: their animations_2.tpac in the companion
        /// CalradiaWorldEnginePB, our action names act_cwe_pb_guard_idle_1-9). Two draws in three take one of theirs, the third
        /// the native calm watch, so a gate's two guards are seldom in step. k: 0-26.</summary>
        public static string GuardActionPb(int k) => k >= 18 ? GuardAction(k - 18) : "act_cwe_pb_guard_idle_" + (1 + k % 9);

        /// <summary>The seated part of a floor sit with Persistent Bannerlord's clips, after native's sit-down k (1-3): the beggar's
        /// own sitting idle two draws in three for beggars, else their floor sit k one draw in two; the rest keep native's.</summary>
        public static string FloorIdlePb(bool beggar, int k, int draw) =>
            beggar ? (draw % 3 == 2 ? "act_sit_idle_on_floor_" + k : "act_cwe_pb_beggar_sit_idle")
                   : (draw % 2 == 0 ? "act_cwe_pb_sit_floor_" + k : "act_sit_idle_on_floor_" + k);

        private static float Between(Random r, float lo, float hi) => lo + (float)r.NextDouble() * (hi - lo);

        private static IdlePlan Solo(string name, string action, float seconds) =>
            Add(new IdlePlan { Name = name, Kind = IdleKind.Solo }, action, seconds);

        private static IdlePlan Add(IdlePlan p, string action, float seconds)
        {
            p.Steps.Add(new IdleStep(action, seconds));
            return p;
        }

        private static readonly List<Entry> Menu = new List<Entry>
        {
            new Entry { Name = "stand", Kind = IdleKind.Solo, Roles = new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.TavernGoer }, Hours = AllHours, Weight = 4,
                Make = (r, f, pb) => Solo("stand", StandAction(f, r.Next(6)), Between(r, 8f, 16f)) },
            new Entry { Name = "watch", Kind = IdleKind.Solo, Roles = new[] { IdleRole.Guard }, Hours = AllHours, Weight = 5,
                Make = (r, f, pb) => f ? Solo("watch", StandAction(true, r.Next(4)), Between(r, 10f, 20f)) : Solo("watch", pb ? GuardActionPb(r.Next(27)) : GuardAction(r.Next(4)), Between(r, 10f, 20f)) },
            new Entry { Name = "talk", Kind = IdleKind.Pair, Roles = new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.TavernGoer, IdleRole.Guard }, Hours = Waking, Weight = 6,
                Make = (r, f, pb) => Pair(r, "talk", "act_talk_to_" + (1 + r.Next(5)), r.Next(3) == 0 ? "act_gossip_2" : "act_listen_1") },
            new Entry { Name = "gossip", Kind = IdleKind.Pair, Roles = new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.TavernGoer }, Hours = Waking, Weight = 3,
                Make = (r, f, pb) => Pair(r, "gossip", "act_gossip_2", "act_listen_1") },
            new Entry { Name = "joke", Kind = IdleKind.Pair, Roles = new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.TavernGoer }, Hours = new[] { IdleHour.Evening }, Weight = 2,
                Make = (r, f, pb) => Joke(r) },
            new Entry { Name = "rest", Kind = IdleKind.Floor, Roles = new[] { IdleRole.Townsman, IdleRole.Townswoman }, Hours = new[] { IdleHour.Evening }, Weight = 2,
                Make = (r, f, pb) => Floor(r, "rest", 25f, 60f, pb && !f, false) },   // (2: one alone at dusk in three sits down a while; women keep native's _4 floor clips)
            new Entry { Name = "beg_sit", Kind = IdleKind.Floor, Roles = new[] { IdleRole.Beggar }, Hours = Waking, Weight = 5,
                Make = (r, f, pb) => Floor(r, "beg_sit", 60f, 180f, pb && !f, true) },   // (women: native's _4 floor clips)
            new Entry { Name = "beg_stand", Kind = IdleKind.Solo, Roles = new[] { IdleRole.Beggar }, Hours = AllHours, Weight = 2,
                Make = (r, f, pb) => Solo("beg_stand", "act_stand_" + (1 + r.Next(3)), Between(r, 10f, 20f)) },   // (the beggar's set: anim_beggar_idle 1-3)
            new Entry { Name = "cheer", Kind = IdleKind.Cheer, Roles = new[] { IdleRole.TavernGoer }, Hours = Late, Weight = 3,
                Make = (r, f, pb) => Solo("cheer", f ? "act_main_story_become_king_female_crowd_" + (1 + r.Next(4)) : "act_cheering_high_0" + (1 + r.Next(8)), Between(r, 3f, 6f)) },
            new Entry { Name = "dance", Kind = IdleKind.Dance, Roles = new[] { IdleRole.TavernGoer }, Hours = Late, Weight = 2,
                Make = (r, f, pb) => Solo("dance", "act_cwe_dance_norse", Between(r, 15f, 30f)) },
        };

        private static IdlePlan Pair(Random r, string name, string lead, string reply)
        {
            float t = Between(r, 10f, 20f);
            var p = new IdlePlan { Name = name, Kind = IdleKind.Pair };
            p.Steps.Add(new IdleStep(lead, t));
            p.PartnerSteps.Add(new IdleStep(reply, t));
            return p;
        }

        /// <summary>One tells it, the other listens and then laughs (taunt_laugh: native's act_taunt_15).</summary>
        private static IdlePlan Joke(Random r)
        {
            var p = new IdlePlan { Name = "joke", Kind = IdleKind.Pair };
            float t = Between(r, 6f, 10f);
            p.Steps.Add(new IdleStep("act_talk_to_" + (1 + r.Next(5)), t));
            p.Steps.Add(new IdleStep("act_listen_1", 3f));
            p.PartnerSteps.Add(new IdleStep("act_listen_1", t));
            p.PartnerSteps.Add(new IdleStep("act_taunt_15", 3f));
            return p;
        }

        /// <summary>Down onto the ground, a while sat, and up again: native's three floor clips by number, each with its own sit-down
        /// and stand-up (women's sets map them to the _4 clips).</summary>
        private static IdlePlan Floor(Random r, string name, float lo, float hi, bool pb, bool beggar)
        {
            int k = 1 + r.Next(3);
            var p = new IdlePlan { Name = name, Kind = IdleKind.Floor };
            p.Steps.Add(new IdleStep("act_sit_down_on_floor_" + k, -1f));
            string sit = pb ? FloorIdlePb(beggar, k, r.Next(6)) : "act_sit_idle_on_floor_" + k;
            p.Steps.Add(new IdleStep(sit, Between(r, lo, hi)));
            p.Steps.Add(new IdleStep("act_stand_up_floor_" + k, -1f));
            return p;
        }

        /// <summary>
        /// The idle for one person, or null. partnerNear: another idle-able person stands within PairMetres (pairs need one).
        /// flatGround: under 8 degrees and dry (floor sits need it). crowd: standing patrons within DanceMetres (the dance and the
        /// cheer need DanceCrowd). danceNow: someone in this place dances already (one at a time). seed: the person and the time.
        /// pb: Persistent Bannerlord's clips may be drawn (town_idles_pb with its pack loaded). Only "watch", "rest" and "beg_sit"
        /// change; the game side re-picks with pb off (the native plan) when a person's set lacks one of theirs.
        /// </summary>
        public static IdlePlan Pick(IdleRole role, IdleHour hour, bool female, bool partnerNear, bool flatGround, int crowd, bool danceNow, int seed, bool pb = false)
        {
            if (role == IdleRole.None) return null;
            var r = new Random(seed);
            var fit = new List<Entry>();
            int total = 0;
            foreach (Entry e in Menu)
            {
                if (Array.IndexOf(e.Roles, role) < 0 || Array.IndexOf(e.Hours, hour) < 0) continue;
                if (e.Kind == IdleKind.Pair && !partnerNear) continue;
                if (e.Kind == IdleKind.Floor && !flatGround) continue;
                if ((e.Kind == IdleKind.Cheer || e.Kind == IdleKind.Dance) && crowd < DanceCrowd) continue;
                if (e.Kind == IdleKind.Dance && danceNow) continue;
                if (e.Name == "dance" && female) continue;   // (anim_tavern_dance_norse is the men's dance)
                fit.Add(e);
                total += e.Weight;
            }
            if (total == 0) return null;
            int roll = r.Next(total);
            foreach (Entry e in fit)
            {
                if ((roll -= e.Weight) < 0) return e.Make(r, female, pb);
            }
            return null;
        }

        /// <summary>Every action the menu can play (the test word checks each has a clip in every town set).</summary>
        public static SortedSet<string> AllActions(bool pb = false)
        {
            var all = new SortedSet<string>(StringComparer.Ordinal);
            foreach (IdleRole role in new[] { IdleRole.Townsman, IdleRole.Townswoman, IdleRole.Guard, IdleRole.Beggar, IdleRole.TavernGoer })
            foreach (IdleHour h in AllHours)
            foreach (bool f in new[] { false, true })
            for (int seed = 0; seed < 400; seed++)
            {
                IdlePlan p = Pick(role, h, f, true, true, DanceCrowd, false, seed, pb);
                if (p == null) continue;
                foreach (IdleStep s in p.Steps) all.Add(s.Action);
                foreach (IdleStep s in p.PartnerSteps) all.Add(s.Action);
            }
            return all;
        }
    }
}
