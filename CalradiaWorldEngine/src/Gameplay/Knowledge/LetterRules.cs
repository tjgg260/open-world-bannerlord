using System;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160 living letters (tools/design/LIVING_LETTERS.md): the pure rules, with no game types (tests: LetterRulesTests).
    /// Who may be written to, what a goodwill letter earns and how often, when a lord agrees to ride with the player or meet him,
    /// the escort, and what a load does with a bearer whose party is gone.
    /// </summary>
    public static partial class LetterRules
    {
        /// <summary>The letter kinds a companion carries.</summary>
        public const string Goodwill = "goodwill", News = "news", Follow = "follow", Meet = "meet", Home = "home", Come = "come";

        public const int GoodwillMin = 2, GoodwillMax = 6;
        /// <summary>Charm points per point of relation above the minimum (charm 300 gives the most).</summary>
        public const int CharmPerPoint = 75;
        /// <summary>One goodwill letter per recipient per 30 days.</summary>
        public const double GoodwillEveryHours = 30 * 24;
        /// <summary>A lord rides with the player or meets him only from this relation up.</summary>
        public const int AgreeRelation = 10;
        public const int MaxEscorts = 2;
        /// <summary>A bearer back with an answer nobody asks for rejoins on her own after a day; the answer goes to the log.</summary>
        public const double RejoinUnaskedHours = 24;

        /// <summary>Whether the player may write to someone: alive, met, not himself, free, grown, and the kind fits who they are.
        /// Why says why not, in the bearer's words to the player.</summary>
        public static bool MayWriteTo(string kind, bool alive, bool met, bool isPlayer, bool prisoner, bool child, bool isLord, bool sameClan, out string why)
        {
            why = "";
            if (isPlayer) { why = "you would be writing to yourself"; return false; }
            if (!alive) { why = "they are dead"; return false; }
            if (child) { why = "a child can't answer a letter"; return false; }
            if (!met) { why = "you have never met them"; return false; }
            if (prisoner) { why = "they are held captive"; return false; }
            switch (kind)
            {
                case Goodwill: if (sameClan) { why = "your own kin need no courting"; return false; } return true;
                case News: return true;
                case Follow:
                case Come:
                case Meet: if (!isLord && !sameClan) { why = "only a lord or your own people can ride to you"; return false; } return true;
                case Home: if (!sameClan) { why = "a letter home goes to your own family"; return false; } return true;
                default: why = "no such letter"; return false;
            }
        }

        /// <summary>A goodwill letter's relation gain: 2, plus 1 for each 75 of the bearer's Charm, at most 6.</summary>
        public static int GoodwillGain(int bearerCharm) => Math.Min(GoodwillMax, GoodwillMin + Math.Max(0, bearerCharm) / CharmPerPoint);

        /// <summary>Whether a goodwill letter to this recipient counts now (the last one counted at lastHours, or never: NaN or negative).</summary>
        public static bool GoodwillCounts(double lastHours, double nowHours) =>
            double.IsNaN(lastHours) || lastHours < 0 || nowHours - lastHours >= GoodwillEveryHours;

        /// <summary>Whether a lord agrees to ride with the player or meet him: relation 10 or more, at peace with him, not leading or in
        /// an army. His own clan's people always agree (the shipped follow and meet letters).</summary>
        public static bool Agrees(bool sameClan, int relation, bool atWar, bool inArmy)
        {
            if (sameClan) return true;
            return relation >= AgreeRelation && !atWar && !inArmy;
        }

        /// <summary>The escort: up to two of the healthy mounted troops the player can spare (she rides alone if none).</summary>
        public static int Escorts(int healthyMounted) => Math.Max(0, Math.Min(MaxEscorts, healthyMounted));

        /// <summary>What a load does with an errand's bearer.</summary>
        public enum OnLoad { Keep, HandBack, LeaveCaptive, Drop }

        /// <summary>A bearer whose party still rides keeps her errand. A captive stays native's (ransom or rescue). A bearer whose party
        /// is gone, free and alive, is handed back to the player's party. A dead one's errand is dropped.</summary>
        public static OnLoad Loaded(bool partyRides, bool bearerAlive, bool bearerCaptive)
        {
            if (!bearerAlive) return OnLoad.Drop;
            if (bearerCaptive) return OnLoad.LeaveCaptive;
            return partyRides ? OnLoad.Keep : OnLoad.HandBack;
        }

        /// <summary>Whether a bearer back with an answer rejoins unasked: a day after she came back.</summary>
        public static bool RejoinsUnasked(double backHours, double nowHours) => backHours >= 0 && nowHours - backHours >= RejoinUnaskedHours;
        // ---------------------------------------------------------------- the ride

        /// <summary>Where the letter is to be handed over.</summary>
        public enum Reach { Party, Settlement, TurnBack }

        /// <summary>Where the bearer rides: to the recipient's party if he is in one, else to the settlement he is in (or was last
        /// known to live in). A recipient who has died, been taken, or joined the player himself ends the errand: she turns back.</summary>
        public static Reach WhereTo(bool alive, bool prisoner, bool withPlayer, bool inParty, bool hasSettlement)
        {
            if (!alive || prisoner || withPlayer) return Reach.TurnBack;
            if (inParty) return Reach.Party;
            return hasSettlement ? Reach.Settlement : Reach.TurnBack;
        }

        /// <summary>A letter is not handed over, nor an answer brought back, sooner than this after she set out or turned for home:
        /// even to a lord in the town at whose gate the player stands she is seen to ride off, and is away a while.</summary>
        public const double MinHoursOut = 1.0;

        /// <summary>The days she expects to be away: there and back at her pace, and a third again for the roads; at least one.</summary>
        public static int DaysAway(float mapUnits, float unitsPerHour)
        {
            if (unitsPerHour <= 0f || mapUnits <= 0f) return 1;
            return Math.Max(1, (int)Math.Ceiling(2.0 * mapUnits / unitsPerHour * 1.33 / 24.0));
        }

        /// <summary>How long a bearer who lost her horse and her party but got away takes to walk back: 4 map units an hour, 6 h at least.</summary>
        public static double AfootHours(float mapUnits) => Math.Max(6.0, mapUnits / 4.0);

        /// <summary>The bearer's errand, as the player finds it when he speaks to her.</summary>
        public enum Stage { Outbound, Back }

        /// <summary>Riding back with the answer counts as back if the player catches her up on the road himself.</summary>
        public static Stage StageOf(bool returning, double backHours) => returning || backHours > 0 ? Stage.Back : Stage.Outbound;

        // ---------------------------------------------------------------- the answer, in the bearer's words

        /// <summary>What the bearer says when asked "What answer do you bring?". name: the recipient; he: "he" or "she"; place: where a
        /// meeting was asked for; news: what a news letter brought back (empty: nothing).</summary>
        public static string Answer(string kind, bool agreed, string name, string he, int gain, string place, string news, string whyNot)
        {
            string He = string.IsNullOrEmpty(he) ? "They" : char.ToUpperInvariant(he[0]) + he.Substring(1);
            switch (kind)
            {
                case Goodwill:
                    return gain > 0 ? $"{name} read it twice and was pleased. {He} thanks you, and will remember it."
                                    : $"{name} took it kindly, but it is not long since your last. {He} sends {(he == "she" ? "her" : he == "he" ? "his" : "their")} thanks all the same.";
                case News:
                    return string.IsNullOrEmpty(news) ? $"{name} had little to tell. All is as you know it." : $"{name} writes back: {news}";
                case Follow:
                    return agreed ? $"{name} will ride with you a while. {He} is on the road to you now." : $"{name} will not come. {He} says {whyNot}.";
                case Meet:
                    return agreed ? $"{name} will meet you at {place}." : $"{name} will not come. {He} says {whyNot}.";
                case Come:
                    return agreed ? $"{name} is on the way to you." : $"{name} will not come. {He} says {whyNot}.";
                case Home:
                    return string.IsNullOrEmpty(news) ? $"{name} sends love, and no other news." : news;
                default:
                    return $"{name} had no answer for you.";
            }
        }

        /// <summary>Why a lord refuses to ride to the player, in his words as the bearer reports them.</summary>
        public static string WhyNot(bool leadsParty, int relation, bool atWar, bool inArmy)
        {
            if (!leadsParty) return "there are no men to bring";
            if (atWar) return "there is a war between you";
            if (inArmy) return "the host can't spare a lance";
            return relation < AgreeRelation ? "you are not yet such friends" : "it can't be done now";
        }

        /// <summary>The letter never reached him: what she says, back with it unopened.</summary>
        public static string Undelivered(string name, bool alive, bool prisoner) =>
            !alive ? $"I bring your letter back unread. {name} is dead."
            : prisoner ? $"I bring your letter back unread. {name} is held captive, and no one would let me near."
            : $"I bring your letter back unread. I could not find {name}.";
    }
}
