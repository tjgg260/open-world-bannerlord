using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// incidents_dialogue (D153; R-147 addendum; tools/design/INCIDENTS_IN_WORLD.md "The dialogue bridge"): the rules for
    /// speaking a native incident through a person in the world instead of a popup. Game-free, so xUnit-tested
    /// (IncidentTalkRulesTests): who speaks it (one of your own men, or a local), how they hail you, where they come from
    /// (after you on foot, or waiting ahead when you ride), the hint under each choice, and the speaker's last line.
    /// </summary>
    public static class IncidentTalkRules
    {
        /// <summary>Who brings the incident: a man of your party (camp life, food, sickness, the march, after a battle, dreams
        /// and signs, a siege) or a local of the nearest settlement (the rest: leaving or entering a place, the villagers, trade,
        /// hunting, fiefs, workshops).</summary>
        public enum Speaker { Local, OwnMan }

        private static readonly string[] OwnTypes =
        {
            "PartyCampLife", "FoodConsumption", "Illness", "AnimalIllness", "HardTravel", "PostBattle", "DreamsSongsAndSigns", "Siege",
        };

        public static Speaker SpeakerOf(string typeId, Func<string, bool> hasTrigger)
        {
            if (!string.IsNullOrEmpty(typeId) && Array.IndexOf(OwnTypes, typeId) >= 0) return Speaker.OwnMan;
            if (hasTrigger != null && (hasTrigger("DuringSiege") || hasTrigger("LeavingBattle"))) return Speaker.OwnMan;
            return Speaker.Local;
        }

        private static readonly string[] OwnHails = { "{TITLE}, a word.", "{TITLE}! A moment, if you will.", "Begging your pardon, {title}." };
        private static readonly string[] LocalHails = { "A word, friend!", "Hold a moment, traveller!", "You there, a word, if you please." };

        /// <summary>The hail before native's text: a man of yours calls you captain ("my lady" for a woman), a local calls you
        /// friend or traveller. <paramref name="seed"/> picks the words (the incident's id hash: the same incident, the same hail).</summary>
        public static string Hail(Speaker who, bool playerFemale, int seed)
        {
            string[] set = who == Speaker.OwnMan ? OwnHails : LocalHails;
            string h = set[((seed % set.Length) + set.Length) % set.Length];
            return h.Replace("{TITLE}", playerFemale ? "My lady" : "Captain").Replace("{title}", playerFemale ? "my lady" : "captain");
        }

        /// <summary>The speaker's opening: the hail, then native's own (localized, variables set) description. Native writes it as
        /// narration ("As you ride off, a villager runs after you..."); until a row has its own spoken words (the table's waves),
        /// it is said as is (the table's plan, CAMP_EVENING 4.5).</summary>
        public static string Opening(string hail, string description)
        {
            string d = (description ?? "").Trim();
            if (string.IsNullOrEmpty(hail)) return d;
            return d.Length == 0 ? hail : hail + " " + d;
        }

        /// <summary>A line as said to this player: "my lord" becomes "my lady" for a woman (the openings are written to a man).</summary>
        public static string ForPlayer(string line, bool playerFemale)
        {
            if (string.IsNullOrEmpty(line) || !playerFemale) return line ?? "";
            return IncidentOpenings.Lady(line);
        }

        /// <summary>An incident with no spoken opening of ours (another mod's): the hail and its title as the topic ("A word,
        /// friend! It's about this: rooster theft."), never native's second-person narration.</summary>
        public static string Topic(string hail, string title)
        {
            string t = (title ?? "").Trim().TrimEnd('.');
            string h = string.IsNullOrEmpty(hail) ? "A word, if you will." : hail;
            if (t.Length == 0) return h;
            return h + " It's about this: " + char.ToLowerInvariant(t[0]) + t.Substring(1) + ".";
        }

        /// <summary>One node of native's option hint (IncidentHint), flattened: its text, its chance (1 = certain), how deep.</summary>
        public struct HintPart
        {
            public string Text;
            public float Chance;
            public HintPart(string text, float chance) { Text = text; Chance = chance; }
        }

        public const int HintCap = 240;

        /// <summary>The hint under a choice, as native's inquiry shows it: its effects joined ("-50 gold; +5 morale (40%)"),
        /// whole parts only under <see cref="HintCap"/>; "" for none.</summary>
        public static string HintText(IList<HintPart> parts)
        {
            if (parts == null || parts.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (HintPart p in parts)
            {
                if (string.IsNullOrWhiteSpace(p.Text)) continue;
                string t = p.Text.Trim();
                if (p.Chance > 0f && p.Chance < 0.999f) t += $" ({(int)Math.Round(p.Chance * 100f)}%)";
                if (sb.Length + (sb.Length > 0 ? 2 : 0) + t.Length > HintCap) break;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(t);
            }
            return sb.ToString();
        }

        /// <summary>The speaker's last line after your choice: what native's option says happened (its result texts, joined), or
        /// a plain close when it says nothing.</summary>
        public static string Afterwards(IList<string> said, Speaker who)
        {
            var sb = new StringBuilder();
            if (said != null)
                foreach (string s in said)
                {
                    if (string.IsNullOrWhiteSpace(s)) continue;
                    if (sb.Length > 0) sb.Append(' ');
                    string t = s.Trim();
                    sb.Append(t);
                    if (!t.EndsWith(".") && !t.EndsWith("!") && !t.EndsWith("?")) sb.Append('.');
                }
            if (sb.Length > 0) return sb.ToString();
            return who == Speaker.OwnMan ? "As you say." : "So be it, then.";
        }

        /// <summary>The most choices a talk offers (native's incidents have 2-4).</summary>
        public const int MaxOptions = 6;

        // ---------------- where the speaker comes from ----------------

        /// <summary>Walking or slow: a speaker comes after you from behind (out of view) and catches you up. Faster (riding):
        /// they wait ahead of you, by the way, out of view until you near them.</summary>
        public const float RideSpeed = 3.0f;
        public const float BehindMin = 35f, BehindMax = 55f, AheadMin = 140f, AheadMax = 200f;
        /// <summary>The talk opens this close; a speaker coming after you gives up past <see cref="GiveUpMetres"/> or after
        /// <see cref="GiveUpSeconds"/> (the incident then passes unseen: native's cooldown, no effect).</summary>
        public const float MeetMetres = 3.0f, GiveUpMetres = 260f, GiveUpSeconds = 150f;
        /// <summary>A speaker after you jogs (native's walk tops out near 1.3 m/s).</summary>
        public const float CatchUpSpeed = 3.2f;
        /// <summary>A talk left without a choice: the speaker waits this long to be spoken to again, then it passes unseen.</summary>
        public const float WaitAfterSeconds = 90f;

        public enum Approach { Behind, Ahead }

        public static Approach ApproachFor(float playerSpeed) => playerSpeed > RideSpeed ? Approach.Ahead : Approach.Behind;

        /// <summary>How far from the player to look for a spot for this approach, for try <paramref name="k"/> of many (the
        /// span is swept from near to far, so the nearest hidden spot is found first).</summary>
        public static float SpawnDistance(Approach a, int k, int tries)
        {
            float t = tries <= 1 ? 0f : Math.Max(0f, Math.Min(1f, k / (float)(tries - 1)));
            return a == Approach.Behind ? BehindMin + t * (BehindMax - BehindMin) : AheadMin + t * (AheadMax - AheadMin);
        }

        /// <summary>Give the incident up (it passes unseen)? A speaker who can't reach you: too far, or too long.</summary>
        public static bool GiveUp(float metres, float seconds) => metres > GiveUpMetres || seconds > GiveUpSeconds;
    }
}
