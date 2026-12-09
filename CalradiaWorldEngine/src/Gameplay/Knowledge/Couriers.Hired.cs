using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160 delta 12-06, "anyone can carry it" (tools/design/LIVING_LETTERS.md; switch living_letters_any_bearer): the errand of a
    /// heroless bearer. The user, 12-06: "I want to be able to send anyone as a nuntius".
    /// <list type="bullet">
    /// <item><b>Who:</b> a soldier and a comrade from the player's roster (a companion picks the man), a runner (a townsman, or the
    /// innkeeper finds one), a village boy, a pilgrim met on the road, or a lord's or notable's man. LetterRules gives each his cost,
    /// pace, who may stop him, how far he goes and how he is lost.</item>
    /// <item><b>The ride:</b> the shipped bearer's (Couriers.Bearer): a real party, seen on the roads, to the recipient's party or
    /// his settlement's gate; the answer is decided there. A runner may sell the letter: it arrives late, and the answer says so.</item>
    /// <item><b>Back:</b> a soldier, a runner or a lord's man rides back up to the player and is spoken to (a hail: the talk opens
    /// with his answer). Then the soldiers fall in; a runner or a lord's man rides off home. A boy or a pilgrim does not come back:
    /// the answer comes by the shipped nameless rider.</item>
    /// <item><b>Lost:</b> soldiers and a lord's man are taken (native captivity); a runner or a pilgrim is robbed; a boy runs home.
    /// The news says so.</item>
    /// </list>
    /// An errand under way runs to its end whatever the switch says later.
    /// </summary>
    internal static partial class Couriers
    {
        public static int HiredSent { get; private set; }
        public static int HiredBack { get; private set; }
        public static int HiredLost { get; private set; }
        public static int Sold { get; private set; }

        public static bool AnyBearerOn => LettersOn && BattleSettings.LivingLettersAnyBearer;

        /// <summary>Any letter carried by a bearer the player chose: a companion (Bearer) or anyone else (BearerKind).</summary>
        internal static bool Carried(Errand e) => e != null && (e.Bearer != null || e.BearerKind != null);

        internal static bool Hired(Errand e) => e != null && e.Bearer == null && e.BearerKind != null;

        /// <summary>The errand of a heroless bearer whose party this is, or null.</summary>
        internal static Errand HiredErrandOf(MobileParty p)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (p == null || k == null) return null;
            foreach (Errand e in k.Errands) if (Hired(e) && e.Party == p.StringId) return e;
            return null;
        }

        /// <summary>Any party carrying a letter of the player's (Witnesses: harmless on the road).</summary>
        internal static bool IsLetterParty(MobileParty p)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (p == null || k == null) return false;
            foreach (Errand e in k.Errands) if (Carried(e) && e.Party == p.StringId) return true;
            return false;
        }

        /// <summary>What the bearer is called, in words.</summary>
        internal static string NameOf(Errand e) =>
            e == null ? "your courier" : e.Bearer != null ? HeroOf(e.Bearer)?.Name?.ToString() ?? "your courier" : e.BearerName ?? "your courier";

        // ---------------------------------------------------------------- choosing

        /// <summary>Who a heroless bearer would be: the bearer kind, his troop, how many, from the roster or hired, under whose banner,
        /// and from where. Built by LetterDialogue from the person spoken to.</summary>
        internal sealed class Offer
        {
            public string Kind;
            public CharacterObject Troop;
            public int Count = 1;
            public bool FromRoster;
            public Hero Owner;           // the lord or notable lending his man
            public Settlement Home;      // the runner's town, the boy's village
            public string Name;          // the soldier's own name for the trip
        }

        /// <summary>A soldier for the trip: the highest-tier fit man of whom two can go, mounted first. Null if there is none.</summary>
        internal static Offer SoldierOffer()
        {
            MobileParty main = MobileParty.MainParty;
            if (main == null) return null;
            CharacterObject best = null;
            foreach (var e in main.MemberRoster.GetTroopRoster())
            {
                if (e.Character == null || e.Character.IsHero || e.Number - e.WoundedNumber < 2) continue;
                if (best == null || (e.Character.IsMounted && !best.IsMounted) || (e.Character.IsMounted == best.IsMounted && e.Character.Tier > best.Tier)) best = e.Character;
            }
            if (best == null) return null;
            return new Offer { Kind = LetterRules.BySoldier, Troop = best, Count = 2, FromRoster = true, Name = FirstName(best.Culture), Home = Settlement.CurrentSettlement };
        }

        /// <summary>A lord's or notable's man: one mounted soldier of his culture, under his banner.</summary>
        internal static Offer LordsManOffer(Hero owner)
        {
            if (owner == null) return null;
            CultureObject c = owner.Culture ?? owner.CurrentSettlement?.Culture;
            CharacterObject rider = CharacterObject.All.Where(x => x.Culture == c && !x.IsHero && x.IsMounted && x.Occupation == Occupation.Soldier)
                                        .OrderBy(x => x.Tier).FirstOrDefault() ?? c?.BasicTroop;
            return rider == null ? null : new Offer { Kind = LetterRules.ByLordsMan, Troop = rider, Owner = owner, Home = owner.CurrentSettlement ?? owner.HomeSettlement };
        }

        private static string FirstName(CultureObject c)
        {
            try { return NameGenerator.Current?.GenerateFirstNameForPlayer(c, false)?.ToString(); }
            catch (Exception) { return null; }
        }

        /// <summary>Whom he can take a letter to: the shipped list, less those out of his reach and the lord lending him.</summary>
        internal static List<Hero> RecipientsFor(Offer o)
        {
            if (o == null) return new List<Hero>();
            return Recipients(null).Where(h =>
            {
                if (h == o.Owner) return false;
                Whereabouts(h, out MobileParty party, out Settlement place);
                return LetterRules.InReach(o.Kind, DaysAway(h, o), party == null && place != null, out _);
            }).ToList();
        }

        internal static string Called(Offer o) =>
            LetterRules.Called(o.Kind, o.Name, o.Troop?.Name?.ToString()?.ToLowerInvariant(), o.Owner?.Name?.ToString(), o.Home?.Name?.ToString());

        /// <summary>His days away (there and back) at his pace.</summary>
        internal static int DaysAway(Hero target, Offer o)
        {
            if (MobileParty.MainParty == null || target == null) return 1;
            float pace = o == null ? 1f : LetterRules.Pace(o.Kind, o.Troop != null && o.Troop.IsMounted);
            return LetterRules.DaysAway((LogFacts.WhereIs(target) - MobileParty.MainParty.Position.ToVec2()).Length, Speed * pace);
        }

        internal static int CostOf(Hero target, Offer o) => o == null ? LetterCost(target) : LetterRules.Cost(o.Kind, LetterCost(target), DaysAway(target, o));

        /// <summary>Whether he can take this letter now; why says why not, in the asker's words.</summary>
        internal static bool CanSendHired(Offer o, Hero target, string letter, out int cost, out string why)
        {
            cost = 0;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (!AnyBearerOn || k == null || o == null || o.Troop == null) { why = "no letters ride these days"; return false; }
            if (MobileParty.MainParty?.MapEvent != null) { why = "not in the middle of a fight"; return false; }
            if (k.Errands.Count(Hired) >= LetterRules.MaxHired) { why = "too many of your letters are on the roads already"; return false; }
            if (!MayWrite(letter, target, out why)) return false;
            if (Whereabouts(target, out MobileParty party, out Settlement place) == LetterRules.Reach.TurnBack) { why = $"no one knows where {target.Name} is"; return false; }
            if (!LetterRules.InReach(o.Kind, DaysAway(target, o), party == null && place != null, out why)) return false;
            if (o.Owner != null && o.Owner.MapFaction != null && Hero.MainHero.MapFaction != null && o.Owner.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction))
            {
                why = "we are at war";
                return false;
            }
            cost = CostOf(target, o);
            if (Hero.MainHero.Gold < cost) { why = $"it will cost {cost} denars"; return false; }
            return true;
        }

        /// <summary>He sets out now (LetterDialogue calls this once the talk has ended).</summary>
        internal static Errand SendByHired(Offer o, Hero target, string letter, out string why)
        {
            if (!CanSendHired(o, target, letter, out int cost, out why)) return null;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            MobileParty main = MobileParty.MainParty;
            Vec2 me = main.Position.ToVec2();
            string called = Called(o);
            Clan clan = o.Kind == LetterRules.ByLordsMan ? (o.Owner.Clan ?? o.Owner.CurrentSettlement?.OwnerClan ?? o.Home?.OwnerClan) : Clan.PlayerClan;
            float speed = Speed * LetterRules.Pace(o.Kind, o.Troop.IsMounted);
            MobileParty p = Bearers.RaiseHired(o.Troop, o.Count, o.FromRoster, clan, o.Home, called, speed, out why);
            if (p == null) return null;
            string place = letter == LetterRules.Meet ? (Settlement.CurrentSettlement ?? LogFacts.Nearest(me))?.StringId : null;
            var e = new Errand
            {
                Id = k.Errands.Count == 0 ? 1 : k.Errands.Max(x => x.Id) + 1, Party = p.StringId, Kind = "letter", Letter = letter, Target = target.StringId,
                Place = place, From = (o.Home ?? LogFacts.Nearest(me))?.StringId, Sender = Hero.MainHero.Name.ToString(), LastX = me.x, LastY = me.y,
                Created = CampaignTime.Now.ToHours, BearerKind = o.Kind, BearerName = called, BearerTroop = o.Troop.StringId, BearerOwner = o.Owner?.StringId,
                Escorts = o.FromRoster ? o.Count : 0,
            };
            k.Errands.Add(e);
            Sent++;
            HiredSent++;
            if (cost > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, true);
            int favour = LetterRules.Favour(o.Kind, o.Owner != null && !o.Owner.IsLord);
            if (favour > 0) ChangeRelationAction.ApplyPlayerRelation(o.Owner, -favour, false, false);
            CoverBearer(e, p);
            BearerSteer(e, p);
            LastReport = $"{called} sets out with a {letter} letter for {target.Name}";
            Log.Info($"letters: #{e.Id} {LastReport} ({o.Kind}, {cost} denars, favour {favour}, {(LogFacts.WhereIs(target) - me).Length:F0} units)");
            return e;
        }

        // ---------------------------------------------------------------- the road

        /// <summary>The bearer's cover for the next hour and a half: only those who may stop him count, at his own share of the
        /// shipped chance (LetterRules.StoppedBy, InterceptFactor). A companion keeps the shipped rule.</summary>
        private static void CoverBearer(Errand e, MobileParty p)
        {
            if (!Hired(e)) { Cover(p); return; }
            IFaction mine = Hero.MainHero?.MapFaction, owner = p.MapFaction;
            Vec2 at = p.Position.ToVec2();
            bool near = false;
            foreach (MobileParty x in MobileParty.All)
            {
                if (x == p || !x.IsActive || x.MapFaction == null || (x.Position.ToVec2() - at).LengthSquared >= InterceptRange * InterceptRange) continue;
                bool bandit = x.IsBandit;
                if (LetterRules.StoppedBy(e.BearerKind, bandit, mine != null && x.MapFaction.IsAtWarWith(mine), owner != null && x.MapFaction.IsAtWarWith(owner)))
                {
                    near = true;
                    break;
                }
            }
            bool seen = near && Rnd.NextDouble() < InterceptChance * LetterRules.InterceptFactor(e.BearerKind);
            p.IgnoreByOtherPartiesTill(seen ? CampaignTime.Now : CampaignTime.HoursFromNow(1.5f));
            if (seen) Log.Info($"letters: #{e.Id} {e.BearerName} seen on the road near {LogFacts.Nearest(at)?.Name}");
        }

        /// <summary>At the recipient, before the reading: a runner may sell the letter (once). True: it was sold, and arrives late.</summary>
        private static bool SoldOnTheRoad(KnowledgeBehavior k, Errand e, MobileParty p, Hero to)
        {
            if (e.BearerKind != LetterRules.ByRunner || e.WaitUntil > 0) return false;
            double now = CampaignTime.Now.ToHours;
            bool war = to?.MapFaction != null && Kingdom.All.Any(kg => kg != to.MapFaction && kg.IsAtWarWith(to.MapFaction));
            e.WaitUntil = now;   // (rolled: never again)
            if (Rnd.NextDouble() >= LetterRules.BribeChance(e.BearerKind, war)) return false;
            e.Bribed = true;
            e.WaitUntil = now + LetterRules.BribeDelayHours;
            Sold++;
            p.SetMoveModeHold();
            Vec2 at = p.Position.ToVec2();
            Settlement near = LogFacts.Nearest(at);
            // (The letter is read by someone else first: it is known where it was sold.)
            k.Add(new Fact
            {
                Kind = FactKind.Courier, Importance = Importance.Local, AboutPlayer = true, X = at.x, Y = at.y, Settlement = near?.StringId,
                Text = $"a letter from {Hero.MainHero.Name} to {to?.Name} was opened and sold near {near?.Name}",
            });
            Log.Info($"letters: #{e.Id} {e.BearerName} sold the letter near {near?.Name}; it arrives {LetterRules.BribeDelayHours:F0} h late");
            return true;
        }

        /// <summary>A boy or a pilgrim does not come back: the answer rides to the player with the shipped nameless rider, from the
        /// settlement nearest where it was given; the bearer goes on his way.</summary>
        private static void ReturnByRider(KnowledgeBehavior k, Errand e, MobileParty p)
        {
            Vec2 at = p.Position.ToVec2();
            Hero to = HeroOf(e.Target);
            Errand back = Send("letter", LogFacts.Nearest(at), at, to?.Name?.ToString() ?? e.Sender, x =>
            {
                x.Letter = e.Letter; x.Target = e.Target; x.Place = e.Place; x.Answer = e.Answer; x.Returning = true; x.Arrived = CampaignTime.Now.ToHours;
                x.AiiAsked = e.AiiAsked; x.AiiAskedAt = e.AiiAskedAt; x.AiiReply = e.AiiReply; x.Undelivered = e.Undelivered;
            });
            if (back == null) { Say($"{e.BearerName}: \"{e.Answer}\""); AiiHandOver(e); }
            Log.Info($"letters: #{e.Id} {e.BearerName} goes on his way; the answer rides back with rider #{back?.Id}");
            e.Party = null;
            if (e.HeldParty == null) k.Errands.Remove(e);
            else e.BearerKind = null;
            Bearers.Dismiss(p, "his errand is done");
        }

        /// <summary>Told his answer: soldiers fall in, a runner or a lord's man rides off home and is gone a little later.</summary>
        private static bool EndHired(Errand e, string reason)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !Hired(e)) return false;
            MobileParty p = PartyOf(e);
            HiredBack++;
            if (LetterRules.RejoinsRoster(e.BearerKind))
            {
                e.Party = null;
                e.BearerKind = null;
                bool ok = p != null && Bearers.HandBack(p, reason);
                if (e.HeldParty == null) k.Errands.Remove(e);
                return ok;
            }
            e.LeaveAt = CampaignTime.Now.ToHours + LetterRules.LeaveAfterHours;
            if (p != null)
            {
                Settlement home = Settlement.Find(e.From ?? "") ?? LogFacts.Nearest(p.Position.ToVec2());
                if (home != null) p.SetMoveGoToSettlement(home, MobileParty.NavigationType.Default, false);
            }
            Log.Info($"letters: #{e.Id} {e.BearerName} rides off home ({reason})");
            return true;
        }

        /// <summary>The player takes the letter back from a heroless bearer on the road: no answer, no refund; he ends once the
        /// encounter is over.</summary>
        internal static void CallOffHired(Errand e)
        {
            if (e == null || e.Returning) return;
            e.Answer = null;
            e.Undelivered = true;
            e.Told = true;
            Log.Info($"letters: #{e.Id} called off by the player ({e.BearerName})");
        }

        /// <summary>Hourly for a heroless bearer done with his answer, riding home: gone at LeaveAt.</summary>
        private static bool HiredLeaving(KnowledgeBehavior k, Errand e, MobileParty p, double now)
        {
            if (e.LeaveAt <= 0) return false;
            if (now < e.LeaveAt && p != null) return true;
            e.Party = null;
            if (e.HeldParty == null) k.Errands.Remove(e);
            else e.BearerKind = null;
            Bearers.Dismiss(p, "home");
            return true;
        }

        /// <summary>Each half second: a heroless bearer whose answer was told rejoins or leaves once no encounter holds his party.</summary>
        private static bool HiredTold(Errand e)
        {
            if (!e.Told || e.LeaveAt > 0 || PlayerEncounter.Current != null) return false;
            if (Campaign.Current?.ConversationManager?.IsConversationInProgress == true) return false;
            EndHired(e, e.Undelivered && !e.Returning ? "called off" : "the answer was told");
            return true;
        }

        /// <summary>A heroless bearer's party is gone: beaten on the road (by: who did it) or missing after a load. His own way of
        /// being lost (LetterRules.LostHow), and the news says so.</summary>
        private static void HiredGone(KnowledgeBehavior k, Errand e, MobileParty p, PartyBase by)
        {
            if (e.LeaveAt > 0) { if (e.HeldParty == null) k.Errands.Remove(e); e.Party = null; e.BearerKind = null; return; }   // (riding home: nothing lost)
            Vec2 at = p != null ? p.Position.ToVec2() : new Vec2(e.LastX, e.LastY);
            Settlement near = LogFacts.Nearest(at);
            if (by != null)
            {
                HiredLost++;
                LostCount++;
                k.Add(new Fact
                {
                    Kind = FactKind.Courier, Importance = Importance.Local, AboutPlayer = true, X = at.x, Y = at.y, Settlement = near?.StringId,
                    Text = LetterRules.LostNews(e.BearerKind, e.BearerName ?? "your courier", near?.Name?.ToString() ?? "the road", by.Name?.ToString()),
                });
                LastReport = $"{e.BearerName} lost near {near?.Name} to {by.Name} ({LetterRules.LostHow(e.BearerKind)})";
            }
            else LastReport = $"{e.BearerName}'s party is gone from the map; the errand ends";
            Log.Info($"letters: #{e.Id} {LastReport}");
            AiiLost(e);
            e.Party = null;
            e.BearerKind = null;
            if (e.HeldParty == null) k.Errands.Remove(e);
        }
    }
}
