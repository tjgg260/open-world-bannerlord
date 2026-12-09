using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// News travels physically (WISHLIST_SOCIETY_WAR.md section 1), behind battle_settings news_physical=1. A world
    /// event's chat line no longer shows the moment it happens anywhere on the map; it shows when the news reaches
    /// the player, with where it came from and how old it is:
    /// <list type="bullet">
    /// <item>seen: the player is within <see cref="KnowledgeBehavior.PlayerWitnessRange"/> map units of it (the native
    /// line, at once);</item>
    /// <item>their own doings (their hero, party, clan's deeds they took part in): at once, as natively;</item>
    /// <item>said in a settlement: entering one, the player hears up to <see cref="OnEntry"/> pieces of its talk, and
    /// one more each hour they stay;</item>
    /// <item>told: in conversation (AskDialogue, "Any news?");</item>
    /// <item>their realm's news: by a courier rider (Couriers, messengers=1), else after the time a rider would take
    /// from where it happened (<see cref="RiderUnitsPerHour"/>).</item>
    /// </list>
    /// Also with news_physical: the encyclopedia's "last seen" of a lord is what the player last heard (their own
    /// sightings, what they were told), not the lord's live position; and the map notices that only repeat a chat line
    /// (war, peace, a siege, a fief taken, a death, an army) are not shown, since the news itself arrives as above.
    /// Offers (marriage, ransom, peace, vassalage...) go to Couriers with messengers=1, else are left native.
    /// Decisions taken (doc section 1, defaults): the kingdom screen and the encyclopedia otherwise stay live truth;
    /// no town criers yet; news is heard on entering a settlement and when asked, not barked in passing.
    /// </summary>
    internal static class PlayerNews
    {
        public static int OnEntry = 3;
        public static float RiderUnitsPerHour = 11f;
        public static int Delivered { get; private set; }
        public static int NoticesHeld { get; private set; }
        public static string LastDelivered { get; private set; } = "";

        private static readonly HashSet<string> InformationalNotices = new HashSet<string>
        {
            "WarMapNotification", "PeaceMapNotification", "SettlementOwnerChangedMapNotification", "SettlementUnderSiegeMapNotification",
            "DeathMapNotification", "ArmyDispersionMapNotification", "KingdomDestroyedMapNotification",   // (ArmyCreation stays: the kingdom layer's messenger brings it)
            "SettlementRebellionMapNotification", "ChildBornMapNotification", "HeirComeOfAgeMapNotification",
        };

        public static bool On => BattleSettings.NewsPhysical && KnowledgeBehavior.Active;

        public static void ApplyPatches(Harmony h)
        {
            KnowledgeBehavior.FactAdded += OnFactAdded;
            KnowledgeBehavior.PlayerEnteredSettlement += OnPlayerEntered;
            Alive.Crier.Heard += OnCrierHeard;
            TryPatch(h, AccessTools.Method(typeof(CampaignInformationManager), nameof(CampaignInformationManager.NewMapNoticeAdded)), nameof(MapNoticePrefix));
            TryPatch(h, AccessTools.Method(typeof(Helpers.HeroHelper), nameof(Helpers.HeroHelper.GetLastSeenText)), nameof(LastSeenPrefix));
        }

        private static void TryPatch(Harmony h, MethodBase target, string prefix)
        {
            if (target == null) { Log.Info($"knowledge: {prefix} target not found"); return; }
            try { h.Patch(target, prefix: new HarmonyMethod(typeof(PlayerNews), prefix)); }
            catch (Exception e) { Log.Info($"knowledge: patching for {prefix} failed: {e.Message}"); }
        }

        /// <summary>The native chat line shows at once: news off, or the player saw it, or it is their own doing.</summary>
        public static bool ShowsAtOnce(Fact f)
        {
            if (!On) return true;
            return f.PlayerKnows && f.PlayerHeard >= f.When - 0.01;
        }

        private static void OnFactAdded(Fact f)
        {
            if (!On || MobileParty.MainParty == null) return;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            float d = (MobileParty.MainParty.Position.ToVec2() - new Vec2(f.X, f.Y)).Length;
            if (d < KnowledgeBehavior.PlayerWitnessRange) { k.PlayerLearn(f, "you saw it"); return; }
            if (f.ByPlayer || f.AboutPlayer && !f.PlayerRealm) { k.PlayerLearn(f, "you"); return; }
            if (f.PlayerRealm || f.Importance == Importance.Realm && f.Factions.Contains(Hero.MainHero?.MapFaction?.StringId ?? "-"))
            {
                if (Couriers.On) Couriers.SendNews(f);
                else
                {
                    f.PlayerDue = f.When + d / RiderUnitsPerHour;
                    f.PlayerDueSource = "word reached you from " + (Settlement.Find(f.Settlement ?? "")?.Name?.ToString() ?? "afar");
                }
            }
        }

        /// <summary>The player heard a proclamation from a town crier (crier_news): the realm's news it cries is now in the journal,
        /// from the crier, and the held-back chat line is not told a second time by a rider or in the next town.</summary>
        /// <summary>The reading just heard matched a held-back fact (Crier.Learn then adds nothing of its own).</summary>
        public static bool CrierMatched { get; private set; }

        private static void OnCrierHeard(string townId, string text)
        {
            if (!On || !BattleSettings.CrierNews) return;
            Settlement town = Settlement.Find(townId ?? "");
            if (town == null) return;
            // The reading frees the one fact it was made from (a war cried is that war, not three others of the week);
            // when there is none the crier enters the proclamation's own words himself (Crier.Learn).
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            CrierMatched = false;
            if (k == null) return;
            double made = Alive.Crier.HeardMadeAt.ToHours;
            string realm = town.MapFaction?.StringId ?? "-";
            Fact f = k.Facts.Where(x => !x.PlayerKnows && (x.Importance == Importance.Realm || x.Kind == FactKind.SettlementTaken) && Math.Abs(x.When - made) < 1.0 && x.Factions.Contains(realm))
                .OrderByDescending(x => x.When).FirstOrDefault();
            if (f != null && k.PlayerLearn(f, $"the crier at {town.Name}")) CrierMatched = true;
            Log.Info($"news: heard from the crier at {town.Name}: \"{text}\" ({(CrierMatched ? "a held-back fact now known" : "entered as heard")})");
        }

        /// <summary>The realm's news the player has now read or heard in a town (the crier's reading, the notice board): the held-back
        /// facts of that realm become known, from that source; or the proclamation itself is entered.</summary>
        internal static void LearnRealm(Settlement town, string text, string source)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (!On || k == null || town == null) return;
            string realm = town.MapFaction?.StringId;
            double now = CampaignTime.Now.ToHours;
            int learned = 0;
            foreach (Fact f in k.Facts.Where(x => !x.PlayerKnows && x.Importance == Importance.Realm && realm != null && x.Factions.Contains(realm) && x.AgeHours(now) < 7 * 24)
                         .OrderByDescending(x => x.When).Take(3).ToList())
            {
                if (k.PlayerLearn(f, source)) learned++;
            }
            if (learned == 0 && !string.IsNullOrEmpty(text))
            {
                var f = new Fact { Kind = FactKind.Other, Importance = Importance.Realm, Text = text, Settlement = town.StringId, X = town.Position.ToVec2().x, Y = town.Position.ToVec2().y };
                if (realm != null) f.Factions.Add(realm);
                k.PlayerLearn(k.AddPrivate(f), source);
            }
            Log.Info($"news: heard from {source}: \"{text}\" ({learned} held-back fact(s) now known)");
        }

        private static void OnPlayerEntered(Settlement s)
        {
            if (!On) return;
            TellFrom(s, OnEntry);
        }

        /// <summary>Hourly: what is due reaches the player; in a settlement, one more piece of its talk.</summary>
        public static void Hourly(KnowledgeBehavior k)
        {
            if (!On) return;
            double now = CampaignTime.Now.ToHours;
            foreach (Fact f in k.Facts.Where(x => !x.PlayerKnows && x.PlayerDue > 0 && x.PlayerDue <= now).ToList()) Deliver(f, f.PlayerDueSource);
            Settlement s = MobileParty.MainParty.CurrentSettlement;
            if (s != null) TellFrom(s, 1);
        }

        /// <summary>Up to <paramref name="max"/> things said in a settlement the player hasn't heard: the widest and
        /// newest news first.</summary>
        public static int TellFrom(Settlement s, int max)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || s == null) return 0;
            int n = 0;
            foreach (Fact f in k.HeldBy(s).Where(f => !f.PlayerKnows && f.Kind != FactKind.Sighting).OrderByDescending(f => f.Importance).ThenByDescending(f => f.When).Take(max).ToList())
            {
                Deliver(f, $"In {s.Name} they are saying");
                n++;
            }
            return n;
        }

        /// <summary>The player hears a fact now: the chat line, with its source and age.</summary>
        public static bool Deliver(Fact f, string source)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !k.PlayerLearn(f, source)) return false;
            string line = $"{source}: {f.Text} ({Age(f)})";
            Delivered++;
            LastDelivered = line;
            try
            {
                InformationManager.DisplayMessage(new InformationMessage(line, f.Color != 0 ? Color.FromUint(f.Color) : Colors.White));
            }
            catch (Exception)
            {
            }
            Log.Info("news: " + line);
            return true;
        }

        public static string Age(Fact f)
        {
            double days = (CampaignTime.Now.ToHours - f.When) / 24.0;
            if (days < 0.5) return "today";
            if (days < 1.5) return "yesterday";
            if (days < 13.5) return $"{Math.Round(days):F0} days ago";
            return $"{Math.Round(days / 7.0):F0} weeks ago";
        }

        // ---------------------------------------------------------------- patches

        private static bool MapNoticePrefix(InformationData informationData)
        {
            if (!On || informationData == null) return true;
            if (Couriers.Replaying) return true;
            string type = informationData.GetType().Name;
            if (InformationalNotices.Contains(type))
            {
                NoticesHeld++;
                return false;   // the news itself comes as above
            }
            if (Couriers.On && Couriers.CarryNotice(informationData)) return false;
            return true;
        }

        private static bool LastSeenPrefix(Hero hero, ref TextObject __result)
        {
            if (!On || hero == null || hero.IsDead || hero.Clan == Clan.PlayerClan || hero.PartyBelongedTo == MobileParty.MainParty) return true;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) return true;
            Fact seen = KnowledgeBehavior.LatestSighting(k.PlayerJournal, hero.StringId);
            if (seen == null)
            {
                __result = new TextObject("{=cwe_lastseen_none}You have no word of where {?HERO.GENDER}she{?}he{\\?} is.");
                Helpers.StringHelpers.SetCharacterProperties("HERO", hero.CharacterObject, __result);
                return false;
            }
            Settlement s = Settlement.Find(seen.Settlement ?? "");
            __result = new TextObject("{=cwe_lastseen}Last heard of near {SETTLEMENT}, {AGE} ({SOURCE}).");
            __result.SetTextVariable("SETTLEMENT", s != null ? s.EncyclopediaLinkWithName : new TextObject("{=!}somewhere"));
            __result.SetTextVariable("AGE", Age(seen));
            __result.SetTextVariable("SOURCE", seen.PlayerSource ?? "");
            return false;
        }
    }
}
