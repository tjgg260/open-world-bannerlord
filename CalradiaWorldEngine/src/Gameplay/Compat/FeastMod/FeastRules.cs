using System.Globalization;
using CalradiaWorldEngine.Gameplay.Alive;

namespace CalradiaWorldEngine.Gameplay.Compat.FeastMod
{
    /// <summary>
    /// Compat workstream 8, FeastMod in the world (tools/design/COMPAT_FEASTMOD.md): the pure rules, with no game types (tests:
    /// FeastRulesTests). Its event kinds (SocialEventType names: Feast, Wedding, Funeral, Birthday) as hall kinds, the criers' words,
    /// and the toast with a guest.
    /// </summary>
    public static class FeastRules
    {
        /// <summary>FeastMod's SocialEventType name as a hall kind (HallRules); an unknown name is a feast.</summary>
        public static string HallKind(string eventType)
        {
            switch (eventType)
            {
                case "Wedding": return HallRules.Wedding;
                case "Funeral": return HallRules.Funeral;
                case "Birthday": return HallRules.Birthday;
                default: return HallRules.Feast;
            }
        }

        /// <summary>One gathering's key: its settlement and start (FeastMod keeps one per settlement at a time).</summary>
        public static string Key(string settlementId, double startDays) =>
            settlementId + "@" + startDays.ToString("F3", CultureInfo.InvariantCulture);

        /// <summary>The player's own gatherings are also cried when they end; a lord's are not (the squares would only repeat).</summary>
        public static bool CryEnd(bool playerHosted) => playerHosted;

        /// <summary>The log's name for it.</summary>
        public static string Title(string kind, string host, string honoree, string partner)
        {
            switch (kind)
            {
                case HallRules.Wedding: return honoree != null && partner != null ? $"the wedding feast of {honoree} and {partner}" : "a wedding feast";
                case HallRules.Funeral: return honoree != null ? $"the rites for {honoree}" : "funeral rites";
                case HallRules.Birthday: return honoree != null ? $"the birthday of {honoree}" : "a birthday";
                default: return host != null ? $"{host}'s feast" : "a feast";
            }
        }

        /// <summary>The crier's words when a gathering begins.</summary>
        public static string Started(string kind, string host, string honoree, string partner, string place)
        {
            switch (kind)
            {
                case HallRules.Wedding:
                    return honoree != null && partner != null
                        ? $"Hear this! {honoree} and {partner} are wed. The wedding feast is kept at {place}, and the lords of the realm are bidden."
                        : $"Hear this! A wedding feast is kept at {place}, and the lords of the realm are bidden.";
                case HallRules.Funeral:
                    return honoree != null
                        ? $"Hear this! {honoree} is dead. Rites are held at {place}; the great of the realm come to mourn."
                        : $"Hear this! Funeral rites are held at {place}; the great of the realm come to mourn.";
                case HallRules.Birthday:
                    return honoree != null
                        ? $"Hear this! {honoree} keeps a birthday at {place}, and {host ?? "the house"} bids the lords to the hall."
                        : $"Hear this! A birthday is kept at {place}, and the lords are bidden to the hall.";
                default:
                    return $"Hear this! {host ?? "The lord"} bids the great of the realm to a feast at {place}. Their banners will be on the roads.";
            }
        }

        /// <summary>The crier's words when the player's gathering ends.</summary>
        public static string Ended(string kind, string place)
        {
            switch (kind)
            {
                case HallRules.Funeral: return $"The rites at {place} are done. The mourners ride home.";
                case HallRules.Wedding: return $"The wedding feast at {place} is ended. The guests ride home.";
                default: return $"The feast at {place} is ended. The guests ride home.";
            }
        }

        // ---------------------------------------------------------------- F4: the toast

        /// <summary>The relation a toast gives: FeastMod's own "Mingle" numbers, +1, +2 with a guest of the player's culture.</summary>
        public static int ToastGain(bool sameCulture) => sameCulture ? 2 : 1;

        /// <summary>One toast per guest per gathering (KnowledgeBehavior.AskTimes key).</summary>
        public static string ToastKey(string gatheringKey, string heroId) => "feast:" + gatheringKey + ":" + heroId;

        /// <summary>What the player says.</summary>
        public static string ToastLine(string kind)
        {
            switch (kind)
            {
                case HallRules.Funeral: return "My sorrow for your loss. We are all poorer today.";
                case HallRules.Rally: return "Your cause has my ear. Tell me of it.";
                case HallRules.Wedding: return "A cup with you, to the couple's health!";
                default: return "A cup with you, my lord. Your health!";
            }
        }

        /// <summary>The guest's answer: the warmth heard in words, never as a number.</summary>
        public static string ToastAnswer(string kind, float relation)
        {
            if (kind == HallRules.Funeral)
                return relation >= 10 ? "You are kind. It is a heavy day, and it is good to see a friend in it." : "...Thank you. It is a heavy day.";
            if (kind == HallRules.Rally)
                return relation >= 10 ? "Then sit with me. A cause needs friends more than swords, at first." : "Hm. Listen, then, and judge for yourself.";
            if (relation >= 30) return "And to yours! You keep a generous hall, and I'll not forget it.";
            if (relation >= 0) return "Your health! It is a fine table, and good company.";
            return "...Your health. A fine table. Perhaps I judged you too quickly.";
        }
    }
}
