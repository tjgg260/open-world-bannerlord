using System;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// R-147 x R-158 wave 2, hailed on the road (compat_aii_hailed; tools/design/R147_AII_WAVE2.md). The rules, with no TaleWorlds
    /// or AI Influence types (AiiHailRulesTests): which roadside scenes hail a passer-by, when (never nagging), and what the
    /// person is told as their own reason when AI Influence brings them up to the player (Scene.ApproachPlayer, 600 characters).
    /// Every situation is the scene's real state; nothing is invented.
    /// </summary>
    public static class AiiHailRules
    {
        public const string HelpAction = "cwe_help_here";
        public const int SituationCap = 600;
        /// <summary>The player passes within this of the person; at a walk or on foot; no hail within <see cref="GapSeconds"/>
        /// of the last; never the same kind twice in a row.</summary>
        public const float HailMetres = 30f, MaxSpeed = 4f, GapSeconds = 240f;

        /// <summary>The roadside scenes (Happenings' kind names) whose person hails a passer-by, with a help our scripted talk
        /// already gives: the wheel mended, the wound tended, food, alms, the child walked home.</summary>
        public static readonly string[] Kinds = { "BrokenWagon", "Wounded", "Refugees", "Pilgrims", "LostChild" };

        public static bool Hails(string kind) => kind != null && Array.IndexOf(Kinds, kind) >= 0;

        /// <summary>May this scene hail the player now?</summary>
        public static bool MayHail(string kind, float metres, float playerSpeed, float secondsSinceLast, string lastKind, bool busy)
        {
            if (!Hails(kind) || busy) return false;
            if (metres > HailMetres || playerSpeed >= MaxSpeed) return false;
            if (secondsSinceLast < GapSeconds) return false;
            return kind != lastKind;
        }

        /// <summary>What is known of the scene, for its situation.</summary>
        public struct SceneIn
        {
            public string Kind;
            /// <summary>Where, as a person says it: "on the road a kilometre east of Calioc".</summary>
            public string Where;
            public string Village, Goal, Home, Near;   // refugees' burned village and where they go; the child's home; near what
            public string Winner, Loser;              // the wounded man's fight, if it was one we know
        }

        private const string Tail = " Do not invent other troubles. If the traveller agrees to help, use mod:" + HelpAction + ".";

        /// <summary>The person's own reason for walking up to the player (English: AI Influence's prompt), under
        /// <see cref="SituationCap"/>; "" for a kind that doesn't hail.</summary>
        public static string Situation(SceneIn s)
        {
            string where = string.IsNullOrEmpty(s.Where) ? "on the road" : s.Where;
            string text;
            switch (s.Kind)
            {
                case "BrokenWagon":
                    text = $"You are a carter. Your wagon's axle broke in a rut {where}; your goods for market lie in the mud and you cannot lift the wagon alone. " +
                           "A traveller is coming along the road. You wave them down and ask them to help you with the wheel.";
                    break;
                case "Wounded":
                    text = $"You were wounded in a fight {where}" +
                           (!string.IsNullOrEmpty(s.Winner) && !string.IsNullOrEmpty(s.Loser) ? $": {s.Winner} broke {s.Loser}, and you were with {s.Loser}" : "") +
                           ". You crawled this far, weak and thirsty. A traveller is passing. You call out and beg for water and for someone to look at your wound.";
                    break;
                case "Refugees":
                    text = (!string.IsNullOrEmpty(s.Village) ? $"Raiders burned {s.Village}, your home, and took the grain and the beasts. " : "You lost your home to raiders. ") +
                           $"You are on the road with your family{(!string.IsNullOrEmpty(s.Goal) ? $", making for {s.Goal}" : "")}, and the children have not eaten since the fire. " +
                           "A traveller with a well-fed company passes. You ask them for food for the children.";
                    break;
                case "Pilgrims":
                    text = $"You are a pilgrim walking to pray{(!string.IsNullOrEmpty(s.Near) ? $", out from {s.Near}" : "")}, {where}. " +
                           "A traveller passes. You greet them in peace and ask for a few coins for the long road.";
                    break;
                case "LostChild":
                    text = $"You are a child{(!string.IsNullOrEmpty(s.Home) ? $" from {s.Home}" : "")}, lost {where}; you are scared and have been crying. " +
                           $"A traveller comes by. You ask them to take you home{(!string.IsNullOrEmpty(s.Home) ? $" to {s.Home}" : "")}.";
                    break;
                default:
                    return "";
            }
            if (text.Length + Tail.Length > SituationCap) text = AiiRules.Cap(text, SituationCap - Tail.Length);
            return text + Tail;
        }

        /// <summary>"on the road about 1 km east of Calioc" from the distance and compass word to the nearest settlement; "on the
        /// road" with none.</summary>
        public static string Where(string near, float metres, string compass)
        {
            if (string.IsNullOrEmpty(near)) return "on the road";
            if (metres < 400f) return $"on the road by {near}";
            return $"on the road {AiiRules.Distance(metres)} {compass ?? "out"} of {near}";
        }
    }
}
