using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Companions
{
    /// <summary>
    /// The campfire (WISHLIST_SOCIETY_WAR.md 5): resting in camp (cwe_camp), "Sit by the fire with your companions" lays
    /// a fire at the player's feet and opens a conversation with the one or two companions nearest -- both speak (a
    /// native multi-agent conversation): a companion tells how he came to be on the road (the native wanderer
    /// backstories, wanderer_strings' backstory_a/b/c for his template), gives his opinion of the last thing you did
    /// (Deeds; by his traits) and the other answers him; good night raises the relation with each (once a day). The camp
    /// is made again when the talk ends.
    /// </summary>
    public static class Campfire
    {
        public const string Options = "cwe_fire_options";

        private static Agent _a, _b;
        internal static readonly bool WorldStateA = WorldStatics.Register("Campfire._a", () => _a = null, () => _a != null ? 1 : 0);
        internal static readonly bool WorldStateB = WorldStatics.Register("Campfire._b", () => _b = null, () => _b != null ? 1 : 0);
        private static GameEntity _fire;
        internal static readonly bool WorldStateFire = WorldStatics.Register("Campfire._fire", () => _fire = null, () => _fire != null ? 1 : 0);
        private static bool _fromCamp;
        private static readonly Dictionary<Hero, CampaignTime> Warmed = new Dictionary<Hero, CampaignTime>();

        public static bool Active { get; private set; }
        public static int Sittings { get; private set; }
        public static int RelationGains { get; private set; }
        public static Hero First => (_a?.Character as CharacterObject)?.HeroObject;
        public static Hero Second => (_b?.Character as CharacterObject)?.HeroObject;

        /// <summary>The companions near enough to sit with (nearest first).</summary>
        public static List<Agent> Companions()
        {
            Banter b = Banter.Instance;
            Agent me = Mission.Current?.MainAgent;
            if (b == null || me == null) return new List<Agent>();
            return b.NearCompanions().OrderBy(a => (a.Position - me.Position).LengthSquared).ToList();
        }

        /// <summary>From the camp menu: leave it (the camp is made again after the talk) and sit down.</summary>
        internal static void FromCampMenu()
        {
            List<Agent> near = Companions();
            if (near.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage("None of your companions is near enough to sit with."));
                return;
            }
            Pacing.CampRest.BreakCamp(null);
            _fromCamp = true;
            if (!Begin(near[0], near.Count > 1 ? near[1] : null))
            {
                _fromCamp = false;
                Pacing.CampRest.TryRest();
            }
        }

        /// <summary>Sits down with one or two companions: the fire, then the talk. False if it could not start.</summary>
        public static bool Begin(Agent a, Agent b)
        {
            Conversation.OpenWorldConversations talks = Conversation.OpenWorldConversations.Instance;
            if (a == null || !a.IsActive() || talks == null || Campaign.Current.ConversationManager.IsConversationInProgress) return false;
            _a = a;
            _b = b != null && b.IsActive() && b != a ? b : null;
            Active = true;
            LayFire();
            Campaign.Current.ConversationManager.ConversationEndOneShot += End;
            if (!talks.StartTalk(a))
            {
                Active = false;
                Campaign.Current.ConversationManager.ConversationEndOneShot -= End;
                PutOut();
                return false;
            }
            Sittings++;
            Log.Info($"campfire: sitting with {First?.Name}{(Second != null ? " and " + Second.Name : "")}");
            return true;
        }

        /// <summary>The camp to make again once the talk is really over (native's EndConversation fires the one-shot before it
        /// clears IsConversationInProgress, so CampRest.TryRest from End() always refused: "Not while talking.").</summary>
        internal static bool RemakeCamp;

        private static void End()
        {
            Active = false;
            PutOut();
            Log.Info("campfire: the talk is over");
            if (_fromCamp)
            {
                _fromCamp = false;
                RemakeCamp = true;
            }
            _a = _b = null;
        }

        private static void LayFire()
        {
            try
            {
                Agent me = Mission.Current.MainAgent;
                Vec2 f = me.LookDirection.AsVec2.LengthSquared > 1e-4f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
                Vec2 p = me.Position.AsVec2 + f * 2.2f;
                MatrixFrame frame = MatrixFrame.Identity;
                frame.origin = new Vec3(p.x, p.y, Mission.Current.Scene.GetTerrainHeight(p, true));
                _fire = GameEntity.Instantiate(Mission.Current.Scene, "burning_campfire", frame);
            }
            catch (Exception e)
            {
                _fire = null;
                Log.Info($"campfire: no fire prefab ({e.GetType().Name})");
            }
        }

        private static void PutOut()
        {
            if (_fire != null) _fire.Remove(0);
            _fire = null;
        }

        // ---- the conversation (CompanionsBehavior registers the flows)

        private static bool IsA(IAgent x) => x == _a;
        private static bool IsB(IAgent x) => _b != null && x == _b;
        private static bool IsMain(IAgent x) => x == Mission.Current?.MainAgent;

        internal static void AddDialogs(CampaignGameStarter starter)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 400)
                .NpcLine(new TextObject("{=!}{CWE_FIRE_OPEN}"), IsA, IsMain).Condition(() => StartCondition(true))
                .NpcLine(new TextObject("{=!}{CWE_FIRE_QUIP}"), IsB, IsA)
                .GotoDialogState(Options));
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow("start", 400)
                .NpcLine(new TextObject("{=!}{CWE_FIRE_OPEN}"), IsA, IsMain).Condition(() => StartCondition(false))
                .GotoDialogState(Options));
            cm.AddDialogFlow(DialogFlow.CreateDialogFlow(Options, 400)
                .BeginPlayerOptions()
                    .PlayerOption(new TextObject("{=!}Tell me how you came to be on the road."), IsA).Condition(StoryCondition)
                        .NpcLine(new TextObject("{=!}{CWE_STORY_1}"), IsA, IsMain)
                        .NpcLine(new TextObject("{=!}{CWE_STORY_2}"), IsA, IsMain)
                        .GotoDialogState(Options)
                    .PlayerOption(new TextObject("{=!}What do you make of {CWE_DEED}?"), IsA).Condition(() => DeedCondition(true))
                        .NpcLine(new TextObject("{=!}{CWE_DEED_A}"), IsA, IsMain)
                        .NpcLine(new TextObject("{=!}{CWE_DEED_B}"), IsB, IsA)
                        .GotoDialogState(Options)
                    .PlayerOption(new TextObject("{=!}What do you make of {CWE_DEED}?"), IsA).Condition(() => DeedCondition(false))
                        .NpcLine(new TextObject("{=!}{CWE_DEED_A}"), IsA, IsMain)
                        .GotoDialogState(Options)
                    .PlayerOption(new TextObject("{=!}Good night."), IsA)
                        .NpcLine(new TextObject("{=!}Good night, {CWE_PLAYER}. Wake me if anything moves out there."), IsA, IsMain)
                        .Consequence(Finish)
                        .CloseDialog()
                .EndPlayerOptions());
        }

        private static bool StartCondition(bool withSecond)
        {
            if (!Active || Campaign.Current.ConversationManager.OneToOneConversationAgent != _a) return false;
            if (withSecond != (_b != null && _b.IsActive())) return false;
            if (withSecond && !Campaign.Current.ConversationManager.ConversationAgents.Contains(_b))
            {
                Campaign.Current.ConversationManager.AddConversationAgents(new List<IAgent> { _b }, true);
            }
            Hero a = First;
            MBTextManager.SetTextVariable("CWE_PLAYER", Hero.MainHero.FirstName);
            MBTextManager.SetTextVariable("CWE_FIRE_OPEN", Pick(a,
                ("Sit, {CWE_PLAYER}. The fire's warm and the night is long.", null, 0),
                ("Pull up a log. There's a little wine left, if you don't mind it sour.", "generosity", 1),
                ("Sit down, captain. I'll keep one eye on the dark.", "calculating", 1),
                ("Join us. It's been a hard road.", "mercy", 1)));
            if (withSecond)
            {
                MBTextManager.SetTextVariable("CWE_FIRE_QUIP", Pick(Second,
                    ("Careful. Once he starts talking, the night gets longer.", null, 0),
                    ("Don't let him tell the bear story again.", null, 0),
                    ("Mind the sparks. I'm attached to this cloak.", "calculating", 1)));
            }
            return true;
        }

        private static bool StoryCondition()
        {
            (string one, string two) = Backstory(First);
            MBTextManager.SetTextVariable("CWE_STORY_1", one);
            MBTextManager.SetTextVariable("CWE_STORY_2", two);
            return true;
        }

        /// <summary>A companion's story in two lines: a wanderer's native backstory (backstory_a/b/c for his template),
        /// else a few words on his culture and trade.</summary>
        public static (string, string) Backstory(Hero h)
        {
            string tpl = h?.Template?.StringId;
            string a = Text("backstory_a", tpl), b = Text("backstory_b", tpl), c = Text("backstory_c", tpl);
            if (a != null) return (a, b != null ? b + (c != null ? " " + c : "") : "That's the long and the short of it.");
            string culture = h?.Culture?.Name?.ToString() ?? "far away";
            return ($"Not much to tell. I'm from {culture} country. I left when there was nothing left to stay for.",
                    "The road pays better than the plough, most days. And you don't have to bury anyone on the road. Usually.");
        }

        private static string Text(string id, string variation)
        {
            if (variation == null) return null;
            try
            {
                if (!GameTexts.TryGetText(id, out TextObject t, variation) || t == null) return null;
                t.SetTextVariable("PLAYER", Hero.MainHero.FirstName);
                string s = t.ToString();
                return string.IsNullOrWhiteSpace(s) || s.Contains("{") ? null : s;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool DeedCondition(bool withSecond)
        {
            if (withSecond != (_b != null && _b.IsActive())) return false;
            Deed d = Deeds.Latest(5f);
            if (d == null) return false;
            MBTextManager.SetTextVariable("CWE_DEED", d.Kind == DeedKind.Raid ? $"what we did at {d.Who}" : d.Kind == DeedKind.Execution ? $"what happened to {d.Who}"
                : d.Kind == DeedKind.Victory ? $"the fight with {d.Who}" : $"how it went against {d.Who}");
            MBTextManager.SetTextVariable("CWE_DEED_A", Opinion(First, d));
            if (withSecond) MBTextManager.SetTextVariable("CWE_DEED_B", Answer(Second, d));
            return true;
        }

        /// <summary>A companion's view of a deed, by his character.</summary>
        public static string Opinion(Hero h, Deed d)
        {
            switch (d.Kind)
            {
                case DeedKind.Victory:
                    return Pick(h, ("We won. That's what matters. Though I lost a friend's son out there.", null, 0),
                        ("A fine fight. I'd ride with you against anyone after that.", "valor", 1),
                        ("Too many dead for a road and a few carts.", "mercy", 1),
                        ("We took what they had. A good day's trade, in its way.", "calculating", 1));
                case DeedKind.Defeat:
                    return Pick(h, ("We were beaten. It happens. What matters is what we do next.", null, 0),
                        ("I keep seeing their charge. We should have stood.", "valor", 1),
                        ("We misjudged them. Scouts first, next time.", "calculating", 1));
                case DeedKind.Raid:
                    return Pick(h, ("It filled the wagons. I won't pretend I'm proud of it.", null, 0),
                        ("I saw a child hide in the well. I'll see her for a long time.", "mercy", 1),
                        ("It's what armies do. The lords will burn ours tomorrow.", "mercy", -1),
                        ("Raiding villages is no way to win a name, {CWE_PLAYER}.", "honor", 1));
                default:
                    return Pick(h, ("It's done. I'd rather not talk about it.", null, 0),
                        ("You had a captive's life in your hands and threw it away. That isn't justice.", "honor", 1),
                        ("He'd have come back with an army. Better now than later.", "calculating", 1),
                        ("Some men will fear you for it. Some will hate you.", "mercy", 1));
            }
        }

        private static string Answer(Hero h, Deed d) =>
            d.Kind == DeedKind.Raid || d.Kind == DeedKind.Execution
                ? Pick(h, ("Leave the captain be. We all chose to ride with this company.", null, 0),
                    ("I agree with you, for once.", "mercy", 1),
                    ("You'd rather we starved? Grow up.", "mercy", -1))
                : Pick(h, ("Drink. Tomorrow comes either way.", null, 0),
                    ("I'll drink to that.", "generosity", 1),
                    ("Keep your voice down. Sound carries at night.", "calculating", 1));

        /// <summary>The first line whose trait fits the hero (the 60% of the time a trait line exists), else the generic.</summary>
        private static string Pick(Hero h, params (string Text, string Trait, int Sign)[] lines)
        {
            var fit = lines.Where(l => l.Trait != null && h != null && Math.Sign(h.GetTraitLevel(Traits.Of(l.Trait))) == l.Sign).ToList();
            var any = lines.Where(l => l.Trait == null).ToList();
            var from = fit.Count > 0 && (any.Count == 0 || MBRandom.RandomFloat < 0.6f) ? fit : any;
            string s = from[MBRandom.RandomInt(from.Count)].Text;
            return s.Replace("{CWE_PLAYER}", Hero.MainHero.FirstName?.ToString() ?? "captain");
        }

        /// <summary>Good night: a relation point with each companion at the fire (once a day each).</summary>
        public static void Finish()
        {
            foreach (Hero h in new[] { First, Second })
            {
                if (h == null || h == Hero.MainHero) continue;
                if (Warmed.TryGetValue(h, out CampaignTime t) && t.ElapsedDaysUntilNow < 1f) continue;
                Warmed[h] = CampaignTime.Now;
                ChangeRelationAction.ApplyPlayerRelation(h, 1, false, true);
                RelationGains++;
            }
        }

        /// <summary>Tests: tonight's relation gains forgotten.</summary>
        public static void ResetForTest() => Warmed.Clear();
    }
}
