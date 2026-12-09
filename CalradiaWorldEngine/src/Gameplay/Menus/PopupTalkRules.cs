using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Menus
{
    /// <summary>
    /// Other mods' popups as talk (mod compatibility workstream 2; switch mod_popups_as_talk; tools/design/MOD_MENUS_AS_TALK.md "Popups").
    /// When a mod shows a popup over the world (an inquiry with buttons, or a list to pick one from), a person near the player says it,
    /// and its buttons become the player's lines. Pure: which popups become talk, what the person says and what the player may answer, so
    /// it is tested offline (xUnit PopupTalkRulesTests).
    /// </summary>
    public static class PopupTalkRules
    {
        /// <summary>The most choices a popup may offer as talk; a longer list stays a popup.</summary>
        public const int MaxChoices = 8;

        /// <summary>
        /// Code that is not a gameplay mod's: the game, its DLC, our own mod, and the shared libraries whose popups are settings and
        /// error windows (MCM, ButterLib, UIExtenderEx, Better Exception Window, Harmony, .NET). Their popups always stay popups.
        /// </summary>
        private static readonly string[] NotAMod =
        {
            "TaleWorlds.", "SandBox", "StoryMode", "NavalDLC", "CalradiaWorldEngine", "Bannerlord.UIExtenderEx", "Bannerlord.ButterLib",
            "Bannerlord.BLSE", "Bannerlord.ModuleManager", "MCM", "MCMv5", "BetterExceptionWindow", "0Harmony", "Harmony", "mscorlib", "System",
            "Microsoft.", "Mono.", "netstandard",
        };

        /// <summary>Whether a popup shown from this assembly (its simple name) is a gameplay mod's.</summary>
        public static bool IsFromMod(string assembly)
        {
            if (string.IsNullOrEmpty(assembly)) return false;
            foreach (string p in NotAMod) if (assembly.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        public enum Why { Talk, NotAMod, NotInWorld, Busy, Timed, ManyPicks, TooManyChoices, NoChoices, NobodyNear }

        /// <summary>
        /// Whether a popup becomes talk. It stays a popup when: it is not a gameplay mod's; the player is not walking the world (a
        /// screen, a battle, a conversation already); it has a timer (it needs an answer before the time runs out); it asks for more
        /// than one pick or offers more than MaxChoices; it offers nothing to pick; or nobody is near to say it.
        /// </summary>
        public static Why Decide(bool fromMod, bool inWorld, bool busy, bool timed, int minPicks, int maxPicks, int choices, bool someoneNear)
        {
            if (!fromMod) return Why.NotAMod;
            if (!inWorld) return Why.NotInWorld;
            if (busy) return Why.Busy;
            if (timed) return Why.Timed;
            if (maxPicks > 1 || minPicks > 1) return Why.ManyPicks;
            if (choices > MaxChoices) return Why.TooManyChoices;
            if (choices < 1) return Why.NoChoices;
            if (!someoneNear) return Why.NobodyNear;
            return Why.Talk;
        }

        /// <summary>What the person says: the popup's text, else its title; a title the text does not already carry leads it.</summary>
        public static string Say(string title, string text)
        {
            title = (title ?? "").Trim().TrimEnd('.', ' ');
            text = (text ?? "").Trim();
            if (text.Length == 0) return title;
            if (title.Length == 0 || text.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0) return text;
            return title + ". " + text;
        }

        /// <summary>A choice the player may say: its words and which of the popup's answers it is.</summary>
        public struct Choice
        {
            public string Text;
            public int Answer;   // -1: the popup's "yes" (affirmative), -2: its "no" (negative), 0..n: the n-th element of a pick list
        }

        /// <summary>
        /// The player's lines for a popup with buttons: its "yes" and "no" when shown, in that order; a popup that shows neither
        /// (a notice) gets one line, "I see.", that answers "yes".
        /// </summary>
        public static List<Choice> ButtonChoices(bool yesShown, string yesText, bool noShown, string noText)
        {
            var c = new List<Choice>(2);
            if (yesShown) c.Add(new Choice { Text = Words(yesText, "Yes."), Answer = -1 });
            if (noShown) c.Add(new Choice { Text = Words(noText, "No."), Answer = -2 });
            if (c.Count == 0) c.Add(new Choice { Text = "I see.", Answer = -1 });
            return c;
        }

        /// <summary>
        /// The player's lines for a pick list (one pick): each enabled element, in order, then "Never mind." (the popup's "no") when it
        /// may be left. Disabled elements are not offered.
        /// </summary>
        public static List<Choice> PickChoices(IList<string> titles, IList<bool> enabled, bool mayLeave, string noText)
        {
            var c = new List<Choice>();
            for (int i = 0; i < titles.Count; i++)
                if (enabled == null || i >= enabled.Count || enabled[i]) c.Add(new Choice { Text = Words(titles[i], "That one."), Answer = i });
            if (mayLeave) c.Add(new Choice { Text = Words(noText, "Never mind."), Answer = -2 });
            return c;
        }

        /// <summary>How many choices a pick list offers as talk (its enabled elements; the leave line not counted).</summary>
        public static int PickCount(IList<bool> enabled, int count)
        {
            if (enabled == null) return count;
            int n = 0;
            for (int i = 0; i < count && i < enabled.Count; i++) if (enabled[i]) n++;
            return n;
        }

        private static string Words(string s, string fallback) => string.IsNullOrWhiteSpace(s) ? fallback : s.Trim();

        private static readonly string[] Acks = { "So be it.", "Very well.", "Aye." };

        /// <summary>The person's last words after the player's answer (the popup's own code then runs).</summary>
        public static string Ack(int seed) => Acks[(int)((uint)seed % (uint)Acks.Length)];
    }
}
