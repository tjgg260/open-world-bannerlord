using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Properties
{
    /// <summary>
    /// Your children's own lines (battle_settings children_lines; PropertiesBehavior's "not yet"). Native has no talk with a hero child -- they never stand in a
    /// location -- so the children of your clan that Court places in your hall and house (property_children) greet you and talk, by their age (7-9, 10-13,
    /// 14-17) and what is true of them and of the world:
    /// <list type="bullet">
    /// <item>"How are your lessons going?": the skill the child is best at, as the tutor would have it;</item>
    /// <item>"What have you been up to today?": by age and by the settlement;</item>
    /// <item>"Do you know what is happening beyond the walls?" (from 8): the realm's wars as the child has heard them;</item>
    /// <item>"Here, a little something" (5 denars): a gift and a little warmth between you (relation +1);</item>
    /// <item>"Come, let me show you something useful" (from 7; once a day each): a little experience in a skill that suits the age.</item>
    /// </list>
    /// </summary>
    public static class ChildTalk
    {
        public static int Talks { get; private set; }
        public static int Taught { get; private set; }
        private static readonly Dictionary<string, int> TaughtOn = new Dictionary<string, int>();
        private static readonly Random Rng = new Random(41);

        private static Hero Child
        {
            get
            {
                if (!BattleSettings.ChildrenLines) return null;
                Hero h = Hero.OneToOneConversationHero;
                return h != null && h.IsChild && h.Clan == Clan.PlayerClan && h.IsAlive ? h : null;
            }
        }

        private static string Parent => Hero.MainHero.IsFemale ? "Mother" : "Father";

        private static int Today => (int)Math.Floor(CampaignTime.Now.ToDays);

        internal static void AddDialogs(CampaignGameStarter s)
        {
            s.AddDialogLine("cwe_child_start", "start", "cwe_child_options", "{=!}{CWE_CHILD_SAY}", Greet, () => Talks++, 400);
            s.AddPlayerLine("cwe_child_lessons", "cwe_child_options", "cwe_child_say", "{=!}How are your lessons going?", () => Child != null, Lessons, 400);
            s.AddPlayerLine("cwe_child_day", "cwe_child_options", "cwe_child_say", "{=!}What have you been up to today?", () => Child != null, Day, 400);
            s.AddPlayerLine("cwe_child_war", "cwe_child_options", "cwe_child_say", "{=!}Do you know what is happening beyond the walls?", () => Child != null && Child.Age >= 8f, War, 400);
            s.AddPlayerLine("cwe_child_gift", "cwe_child_options", "cwe_child_say", "{=!}Here, a little something for you. (5{GOLD_ICON})", () => Child != null && Hero.MainHero.Gold >= 5, Gift, 400);
            s.AddPlayerLine("cwe_child_teach", "cwe_child_options", "cwe_child_say", "{=!}Come, let me show you something useful.",
                () => Child != null && Child.Age >= 7f && !(TaughtOn.TryGetValue(Child.StringId, out int d) && d == Today), Teach, 400);
            s.AddDialogLine("cwe_child_say", "cwe_child_say", "cwe_child_options", "{=!}{CWE_CHILD_SAY}", null, null, 400);
            s.AddPlayerLine("cwe_child_bye", "cwe_child_options", "close_window", "{=!}Off you go, then.", () => Child != null, null, 300);
        }

        private static void Say(string text) => MBTextManager.SetTextVariable("CWE_CHILD_SAY", text);

        private static string Pick(params string[] lines) => lines[Rng.Next(lines.Length)];

        private static int Band(Hero h) => h.Age < 10f ? 0 : h.Age < 14f ? 1 : 2;

        private static bool Greet()
        {
            Hero h = Child;
            if (h == null) return false;
            string p = Parent;
            bool late = Campaign.Current.IsNight;
            string[] lines;
            switch (Band(h))
            {
                case 0:
                    lines = late
                        ? new[] { $"{p}! I'm not asleep. I'm only lying down with my eyes shut.", $"{p}... is it morning already?" }
                        : new[] { $"{p}! You're back! Did you bring me anything?", $"{p}, {p}! Watch me -- look how fast I can run!", $"You've been away for ever. I counted the days on the wall." };
                    break;
                case 1:
                    lines = late
                        ? new[] { $"{p}. It's late. I was only reading.", "I couldn't sleep. The house is too quiet when you are away." }
                        : new[] { $"Oh. {p}. I was just coming to find you.", $"{p}, tutor says I'm to read the whole of the old chronicle by the new moon. Is that fair?", "You look tired. Did the roads go badly?" };
                    break;
                default:
                    lines = late
                        ? new[] { $"{p}. I had hoped to speak with you, but not at this hour.", "Can't sleep either? There is too much to think about." }
                        : new[] { $"{p}. I'm glad you're home; there are things I would like to ask.", $"{p}. People look at me differently now, when I walk through the hall. Is that how it begins?", "Welcome home. The steward has been keeping me from the accounts, but I've read them anyway." };
                    break;
            }
            Say(Pick(lines));
            return true;
        }

        private static void Lessons()
        {
            Hero h = Child;
            if (h == null) return;
            SkillObject best = null;
            int bestValue = -1;
            foreach (SkillObject sk in new[] { DefaultSkills.OneHanded, DefaultSkills.TwoHanded, DefaultSkills.Polearm, DefaultSkills.Bow, DefaultSkills.Crossbow, DefaultSkills.Throwing, DefaultSkills.Riding, DefaultSkills.Athletics, DefaultSkills.Crafting, DefaultSkills.Scouting, DefaultSkills.Tactics, DefaultSkills.Roguery, DefaultSkills.Charm, DefaultSkills.Leadership, DefaultSkills.Trade, DefaultSkills.Steward, DefaultSkills.Medicine, DefaultSkills.Engineering })
            {
                int v = h.GetSkillValue(sk);
                if (v > bestValue) { bestValue = v; best = sk; }
            }
            string name = best?.Name.ToString() ?? "reading";
            string p = Parent;
            switch (Band(h))
            {
                case 0: Say(Pick($"Tutor says I have a knack for {name}, {p}! And I only fell asleep in the lesson once this week.", $"I like {name} best. Nobody else in the nursery can do it as well as me.")); break;
                case 1: Say(Pick($"Tutor makes me drill {name} till dark. I'm rather good at it, he says, though he'd never tell me to my face.", $"{name} I can do. Letters, I can't be doing with.")); break;
                default: Say(Pick($"I have a head for {name}, {p}, and I'd like to do more with it than the tutor allows.", $"{name}, mostly. Tutor says there is nothing more he can teach me; I think he means he is tired of my questions.")); break;
            }
        }

        private static void Day()
        {
            Hero h = Child;
            if (h == null) return;
            string where = Settlement.CurrentSettlement?.Name?.ToString() ?? "the house";
            switch (Band(h))
            {
                case 0:
                    Say(Pick("I chased the geese in the yard and the cook shouted at me!", "I counted all the steps up to the gallery. There are forty-one.", "I played at knights with the stable boy. I won. He says I cheated.", $"We went down to the market in {where}, and a man gave me a honey cake for nothing."));
                    break;
                case 1:
                    Say(Pick("I watched the guards drill. The captain says I stand like a sack of oats.", $"I was meant to be at my lessons, but I was down at the market in {where}... you won't tell the tutor?", "I helped in the kitchen. The cook let me stir the pot, and then I burned my thumb."));
                    break;
                default:
                    Say(Pick($"I sat in the hall and listened to petitioners. Is it always so slow in {where}?", "I rode out with the steward and watched him settle accounts. It was dull, but I learned a good deal.", "I walked the walls with the captain of the guard. He talks of nothing but how things were in his day."));
                    break;
            }
        }

        private static void War()
        {
            Hero h = Child;
            if (h == null) return;
            IFaction mine = Hero.MainHero.MapFaction;
            string enemy = null;
            try { enemy = Kingdom.All.Where(k => k != mine && mine != null && mine.IsAtWarWith(k)).Select(k => k.Name.ToString()).FirstOrDefault(); } catch (Exception) { }
            string p = Parent;
            if (enemy != null)
                Say(Band(h) == 0 ? $"Tutor says we are at war with {enemy}. Will you have to go and fight, {p}? Promise you'll come back." : $"We are at war with {enemy}, aren't we? I hear the servants talk. Don't tell me it's nothing, {p}.");
            else
                Say(Band(h) == 0 ? "Tutor says it is quiet outside. I think that's boring." : "All is quiet, they say. Tutor says the quiet never lasts, and that it's the best time to prepare.");
        }

        private static void Gift()
        {
            Hero h = Child;
            if (h == null || Hero.MainHero.Gold < 5) return;
            try
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, h, 5, true);
                ChangeRelationAction.ApplyPlayerRelation(h, 1, false, false);
            }
            catch (Exception e) { Log.Info($"properties: a child's gift {e.GetType().Name}: {e.Message}"); }
            Say(Band(h) == 0 ? "Five whole denars! I shall buy honey cakes... and a wooden sword... and more honey cakes!" : Band(h) == 1 ? "Thank you. I'll save it. Perhaps for a book." : "You needn't have. But thank you -- it's the thought that counts, they say.");
        }

        private static void Teach()
        {
            Hero h = Child;
            if (h == null) return;
            TaughtOn[h.StringId] = Today;
            SkillObject skill = Band(h) == 0 ? DefaultSkills.Athletics : Band(h) == 1 ? DefaultSkills.OneHanded : DefaultSkills.Leadership;
            try { h.AddSkillXp(skill, 25f); Taught++; }
            catch (Exception e) { Log.Info($"properties: teaching a child {e.GetType().Name}: {e.Message}"); }
            Say(Band(h) == 0 ? "Like this? Show me again -- again!" : Band(h) == 1 ? "Elbow in, point up, step through. Like that? My arm aches already." : "You make it sound so simple. I'll think about it tonight.");
        }
    }
}
