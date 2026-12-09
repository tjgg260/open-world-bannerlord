using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// Messengers and letters (WISHLIST_SOCIETY_WAR.md section 2), behind battle_settings messengers=1. A courier is a
    /// real party of two riders (CustomPartyComponent), riding at <see cref="Speed"/> map units an hour (a trot or easy
    /// canter: 3-4 times an army's pace, as medieval couriers against armies), on its own errand
    /// (SetDoNotMakeNewDecisions). In the world PartyPresence shows them as riders like any party; on the map they are
    /// parties like any other, so bandits and enemies can catch them (decision 1: couriers can be intercepted; a lost
    /// courier becomes news itself). A courier keeps to side roads: the native AI passes it by (IgnoreByOtherPartiesTill)
    /// except in an hour when it is seen -- <see cref="InterceptChance"/> each hour an enemy is within
    /// <see cref="InterceptRange"/> -- so most get through and some don't (two riders on the open road were caught
    /// every time in the integration run).
    /// <list type="bullet">
    /// <item><b>Your realm's news</b> (war on your kingdom, your fief besieged, a clan member dead): a herald leaves from
    /// where it happened (the ruler's side for war and peace) and rides to where the sender last knew you were, then
    /// after you; arriving, the rider brings word (PlayerNews.Deliver).</item>
    /// <item><b>Offers</b> (marriage, ransom, peace, alliance, call to war: the map notices that need an answer) ride
    /// the same way and are shown natively on arrival. Mercenary and vassal offers and votes stay with the kingdom
    /// layer (phase4_fixes), which shows them at once.</item>
    /// <item><b>Letters</b> you send (AskDialogue, to a companion or a party of your clan): "come to me" (the party
    /// rides to where you were when the letter arrived) or "ride with me" (it follows you for three days); calls and
    /// meetings first (decision 3, the recommended scope). The rider comes back with the answer. A letter costs
    /// <see cref="CostBase"/> gold and 1 for every <see cref="CostPerUnits"/> map units (decision 4).</item>
    /// </list>
    /// Errands are saved with the knowledge store; a courier whose errand is gone is disbanded. Sending companions on
    /// native missions still uses native timing (decision 2: native for now).
    /// </summary>
    internal static partial class Couriers
    {
        public static float Speed = 11f, ArriveRange = 2f, ChaseRange = 40f;
        public static int CostBase = 20, CostPerUnits = 5;
        /// <summary>Each campaign hour an enemy party is within <see cref="InterceptRange"/> map units: the chance the
        /// courier is seen (open to the native AI's chase for that hour). Tests set it to 0 or 1.</summary>
        public static float InterceptChance = 0.15f, InterceptRange = 6f;
        private static readonly Random Rnd = new Random();

        public sealed class Errand
        {
            public int Id;
            public string Party;
            public string Kind;            // news, notice, letter
            public int Fact;
            public int Notice = -1;        // runtime notice slot (the offer's native data is not saved)
            // couriers_offers_saved: what the offer is made of, saved with the errand and rebuilt after a load (RebuildOffers)
            public string Offer;           // Marriage, Peace or Ransom
            public string OfferA, OfferB;  // the suitor and the maiden, the realm, or the captive (string ids)
            public int OfferGold, OfferDays;   // a peace offer's tribute and its days
            public string OfferText;       // the offer's text as native wrote it
            public string Letter;          // come, follow, meet (at Place), home (to Target in Place; the answer comes back)
            public string Place;           // the settlement a letter names (meet) or goes to (home)
            public string Answer;          // a home letter's reply, told when the rider is back
            public string Target;          // hero id the letter is for
            public string From;            // settlement the rider set out from
            public string Sender;          // who sent it (shown to the player)
            public float LastX, LastY;     // where the sender believed the player to be
            public bool Returning, Searching, Lost;
            public double Created, Arrived, HoldUntil;
            public string HeldParty;       // the party a letter set moving (released at HoldUntil)
            // R-160 living letters (Couriers.Bearer.cs): a companion carries the letter herself.
            public string Bearer;          // her hero id; null for a hired rider, and again once she has rejoined
            public int Escorts;            // the player's men who rode with her
            public double Back;            // when she reached the player again and began to wait to be asked
            public double AfootUntil;      // her party was lost and she got away: when she walks back in
            public bool Undelivered;       // the letter never reached him
            // R-160 delta 12-06 (Couriers.Hired.cs; living_letters_any_bearer): anyone carries it. BearerKind null: a companion (Bearer).
            public string BearerKind;      // LetterRules.BySoldier, ByRunner, ByBoy, ByPilgrim, ByLordsMan
            public string BearerName;      // what he is called ("Hardred, your spearman", "a runner from Sargot")
            public string BearerTroop;     // his troop id (a soldier's, to go back to the roster)
            public string BearerOwner;     // the lord or notable whose man he is
            public bool Bribed;            // a runner sold the letter: it came late, and was known already
            public double WaitUntil;       // he waits where he is till then (a sold letter's delay; an AI reply)
            public double LeaveAt;         // told his answer: he rides off home, and is removed at this hour
            public bool Told;              // the player heard the answer from him (a heroless bearer ends after the talk, not in it)
            // R-160 AI Influence's letters carried (Couriers.Aii.cs; living_letters_aii).
            public bool AiiAsked;          // AI Influence was handed our letter at the arrival (H1): never twice
            public double AiiAskedAt;
            public string AiiReply;        // the recipient's own AI-written reply, carried home
            public double AiiHandedAt;     // the answer was handed over (a reply after this is dropped)
            public string AiiHero, AiiText;   // an incoming AI Influence letter held for a bearer (Kind "aii_in")
            public bool Released;          // that held letter has been shown (exactly once)
        }

        private static readonly Dictionary<int, InformationData> Notices = new Dictionary<int, InformationData>();
        private static int _nextNotice = 1;
        private static float _tick;

        public static bool Replaying { get; private set; }
        public static int Intercepted { get; private set; }

        /// <summary>Offers a rider has brought (their native data): the kingdom layer's in-person messengers
        /// (KingdomClan.Couriers, phase4_couriers) leave these alone -- one delivery, not a rider and then a messenger on foot.</summary>
        private static readonly List<InformationData> Brought = new List<InformationData>();

        internal static bool BroughtByRider(object data) => data is InformationData d && Brought.Contains(d);
        public static bool On => BattleSettings.Messengers && KnowledgeBehavior.Active;
        public static int Sent { get; private set; }
        public static int Arrivals { get; private set; }
        public static int LostCount { get; private set; }
        public static string LastReport { get; private set; } = "";

        /// <summary>The offers that need an answer and are carried by a rider; everything else stays native (mercenary and vassal
        /// offers and votes belong to the kingdom layer; a deadline notice such as a party about to disband cannot wait for a ride).</summary>
        private static readonly HashSet<string> CarriedOffers = new HashSet<string>
        {
            // (Alliance and call-to-war offers lapse natively after 24 h, before most riders arrive: they stay native.)
            "MarriageOfferMapNotification", "PeaceOfferMapNotification", "RansomOfferMapNotification",
        };

        /// <summary>A new campaign (or a load): offers carried by riders of the one before are gone with it.</summary>
        internal static void ResetSession()
        {
            Notices.Clear(); Brought.Clear(); _rebuild = false;
            AiiHanded.Clear(); while (AiiReplies.TryDequeue(out _)) { } _aiiDirty = true;   // (living_letters_aii)
        }

        /// <summary>The native side withdrew an offer a rider still carries (a ransom or marriage offer cancelled by native
        /// on its own): his letter is void, or posting it would hand native's popup empty heroes.</summary>
        internal static void Withdraw(Func<InformationData, bool> match)
        {
            foreach (int slot in Notices.Where(kv => match(kv.Value)).Select(kv => kv.Key).ToList())
            {
                Notices.Remove(slot);
                // (and not rebuilt after a later load: couriers_offers_saved)
                foreach (Errand e in KnowledgeBehavior.Instance?.Errands ?? Enumerable.Empty<Errand>())
                    if (e.Kind == "notice" && e.Notice == slot) e.Offer = null;
            }
        }

        // ---------------------------------------------------------------- offers kept over a save (couriers_offers_saved)

        private static bool _rebuild;
        public static int OffersRebuilt { get; private set; }
        public static int OffersLapsed { get; private set; }

        /// <summary>The native data of the offer a rider carries, or null (tests).</summary>
        internal static InformationData CarriedOffer(Errand e) => e != null && Notices.TryGetValue(e.Notice, out InformationData d) ? d : null;

        /// <summary>A game was loaded: its riders' offers are rebuilt on the first tick (the heroes and realms are all there by then).</summary>
        internal static void OnLoaded() { _rebuild = BattleSettings.CouriersOffersSaved; OffersRebuilt = OffersLapsed = 0; }

        /// <summary>What the offer is made of, kept with the rider's errand (it is saved with the knowledge; the native data is not).</summary>
        private static void Keep(Errand e, InformationData data)
        {
            if (!BattleSettings.CouriersOffersSaved || e == null || data == null) return;
            e.OfferText = data.DescriptionText?.ToString();
            switch (data)
            {
                case TaleWorlds.CampaignSystem.MapNotificationTypes.MarriageOfferMapNotification m:
                    e.Offer = "Marriage"; e.OfferA = m.Suitor?.StringId; e.OfferB = m.Maiden?.StringId; break;
                case TaleWorlds.CampaignSystem.MapNotificationTypes.PeaceOfferMapNotification p:
                    e.Offer = "Peace"; e.OfferA = p.OpponentFaction?.StringId; e.OfferGold = p.TributeAmount; e.OfferDays = p.TributeDurationInDays; break;
                case TaleWorlds.CampaignSystem.MapNotificationTypes.RansomOfferMapNotification r:
                    e.Offer = "Ransom"; e.OfferA = r.CaptiveHero?.StringId; break;
            }
        }

        private static InformationData Rebuild(Errand e)
        {
            Hero H(string id) => string.IsNullOrEmpty(id) ? null : Hero.FindFirst(h => h.StringId == id);
            var text = new TextObject(e.OfferText ?? "");
            switch (e.Offer)
            {
                case "Marriage":
                    Hero suitor = H(e.OfferA), maiden = H(e.OfferB);
                    return suitor != null && maiden != null ? new TaleWorlds.CampaignSystem.MapNotificationTypes.MarriageOfferMapNotification(suitor, maiden, text) : null;
                case "Peace":
                    IFaction realm = (IFaction)Kingdom.All.FirstOrDefault(k => k.StringId == e.OfferA) ?? Clan.All.FirstOrDefault(c => c.StringId == e.OfferA);
                    return realm != null ? new TaleWorlds.CampaignSystem.MapNotificationTypes.PeaceOfferMapNotification(realm, e.OfferGold, e.OfferDays, text) : null;
                case "Ransom":
                    Hero captive = H(e.OfferA);
                    return captive != null ? new TaleWorlds.CampaignSystem.MapNotificationTypes.RansomOfferMapNotification(captive, text) : null;
            }
            return null;
        }

        /// <summary>Still open: native's own check (marriage: its live offer; ransom: the captive still held), and a peace offer only
        /// while the war goes on (native's peace notice has no check of its own).</summary>
        private static bool StillOpen(InformationData d) =>
            d != null && d.IsValid() && !(d is TaleWorlds.CampaignSystem.MapNotificationTypes.PeaceOfferMapNotification p &&
                                          (p.OpponentFaction == null || Hero.MainHero?.MapFaction == null || !FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, p.OpponentFaction)));

        /// <summary>After a load: each rider's offer rebuilt into a notice slot, so his arrival shows it and native's cancel events
        /// (Withdraw) still find it; one that lapsed while the game was away is dropped and the rider brings nothing, as before.</summary>
        private static void RebuildOffers(KnowledgeBehavior k)
        {
            foreach (Errand e in k.Errands)
            {
                if (e.Kind != "notice" || e.Notice >= 0 || e.Offer == null) continue;
                InformationData data = null;
                try { data = Rebuild(e); }
                catch (Exception ex) { Log.Info($"couriers: rebuilding {e.Offer} offer #{e.Id} failed: {ex.Message}"); }
                if (!StillOpen(data)) { OffersLapsed++; e.Offer = null; continue; }
                int slot = _nextNotice++;
                Notices[slot] = data;
                e.Notice = slot;
                OffersRebuilt++;
            }
            if (OffersRebuilt + OffersLapsed > 0) Log.Info($"couriers: after the load {OffersRebuilt} carried offer(s) rebuilt, {OffersLapsed} lapsed");
        }

        // ---------------------------------------------------------------- sending

        /// <summary>Your realm's news: a herald from where it happened.</summary>
        public static Errand SendNews(Fact f)
        {
            Settlement from = Settlement.Find(f.Settlement ?? "") ?? LogFacts.Nearest(new Vec2(f.X, f.Y));
            Vec2 at = new Vec2(f.X, f.Y);
            if (f.Kind == FactKind.War || f.Kind == FactKind.Peace || f.Kind == FactKind.Kingdom)
            {
                Hero ruler = Hero.MainHero?.MapFaction?.Leader;
                if (ruler != null && ruler != Hero.MainHero)
                {
                    at = LogFacts.WhereIs(ruler);
                    from = ruler.CurrentSettlement ?? LogFacts.Nearest(at) ?? from;
                }
            }
            return Send("news", from, at, Hero.MainHero?.MapFaction?.Leader?.Name?.ToString() ?? from?.Name?.ToString(), e => e.Fact = f.Id);
        }

        /// <summary>An offer that needs the player's answer: carried to them, shown natively on arrival.</summary>
        public static bool CarryNotice(InformationData data)
        {
            if (data == null || !CarriedOffers.Contains(data.GetType().Name)) return false;
            Hero sender = HeroIn(data);
            Vec2 at = sender != null ? LogFacts.WhereIs(sender) : Vec2.Invalid;
            if (!at.IsValid) return false;
            Settlement from = sender.CurrentSettlement ?? LogFacts.Nearest(at);
            int slot = _nextNotice++;
            Notices[slot] = data;
            if (Send("notice", from, at, sender.Name.ToString(), e => { e.Notice = slot; Keep(e, data); }) != null) return true;
            Notices.Remove(slot);
            return false;
        }

        /// <summary>Enemy orders on the road (courier_intercept; WISHLIST_SOCIETY_WAR 2d): a realm at war with the player's sends its ruler's
        /// word to a fortification of its own -- a host raised, a war declared -- by a rider that is a party like any other. It rides
        /// to the gate and is gone; if it is waylaid by the player's side before, the letter is read and the player knows what it said.
        /// At most <see cref="MaxIntel"/> riders at once, one a kingdom.</summary>
        public static Errand SendIntel(Kingdom from, string text, FactKind kind, Settlement dest)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (!On || !BattleSettings.CourierIntercept || k == null || from?.Leader == null || dest == null || MobileParty.MainParty == null) return null;
            IFaction mine = Hero.MainHero?.MapFaction;
            if (mine == null || from == mine || !from.IsAtWarWith(mine) || from.IsEliminated) return null;
            if (k.Errands.Count(e => e.Kind == "intel") >= MaxIntel || k.Errands.Any(e => e.Kind == "intel" && e.Sender == from.StringId)) return null;
            Vec2 at = LogFacts.WhereIs(from.Leader);
            if (!at.IsValid || from.Leader.IsPrisoner) return null;
            Settlement home = from.Leader.CurrentSettlement ?? LogFacts.Nearest(at);
            if (home == null || home == dest || (home.Position.ToVec2() - dest.Position.ToVec2()).Length < 10f) return null;
            MobileParty p = Spawn(home, at, from.RulingClan);
            if (p == null) return null;
            var f = new Fact { Kind = kind, Importance = Importance.Regional, Truth = Truth.True, Text = text, Settlement = home.StringId, X = at.x, Y = at.y };
            k.AddPrivate(f);
            f.Settlements[home.StringId] = f.When;
            var e2 = new Errand
            {
                Id = k.Errands.Count == 0 ? 1 : k.Errands.Max(x => x.Id) + 1, Party = p.StringId, Kind = "intel", From = home.StringId, Sender = from.StringId,
                Place = dest.StringId, Fact = f.Id, Created = CampaignTime.Now.ToHours,
            };
            k.Errands.Add(e2);
            Sent++;
            Steer(e2, p);
            Log.Info($"couriers: an enemy rider #{e2.Id} of {from.Name} from {home.Name} to {dest.Name} carries: {text}");
            return e2;
        }

        public const int MaxIntel = 4;

        /// <summary>An army raised by a realm at war with the player's: its ruler summons his lords (the rider carries the call).</summary>
        public static void OnArmyCreated(KnowledgeBehavior k, Army army)
        {
            try
            {
                Kingdom kd = army?.Kingdom;
                if (kd == null || army.LeaderParty == null) return;
                Settlement dest = Settlement.All.Where(s => (s.IsTown || s.IsCastle) && s.MapFaction == kd).OrderBy(s => (s.Position.ToVec2() - army.LeaderParty.Position.ToVec2()).Length)
                    .Skip(1).FirstOrDefault();
                string lead = army.LeaderParty.LeaderHero?.Name?.ToString() ?? "A lord";
                SendIntel(kd, $"{kd.Leader?.Name} orders the lords of {kd.Name} to join {lead}'s host", FactKind.Army, dest);
            }
            catch (Exception e) { Log.Info($"couriers: enemy orders not sent: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A letter from the player to a hero of their clan leading a party (or anyone in a party).</summary>
        public static Errand SendLetter(Hero target, string letter, out string why)
        {
            why = "";
            if (letter == "home") return SendHome(target, out why);
            if (target?.PartyBelongedTo == null || target.PartyBelongedTo == MobileParty.MainParty) { why = "they are not leading a party out there"; return null; }
            int cost = LetterCost(target);
            if (Hero.MainHero.Gold < cost) { why = $"a rider costs {cost} denars"; return null; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            // ("Meet me at ...": here, the settlement the player is in or the nearest to him.)
            string place = letter == "meet" ? (Settlement.CurrentSettlement ?? LogFacts.Nearest(me))?.StringId : null;
            Errand e = Send("letter", LogFacts.Nearest(me), me, Hero.MainHero.Name.ToString(), x => { x.Letter = letter; x.Target = target.StringId; x.Place = place; });
            if (e == null) { why = "no rider could be found"; return null; }
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, true);
            return e;
        }

        public static int LetterCost(Hero target)
        {
            Vec2 at = target?.PartyBelongedTo != null ? target.PartyBelongedTo.Position.ToVec2()
                : (target?.CurrentSettlement ?? target?.HomeSettlement) is Settlement s ? s.Position.ToVec2() : Vec2.Invalid;
            if (!at.IsValid) return CostBase;
            return CostBase + (int)((at - MobileParty.MainParty.Position.ToVec2()).Length / CostPerUnits);
        }

        /// <summary>A letter home: to a hero of the clan in a settlement (the spouse, a child, a relative). The rider goes there, the
        /// hero's answer -- how the house fares, the children, what the settlement says -- rides back with him.</summary>
        private static Errand SendHome(Hero target, out string why)
        {
            why = "";
            Settlement home = target?.CurrentSettlement ?? target?.HomeSettlement;
            if (target == null || !target.IsAlive || target == Hero.MainHero) { why = "there is no one to write to"; return null; }
            if (target.PartyBelongedTo != null) { why = $"{target.Name} is away on the road"; return null; }
            if (home == null) { why = $"no one knows where {target.Name} is"; return null; }
            int cost = LetterCost(target);
            if (Hero.MainHero.Gold < cost) { why = $"a rider costs {cost} denars"; return null; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            Errand e = Send("letter", LogFacts.Nearest(me), me, Hero.MainHero.Name.ToString(), x => { x.Letter = "home"; x.Target = target.StringId; x.Place = home.StringId; });
            if (e == null) { why = "no rider could be found"; return null; }
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, true);
            return e;
        }

        /// <summary>A home letter's recipient: whether the rider is bound for a settlement and not a party.</summary>
        private static bool Outbound(Errand e) => e.Kind == "letter" && e.Letter == "home" && !e.Returning && e.Arrived <= 0;

        /// <summary>The reply: the recipient writes of the house, the children and what the settlement is saying (up to two things, which
        /// the player then knows, from the letter).</summary>
        private static string Reply(KnowledgeBehavior k, Hero who, Settlement s)
        {
            var parts = new List<string>();
            if (s.Town != null)
            {
                Town t = s.Town;
                parts.Add(t.FoodStocks < 20 ? $"The granaries of {s.Name} are nearly empty." : t.Loyalty < 30f ? $"{s.Name} is restless." : $"All is quiet in {s.Name}.");
            }
            var kids = who.Children.Where(c => c.IsAlive).Select(c => c.FirstName.ToString()).Take(4).ToList();
            if (kids.Count > 0) parts.Add($"{string.Join(" and ", kids)} {(kids.Count > 1 ? "are" : "is")} well and ask{(kids.Count > 1 ? "" : "s")} after you.");
            else if (who.Spouse == Hero.MainHero) parts.Add("The house is well, and misses you.");
            foreach (Fact f in k.HeldBy(s).Where(x => !x.PlayerKnows && x.Importance != Importance.Realm && x.Kind != FactKind.Sighting).OrderByDescending(x => x.When).Take(2).ToList())
            {
                if (k.PlayerLearn(f, $"a letter from {who.Name}")) parts.Add($"They say: {f.Text}.");
            }
            return $"{who.Name} writes from {s.Name}: " + string.Join(" ", parts);
        }

        private static void ArriveHome(KnowledgeBehavior k, Errand e, MobileParty p, Settlement s)
        {
            Arrivals++;
            Hero who = Hero.FindFirst(h => h.StringId == e.Target);
            e.Answer = who != null ? Reply(k, who, s) : $"No answer came from {s.Name}.";
            e.Arrived = CampaignTime.Now.ToHours;
            e.Returning = true;
            e.Searching = false;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            e.LastX = me.x;
            e.LastY = me.y;
            LastReport = $"letter delivered to {who?.Name} at {s.Name}";
            Log.Info("couriers: " + LastReport);
            Steer(e, p);
        }

        private static Errand Send(string kind, Settlement from, Vec2 at, string sender, Action<Errand> fill)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || MobileParty.MainParty == null) return null;
            if (!at.IsValid) at = from?.Position.ToVec2() ?? MobileParty.MainParty.Position.ToVec2();
            // (News and letters: the player's own people; an offer: the sender's side, unless that is at war with the player.)
            Clan owner = from?.OwnerClan;
            MobileParty p = Spawn(from, at, (kind == "notice" || kind == AiiInKind) && owner != null && !(owner.MapFaction?.IsAtWarWith(Hero.MainHero.MapFaction) ?? false) ? owner : Clan.PlayerClan);
            if (p == null) return null;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            var e = new Errand
            {
                Id = k.Errands.Count == 0 ? 1 : k.Errands.Max(x => x.Id) + 1, Party = p.StringId, Kind = kind, From = from?.StringId, Sender = sender,
                LastX = me.x, LastY = me.y, Created = CampaignTime.Now.ToHours,
            };
            fill(e);
            k.Errands.Add(e);
            Sent++;
            Steer(e, p);
            Log.Info($"couriers: {kind} rider #{e.Id} from {from?.Name} ({sender}), {(at - me).Length:F0} units from the player");
            return e;
        }

        private static MobileParty Spawn(Settlement home, Vec2 at, Clan clan)
        {
            CultureObject culture = clan?.Culture ?? home?.Culture ?? Hero.MainHero.Culture;
            CharacterObject rider = CharacterObject.All.Where(c => c.Culture == culture && !c.IsHero && c.IsMounted && c.Occupation == Occupation.Soldier)
                .OrderBy(c => c.Tier).FirstOrDefault() ?? culture?.BasicTroop;
            if (rider == null) return null;
            TroopRoster troops = TroopRoster.CreateDummyTroopRoster();
            troops.AddToCounts(rider, 2);
            try
            {
                // Setting out from a settlement: from its gate. Its own position can lie off the land navmesh (a port's
                // centre): a rider made there never moved (the integration run's herald from Diathma, "0 arrivals").
                // A point off the land navmesh (a ruler or the player at sea, a port's water): from the gate instead.
                CampaignVec2 start = new CampaignVec2(at, true);
                if (home != null && home.GatePosition.IsValid() && ((at - home.Position.ToVec2()).Length < 3f ||
                    !Helpers.NavigationHelper.IsPositionValidForNavigationType(start, MobileParty.NavigationType.Default)))
                    start = home.GatePosition;
                MobileParty p = CustomPartyComponent.CreateCustomPartyWithTroopRoster(start, 0.5f, home ?? Settlement.All.First(s => s.IsTown),
                    new TextObject("{=cwe_courier}Courier"), clan, troops, TroopRoster.CreateDummyTroopRoster(), null, "", "", Speed, true);
                p.Ai.SetDoNotMakeNewDecisions(true);
                Cover(p);
                return p;
            }
            catch (Exception ex)
            {
                Log.Info($"couriers: a rider could not be raised: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private static Hero HeroIn(object data)
        {
            for (Type t = data.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (FieldInfo fi in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (fi.GetValue(data) is Hero h && h != Hero.MainHero && h.IsAlive) return h;
                }
                foreach (PropertyInfo pi in t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                {
                    if (pi.GetIndexParameters().Length != 0 || !typeof(Hero).IsAssignableFrom(pi.PropertyType)) continue;
                    try { if (pi.GetValue(data) is Hero h && h != Hero.MainHero && h.IsAlive) return h; } catch (Exception) { }
                }
            }
            return Hero.MainHero?.MapFaction?.Leader != Hero.MainHero ? Hero.MainHero?.MapFaction?.Leader : null;
        }

        // ---------------------------------------------------------------- riding

        /// <summary>The courier's cover for the next hour and a half: passed by unless seen near an enemy.</summary>
        private static void Cover(MobileParty p)
        {
            bool enemyNear = p.MapFaction != null && MobileParty.All.Any(x => x != p && x.IsActive && x.MapFaction != null && x.MapFaction.IsAtWarWith(p.MapFaction)
                                                                        && (x.Position.ToVec2() - p.Position.ToVec2()).LengthSquared < InterceptRange * InterceptRange);
            bool seen = enemyNear && Rnd.NextDouble() < InterceptChance;
            p.IgnoreByOtherPartiesTill(seen ? CampaignTime.Now : CampaignTime.HoursFromNow(1.5f));
            if (seen) Log.Info($"couriers: a rider seen on the road near {LogFacts.Nearest(p.Position.ToVec2())?.Name}");
        }

        public static void Hourly(KnowledgeBehavior k)
        {
            double now = CampaignTime.Now.ToHours;
            AiiRefresh(k, true);
            foreach (Errand e in k.Errands.ToList())
            {
                // (Released even with the switch off or the held party gone: a party must never stay frozen.)
                MobileParty held = e.HeldParty != null ? MobileParty.All.FirstOrDefault(p => p.StringId == e.HeldParty) : null;
                if (e.HeldParty != null && (held == null || now >= e.HoldUntil || !On))
                {
                    held?.Ai.SetDoNotMakeNewDecisions(false);
                    if (e.Kind == EnvoyKind) held?.IgnoreByOtherPartiesTill(CampaignTime.Now);   // (the truce of parley ends with it)
                    e.HeldParty = null;
                }
                else EnvoyHeld(e, held, now);
                if (BearerHourly(k, e, now)) continue;   // (R-160: a companion's errand ends by its own rules, whatever the switches say)
                if (e.Kind == AiiInKind && AiiHourly(k, e, now)) continue;   // (living_letters_aii: a held letter is never lost)
                if (!On) continue;
                MobileParty p = PartyOf(e);
                if (p == null)
                {
                    if (!e.Lost && e.HeldParty == null)
                    {
                        if (e.Party != null) Log.Info($"couriers: rider #{e.Id} ({e.Kind}) is gone from the map; its errand dropped");
                        AiiLost(e);   // (living_letters_aii: a reply it carried still reaches the player)
                        if (e.Notice >= 0) Notices.Remove(e.Notice);
                        k.Errands.Remove(e);
                    }
                    continue;
                }
                if (now - e.Created > 24 * 12)   // a week and a half in the saddle: called off
                {
                    Log.Info($"couriers: rider #{e.Id} ({e.Kind}) called off after {now - e.Created:F0} h, {(TargetParty(e) != null ? (TargetParty(e).Position.ToVec2() - p.Position.ToVec2()).Length : -1f):F0} units short");
                    if (e.Notice >= 0) Notices.Remove(e.Notice);
                    AiiLost(e);
                    Finish(k, e, p);
                    continue;
                }
                Cover(p);
                Steer(e, p);
            }
            // Riders with no errand (an older save, a lost record): sent home.
            foreach (MobileParty p in MobileParty.All.Where(x => x.IsActive && x.PartyComponent is CustomPartyComponent && x.Name?.ToString() == new TextObject("{=cwe_courier}Courier").ToString()).ToList())
            {
                if (!k.Errands.Any(e => e.Party == p.StringId)) Disband(p);
            }
        }

        /// <summary>Every half second of campaign play: arrivals, and the chase once near the player.</summary>
        public static void Tick(KnowledgeBehavior k, float dt)
        {
            _tick += dt;
            if (_tick < 0.5f || !On) return;
            _tick = 0f;
            if (_rebuild) { _rebuild = false; RebuildOffers(k); }   // (couriers_offers_saved: the first tick after a load)
            AiiDrain(k);   // (living_letters_aii: replies taken at AI Influence's H2 go onto their errands)
            foreach (Errand e in k.Errands.ToList())
            {
                MobileParty p = PartyOf(e);
                if (p == null) continue;
                if (Carried(e)) { BearerTick(k, e, p); continue; }
                if (e.Kind == EnvoyKind && !e.Returning) { EnvoyTick(k, e, p); continue; }   // (compat_diplomacy_envoys)
                Vec2 at = p.Position.ToVec2();
                if (e.Kind == "intel")
                {
                    Settlement dest = Settlement.Find(e.Place ?? "");
                    if (dest == null) { Finish(k, e, p); continue; }
                    if ((dest.Position.ToVec2() - at).Length < ArriveRange + 1.5f)
                    {
                        Fact letter = k.ById(e.Fact);
                        if (letter != null) letter.Settlements[dest.StringId] = CampaignTime.Now.ToHours;   // known at its destination: the realm's people carry it on
                        Log.Info($"couriers: enemy rider #{e.Id} delivered at {dest.Name}");
                        Finish(k, e, p);
                    }
                    continue;
                }
                if (Outbound(e))
                {
                    Settlement hs = Settlement.Find(e.Place ?? "");
                    if (hs != null && (hs.Position.ToVec2() - at).Length < ArriveRange + 1.5f) ArriveHome(k, e, p, hs);
                    continue;
                }
                MobileParty target = TargetParty(e);
                if (target == null) continue;
                float d = (target.Position.ToVec2() - at).Length;
                if (d < ArriveRange) Arrive(k, e, p, target);
                else if (d < ChaseRange) { e.Searching = true; p.SetMoveGoToPoint(target.Position, MobileParty.NavigationType.Default); }
            }
        }

        private static MobileParty PartyOf(Errand e) => e.Party == null ? null : MobileParty.All.FirstOrDefault(x => x.StringId == e.Party && x.IsActive);

        /// <summary>Whom the rider is riding to now: the player (news, offers, a letter's answer) or the letter's
        /// recipient's party; null when done.</summary>
        private static MobileParty TargetParty(Errand e)
        {
            if (e.Arrived > 0 && !e.Returning) return null;
            if (e.Kind == "intel") return null;
            if (e.Kind == "letter" && !e.Returning) return e.Letter == "home" ? null : Hero.FindFirst(h => h.StringId == e.Target)?.PartyBelongedTo;
            return MobileParty.MainParty;
        }

        /// <summary>To the player: first to where the sender believed them to be, asking after them there, then after
        /// them; to a letter's recipient: after their party.</summary>
        private static void Steer(Errand e, MobileParty p)
        {
            if (e.Kind == EnvoyKind && !e.Returning) { EnvoySteer(e, p); return; }
            if (e.Kind == "intel")
            {
                Settlement dest = Settlement.Find(e.Place ?? "");
                if (dest != null) p.SetMoveGoToPoint(dest.GatePosition.IsValid() ? dest.GatePosition : new CampaignVec2(dest.Position.ToVec2(), true), MobileParty.NavigationType.Default);
                return;
            }
            if (Outbound(e))
            {
                Settlement hs = Settlement.Find(e.Place ?? "");
                if (hs != null) p.SetMoveGoToPoint(hs.GatePosition.IsValid() ? hs.GatePosition : new CampaignVec2(hs.Position.ToVec2(), true), MobileParty.NavigationType.Default);
                return;
            }
            MobileParty target = TargetParty(e);
            if (target == null) return;
            Vec2 at = p.Position.ToVec2();
            if (target == MobileParty.MainParty && !e.Searching)
            {
                Vec2 last = new Vec2(e.LastX, e.LastY);
                if ((at - last).Length < 3f || (target.Position.ToVec2() - at).Length < ChaseRange) e.Searching = true;
                else { p.SetMoveGoToPoint(new CampaignVec2(last, true), MobileParty.NavigationType.Default); return; }
            }
            p.SetMoveGoToPoint(target.Position, MobileParty.NavigationType.Default);
        }

        private static void Arrive(KnowledgeBehavior k, Errand e, MobileParty p, MobileParty target)
        {
            Arrivals++;
            string from = Settlement.Find(e.From ?? "")?.Name?.ToString() ?? "afar";
            if (e.Returning)
            {
                // The answer to a letter.
                Hero to = Hero.FindFirst(h => h.StringId == e.Target);
                string answer = e.Answer ?? (e.Letter == "follow" ? $"{to?.Name} sends word: we ride to join you."
                    : e.Letter == "meet" ? $"{to?.Name} sends word: we shall meet you at {Settlement.Find(e.Place ?? "")?.Name}."
                    : $"{to?.Name} sends word: we are on our way to you.");
                Say(answer);
                AiiHandOver(e);   // (living_letters_aii: the recipient's own letter, shown once)
                LastReport = answer;
                Finish(k, e, p);
                return;
            }
            e.Arrived = CampaignTime.Now.ToHours;
            switch (e.Kind)
            {
                case AiiInKind:
                    AiiRelease(e, "brought by a rider");
                    LastReport = $"a rider brings a letter from {Hero.Find(e.AiiHero ?? "")?.Name}";
                    Finish(k, e, p);
                    break;
                case "news":
                    Fact f = k.ById(e.Fact);
                    if (f != null) PlayerNews.Deliver(f, $"A rider from {from} brings word");
                    LastReport = $"news from {from}: {f?.Text}";
                    Finish(k, e, p);
                    break;
                case "notice":
                    if (Notices.TryGetValue(e.Notice, out InformationData data) && (BattleSettings.CouriersOffersSaved ? StillOpen(data) : data.IsValid()))
                    {
                        Notices.Remove(e.Notice);
                        Say($"A rider from {e.Sender} brings a letter.");
                        Brought.Add(data);
                        if (Brought.Count > 64) Brought.RemoveAt(0);
                        Replaying = true;
                        try { Campaign.Current.CampaignInformationManager.NewMapNoticeAdded(data); }
                        catch (Exception ex) { Log.Info($"couriers: replaying {data.GetType().Name} failed: {ex.Message}"); }
                        finally { Replaying = false; }
                        LastReport = $"an offer from {e.Sender}: {data.GetType().Name}";
                    }
                    Finish(k, e, p);
                    break;
                case "letter":
                    Hero to = Hero.FindFirst(h => h.StringId == e.Target);
                    MobileParty party = to?.PartyBelongedTo;
                    if (party != null && party != MobileParty.MainParty)
                    {
                        Summon(e, party);
                        LastReport = $"letter to {to.Name} delivered ({e.Letter})";
                        Log.Info("couriers: " + LastReport);
                    }
                    e.Returning = true;
                    e.Searching = false;
                    var me = MobileParty.MainParty.Position.ToVec2();
                    e.LastX = me.x;
                    e.LastY = me.y;
                    Steer(e, p);
                    break;
            }
        }

        private static void Finish(KnowledgeBehavior k, Errand e, MobileParty p)
        {
            if (e.HeldParty == null) k.Errands.Remove(e);
            else e.Party = null;   // kept until the held party is released
            Disband(p);
        }

        private static void Disband(MobileParty p)
        {
            if (Bearers.BearerOf(p) != null) { Bearers.HandBack(p, "her party was disbanded"); return; }   // (R-160: never ended with her in it)
            try { DestroyPartyAction.Apply(null, p); }
            catch (Exception ex) { Log.Info($"couriers: disbanding a rider failed: {ex.Message}"); }
        }

        /// <summary>A courier caught on the road: its errand is lost, and that is news where it happened.</summary>
        public static void OnPartyDestroyed(KnowledgeBehavior k, MobileParty p, PartyBase by)
        {
            if (p == null) return;
            Errand e = k.Errands.FirstOrDefault(x => x.Party == p.StringId);
            if (e == null) return;
            if (e.Bearer != null) { PartyGone(k, e, HeroOf(e.Bearer), by, CampaignTime.Now.ToHours); return; }
            if (Hired(e)) { HiredGone(k, e, p, by); return; }
            if (e.Kind == AiiInKind) { AiiRelease(e, "its bearer was lost"); k.Errands.Remove(e); return; }
            if (e.AiiReply != null) AiiLost(e);   // (a nameless rider with an AI-written reply)
            if (e.Kind == "intel")
            {
                Fact letter = k.ById(e.Fact);
                IFaction mine = Hero.MainHero?.MapFaction;
                bool ours = by != null && mine != null && by.MapFaction == mine;
                if (ours && letter != null && k.PlayerLearn(letter, "a letter taken from a rider"))
                {
                    Intercepted++;
                    LastReport = $"a rider's letter: {letter.Text}";
                    Say(by == PartyBase.MainParty ? $"You find the dead rider's letter and read it: {letter.Text}." : $"{by.Name} waylaid an enemy rider; his letter reads: {letter.Text}.");
                    Log.Info("couriers: " + LastReport);
                }
                k.Errands.Remove(e);
                return;
            }
            e.Lost = true;
            LostCount++;
            if (e.Notice >= 0) Notices.Remove(e.Notice);
            Vec2 at = p.Position.ToVec2();
            Settlement near = LogFacts.Nearest(at);
            k.Add(new Fact
            {
                Kind = FactKind.Courier, Importance = Importance.Local, X = at.x, Y = at.y, Settlement = near?.StringId,
                Text = by != null ? $"a courier riding from {Settlement.Find(e.From ?? "")?.Name?.ToString() ?? "afar"} was waylaid near {near?.Name} by {by.Name}"
                                  : $"a courier riding from {Settlement.Find(e.From ?? "")?.Name?.ToString() ?? "afar"} never came past {near?.Name}",
            });
            k.Errands.Remove(e);
            Log.Info($"couriers: rider #{e.Id} ({e.Kind}) lost to {by?.Name?.ToString() ?? "nobody known (destroyed with no destroyer)"}");
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
