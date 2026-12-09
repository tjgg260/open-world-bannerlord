using System;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// R-163 B2, "people tell the way" (tools/design/MOD_MAP_UI.md): what a person answers when the player asks after something a quest or a
    /// mod tracks ("I'm looking for... on an errand"). No game types (TrackedWayRulesTests). The words follow the ask dialogue's "way" and
    /// "lord" answers (Knowledge/AskDialogue): a place is told by its direction and distance, worse with a stranger's poor knowledge of it,
    /// turned right round by a liar; a man, a party or an army is told only by someone within word of it (<see cref="HeardOfKm"/>), as
    /// "rode off to the north this morning".
    /// </summary>
    public static class TrackedWayRules
    {
        private static readonly string[] Eight = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        /// <summary>Within this many km of the speaker a moving thing is known of (word of a party passing travels a day's ride; an army's
        /// further). A settlement or a marked place is always known, more or less well.</summary>
        public static float HeardOfKm(TrackKind k)
        {
            switch (k)
            {
                case TrackKind.Army: return 40f;
                case TrackKind.Party: return 20f;
                case TrackKind.Hero: return 20f;
                default: return float.MaxValue;
            }
        }

        public static bool Moves(TrackKind k) => k == TrackKind.Hero || k == TrackKind.Party || k == TrackKind.Army;

        /// <summary>The octant (0 = north, clockwise) of a step in map or scene units (+y north).</summary>
        public static int Octant(float dx, float dy)
        {
            double ang = Math.Atan2(dx, dy) * 180.0 / Math.PI;
            if (ang < 0) ang += 360.0;
            return (int)Math.Round(ang / 45.0) % 8;
        }

        /// <summary>When a moving thing passed, as people say it, from how far it is now (km) at about 4 km an hour.</summary>
        public static string Ago(float km)
        {
            float hours = km / 4f;
            if (hours < 1.5f) return "not an hour since";
            if (hours < 5f) return "a few hours ago";
            if (hours < 12f) return "earlier today";
            if (hours < 30f) return "yesterday";
            return "some days ago";
        }

        /// <summary>
        /// The answer. <paramref name="dx"/>, <paramref name="dy"/>: from the speaker to the thing (+y north); <paramref name="km"/> its
        /// distance; <paramref name="distance"/> the ask dialogue's words for it ("a day's march"); <paramref name="familiarity"/> 0-1
        /// (the speaker's with the place, or 1 paid); <paramref name="roll"/> 0-1 from the speaker's seed; <paramref name="lies"/> the
        /// speaker's lie for this question; <paramref name="pick"/> chooses among wordings. Returns the line, and whether the speaker knew.
        /// </summary>
        public static (string Line, bool Known) Answer(TrackKind kind, string name, float dx, float dy, float km, string distance, float familiarity,
                                                      double roll, bool lies, bool paid, int pick)
        {
            if (string.IsNullOrEmpty(name)) name = "That";
            int oct = Octant(dx, dy);
            if (lies) oct = (oct + 4) % 8;
            else if (roll > familiarity) oct = (oct + (((int)(roll * 1000)) % 2 == 0 ? 1 : 7)) % 8;
            int p = Math.Abs(pick);
            if (Moves(kind))
            {
                if (!lies && km > HeardOfKm(kind) && !paid)
                    return (Pick(p, $"No word of {name} hereabouts.", $"I've heard nothing of {name}.", $"{name}? Not seen this way."), false);
                if (km < 0.5f && !lies)
                    return (Pick(p, $"{name}? Close by, I'd say. Look about you.", $"{name} is hereabouts still."), true);
                string who = kind == TrackKind.Army ? "marched off" : "rode off";
                return (Pick(p, $"{name}? {Cap(who)} to the {Eight[oct]} {Ago(km)}.", $"{name} {who} {Eight[oct]}, {Ago(km)}. {Cap(distance)} by now, maybe."), true);
            }
            if (!lies && familiarity < 0.3f && !paid)
                return (Pick(p, $"{name}? Somewhere off to the {Eight[oct]}. I've never been.", $"Far to the {Eight[oct]}, that's all I know."), false);
            string hedge = familiarity < 0.6f && !paid ? " " + Pick(p, "Or so I'm told.", "If memory serves.", "Ask again on the way.") : "";
            return ($"{name} lies {Eight[oct]} of here, {distance}.{hedge}", true);
        }

        private static string Pick(int p, params string[] options) => options[p % options.Length];

        private static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
    }
}
