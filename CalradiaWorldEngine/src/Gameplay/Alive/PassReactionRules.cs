using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>What a passer-by does as the player goes by (R-148, the movement half; pure, no game types, so xUnit tests it).</summary>
    public enum Reaction { None, Greet, Bow, StepAside, Stare, Flee, Follow, Snub }

    /// <summary>Who the passer-by is.</summary>
    public enum PasserRole { Townsfolk, Child, Guard, Merchant }

    /// <summary>What the people around read off the player (KCD2's rule: rank, steel, blood and name).</summary>
    public struct PlayerLook
    {
        /// <summary>0 a commoner, 1 a clan of standing (tier 3+), 2 a noble (a lord of a realm, a ruler).</summary>
        public int Rank;
        /// <summary>A weapon in the hand (drawn), not on the belt.</summary>
        public bool Armed;
        /// <summary>Killed someone in the last few minutes.</summary>
        public bool Bloody;
        public bool Mounted;
        /// <summary>The player's ground speed, m/s.</summary>
        public float Speed;
        /// <summary>At war with the place's realm.</summary>
        public bool Hostile;
        /// <summary>Wanted here (the realm's crime rating on the player is high).</summary>
        public bool Criminal;
        /// <summary>The player's relation with the place's lord, -100..100.</summary>
        public float Relation;
    }

    /// <summary>One person near the player, as the rules see them.</summary>
    public struct Passer
    {
        public PasserRole Role;
        public float Dist;
        /// <summary>Metres along the player's path (positive: ahead of the player).</summary>
        public float Ahead;
        /// <summary>Metres off the player's path, signed (positive: to the player's left).</summary>
        public float Lateral;
        /// <summary>The player is within their sight (about 70 degrees either side of where they face).</summary>
        public bool Sees;
        /// <summary>Held by something else: a work spot, an idle, a talk, a scripted pose, a horse.</summary>
        public bool Busy;
    }

    /// <summary>
    /// The pass-reaction rules (R-148): one decision per person when they come within <see cref="Reach"/> of the player, a cooldown per
    /// person, a cap on how many react at once and a gap between starts, so a street never reacts as one body (P9).
    /// </summary>
    public sealed class PassReactionRules
    {
        public const float Reach = 15f;
        public const float StepAsideAhead = 10f, StepAsideLane = 2.2f, StepAsideSpeed = 1.5f, StepAsideBy = 2.5f;
        public const float FleeNear = 12f, FleeMetres = 18f, FollowNear = 10f, FollowBehind = 3f;
        public const int MaxAtOnce = 4;
        public const double PersonCooldown = 120.0, StartGap = 0.4;

        private readonly Dictionary<int, double> _last = new Dictionary<int, double>();
        private readonly List<int> _drop = new List<int>();
        private double _lastStart = double.NegativeInfinity;

        /// <summary>The reaction for one person now; roll is uniform in [0, 1).</summary>
        public static Reaction Decide(in PlayerLook p, in Passer o, double roll)
        {
            if (o.Busy || o.Dist > Reach) return Reaction.None;
            bool armedMan = o.Role == PasserRole.Guard;

            // An enemy of the realm or a wanted man: guards watch him, everyone else gets out of his way.
            if (p.Hostile || p.Criminal)
            {
                if (armedMan) return Reaction.Stare;
                return o.Dist < FleeNear ? Reaction.Flee : Reaction.Stare;
            }

            // A rider bearing down: whoever is in his lane steps off it (guards too: a horse is a horse).
            if (p.Mounted && p.Speed > StepAsideSpeed && o.Ahead > 0f && o.Ahead < StepAsideAhead && Math.Abs(o.Lateral) < StepAsideLane)
                return Reaction.StepAside;

            // Fresh blood: people stare, and the timid near him back away.
            if (p.Bloody)
            {
                if (!armedMan && o.Dist < 6f && roll < 0.3) return Reaction.Flee;
                return o.Sees ? Reaction.Stare : Reaction.None;
            }

            // A drawn blade in the street: the guard watches him with his hand ready, townsfolk eye him.
            if (p.Armed)
            {
                if (armedMan) return Reaction.Stare;
                if (o.Role == PasserRole.Child) return o.Sees && roll < 0.5 ? Reaction.Stare : Reaction.None;
                return o.Sees && roll < 0.7 ? Reaction.Stare : Reaction.None;
            }

            if (!o.Sees) return Reaction.None;

            // Children: some run along after a passer-by, the rest may wave.
            if (o.Role == PasserRole.Child)
            {
                double follow = (p.Mounted ? 0.35 : 0.2) + (p.Rank >= 1 ? 0.1 : 0.0);
                if (o.Dist < FollowNear && p.Speed < 4.5f && roll < follow) return Reaction.Follow;
                return roll < follow + 0.3 ? Reaction.Greet : Reaction.None;
            }

            // A guard salutes a lord and otherwise keeps to his watch.
            if (armedMan)
            {
                if (p.Rank >= 2) return roll < 0.8 ? Reaction.Bow : Reaction.None;
                return roll < 0.15 ? Reaction.Stare : Reaction.None;
            }

            // Bad blood with the lord of the place: a cold look instead of a greeting.
            if (p.Relation <= -20f && roll < 0.4) return Reaction.Snub;

            if (p.Rank >= 2) return roll < 0.8 ? Reaction.Bow : Reaction.None;
            double greet = (o.Role == PasserRole.Merchant ? 0.4 : p.Rank >= 1 ? 0.45 : 0.2) + Math.Max(0f, p.Relation) / 400.0;
            return roll < greet ? Reaction.Greet : Reaction.None;
        }

        /// <summary>The greeting gesture by where the player is: native maps act_greeting_front_1-4 (6 in some sets),
        /// act_greeting_left_1-4 and act_greeting_right_1-4. side: the player's bearing from the person's facing, degrees, positive to
        /// their left. A bow takes the front gestures (native has no bow clip).</summary>
        public static string GreetAction(float sideDegrees, bool bow, int draw)
        {
            int k = 1 + (draw & int.MaxValue) % 4;
            if (bow || Math.Abs(sideDegrees) <= 35f) return "act_greeting_front_" + k;
            return (sideDegrees > 0f ? "act_greeting_left_" : "act_greeting_right_") + k;
        }

        /// <summary>A scared start before running, then a cowering idle once out of reach.</summary>
        public static string ScaredStart(int draw) => "act_scared_reaction_" + (1 + (draw & int.MaxValue) % 2);
        public static string ScaredIdle(int draw) => "act_scared_idle_" + (1 + (draw & int.MaxValue) % 3);
        public static string ScaredEnd(int draw) => "act_scared_to_normal_" + (1 + (draw & int.MaxValue) % 3);

        /// <summary>How long a reaction may hold its person at most (seconds), by kind; roll in [0, 1).</summary>
        public static float HoldFor(Reaction r, double roll)
        {
            switch (r)
            {
                case Reaction.Greet: case Reaction.Bow: return 4f;
                case Reaction.Stare: case Reaction.Snub: return 3f + (float)(roll * 3.0);
                case Reaction.StepAside: return 10f;
                case Reaction.Flee: return 16f;
                case Reaction.Follow: return 12f + (float)(roll * 13.0);
                default: return 0f;
            }
        }

        /// <summary>The stagger before a reaction shows, so two people never move in step (seconds; roll in [0, 1)).</summary>
        public static float Delay(Reaction r, double roll) => r == Reaction.StepAside || r == Reaction.Flee ? (float)(roll * 0.3) : 0.2f + (float)(roll * 0.6);

        /// <summary>The side a person steps to, off the player's lane: away from it, to the player's left when dead ahead.</summary>
        public static float StepSide(float lateral) => lateral >= 0f ? 1f : -1f;

        /// <summary>The bark tag ambient-talk keys its line to (R-94's half of R-148).</summary>
        public static string Tag(Reaction r)
        {
            switch (r)
            {
                case Reaction.Greet: return "react_greet";
                case Reaction.Bow: return "react_bow";
                case Reaction.StepAside: return "react_step_aside";
                case Reaction.Stare: return "react_stare";
                case Reaction.Flee: return "react_flee";
                case Reaction.Follow: return "react_follow";
                case Reaction.Snub: return "react_snub";
                default: return null;
            }
        }

        /// <summary>May this person begin a reaction now? Cooldown per person, a gap between any two starts, a cap at once.
        /// A person stepping out of a rider's lane or fleeing skips the gap (safety before manners), never the cap.</summary>
        public bool CanStart(double now, int id, Reaction r, int reactingNow)
        {
            if (r == Reaction.None || reactingNow >= MaxAtOnce) return false;
            if (_last.TryGetValue(id, out double t) && now - t < PersonCooldown) return false;
            bool urgent = r == Reaction.StepAside || r == Reaction.Flee;
            return urgent || now - _lastStart >= StartGap;
        }

        public void Started(double now, int id)
        {
            _last[id] = now;
            _lastStart = now;
        }

        /// <summary>A person was decided on and did nothing: no second look for a while (a decision is made once per pass).</summary>
        public void Passed(double now, int id) => _last[id] = now;

        /// <summary>Forget people last seen long ago (keeps the table small; call now and then, not per tick).</summary>
        public void Prune(double now)
        {
            _drop.Clear();
            foreach (KeyValuePair<int, double> kv in _last) if (now - kv.Value > PersonCooldown * 2) _drop.Add(kv.Key);
            foreach (int id in _drop) _last.Remove(id);
        }

        public int Known => _last.Count;
    }
}
