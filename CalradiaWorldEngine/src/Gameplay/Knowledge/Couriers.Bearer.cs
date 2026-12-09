using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// R-160 living letters (tools/design/LIVING_LETTERS.md; switch living_letters): the errand of a companion who carries the
    /// player's letter herself (Bearers raises her party; LetterRules holds the rules; LetterDialogue the talk).
    /// <list type="bullet">
    /// <item><b>Out:</b> she rides after the recipient -- his party wherever it goes, or the gate of the settlement he is in -- under the
    /// hired riders' cover (Cover: seen by an enemy near her only some hours). If he dies, is taken, or joins the player while
    /// she rides, she turns back with the letter unread.</item>
    /// <item><b>The reading:</b> at arrival his answer is decided by native relation and diplomacy and applied at once; its words are
    /// kept on the errand. The player hears nothing until she is back.</item>
    /// <item><b>Back:</b> she rides to where she left the player, then after him, and keeps beside his party. He asks "What answer do
    /// you bring?" (LetterDialogue); she tells it and falls in with her escort. Unasked for a day, she falls in and says it.</item>
    /// <item><b>Lost:</b> her party beaten, native captivity takes her (ransom or rescue stay native); the news names her and her
    /// captor. If she got away she walks back alone, without her escort.</item>
    /// </list>
    /// A bearer's errand runs to its end whatever the switch says later: only giving a new letter needs living_letters.
    /// </summary>
    internal static partial class Couriers
    {
        /// <summary>At most this many companions out with letters at once.</summary>
        public const int MaxBearers = 3;

        public static int BearersSent { get; private set; }
        public static int BearersBack { get; private set; }
        public static int BearersTaken { get; private set; }
        public static int BearersRejoined { get; private set; }

        public static bool LettersOn => On && BattleSettings.LivingLetters;

        private static Hero HeroOf(string id) => string.IsNullOrEmpty(id) ? null : Hero.Find(id);

        internal static IEnumerable<Errand> BearerErrands(KnowledgeBehavior k) => k == null ? Enumerable.Empty<Errand>() : k.Errands.Where(e => e.Bearer != null);

        /// <summary>The errand this companion is out on, or null.</summary>
        internal static Errand ErrandOf(Hero bearer) =>
            bearer == null ? null : BearerErrands(KnowledgeBehavior.Instance).FirstOrDefault(e => e.Bearer == bearer.StringId);

        /// <summary>A party led by a companion with a letter (PartyHail and the talk handler: she is spoken to, not hailed).</summary>
        internal static bool IsBearerParty(MobileParty p)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (p == null || k == null) return false;
            foreach (Errand e in k.Errands) if (e.Bearer != null && e.Party == p.StringId) return true;
            return false;
        }

        // ---------------------------------------------------------------- who, and what for

        /// <summary>Whom a companion can carry a letter to: the lords and ladies the player has met and his own clan, alive, free and
        /// grown, with a party or a settlement to be found in; the nearest first.</summary>
        public static List<Hero> Recipients(Hero bearer)
        {
            var list = new List<Hero>();
            if (MobileParty.MainParty == null) return list;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            foreach (Hero h in Hero.AllAliveHeroes)
            {
                if (h == bearer || h == Hero.MainHero || h.PartyBelongedTo == MobileParty.MainParty) continue;
                if (!(h.IsLord || h.Clan == Clan.PlayerClan)) continue;
                if (!MayWrite(LetterRules.News, h, out _)) continue;
                if (Whereabouts(h, out _, out _) == LetterRules.Reach.TurnBack) continue;
                list.Add(h);
            }
            return list.OrderBy(h => (LogFacts.WhereIs(h) - me).LengthSquared).Take(30).ToList();
        }

        public static bool MayWrite(string kind, Hero h, out string why)
        {
            why = "there is no one to write to";
            if (h == null) return false;
            bool kin = h.Clan == Clan.PlayerClan;
            return LetterRules.MayWriteTo(kind, h.IsAlive, h.HasMet || kin, h == Hero.MainHero, h.IsPrisoner, h.IsChild, h.IsLord, kin, out why)
                   && (kind != LetterRules.Home || h.PartyBelongedTo == null || Fail(out why, $"{h.Name} is away on the road"));
        }

        private static bool Fail(out string why, string text) { why = text; return false; }

        /// <summary>Where he is to be found now: his party (not the player's) or a settlement.</summary>
        private static LetterRules.Reach Whereabouts(Hero h, out MobileParty party, out Settlement place)
        {
            party = h?.PartyBelongedTo;
            place = h?.CurrentSettlement ?? (party == null ? h?.HomeSettlement : null);
            bool withPlayer = party != null && party == MobileParty.MainParty;
            if (party != null && (!party.IsActive || party.CurrentSettlement != null)) { place = party.CurrentSettlement ?? place; party = null; }
            return LetterRules.WhereTo(h != null && h.IsAlive, h != null && h.IsPrisoner, withPlayer, party != null, place != null);
        }

        private static Vec2 GateOf(Settlement s) => s.GatePosition.IsValid() ? s.GatePosition.ToVec2() : s.Position.ToVec2();

        private static string HeShe(Hero h) => h == null ? "they" : h.IsFemale ? "she" : "he";

        // ---------------------------------------------------------------- sending

        /// <summary>Whether this companion can set out with this letter now, and what it costs; why says why not, in her words.</summary>
        public static bool CanSend(Hero bearer, Hero target, string kind, out int cost, out string why)
        {
            cost = 0;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (!LettersOn || k == null) { why = "no letters ride these days"; return false; }
            if (!Bearers.CanCarry(bearer, out why)) return false;
            if (ErrandOf(bearer) != null) { why = "I carry one already"; return false; }
            if (BearerErrands(k).Count() >= MaxBearers) { why = "too many of us are away with letters already"; return false; }
            if (!MayWrite(kind, target, out why)) return false;
            if (Whereabouts(target, out _, out _) == LetterRules.Reach.TurnBack) { why = $"no one knows where {target.Name} is"; return false; }
            cost = LetterCost(target);
            if (Hero.MainHero.Gold < cost) { why = $"the road will cost {cost} denars, for fodder and beds"; return false; }
            return true;
        }

        /// <summary>The days she expects to be away.</summary>
        public static int DaysAway(Hero target) =>
            LetterRules.DaysAway(MobileParty.MainParty == null || target == null ? 0f : (LogFacts.WhereIs(target) - MobileParty.MainParty.Position.ToVec2()).Length, Speed);

        /// <summary>She sets out now (LetterDialogue calls this once the talk has ended: her agent must not change parties in mid-sentence).</summary>
        public static Errand SendByBearer(Hero bearer, Hero target, string kind, out string why)
        {
            if (!CanSend(bearer, target, kind, out int cost, out why)) return null;
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            MobileParty main = MobileParty.MainParty;
            Vec2 me = main.Position.ToVec2();
            int escorts = LetterRules.Escorts(Bearers.PickEscort(main.MemberRoster, Bearers.MaxEscorts).Sum(x => x.Count));
            MobileParty p = Bearers.Raise(bearer, escorts, Speed, out why);
            if (p == null) return null;
            Cover(p);
            string place = kind == LetterRules.Meet ? (Settlement.CurrentSettlement ?? LogFacts.Nearest(me))?.StringId : null;
            var e = new Errand
            {
                Id = k.Errands.Count == 0 ? 1 : k.Errands.Max(x => x.Id) + 1, Party = p.StringId, Kind = "letter", Letter = kind, Target = target.StringId,
                Place = place, From = LogFacts.Nearest(me)?.StringId, Sender = Hero.MainHero.Name.ToString(), LastX = me.x, LastY = me.y,
                Created = CampaignTime.Now.ToHours, Bearer = bearer.StringId, Escorts = p.MemberRoster.TotalManCount - 1,
            };
            k.Errands.Add(e);
            Sent++;
            BearersSent++;
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, cost, true);
            BearerSteer(e, p);
            LastReport = $"{bearer.Name} rides out with a {kind} letter for {target.Name}";
            Log.Info($"letters: #{e.Id} {LastReport} ({e.Escorts} escort, {cost} denars, {(LogFacts.WhereIs(target) - me).Length:F0} units)");
            return e;
        }

        // ---------------------------------------------------------------- riding

        /// <summary>Every half second (Tick): arrival at the recipient, the turn back, and the last chase to the player.</summary>
        private static void BearerTick(KnowledgeBehavior k, Errand e, MobileParty p)
        {
            if (Hired(e) && HiredTold(e)) return;   // (he ended: his party may be gone)
            if (e.Back > 0 || e.LeaveAt > 0 || p.MapEvent != null) return;
            Vec2 at = p.Position.ToVec2();
            if (!e.Returning)
            {
                double now = CampaignTime.Now.ToHours;
                if (e.Arrived > 0) { AiiWaitTick(k, e, p, now); return; }   // (delivered: waits at the recipient for his AI-written reply)
                if (e.WaitUntil > now) return;                               // (a sold letter: late)
                Hero to = HeroOf(e.Target);
                switch (Whereabouts(to, out MobileParty party, out Settlement place))
                {
                    case LetterRules.Reach.Party:
                        if ((party.Position.ToVec2() - at).Length < ArriveRange && CampaignTime.Now.ToHours - e.Created >= LetterRules.MinHoursOut) Reached(k, e, p, to);
                        else if ((party.Position.ToVec2() - at).Length < ChaseRange) p.SetMoveGoToPoint(party.Position, MobileParty.NavigationType.Default);
                        break;
                    case LetterRules.Reach.Settlement:
                        // (To its gate: a port's centre can lie 6 units from the gate she rides to -- Sargot, run 20261202_202214,
                        // where she stood at the gate for good. A letter is never handed over in the hour it was given.)
                        if (((GateOf(place) - at).Length < ArriveRange || (place.Position.ToVec2() - at).Length < ArriveRange + 1.5f) &&
                            CampaignTime.Now.ToHours - e.Created >= LetterRules.MinHoursOut) Reached(k, e, p, to);
                        break;
                    default:
                        TurnBack(e, p, LetterRules.Undelivered(to?.Name?.ToString() ?? "him", to != null && to.IsAlive, to != null && to.IsPrisoner));
                        break;
                }
                return;
            }
            MobileParty main = MobileParty.MainParty;
            float d = (main.Position.ToVec2() - at).Length;
            if (d < ArriveRange && CampaignTime.Now.ToHours - e.Arrived >= LetterRules.MinHoursOut) ArriveBack(e, p);
            else if (d < ChaseRange) { e.Searching = true; p.SetMoveGoToPoint(main.Position, MobileParty.NavigationType.Default); }
        }

        /// <summary>Her heading, set each hour and at each turn of the errand.</summary>
        private static void BearerSteer(Errand e, MobileParty p)
        {
            MobileParty main = MobileParty.MainParty;
            if (e.LeaveAt > 0) return;   // (riding off home: EndHired set his way)
            if (e.Back > 0) { p.SetMoveEscortParty(main, MobileParty.NavigationType.Default, false); return; }
            if (!e.Returning && (e.Arrived > 0 || e.WaitUntil > CampaignTime.Now.ToHours)) { p.SetMoveModeHold(); return; }   // (waiting where he is)
            if (!e.Returning)
            {
                switch (Whereabouts(HeroOf(e.Target), out MobileParty party, out Settlement place))
                {
                    case LetterRules.Reach.Party: p.SetMoveGoToPoint(party.Position, MobileParty.NavigationType.Default); break;
                    case LetterRules.Reach.Settlement:
                        p.SetMoveGoToPoint(place.GatePosition.IsValid() ? place.GatePosition : new CampaignVec2(place.Position.ToVec2(), true), MobileParty.NavigationType.Default);
                        break;
                }
                return;
            }
            Vec2 at = p.Position.ToVec2();
            if (!e.Searching)
            {
                Vec2 last = new Vec2(e.LastX, e.LastY);
                if ((at - last).Length < 3f || (main.Position.ToVec2() - at).Length < ChaseRange) e.Searching = true;
                else { p.SetMoveGoToPoint(new CampaignVec2(last, true), MobileParty.NavigationType.Default); return; }
            }
            p.SetMoveGoToPoint(main.Position, MobileParty.NavigationType.Default);
        }

        private static void Homeward(Errand e, MobileParty p)
        {
            if (Hired(e) && !LetterRules.ComesBack(e.BearerKind) && KnowledgeBehavior.Instance != null) { ReturnByRider(KnowledgeBehavior.Instance, e, p); return; }
            e.Arrived = CampaignTime.Now.ToHours;
            e.Returning = true;
            e.Searching = false;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            e.LastX = me.x;
            e.LastY = me.y;
            BearerSteer(e, p);
        }

        private static void TurnBack(Errand e, MobileParty p, string answer)
        {
            e.Answer = answer;
            e.Undelivered = true;
            LastReport = $"letter #{e.Id} not delivered: {answer}";
            Log.Info("letters: " + LastReport);
            Homeward(e, p);
        }

        // ---------------------------------------------------------------- the reading

        /// <summary>At the recipient: a runner may have sold the letter on the way (it arrives late); otherwise it is read now.</summary>
        private static void Reached(KnowledgeBehavior k, Errand e, MobileParty p, Hero to)
        {
            if (SoldOnTheRoad(k, e, p, to)) return;
            Deliver(k, e, p, to);
        }

        /// <summary>She hands the letter over: his answer is decided and takes effect now; she carries its words back.</summary>
        private static void Deliver(KnowledgeBehavior k, Errand e, MobileParty p, Hero to)
        {
            Arrivals++;
            Hero bearer = HeroOf(e.Bearer);
            string name = to.Name.ToString(), he = HeShe(to);
            bool kin = to.Clan == Clan.PlayerClan;
            int relation = (int)to.GetRelationWithPlayer();
            MobileParty led = to.PartyBelongedTo != null && to.PartyBelongedTo.LeaderHero == to ? to.PartyBelongedTo : null;
            bool atWar = to.MapFaction != null && Hero.MainHero.MapFaction != null && to.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction);
            bool inArmy = led?.Army != null;
            Settlement near = to.CurrentSettlement ?? LogFacts.Nearest(p.Position.ToVec2());
            switch (e.Letter)
            {
                case LetterRules.Goodwill:
                {
                    double last = k.Goodwill.TryGetValue(to.StringId, out double t) ? t : -1;
                    int gain = !e.Bribed && LetterRules.GoodwillCounts(last, CampaignTime.Now.ToHours) ? LetterRules.GoodwillGain(bearer?.GetSkillValue(DefaultSkills.Charm) ?? 0) : 0;
                    if (gain > 0)
                    {
                        // (No native corner notice: the player hears of it from her, when she is back.)
                        ChangeRelationAction.ApplyPlayerRelation(to, gain, false, false);
                        k.Goodwill[to.StringId] = CampaignTime.Now.ToHours;
                    }
                    e.Answer = LetterRules.Answer(e.Letter, true, name, he, gain, null, null, null);
                    break;
                }
                case LetterRules.News:
                {
                    var told = new List<string>();
                    string doing = led?.Army != null ? $"{name} rides with the host of {led.Army.LeaderParty?.LeaderHero?.Name}."
                        : led?.SiegeEvent != null ? $"{name} lies before {led.SiegeEvent.BesiegedSettlement?.Name}."
                        : to.CurrentSettlement != null ? $"{name} keeps to {to.CurrentSettlement.Name}." : near != null ? $"{name} is in the field near {near.Name}." : null;
                    if (doing != null) told.Add(doing);
                    foreach (Fact f in k.HeldBy(to, near).Where(x => !e.Bribed && !x.PlayerKnows && x.Kind != FactKind.Sighting).OrderByDescending(x => (int)x.Importance).ThenByDescending(x => x.When).Take(2).ToList())
                    {
                        if (k.PlayerLearn(f, $"a letter from {name}")) told.Add($"{char.ToUpperInvariant(f.Text[0]) + f.Text.Substring(1)}.");
                    }
                    e.Answer = LetterRules.Answer(e.Letter, true, name, he, 0, null, string.Join(" ", told), null);
                    break;
                }
                case LetterRules.Home:
                    e.Answer = near != null ? Reply(k, to, near) : LetterRules.Answer(e.Letter, true, name, he, 0, null, null, null);
                    break;
                default:   // follow, meet, come
                {
                    bool agreed = led != null && LetterRules.Agrees(kin, relation, atWar, inArmy);
                    if (agreed) Summon(e, led);
                    e.Answer = LetterRules.Answer(e.Letter, agreed, name, he, 0, Settlement.Find(e.Place ?? "")?.Name?.ToString(), null,
                                                  LetterRules.WhyNot(led != null, relation, atWar, inArmy));
                    break;
                }
            }
            if (e.Bribed) e.Answer = LetterRules.Bribed(name, he) + (e.Letter == LetterRules.Goodwill || e.Letter == LetterRules.News ? "" : " " + e.Answer);
            LastReport = $"{NameOf(e)} gave {name} the {e.Letter} letter{(near != null ? " near " + near.Name : "")}: {e.Answer}";
            Log.Info($"letters: #{e.Id} {LastReport}");
            if (AiiAsk(e, to, p)) return;   // (living_letters_aii: he waits for the recipient's own reply)
            Homeward(e, p);
        }

        /// <summary>The summoned party sets out (the shipped rule): to the player, to ride with him, or to the meeting place; released at HoldUntil.</summary>
        private static void Summon(Errand e, MobileParty party)
        {
            party.Ai.SetDoNotMakeNewDecisions(true);
            Settlement meet = e.Letter == "meet" ? Settlement.Find(e.Place ?? "") : null;
            if (e.Letter == "follow") party.SetMoveEscortParty(MobileParty.MainParty, MobileParty.NavigationType.Default, false);
            else if (meet != null) party.SetMoveGoToSettlement(meet, MobileParty.NavigationType.Default, false);
            else party.SetMoveGoToPoint(MobileParty.MainParty.Position, MobileParty.NavigationType.Default);
            e.HeldParty = party.StringId;
            // (The ride there: a fixed 48 h let a party hundreds of units away go back to its own AI before it arrived.)
            float away = (party.Position.ToVec2() - (meet != null ? meet.Position.ToVec2() : MobileParty.MainParty.Position.ToVec2())).Length;
            double ride = away / Math.Max(1f, party.Speed) * 1.5;
            e.HoldUntil = CampaignTime.Now.ToHours + (e.Letter == "follow" ? ride + 72 : Math.Max(48, ride + 12));
        }

        // ---------------------------------------------------------------- back

        private static void ArriveBack(Errand e, MobileParty p)
        {
            e.Back = CampaignTime.Now.ToHours;
            BearersBack++;
            BearerSteer(e, p);
            string who = NameOf(e);
            LastReport = $"{who} is back";
            Log.Info($"letters: #{e.Id} {LastReport}, and keeps beside the player until asked");
            string Who = char.ToUpperInvariant(who[0]) + who.Substring(1);
            Say(Hired(e) && e.Escorts > 1 ? $"{Who}, and his comrade, have ridden back, and wait to speak with you." : $"{Who} has ridden back, and waits to speak with you.");
        }

        /// <summary>The player met her himself (LetterDialogue): riding back counts as back.</summary>
        internal static void MetOnTheRoad(Errand e)
        {
            if (e == null || e.Back > 0 || !e.Returning) return;
            MobileParty p = PartyOf(e);
            if (p != null) ArriveBack(e, p);
        }

        /// <summary>The player takes the letter back before it is delivered (LetterDialogue): no answer, no refund.</summary>
        internal static void CallOff(Errand e)
        {
            if (e == null || e.Returning) return;
            e.Answer = null;
            e.Undelivered = true;
            Rejoin(e, "called off by the player");
        }

        /// <summary>She and her escort fall in with the player's party again; her party ends. The errand stays only while a lord she
        /// summoned is still held to his word (HeldParty, released by Hourly).</summary>
        internal static bool Rejoin(Errand e, string reason)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (Hired(e)) return EndHired(e, reason);
            if (e == null || k == null || e.Bearer == null) return false;
            MobileParty p = PartyOf(e);
            Hero bearer = HeroOf(e.Bearer);
            e.Party = null;      // (before the party ends: OnPartyDestroyed must not read it as waylaid)
            e.Bearer = null;
            bool ok = p != null ? Bearers.HandBack(p, reason) : Bearers.Return(bearer, reason);
            if (e.HeldParty == null) k.Errands.Remove(e);
            if (ok) BearersRejoined++;
            return ok;
        }

        // ---------------------------------------------------------------- each hour

        /// <summary>Hourly, before the hired riders' rules. True: this errand is a bearer's and was dealt with.</summary>
        private static bool BearerHourly(KnowledgeBehavior k, Errand e, double now)
        {
            if (!Carried(e)) return false;
            Hero bearer = HeroOf(e.Bearer);
            MobileParty p = PartyOf(e);
            if (Hired(e) && HiredLeaving(k, e, p, now)) return true;
            if (p == null)
            {
                if (Hired(e)) HiredGone(k, e, null, null);
                else PartyGone(k, e, bearer, null, now);
                return true;
            }
            if (!On) { Rejoin(e, "messengers are off"); return true; }
            if (p.MapEvent != null) return true;
            if (e.Back > 0)
            {
                if (LetterRules.RejoinsUnasked(e.Back, now))
                {
                    if (!string.IsNullOrEmpty(e.Answer)) Say($"{NameOf(e)}: \"{e.Answer}\"");
                    AiiHandOver(e);
                    Rejoin(e, "back a day and never asked");
                }
                else BearerSteer(e, p);
                return true;
            }
            if (!e.Returning && now - e.Created > 24 * 12)
            {
                Hero to = HeroOf(e.Target);
                TurnBack(e, p, LetterRules.Undelivered(to?.Name?.ToString() ?? "him", true, false));
                return true;
            }
            CoverBearer(e, p);
            BearerSteer(e, p);
            return true;
        }

        // ---------------------------------------------------------------- lost

        /// <summary>Her party is gone from the map: beaten on the road (by: who did it), or missing after a load. LetterRules.Loaded
        /// decides: a captive stays native's (ransom, rescue or escape), a free bearer walks back, a dead one's errand ends.</summary>
        private static void PartyGone(KnowledgeBehavior k, Errand e, Hero bearer, PartyBase by, double now)
        {
            if (e.AfootUntil > 0)
            {
                // She got away and is walking back.
                if (bearer == null || !bearer.IsAlive) { e.Bearer = null; if (e.HeldParty == null) k.Errands.Remove(e); return; }
                if (!bearer.IsPrisoner)
                {
                    if (now >= e.AfootUntil && MobileParty.MainParty.MapEvent == null)
                    {
                        string her = bearer.IsFemale ? "her" : "his";
                        Say($"{bearer.Name} walks into camp, without {her} horse or {her} letter.");
                        Rejoin(e, "walked back after her party was lost");
                    }
                    return;
                }
                // (Taken after all -- native made her a prisoner after her party ended, or she was caught walking: the captive's news below.)
                e.AfootUntil = 0;
            }
            AiiLost(e);   // (living_letters_aii: an AI-written reply she carried is not lost with her)
            Vec2 at = bearer != null ? LogFacts.WhereIs(bearer) : Vec2.Invalid;
            if (!at.IsValid) at = new Vec2(e.LastX, e.LastY);
            Settlement near = LogFacts.Nearest(at);
            string who = bearer?.Name?.ToString() ?? "your courier";
            switch (LetterRules.Loaded(false, bearer != null && bearer.IsAlive, bearer != null && bearer.IsPrisoner))
            {
                case LetterRules.OnLoad.LeaveCaptive:
                {
                    string captor = bearer.PartyBelongedToAsPrisoner?.Name?.ToString() ?? by?.Name?.ToString();
                    BearersTaken++;
                    LostCount++;
                    k.Add(new Fact
                    {
                        Kind = FactKind.Courier, Importance = Importance.Regional, AboutPlayer = true, X = at.x, Y = at.y, Settlement = near?.StringId, Hero = bearer.StringId,
                        Text = captor != null ? $"{who}, riding with a letter, was taken near {near?.Name} by {captor}" : $"{who}, riding with a letter, was taken near {near?.Name}",
                    });
                    LastReport = $"{who} was taken{(captor != null ? " by " + captor : "")} near {near?.Name}";
                    Log.Info($"letters: #{e.Id} {LastReport}; her captivity is native's (ransom, rescue or escape)");
                    e.Bearer = null;
                    e.Party = null;
                    if (e.HeldParty == null) k.Errands.Remove(e);
                    break;
                }
                case LetterRules.OnLoad.HandBack:
                    e.Party = null;
                    e.Lost = true;
                    e.Undelivered = !e.Returning;
                    e.AfootUntil = now + LetterRules.AfootHours((MobileParty.MainParty.Position.ToVec2() - at).Length);
                    if (by != null)
                    {
                        LostCount++;
                        k.Add(new Fact
                        {
                            Kind = FactKind.Courier, Importance = Importance.Local, AboutPlayer = true, X = at.x, Y = at.y, Settlement = near?.StringId, Hero = bearer.StringId,
                            Text = $"{who}, riding with a letter, was set upon near {near?.Name} by {by.Name} and got away on foot",
                        });
                    }
                    LastReport = $"{who} lost the courier party near {near?.Name} and walks back";
                    Log.Info($"letters: #{e.Id} {LastReport} ({e.AfootUntil - now:F0} h)");
                    break;
                default:
                    Log.Info($"letters: #{e.Id} its bearer is dead or gone; the errand ends");
                    e.Bearer = null;
                    e.Party = null;
                    if (e.HeldParty == null) k.Errands.Remove(e);
                    break;
            }
        }
    }
}
