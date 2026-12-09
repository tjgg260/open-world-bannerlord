using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Alive;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// "What news?" (news_ask; tools/design/NEWS_ASK.md): which of the facts a person holds they tell, and the line they say it with.
    /// Pure (no game types): the offline tests compile this file with Fact, KnowledgeRules and the ambient talk tables.
    /// <list type="bullet">
    /// <item><b>Who knows what:</b> only what their own place or party holds, from the hour it got there (the knowledge layer moves news
    /// only physically: a rider, a caravan, the day's diffusion at caravan pace); a sighting is not news; a month on it is not news.</item>
    /// <item><b>Which first:</b> the gravest, newest and nearest. A step of importance weighs two days of age; a day's ride away
    /// weighs a day of age. Ties: the newer, then the first recorded.</item>
    /// <item><b>What is told:</b> the first the player has not heard; if they have heard it all, "nothing you won't have heard";
    /// if the person holds nothing, "Nothing that I've heard."</item>
    /// <item><b>The line:</b> a "tell" frame of the speaker's culture table (a bark line whose condition names the tag "tell", which
    /// ambient talk never sets, so it is never said in passing) that fits the speaker's voice role and the fact, preferring one the
    /// voice has every clip of (spoken) over one it can only show (silent, the text on screen).</item>
    /// </list>
    /// </summary>
    public static class NewsTellRules
    {
        /// <summary>A month on, it is no longer news (as ambient talk's frames).</summary>
        public const double NewsHours = 30 * 24;
        /// <summary>A day's ride on the roads, in kilometres: the "nearest" weighs as age.</summary>
        public const double DayRideKm = 40;
        /// <summary>The tag every tell line names: never true in ambient talk.</summary>
        public const string TellTag = "tell";

        public enum Outcome { Tell, NothingHeard, NothingNew }

        /// <summary>Whether a person at <paramref name="place"/> (a settlement id, or null) with <paramref name="party"/> (a party id, or
        /// null) knows the fact now, and since when.</summary>
        public static bool Knows(Fact f, string place, string party, double now, out double since)
        {
            since = double.MaxValue;
            if (f == null || f.Kind == FactKind.Sighting || f.AgeHours(now) > NewsHours) return false;
            if (place != null && f.Settlements.TryGetValue(place, out double s) && s <= now) since = Math.Min(since, s);
            if (party != null && f.Parties.TryGetValue(party, out double p) && p <= now) since = Math.Min(since, p);
            return since <= now;
        }

        /// <summary>How much the fact is worth the telling: gravest, newest, nearest.</summary>
        public static double Weight(Fact f, double now, double km) => (int)f.Importance * 48.0 - f.AgeHours(now) - km / DayRideKm * 24.0;

        /// <summary>The facts a person knows, best first. <paramref name="km"/>: the fact's distance from the speaker.</summary>
        public static List<Fact> Order(IEnumerable<Fact> facts, string place, string party, double now, Func<Fact, double> km)
        {
            var known = new List<Fact>();
            var weight = new Dictionary<Fact, double>();
            foreach (Fact f in facts)
            {
                if (!Knows(f, place, party, now, out _)) continue;
                known.Add(f);
                weight[f] = Weight(f, now, km(f));
            }
            known.Sort((a, b) =>
            {
                int c = weight[b].CompareTo(weight[a]);
                if (c != 0) return c;
                c = b.When.CompareTo(a.When);
                return c != 0 ? c : a.Id.CompareTo(b.Id);
            });
            return known;
        }

        /// <summary>What is told from the ordered facts: the first the player has not heard.</summary>
        public static Outcome Choose(List<Fact> ordered, out Fact told)
        {
            told = null;
            if (ordered == null || ordered.Count == 0) return Outcome.NothingHeard;
            foreach (Fact f in ordered)
                if (!f.PlayerKnows) { told = f; return Outcome.Tell; }
            return Outcome.NothingNew;
        }

        /// <summary>The voice role a speaker's lines are chosen by (VoiceLines.RoleOf's roles).</summary>
        public static bool RoleFits(string[] roles, string role)
        {
            foreach (string r in roles) if (r == "any" || r == role) return true;
            return false;
        }

        /// <summary>The tags a tell line's condition is read against for this fact.</summary>
        public static HashSet<string> TagsFor(TalkFact f)
        {
            var tags = new HashSet<string> { TellTag };
            if (f == null) return tags;
            tags.Add("fact_" + f.Kind);
            if (f.Ours) tags.Add("ours");
            if (f.OurLord) tags.Add("ourlord");
            if (f.Lady) tags.Add("lady");
            return tags;
        }

        /// <summary>The tell frame for this fact: of the lines that fit the role and the fact and whose names all fill, one the voice
        /// can say whole (spoken), else one it can only show (silent); the seed picks among them. Null when no frame fits the fact
        /// (its kind has no tell frame, or a slot finds no name).</summary>
        public static TalkLine PickTell(TalkTable table, string role, TalkFact f, TalkNames names, string voice, Func<string, string, bool> hasClip, int seed, out bool spoken)
        {
            spoken = false;
            if (table == null || f == null || names == null) return null;
            HashSet<string> tags = TagsFor(f);
            var say = new List<TalkLine>();
            var show = new List<TalkLine>();
            foreach (TalkLine l in table.Barks)
            {
                if (l.Parts == null || l.FactKind != f.Kind || !RoleFits(l.Roles, role) || !l.When.Holds(tags)) continue;
                if (!TalkFrames.CanSay(l, voice, f, names, (v, k) => true)) continue;   // every slot fills
                (hasClip != null && TalkFrames.CanSay(l, voice, f, names, hasClip) ? say : show).Add(l);
            }
            List<TalkLine> from = say.Count > 0 ? say : show;
            if (from.Count == 0) return null;
            spoken = say.Count > 0;
            return from[(seed & 0x7fffffff) % from.Count];
        }

        /// <summary>The plain line for nothing to tell: "Nothing that I've heard." (the set bark_tell_none) or, when the player has heard
        /// it all, bark_tell_known. Null when the table has none for the role.</summary>
        public static TalkLine PickNone(TalkTable table, string role, Outcome outcome, string voice, Func<string, string, bool> hasClip, out bool spoken)
        {
            spoken = false;
            if (table == null) return null;
            string set = outcome == Outcome.NothingNew ? "bark_tell_known" : "bark_tell_none";
            var tags = new HashSet<string> { TellTag };
            TalkLine silent = null;
            foreach (TalkLine l in table.Barks)
            {
                if (l.Set != set || l.Parts != null || !RoleFits(l.Roles, role) || !l.When.Holds(tags)) continue;
                if (hasClip != null && hasClip(voice, l.Key)) { spoken = true; return l; }
                if (silent == null) silent = l;
            }
            return silent;
        }

        /// <summary>The words for nothing to tell when the table has no line for it.</summary>
        public static string NoneText(Outcome outcome) => outcome == Outcome.NothingNew ? "Nothing you won't have heard already." : "Nothing that I've heard.";
    }
}
