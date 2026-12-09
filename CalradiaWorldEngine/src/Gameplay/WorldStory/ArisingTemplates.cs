using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Knowledge;
using CalradiaWorldEngine.Gameplay.QuestScroll;
using CalradiaWorldEngine.Gameplay.WorldStory.Sim;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Issues;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.WorldStory
{
    /// <summary>Something happening in the world that someone might pay a stranger to do something about. It lapses by itself: if nobody comes, the
    /// world goes on.</summary>
    public sealed class Opening
    {
        public string Template, Subject, SubjectName, Realm, RealmName, About, AboutName, Party, Contest, Why;
        public double Since, Until;
        public float X, Y;
        /// <summary>R-126 (world_quests): the cause's kind for the quest parts (Sim/QuestParts), and whether it is a cause near the player
        /// (offered hourly). Null and false with the switch off, and in older saves.</summary>
        public string Cause;
        public bool Local;
        /// <summary>R-126 phase 2: the notable the player told of it (world_quests_report), who gives the job if he can; a lonely stretch the band
        /// holds (scene metres "x,y", from S5's land places through Wayside.Planned). Null otherwise.</summary>
        public string Giver, Lead;
    }

    /// <summary>
    /// One quest's facts (saved as JSON in one string field of <see cref="ArisingIssue"/> / <see cref="ArisingQuest"/>): ids and the names as they were,
    /// so a dead target or a lost town is something to react to and never a dangling reference.
    /// </summary>
    public sealed class QuestCase
    {
        public string Template, Subject, SubjectName, Realm, RealmName, About, AboutName, Party, Contest, Why;
        public string Giver, GiverName, Target, TargetName, There, ThereName, Other, OtherName, ReportTo, ReportToName, OwnerSeen;
        public int Amount, Gold, Stage;
        public double Since;
        public float Days, X, Y;
        /// <summary>R-126: the parts it was built from (Cause, the cause's id, Want, Obstacle, Ways), the goods to bring back (an item id),
        /// a band's camp (a hideout settlement id), and the wording's variant.</summary>
        public string Cause, CauseId, Want, Obstacle, Ways, Item, Camp, Variant;
        /// <summary>R-126 phase 2: the stretch the band holds (scene metres "x,y"), and whether the player brought the matter (reported).</summary>
        public string Lead;
        public bool Reported;
    }

    /// <summary>
    /// What can arise, and from what. Each template names the events that open it, who could plausibly be asking (cast from whoever is alive and in place on the
    /// day), and when it stops mattering. The player is a hired hand: the people asking are townsmen and headmen, never a chosen one's mentor, and the
    /// people who count do not know the player's name.
    /// </summary>
    internal static class ArisingTemplates
    {
        public const string Letter = "letter", Grain = "grain", Muster = "muster", Witness = "witness", Birth = "birth";
        /// <summary>R-126's shells (world_quests): get back what was taken, hunt the band, warn the next place, grain for a burned village.</summary>
        public const string Recover = "recover", Hunt = "hunt", Warn = "warn", Relief = "relief";
        public const string GrainId = "grain";

        /// <summary>How near the player a cause must be to become a job of its own (world_quests_km, in map units).</summary>
        public static float LocalRange => BattleSettings.WorldQuestsKm * 1000f / Math.Max(1f, LivingWorld.Scale);

        /// <summary>R-126 phase 2: what counts as near the player (world_quests_near_km, in map units).</summary>
        public static float NearRange => BattleSettings.WorldQuestsNearKm * 1000f / Math.Max(1f, LivingWorld.Scale);

        /// <summary>The opening's distance from the player now, in map units (a large number with no player).</summary>
        internal static float FromPlayer(Opening o)
        {
            MobileParty me = MobileParty.MainParty;
            return me == null ? float.MaxValue : (new Vec2(o.X, o.Y) - me.Position.ToVec2()).Length;
        }

        private static bool Near(WorldEvent e)
        {
            MobileParty me = MobileParty.MainParty;
            return me != null && (e.X != 0f || e.Y != 0f) && (new Vec2(e.X, e.Y) - me.Position.ToVec2()).Length <= LocalRange;
        }

        /// <summary>The cause's kind for the quest parts, with world_quests on.</summary>
        private static Opening Tag(Opening o, string cause, bool local = false)
        {
            if (BattleSettings.WorldQuests)
            {
                o.Cause = cause;
                o.Local = local;
            }
            return o;
        }

        /// <summary>The openings one event makes, if any.</summary>
        public static IEnumerable<Opening> OpeningsFor(WorldEvent e)
        {
            switch (e.Kind)
            {
                case WorldEventKind.TownStarving:
                    if (e.Settlement != null) yield return Tag(Open(Grain, e, 14f), "starving");
                    break;
                case WorldEventKind.ArmyMustered:
                    if (e.Party != null) yield return Tag(Open(Muster, e, 6f), "muster");
                    break;
                case WorldEventKind.RulerDied:
                case WorldEventKind.LordDied:
                    if (e.Detail == "DiedInBattle" || e.Detail == "Executed" || e.Detail == "ExecutionAfterMapEvent" || e.Detail == "Murdered") yield return Tag(Open(Witness, e, 10f), "death");
                    break;
                case WorldEventKind.PartyRobbed:
                case WorldEventKind.PartyBeatenInWar:
                    // a village's carts or a caravan beaten near the player (NativeWorldEvents.OnBattleEnded): fresh for three days
                    if (BattleSettings.WorldQuests && e.Settlement != null && e.Party != null && Near(e))
                        yield return Tag(Open(Recover, e, 3f), e.Kind == WorldEventKind.PartyRobbed ? "robbed" : "warloss", true);
                    break;
                case WorldEventKind.VillageRaided:
                    if (BattleSettings.WorldQuests && e.Settlement != null && Near(e)) yield return Tag(Open(Relief, e, 4f), "raided", true);
                    break;
                case WorldEventKind.SuccessionOpened:
                {
                    Opening o = Tag(Open(Letter, e, 5f), "claim");
                    o.Contest = "vote:" + e.Kingdom;
                    o.Why = Chronicle.T("{=cwe_ws_why_vote}the council of {REALM} is choosing a ruler", ("REALM", e.KingdomName));
                    yield return o;
                    break;
                }
                case WorldEventKind.RebellionRose:
                {
                    Opening o = Tag(Open(Letter, e, 12f), "claim");
                    o.Contest = "rebels:" + e.Clan;
                    o.Why = Chronicle.T("{=cwe_ws_why_rising}{TOWN} has risen against {REALM}", ("TOWN", e.SettlementName), ("REALM", e.KingdomName));
                    yield return o;
                    break;
                }
                case WorldEventKind.ClanDefected:
                {
                    Opening o = Tag(Open(Letter, e, 8f), "claim");
                    o.Realm = e.Kingdom2;
                    o.RealmName = e.Kingdom2Name;
                    o.Why = Chronicle.T("{=cwe_ws_why_defect}{CLAN} has gone over from {REALM}, and others are thinking of it", ("CLAN", e.ClanName), ("REALM", e.Kingdom2Name));
                    yield return o;
                    break;
                }
                case WorldEventKind.ClaimWhispered:
                case WorldEventKind.ClaimDeclared:
                {
                    Opening o = Tag(Open(Letter, e, 10f), "claim");
                    o.Contest = "claim:" + e.Party;
                    o.Why = Chronicle.T("{=cwe_ws_why_claim}{WHO} has a claim on {REALM}, and is counting friends", ("WHO", e.HeroName), ("REALM", e.KingdomName));
                    yield return o;
                    if (e.Kind == WorldEventKind.ClaimWhispered && (e.Detail == ClaimKinds.Bastard || e.Detail == ClaimKinds.FalseHeir))
                    {
                        Opening b = Tag(Open(Birth, e, 12f), "birth");
                        b.Contest = "claim:" + e.Party;
                        b.Why = e.Party;
                        yield return b;
                    }
                    break;
                }
                case WorldEventKind.FactionFormed:
                case WorldEventKind.CivilWarBegan:
                {
                    Opening o = Tag(Open(Letter, e, 12f), "claim");
                    o.Contest = $"bellum:{e.Kingdom}|{e.Clan}|{e.Detail}";
                    o.Why = Chronicle.T("{=cwe_ws_why_faction}{WHO} of {CLAN} has a party in {REALM} now, and is counting friends", ("WHO", e.HeroName), ("CLAN", e.ClanName), ("REALM", e.KingdomName));
                    yield return o;
                    break;
                }
            }
        }

        private static Opening Open(string template, WorldEvent e, float days) => new Opening
        {
            Template = template, Subject = e.Settlement, SubjectName = e.SettlementName, Realm = e.Kingdom, RealmName = e.KingdomName, About = e.Hero, AboutName = e.HeroName, Party = e.Party,
            Why = e.Detail, Since = e.Hours, Until = e.Hours + days * 24, X = e.X, Y = e.Y,
        };

        // ---------------------------------------------------------------- whether it still matters

        /// <summary>Still something a stranger could help with? False, and why not, when events have moved on.</summary>
        public static bool StillMatters(string template, string subject, string realm, string party, string contest, int stage, out string why)
        {
            why = null;
            switch (template)
            {
                case Grain:
                    if (WorldStoryBehavior.Instance?.Data.Starving.Contains(subject ?? "") == true) return true;
                    why = "grain.fed";
                    return false;
                case Muster:
                {
                    if (stage >= 1) return true;   // (what was seen can still be told)
                    Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == realm);
                    if (k != null && k.Armies.Any(a => a.LeaderParty?.StringId == party)) return true;
                    why = "muster.gone";
                    return false;
                }
                case Birth:
                    if (contest != null && WorldStoryBehavior.Instance?.Politics.Contests().All(c => c.Id != contest) == true) { why = "birth.settled"; return false; }
                    return true;
                case Letter:
                {
                    Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == realm);
                    if (k == null || k.IsEliminated) { why = "letter.realm_gone"; return false; }
                    if (contest != null && WorldStoryBehavior.Instance?.Politics.Contests().All(c => c.Id != contest) == true) { why = "letter.settled"; return false; }
                    return true;
                }
                case Hunt:
                    if (stage >= 1 || PartyById(party)?.IsActive == true) return true;   // (beaten or found can still be told)
                    why = "hunt.gone";
                    return false;
                case Warn:
                    if (PartyById(party)?.IsActive == true) return true;
                    why = "warn.gone";
                    return false;
            }
            return true;
        }

        /// <summary>A party by its id, alive or not (null when it is gone from the campaign). Daily and hourly, never per frame.</summary>
        internal static MobileParty PartyById(string id) => string.IsNullOrEmpty(id) ? null : MobileParty.All.FirstOrDefault(p => p.StringId == id);

        // ---------------------------------------------------------------- casting

        private static bool Free(Hero h) => h != null && h.IsAlive && h.IsNotable && h.CurrentSettlement != null && h.Issue == null && h.CanHaveCampaignIssues() && h != Hero.MainHero;

        private static bool NotAgainstPlayer(Settlement s) => s?.MapFaction == null || Hero.MainHero?.MapFaction == null || !s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction);

        /// <summary>R-126 phase 2: a notable who could take on a job of ours now, in a place at peace with the player.</summary>
        internal static bool IsFree(Hero h) => Free(h) && NotAgainstPlayer(h.CurrentSettlement);

        /// <summary>R-126 phase 2: a place at peace with the player with someone free to ask.</summary>
        internal static bool CanGive(Settlement s)
        {
            if (s == null || !NotAgainstPlayer(s)) return false;
            foreach (Hero h in s.Notables) if (Free(h)) return true;
            return false;
        }

        /// <summary>R-126: one of the candidates, in today's order: the first with no salt (exactly as before), else a salted draw over the first
        /// four that favours the front (Sim/WorldSalt.PickAmong), so the nearest town is likeliest but two campaigns need not ask the same man.</summary>
        private static T Choose<T>(IEnumerable<T> ordered, Opening o, string what) where T : class
        {
            string salt = QuestSalt.Now;
            if (salt.Length == 0) return ordered.FirstOrDefault();
            List<T> list = ordered.Take(4).ToList();
            return list.Count == 0 ? null : list[WorldSalt.PickAmong(list.Count, salt, OpeningKey(o) + "|" + what)];
        }

        /// <summary>An opening's own id: the same for the same opening in every session (the parts and the salt key on it).</summary>
        internal static string OpeningKey(Opening o) => $"{o.Cause ?? o.Template}:{o.Subject ?? o.Party ?? o.Realm ?? o.About ?? ""}:{(long)o.Since}";

        /// <summary>A notable of this place, the headman first (a village's own voice), the rest after; with world_quests_near, a town's merchants
        /// before its other notables (theirs are the carts on its roads).</summary>
        private static IEnumerable<Hero> Locals(Settlement s, Func<Hero, bool> ok) =>
            s == null ? Enumerable.Empty<Hero>() : s.Notables.Where(ok).OrderByDescending(h => h.IsHeadman ? 2 : BattleSettings.WorldQuestsNear && h.IsMerchant ? 1 : 0);

        /// <summary>R-126 phase 2: the giver an opening names (the notable the player told, a robbed caravan's merchant), when he can give it.</summary>
        private static Hero Named(Opening o, string id) =>
            BattleSettings.WorldQuestsNear || BattleSettings.WorldQuestsReport ? (Hero.Find(id ?? "") is Hero h && Free(h) && NotAgainstPlayer(h.CurrentSettlement) ? h : null) : null;

        /// <summary>Who is asking and of whom, from whoever is there today. False: nobody fits, and the opening lapses.</summary>
        public static bool TryCast(Opening o, out QuestCase c)
        {
            c = null;
            Vec2 at = new Vec2(o.X, o.Y);
            switch (o.Template)
            {
                case Grain:
                {
                    Settlement town = Settlement.Find(o.Subject ?? "");
                    Hero g = town == null ? null : Choose(town.Notables.Where(Free).OrderByDescending(h => h.IsMerchant ? 2 : h.IsArtisan ? 1 : 0), o, "giver");
                    if (g == null || !NotAgainstPlayer(town)) return false;
                    ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>(GrainId);
                    if (grain == null) return false;
                    int n = Math.Min(30, 10 + (int)(town.Town.Prosperity / 500f));
                    int price = Math.Max(town.Town.GetItemPrice(grain), grain.Value);
                    c = Case(o, g);
                    c.Amount = n;
                    c.Gold = (int)(n * price * 1.5f);
                    c.Days = 12f;
                    return true;
                }
                case Letter:
                {
                    Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == o.Realm);
                    if (k == null || k.IsEliminated) return false;
                    if (k.Leader == Hero.MainHero) return false;   // (nobody asks the ruler to carry the plot against the ruler)
                    List<Settlement> towns = k.Settlements.Where(s => s.IsTown && !s.IsUnderSiege && NotAgainstPlayer(s)).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).ToList();
                    Settlement from = Choose(towns.Where(s => s.Notables.Any(n => Free(n) && (n.IsMerchant || n.IsGangLeader))), o, "from");
                    if (from == null) return false;
                    Hero g = Choose(from.Notables.Where(n => Free(n) && (n.IsMerchant || n.IsGangLeader)), o, "giver");
                    if (g == null) return false;
                    Settlement to = Choose(towns.Where(s => s != from && s.Position.ToVec2().Distance(from.Position.ToVec2()) > 40f && s.Position.ToVec2().Distance(from.Position.ToVec2()) < 500f).Where(s => s.Notables.Any(n => n.IsAlive)), o, "to");
                    Hero t = to == null ? null : Choose(to.Notables.Where(n => n.IsAlive), o, "target");
                    if (t == null) return false;
                    Hero other = from.Notables.FirstOrDefault(n => n.IsAlive && n != g);
                    c = Case(o, g);
                    SetTarget(c, t);
                    if (other != null) { c.Other = other.StringId; c.OtherName = other.Name?.ToString(); }
                    c.Gold = (int)((120f + from.Position.ToVec2().Distance(to.Position.ToVec2()) * 0.5f) * JobsBehavior.PayScale(from));
                    c.Days = Math.Max(4f, (float)(o.Until - CampaignTime.Now.ToHours) / 24f + 2f);
                    return true;
                }
                case Muster:
                {
                    Kingdom army = Kingdom.All.FirstOrDefault(x => x.StringId == o.Realm);
                    if (army == null) return false;
                    Settlement from = Choose(Settlement.All.Where(s => s.IsTown && s.MapFaction != null && s.MapFaction.IsAtWarWith(army) && NotAgainstPlayer(s) && s.Position.ToVec2().Distance(at) < 300f && s.Notables.Any(Free))
                        .OrderBy(s => (s.Position.ToVec2() - at).LengthSquared), o, "from");
                    Hero g = from == null ? null : Choose(from.Notables.Where(Free), o, "giver");
                    if (g == null) return false;
                    c = Case(o, g);
                    c.Gold = (int)(180f * JobsBehavior.PayScale(from));
                    c.Days = 5f;
                    return true;
                }
                case Birth:
                {
                    Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == o.Realm);
                    if (k == null || k.IsEliminated || k.Leader == Hero.MainHero) return false;
                    Settlement from = Choose(k.Settlements.Where(s => s.IsTown && !s.IsUnderSiege && NotAgainstPlayer(s) && s.Notables.Count(Free) >= 1 && s.Notables.Count(n => n.IsAlive) >= 2).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared), o, "from");
                    if (from == null) return false;
                    Hero g = Choose(from.Notables.Where(Free), o, "giver");
                    if (g == null) return false;
                    Hero other = from.Notables.FirstOrDefault(n => n.IsAlive && n != g);
                    Settlement near = k.Settlements.Where(s => s.IsVillage && s.Notables.Any(n => n.IsAlive)).OrderBy(s => s.Position.DistanceSquared(from.Position)).Skip(2).FirstOrDefault();
                    Hero t = near?.Notables.FirstOrDefault(n => n.IsHeadman && n.IsAlive) ?? near?.Notables.FirstOrDefault(n => n.IsAlive);
                    if (t == null) return false;
                    c = Case(o, g);
                    SetTarget(c, t);
                    if (other != null) { c.Other = other.StringId; c.OtherName = other.Name?.ToString(); }
                    c.Gold = (int)(150f * JobsBehavior.PayScale(from));
                    c.Days = 9f;
                    return true;
                }
                case Witness:
                {
                    if (!at.IsValid || at.x == 0f && at.y == 0f) return false;
                    Settlement near = Settlement.All.Where(s => s.IsVillage && s.Notables.Any(n => n.IsAlive)).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
                    Hero t = near?.Notables.FirstOrDefault(n => n.IsHeadman && n.IsAlive) ?? near?.Notables.FirstOrDefault(n => n.IsAlive);
                    if (t == null) return false;
                    Kingdom k = Kingdom.All.FirstOrDefault(x => x.StringId == o.Realm);
                    Settlement from = Choose((k?.Settlements ?? Enumerable.Empty<Settlement>()).Where(s => s.IsTown && NotAgainstPlayer(s) && s.Notables.Any(Free)).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared), o, "from")
                        ?? Choose(Settlement.All.Where(s => s.IsTown && NotAgainstPlayer(s) && s.Notables.Any(Free)).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared), o, "from2");
                    Hero g = from == null ? null : Choose(from.Notables.Where(Free), o, "giver");
                    if (g == null) return false;
                    c = Case(o, g);
                    SetTarget(c, t);
                    c.Gold = (int)(100f * JobsBehavior.PayScale(from));
                    c.Days = 8f;
                    return true;
                }
                case Recover:
                {
                    // the village whose carts were taken: its own produce, brought back from the band or bought
                    Settlement home = Settlement.Find(o.Subject ?? "");
                    ItemObject goods = home?.Village?.VillageType?.PrimaryProduction;
                    if (goods == null || o.Why != "villagers" || !NotAgainstPlayer(home)) return false;
                    Hero g = Choose(Locals(home, Free), o, "giver");
                    if (g == null) return false;
                    c = Case(o, g);
                    c.Item = goods.StringId;
                    c.Amount = Math.Min(12, 4 + (int)(home.Village.Hearth / 150f));
                    Settlement market = home.Village.Bound;
                    int price = Math.Max(goods.Value, market?.Town?.GetItemPrice(goods) ?? goods.Value);
                    c.Gold = (int)(c.Amount * price * 1.3f);
                    c.Variant = PartyById(o.Party)?.IsActive == true ? "band" : "price";
                    c.Days = 8f;
                    return true;
                }
                case Hunt:
                {
                    MobileParty band = PartyById(o.Party);
                    if (band == null || !band.IsActive || !band.IsBandit) return false;
                    Settlement home = Settlement.Find(o.Subject ?? "");
                    if (home == null || !NotAgainstPlayer(home)) return false;
                    // the one the player told, else a robbed caravan's own merchant (phase 2), else the place's own
                    Hero g = Named(o, o.Giver) ?? (o.Why == "caravan" ? Named(o, o.About) : null) ?? Choose(Locals(home, Free), o, "giver");
                    if (g == null) return false;
                    c = Case(o, g);
                    c.Party = band.StringId;
                    c.Amount = band.MemberRoster?.TotalManCount ?? 0;
                    Settlement camp = band.HomeSettlement;
                    if (camp != null && camp.IsHideout)
                    {
                        // someone near where it happened saw which way they went
                        Settlement near = Settlement.All.Where(s => s.IsVillage && s != home && s.Notables.Any(n => n.IsAlive)).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
                        Hero t = near == null ? null : Locals(near, n => n.IsAlive).FirstOrDefault();
                        if (t != null)
                        {
                            c.Camp = camp.StringId;
                            c.Variant = "camp";
                            SetTarget(c, t);
                        }
                    }
                    c.Gold = (int)((80f + 6f * c.Amount) * JobsBehavior.PayScale(home));
                    c.Days = 6f;
                    c.Lead = o.Lead;
                    c.Reported = o.Giver != null && g.StringId == o.Giver;
                    return true;
                }
                case Warn:
                {
                    // the next place in the way of the men who did it, warned in time
                    MobileParty raider = PartyById(o.Party);
                    if (raider == null || !raider.IsActive || raider.MapFaction == null) return false;
                    IFaction enemy = raider.MapFaction;
                    Vec2 rp = raider.Position.ToVec2();
                    Settlement from = Settlement.Find(o.Subject ?? "");
                    if (from == null || !from.Notables.Any(Free) || !NotAgainstPlayer(from))
                        from = Choose(Settlement.All.Where(s => s.IsTown && s.MapFaction != null && s.MapFaction.IsAtWarWith(enemy) && NotAgainstPlayer(s) && s.Position.ToVec2().Distance(rp) < 300f && s.Notables.Any(Free))
                            .OrderBy(s => (s.Position.ToVec2() - rp).LengthSquared), o, "from");
                    Hero told = Named(o, o.Giver);
                    if (told != null) from = told.CurrentSettlement;
                    Hero g = told ?? (from == null ? null : Choose(Locals(from, Free), o, "giver"));
                    if (g == null) return false;
                    // a band's next village is one it can reach soon (phase 2: within the near range of it), a host's within a day or two
                    float reach = o.Cause == "band" ? NearRange * 1.5f : 300f;
                    Settlement to = Choose(Settlement.All.Where(s => s.IsVillage && s != from && s.MapFaction != null && s.MapFaction.IsAtWarWith(enemy) && NotAgainstPlayer(s)
                        && s.Position.ToVec2().Distance(rp) < reach && s.Notables.Any(n => n.IsAlive)).OrderBy(s => (s.Position.ToVec2() - rp).LengthSquared), o, "to");
                    Hero t = to == null ? null : Locals(to, n => n.IsAlive).FirstOrDefault();
                    if (t == null) return false;
                    c = Case(o, g);
                    SetTarget(c, t);
                    c.Party = raider.StringId;
                    if (c.Realm == null && enemy is Kingdom k)
                    {
                        c.Realm = k.StringId;
                        c.RealmName = k.Name?.ToString();
                    }
                    c.Gold = (int)(70f * JobsBehavior.PayScale(from));
                    c.Days = 3f;
                    c.Reported = told != null;
                    if (o.Cause == "band") c.Amount = raider.MemberRoster?.TotalManCount ?? 0;
                    return true;
                }
                case Relief:
                {
                    Settlement v = Settlement.Find(o.Subject ?? "");
                    if (v == null || !v.IsVillage || !NotAgainstPlayer(v)) return false;
                    ItemObject grain = MBObjectManager.Instance.GetObject<ItemObject>(GrainId);
                    Hero g = Choose(Locals(v, Free), o, "giver");
                    if (g == null || grain == null) return false;
                    c = Case(o, g);
                    c.Amount = Math.Min(15, 5 + (int)(v.Village.Hearth / 200f));
                    c.Gold = c.Amount * grain.Value;   // what it costs, not what it's worth
                    c.Days = 10f;
                    return true;
                }
            }
            return false;
        }

        /// <summary>R-126: what is known about an opening's cause now, as the quest parts' facts (Sim/QuestParts). A fact not known is left out.</summary>
        internal static QuestCause CauseOf(Opening o)
        {
            var c = new QuestCause(o.Cause, OpeningKey(o));
            MobileParty party = PartyById(o.Party);
            bool alive = party != null && party.IsActive;
            Settlement s = Settlement.Find(o.Subject ?? "");
            bool goods = o.Why == "villagers" && s?.Village?.VillageType?.PrimaryProduction != null;
            switch (o.Cause)
            {
                case "robbed":
                    if (goods) c.Facts.Add(QuestParts.FGoods);
                    if (alive && party.IsBandit)
                    {
                        c.Facts.Add(QuestParts.FBand);
                        if (party.HomeSettlement?.IsHideout == true) c.Facts.Add(QuestParts.FCamp);
                    }
                    break;
                case "warloss":
                    if (goods) c.Facts.Add(QuestParts.FGoods);
                    if (alive) { c.Facts.Add(QuestParts.FRaider); c.Facts.Add(QuestParts.FNext); }
                    break;
                case "raided":
                    if (s != null && s.IsVillage) c.Facts.Add(QuestParts.FVillage);
                    if (alive) { c.Facts.Add(QuestParts.FRaider); c.Facts.Add(QuestParts.FNext); }
                    break;
                case "starving": c.Facts.Add(QuestParts.FTown); break;
                case "muster":
                    c.Facts.Add(QuestParts.FHost);
                    if (alive) { c.Facts.Add(QuestParts.FRaider); c.Facts.Add(QuestParts.FNext); }
                    break;
                case "band":
                    // a band in sight of a place now (phase 2): hunt it, find its camp, or warn the village past it
                    if (alive && party.IsBandit)
                    {
                        c.Facts.Add(QuestParts.FBand);
                        c.Facts.Add(QuestParts.FRaider);
                        c.Facts.Add(QuestParts.FNext);
                        if (party.HomeSettlement?.IsHideout == true) c.Facts.Add(QuestParts.FCamp);
                    }
                    break;
                case "death": c.Facts.Add(QuestParts.FSpot); break;
                case "claim": c.Facts.Add(QuestParts.FRealm); c.Facts.Add(QuestParts.FOther); break;
                case "birth": c.Facts.Add(QuestParts.FStory); c.Facts.Add(QuestParts.FOther); break;
            }
            return c;
        }

        private static QuestCase Case(Opening o, Hero giver)
        {
            Settlement home = giver.CurrentSettlement;
            return new QuestCase
            {
                Template = o.Template, Subject = o.Subject, SubjectName = o.SubjectName, Realm = o.Realm, RealmName = o.RealmName, About = o.About, AboutName = o.AboutName, Party = o.Party, Contest = o.Contest, Why = o.Why,
                Since = o.Since, X = o.X, Y = o.Y, Giver = giver.StringId, GiverName = giver.Name?.ToString(), ReportTo = giver.StringId, ReportToName = giver.Name?.ToString(), OwnerSeen = home?.OwnerClan?.StringId,
            };
        }

        public static void SetTarget(QuestCase c, Hero t)
        {
            c.Target = t?.StringId;
            c.TargetName = t?.Name?.ToString();
            Settlement there = t?.CurrentSettlement ?? t?.HomeSettlement;
            c.There = there?.StringId;
            c.ThereName = there?.Name?.ToString();
        }

        /// <summary>Someone else in the same place, when the person asked for is gone: a dead headman's place is taken by another (null: nobody left).</summary>
        public static Hero Successor(string settlementId, string notThis)
        {
            Settlement s = Settlement.Find(settlementId ?? "");
            return s?.Notables.FirstOrDefault(n => n.IsAlive && n.StringId != notThis);
        }

        // ---------------------------------------------------------------- what is said

        /// <summary>
        /// The words: fixed sentences with tokens for names, places and numbers. Everything said aloud fits one of these; speech that must be recorded later
        /// can drop the tokens' sentences into a subtitle-only part (WORLD_STORY.md section 6).
        /// </summary>
        private static readonly Dictionary<string, string> Words = new Dictionary<string, string>
        {
            // A letter: someone is counting friends, and wants it done quietly.
            ["letter.title"] = "{=cwe_ws_letter_title}A letter that should not go by the usual road",
            ["letter.desc"] = "{=cwe_ws_letter_desc}{G} wants a sealed letter taken to {T} in {THERE}, because {WHY}.",
            ["letter.brief"] = "{=cwe_ws_letter_brief}You've heard, I suppose: {WHY}. At a time like this people want to know who stands where. I have a letter for {T} in {THERE}, and I'd rather it didn't go through anyone who answers to a lord.",
            ["letter.explain"] = "{=cwe_ws_letter_explain}Into {T}'s own hand. {GOLD} denars when it's there. Don't read it, and I won't ask whether you did.",
            ["letter.accepted"] = "{=cwe_ws_letter_accepted}Here. If anyone asks, you're carrying a bill for wool.",
            ["letter.discuss"] = "{=cwe_ws_letter_discuss}Has it gone? It's no use to anyone in your saddlebag.",
            ["letter.log_start"] = "{=cwe_ws_letter_log}{G} gave you a sealed letter for {T} in {THERE}, {WAY}. {WHY_CAP}.",
            ["letter.note"] = "{=cwe_ws_letter_note}Carry {G}'s sealed letter to {T} at {THERE}. {O_NOTE}",
            ["letter.o_note"] = "{=cwe_ws_letter_o_note}{O} at {HOME} would likely pay to see it first.",
            ["letter.p_deliver"] = "{=cwe_ws_letter_p_deliver}A letter for you, from {G}. Sealed, as it left.",
            ["letter.n_deliver"] = "{=cwe_ws_letter_n_deliver}From {G}? So that's how it is. Tell no one you came here. I'll send word when I've made up my mind.",
            ["letter.p_other"] = "{=cwe_ws_letter_p_other}{G} has given me a letter for {T} in {THERE}. I thought you might want to see it first.",
            ["letter.n_other"] = "{=cwe_ws_letter_n_other}You did right. It goes no further. Here's for your trouble, and you were never here.",
            ["letter.done"] = "{=cwe_ws_letter_done}The letter is in {T}'s hands, and {G} has what was promised to you waiting.",
            ["letter.betrayed"] = "{=cwe_ws_letter_betrayed}You sold {G}'s letter to {O}. You won't be welcome at {G}'s door again.",
            ["letter.chron_done"] = "{=cwe_ws_letter_chron}{WHO_RIDER} carried word from {HOME} to {THERE} while {WHY}.",
            ["letter.chron_betrayed"] = "{=cwe_ws_letter_chron2}A letter from {HOME} to {THERE} never arrived, while {WHY}. It was said to have been sold on the road.",
            ["letter.rumour"] = "{=cwe_ws_letter_rumour}They say {G} in {HOME} is looking for a rider who keeps his mouth shut.",
            ["letter.settled"] = "{=cwe_ws_letter_settled}It's settled now, whatever was in the letter. {G} won't need it delivered; burn it.",
            ["letter.realm_gone"] = "{=cwe_ws_letter_realm_gone}{REALM} is gone, and nobody cares any more what {G} wrote about it. Burn the letter.",
            ["letter.target_gone"] = "{=cwe_ws_letter_target_gone}{T} is dead. Nobody at {THERE} will take the letter now; burn it.",
            // Grain: a town with no bread.
            ["grain.title"] = "{=cwe_ws_grain_title}Grain for {TOWN}",
            ["grain.desc"] = "{=cwe_ws_grain_desc}{TOWN} has no bread, and {G} will pay well above the market for {N} loads of grain.",
            ["grain.brief"] = "{=cwe_ws_grain_brief}You can see how it is. There's no bread in {TOWN}, and the lord's men have their own to feed. I can raise some money among the guild. I can't raise grain.",
            ["grain.explain"] = "{=cwe_ws_grain_explain}Bring me {N} loads and I'll pay {GOLD} denars, half as much again as they're worth anywhere else. Sooner is better. People are already selling their doors.",
            ["grain.accepted"] = "{=cwe_ws_grain_accepted}Then go, and don't let anyone see what you're carrying when you come back through the gate.",
            ["grain.discuss"] = "{=cwe_ws_grain_discuss}{N} loads. Have you got them? Nobody here has eaten properly in days.",
            ["grain.log_start"] = "{=cwe_ws_grain_log}{TOWN} has run out of bread. {G} will pay {GOLD} denars for {N} loads of grain.",
            ["grain.note"] = "{=cwe_ws_grain_note}Bring {N} loads of grain to {G} at {TOWN}.",
            ["grain.p_deliver"] = "{=cwe_ws_grain_p_deliver}I've brought the grain: {N} loads.",
            ["grain.n_deliver"] = "{=cwe_ws_grain_n_deliver}Get it inside, quickly. There'll be a queue by morning, and I'll be the one who decides who's first. Here's your money.",
            ["grain.done"] = "{=cwe_ws_grain_done}You brought {N} loads of grain into {TOWN}, and {G} paid you for them.",
            ["grain.chron_done"] = "{=cwe_ws_grain_chron}{WHO_RIDER} brought grain into hungry {TOWN}, and for a few days there was bread.",
            ["grain.rumour"] = "{=cwe_ws_grain_rumour}They say {G} in {TOWN} is paying half as much again for grain, and asking no questions.",
            ["grain.fed"] = "{=cwe_ws_grain_fed}There is bread in {TOWN} again, and {G} no longer needs your grain at that price.",
            // A muster: how many, and which way.
            ["muster.title"] = "{=cwe_ws_muster_title}Count the host of {REALM}",
            ["muster.desc"] = "{=cwe_ws_muster_desc}{G} wants to know how big the host of {REALM} is, and has no one to send.",
            ["muster.brief"] = "{=cwe_ws_muster_brief}{REALM} is gathering a host under {WHO}. We hear a different number from every carter. If it comes here, some of us will want to have sold up before it does.",
            ["muster.explain"] = "{=cwe_ws_muster_explain}Get close enough to count their fires, then come back and tell me. {GOLD} denars. Don't get yourself caught; I never sent you.",
            ["muster.accepted"] = "{=cwe_ws_muster_accepted}Last we heard they were {WAY}. They won't stay there.",
            ["muster.discuss"] = "{=cwe_ws_muster_discuss}Well? How many?",
            ["muster.log_start"] = "{=cwe_ws_muster_log}{G} at {HOME} will pay {GOLD} denars for a true count of the host of {REALM}, under {WHO}, last heard of {WAY}.",
            ["muster.note"] = "{=cwe_ws_muster_note}Ride near enough to the host of {REALM} to count it, last heard of {WAY}, then tell {G} at {HOME}.",
            ["muster.note_seen"] = "{=cwe_ws_muster_note_seen}Tell {G} at {HOME} what you counted: about {N} men.",
            ["muster.seen"] = "{=cwe_ws_muster_seen}You've counted the host of {REALM}: about {N} men. {G} at {HOME} will want to know.",
            ["muster.p_report"] = "{=cwe_ws_muster_p_report}I've seen them. About {N} men, under {WHO}.",
            ["muster.n_report"] = "{=cwe_ws_muster_n_report}That many. Well, that decides a few things for a few people. Your money, and we didn't speak.",
            ["muster.done"] = "{=cwe_ws_muster_done}You told {G} the size of the host of {REALM}.",
            ["muster.chron_done"] = "{=cwe_ws_muster_chron}Word of the true size of the host of {REALM} reached {HOME} before the host did.",
            ["muster.rumour"] = "{=cwe_ws_muster_rumour}They say {G} in {HOME} would pay for a true count of the host of {REALM}.",
            ["muster.gone"] = "{=cwe_ws_muster_gone}The host of {REALM} has broken up, and {G} has no more need of a count.",
            // A witness: how someone died, from someone who saw it.
            ["witness.title"] = "{=cwe_ws_witness_title}How {WHO} died",
            ["witness.desc"] = "{=cwe_ws_witness_desc}{G} wants to know how {WHO} really died, and has heard that {T} of {THERE} saw something.",
            ["witness.brief"] = "{=cwe_ws_witness_brief}There are three stories going round about how {WHO} died, and every one of them helps somebody. {T} at {THERE} is the nearest anyone lives to where it happened.",
            ["witness.explain"] = "{=cwe_ws_witness_explain}Go and ask, and bring me what you're told, not what you'd like to have been told. {GOLD} denars.",
            ["witness.accepted"] = "{=cwe_ws_witness_accepted}Don't say who sent you. People out there have had enough lords' men asking them things.",
            ["witness.discuss"] = "{=cwe_ws_witness_discuss}What did you hear about {WHO}?",
            ["witness.log_start"] = "{=cwe_ws_witness_log}{G} wants to know how {WHO} died. {T} at {THERE}, {WAY}, may have seen it.",
            ["witness.note"] = "{=cwe_ws_witness_note}Ask {T} at {THERE} how {WHO} died, then tell {G} at {HOME}.",
            ["witness.note_told"] = "{=cwe_ws_witness_note_told}Tell {G} at {HOME} what you heard about how {WHO} died.",
            ["witness.p_ask"] = "{=cwe_ws_witness_p_ask}I've come about {WHO}. They tell me you saw something.",
            ["witness.n_ask"] = "{=cwe_ws_witness_n_ask}{TOLD} That's all I know, and I'd thank you not to say where you heard it.",
            ["witness.told"] = "{=cwe_ws_witness_told}{T} at {THERE} told you what they saw. {G} at {HOME} is waiting to hear it.",
            ["witness.p_report"] = "{=cwe_ws_witness_p_report}I found someone who saw how {WHO} died.",
            ["witness.n_report"] = "{=cwe_ws_witness_n_report}So that's the way of it. Good. Now at least I know which of them is lying. Here.",
            ["witness.done"] = "{=cwe_ws_witness_done}You told {G} how {WHO} died.",
            ["witness.chron_done"] = "{=cwe_ws_witness_chron}In {HOME} they stopped arguing about how {WHO} died: someone had gone and asked.",
            ["witness.rumour"] = "{=cwe_ws_witness_rumour}They say {G} in {HOME} is paying to hear the truth about how {WHO} died.",
            ["witness.target_gone"] = "{=cwe_ws_witness_target_gone}Nobody is left at {THERE} who saw anything. {G} will have to go on wondering.",
            // A witness to a birth: whether the story about an heir is true, and what the player says it was.
            ["birth.title"] = "{=cwe_ws_birth_title}What was said about {WHO}'s birth",
            ["birth.desc"] = "{=cwe_ws_birth_desc}{G} wants someone to find out from {T} of {THERE} whether the story about {WHO} is true.",
            ["birth.brief"] = "{=cwe_ws_birth_brief}You'll have heard the story about {WHO}, and the old ruler. {T} of {THERE} was there at the right time, they say, and knows what's true. There are people in this town who'd give a lot to be sure.",
            ["birth.explain"] = "{=cwe_ws_birth_explain}Go and ask, and come back and tell me what was said. {GOLD} denars. What I do with it is my affair.",
            ["birth.accepted"] = "{=cwe_ws_birth_accepted}Be careful who hears you asking. Half of them want it to be true.",
            ["birth.discuss"] = "{=cwe_ws_birth_discuss}Well? Is there anything in it?",
            ["birth.log_start"] = "{=cwe_ws_birth_log}{G} wants to know whether the story about {WHO} is true. {T} at {THERE}, {WAY}, was there.",
            ["birth.note"] = "{=cwe_ws_birth_note}Ask {T} at {THERE} about {WHO}'s birth, then tell {G} at {HOME}. {O_NOTE_BIRTH}",
            ["birth.note_told"] = "{=cwe_ws_birth_note_told}Tell {G} at {HOME} that the story about {WHO} is true, or tell {O} it isn't. Only you know what was said.",
            ["birth.o_note"] = "{=cwe_ws_birth_o_note}{O} at {HOME} would pay to hear it first.",
            ["birth.p_ask"] = "{=cwe_ws_birth_p_ask}They say you know something about {WHO}, and whose child that is.",
            ["birth.n_ask"] = "{=cwe_ws_birth_n_ask}I know what I saw, a long time ago, and what I was paid to forget. You can make of it what you like. It won't be me who says it in the square.",
            ["birth.told"] = "{=cwe_ws_birth_told}{T} at {THERE} has told you what they remember, which could be taken more than one way. What it means now depends on what you say.",
            ["birth.p_true"] = "{=cwe_ws_birth_p_true}There's truth in it. I heard it from someone who was there.",
            ["birth.n_true"] = "{=cwe_ws_birth_n_true}Then people should hear it. Leave that to me. Here's what you were promised.",
            ["birth.p_false"] = "{=cwe_ws_birth_p_false}The story about {WHO} is a lie. I went and asked.",
            ["birth.n_false"] = "{=cwe_ws_birth_n_false}That's what I wanted to hear, and it's what will be heard. Take this, and we didn't speak.",
            ["birth.done"] = "{=cwe_ws_birth_done}You told {G} the story about {WHO} is true.",
            ["birth.sold"] = "{=cwe_ws_birth_sold}You told {O} the story about {WHO} is a lie.",
            ["birth.chron_done"] = "{=cwe_ws_birth_chron}Word spread from {HOME}: someone had found a witness to {WHO}'s birth.",
            ["birth.chron_sold"] = "{=cwe_ws_birth_chron2}Word spread from {HOME}: the tale of {WHO}'s birth had been looked into, and was a lie.",
            ["birth.rumour"] = "{=cwe_ws_birth_rumour}They say {G} in {HOME} is paying someone to look into that story about {WHO}.",
            ["birth.settled"] = "{=cwe_ws_birth_settled}Nobody cares now what {WHO} was born. It has gone too far for that, or not far enough.",
            ["birth.target_gone"] = "{=cwe_ws_birth_target_gone}Nobody at {THERE} remembers anything now. {G} will have to do without.",
            // R-126: what was taken on the road, brought back.
            ["recover.title"] = "{=cwe_wq_recover_title}What was taken from the carts of {TOWN}",
            ["recover.desc"] = "{=cwe_wq_recover_desc}{G} wants {N} loads of {ITEM} brought back: {BY} took them from the carts of {TOWN} {WAY}.",
            ["recover.brief"] = "{=cwe_wq_recover_brief}They had our carts on the road, and what they took is sold on by now, for all I know. {N} loads of {ITEM}. We can't go to market without it.",
            ["recover.brief_band"] = "{=cwe_wq_recover_brief_band}You'll have heard. They had our carts on the road, and they're still out there with what was on them. {N} loads of {ITEM}: a season's work.",
            ["recover.explain"] = "{=cwe_wq_recover_explain}Bring me {N} loads of {ITEM}, however you come by them, and I'll pay {GOLD} denars. Take it off them or buy it where you can; I won't ask which.",
            ["recover.accepted"] = "{=cwe_wq_recover_accepted}Then go. The sooner it's back, the less of the season is lost.",
            ["recover.discuss"] = "{=cwe_wq_recover_discuss}Have you got it? {N} loads of {ITEM}.",
            ["recover.log_start"] = "{=cwe_wq_recover_log}{G} of {TOWN} will pay {GOLD} denars for {N} loads of {ITEM}: {BY} took them from the carts {WAY}.",
            ["recover.note"] = "{=cwe_wq_recover_note}Bring {N} loads of {ITEM} to {G} at {HOME}: take them back, or buy them.",
            ["recover.p_deliver"] = "{=cwe_wq_recover_p_deliver}Here's what was taken: {N} loads of {ITEM}.",
            ["recover.n_deliver"] = "{=cwe_wq_recover_n_deliver}That's ours, near enough. Here's what I promised. Don't tell the others what I paid, or they'll all want their carts robbed.",
            ["recover.done"] = "{=cwe_wq_recover_done}You brought {G} {N} loads of {ITEM} to make good what the road took.",
            ["recover.chron_done"] = "{=cwe_wq_recover_chron}{WHO_RIDER} made good what was taken from the carts of {TOWN}.",
            ["recover.rumour"] = "{=cwe_wq_recover_rumour}They say {G} in {HOME} will pay for what was taken off their carts.",
            // R-126: the band that did it.
            ["hunt.title"] = "{=cwe_wq_hunt_title}The band that robbed the carts of {TOWN}",
            ["hunt.desc"] = "{=cwe_wq_hunt_desc}{G} wants the band that robbed the carts of {TOWN} {WAY} dealt with.",
            ["hunt.brief"] = "{=cwe_wq_hunt_brief}There are {N} of them, and they'll be back on the road as soon as they've drunk what they took. Nobody here can go after them.",
            ["hunt.explain"] = "{=cwe_wq_hunt_explain}Break them, and {GOLD} denars are yours.",
            ["hunt.explain_camp"] = "{=cwe_wq_hunt_explain_camp}Break them, and {GOLD} denars are yours. If they're too many for you, ask {T} at {THERE} where they hole up: knowing that is worth half.",
            ["hunt.accepted"] = "{=cwe_wq_hunt_accepted}Watch the woods. They know the road better than you do.",
            ["hunt.discuss"] = "{=cwe_wq_hunt_discuss}Well? Are they still out there?",
            ["hunt.log_start"] = "{=cwe_wq_hunt_log}{G} of {TOWN} will pay {GOLD} denars to see broken the band of {N} that robbed their carts {WAY}.",
            ["hunt.note"] = "{=cwe_wq_hunt_note}Beat the band that robbed the carts of {TOWN}, then tell {G} at {HOME}.",
            ["hunt.note_camp"] = "{=cwe_wq_hunt_note_camp}Beat the band that robbed the carts of {TOWN}, or ask {T} at {THERE} where they hole up; then tell {G} at {HOME}.",
            ["hunt.note_told"] = "{=cwe_wq_hunt_note_told}Tell {G} at {HOME} what you know of the band.",
            ["hunt.beaten"] = "{=cwe_wq_hunt_beaten}You beat the band that robbed the carts of {TOWN}. {G} at {HOME} will want to hear it.",
            ["hunt.p_ask"] = "{=cwe_wq_hunt_p_ask}They tell me you saw which way the band went, the one that robbed the carts.",
            ["hunt.n_ask"] = "{=cwe_wq_hunt_n_ask}Up into the rough ground, the way they always go. There's a camp up there everyone knows of and nobody visits. Here, I'll show you on your map.",
            ["hunt.told"] = "{=cwe_wq_hunt_told}{T} at {THERE} showed you where the band holes up. {G} at {HOME} will want to know.",
            ["hunt.p_report"] = "{=cwe_wq_hunt_p_report}That band won't rob anyone again.",
            ["hunt.n_report"] = "{=cwe_wq_hunt_n_report}Good. Then the carts can go out again. Here's your money, and there's a drink for you here whenever you pass.",
            ["hunt.p_found"] = "{=cwe_wq_hunt_p_report_camp}I know where they hole up.",
            ["hunt.n_found"] = "{=cwe_wq_hunt_n_report_camp}That's more than the lord's men ever found out. It's worth something. Here.",
            ["hunt.done"] = "{=cwe_wq_hunt_done}You told {G} the band that robbed the carts of {TOWN} was dealt with.",
            ["hunt.done_found"] = "{=cwe_wq_hunt_done_camp}You told {G} where the band that robbed the carts of {TOWN} holes up.",
            ["hunt.chron_done"] = "{=cwe_wq_hunt_chron}The band that robbed the carts of {TOWN} was broken on the road, by {WHO_RIDER_LC}.",
            ["hunt.chron_camp"] = "{=cwe_wq_hunt_chron_camp}In {TOWN} they learned where the band that robbed their carts holed up.",
            ["hunt.rumour"] = "{=cwe_wq_hunt_rumour}They say {G} in {HOME} will pay to see the band that robbed their carts broken.",
            ["hunt.gone"] = "{=cwe_wq_hunt_gone}Someone else has seen to that band, or they've gone for good. {G} has no more need of you.",
            // R-126 phase 2: a band seen on the road by a place (cause "band"), not a robbery.
            ["hunt.title_band"] = "{=cwe_wq_hunt_title_band}The band on the road by {TOWN}",
            ["hunt.desc_band"] = "{=cwe_wq_hunt_desc_band}{G} wants the band that has been on the road by {TOWN} dealt with.",
            ["hunt.brief_band"] = "{=cwe_wq_hunt_brief_band}There are {N} of them on our road, and the carts won't go out while they're there. Nobody here can go after them.",
            ["hunt.log_start_band"] = "{=cwe_wq_hunt_log_band}{G} of {TOWN} will pay {GOLD} denars to see broken the band of {N} on the road {WAY}.",
            ["hunt.note_band"] = "{=cwe_wq_hunt_note_band}Beat the band on the road by {TOWN}, then tell {G} at {HOME}.",
            ["hunt.note_camp_band"] = "{=cwe_wq_hunt_note_camp_band}Beat the band on the road by {TOWN}, or ask {T} at {THERE} where they hole up; then tell {G} at {HOME}.",
            ["hunt.beaten_band"] = "{=cwe_wq_hunt_beaten_band}You beat the band that was on the road by {TOWN}. {G} at {HOME} will want to hear it.",
            ["hunt.p_ask_band"] = "{=cwe_wq_hunt_p_ask_band}They tell me you saw which way that band went, the one on the road.",
            ["hunt.done_band"] = "{=cwe_wq_hunt_done_band}You told {G} the band on the road by {TOWN} was dealt with.",
            ["hunt.done_found_band"] = "{=cwe_wq_hunt_done_camp_band}You told {G} where the band on the road by {TOWN} holes up.",
            ["hunt.chron_done_band"] = "{=cwe_wq_hunt_chron_band}The band on the road by {TOWN} was broken, by {WHO_RIDER_LC}.",
            ["hunt.chron_camp_band"] = "{=cwe_wq_hunt_chron_camp_band}In {TOWN} they learned where the band on their road holed up.",
            ["hunt.rumour_band"] = "{=cwe_wq_hunt_rumour_band}They say {G} in {HOME} will pay to see the band on their road broken.",
            ["any.lead"] = "{=cwe_wq_lead}They were last seen where the trees close in on the road.",
            // R-126: word ahead of the men who did it.
            ["warn.title"] = "{=cwe_wq_warn_title}Word for {THERE}",
            ["warn.desc"] = "{=cwe_wq_warn_desc}{G} wants {T} at {THERE} warned that the men of {REALM} are near.",
            ["warn.brief"] = "{=cwe_wq_warn_brief}The men of {REALM} have been on this road, and they won't stop here. {THERE} doesn't know yet. If someone gets there first, they can drive the beasts into the woods and hide what they can.",
            ["warn.explain"] = "{=cwe_wq_warn_explain}Ride to {T} at {THERE} and tell them. {GOLD} denars from me, and they'll thank you more than that.",
            ["warn.accepted"] = "{=cwe_wq_warn_accepted}Go now. Don't stop for anyone in {REALM}'s colours.",
            ["warn.discuss"] = "{=cwe_wq_warn_discuss}Have they been told at {THERE}?",
            ["warn.log_start"] = "{=cwe_wq_warn_log}{G} wants {T} at {THERE}, {WAY}, warned that the men of {REALM} are near.",
            ["warn.note"] = "{=cwe_wq_warn_note}Warn {T} at {THERE} that the men of {REALM} are near.",
            ["warn.p_warn"] = "{=cwe_wq_warn_p_warn}The men of {REALM} are near. {G} sent me to warn you.",
            ["warn.n_warn"] = "{=cwe_wq_warn_n_warn}Then we'll drive the beasts up into the woods tonight, and bury the rest. You may have saved more than you know.",
            ["warn.done"] = "{=cwe_wq_warn_done}You warned {T} at {THERE} that the men of {REALM} were near.",
            ["warn.chron_done"] = "{=cwe_wq_warn_chron}{THERE} had word before the men of {REALM} came, and hid what it could.",
            ["warn.rumour"] = "{=cwe_wq_warn_rumour}They say {G} wants a fast rider to carry a warning to {THERE}.",
            ["warn.gone"] = "{=cwe_wq_warn_gone}The men of {REALM} have gone elsewhere, and the warning isn't needed now.",
            // R-126 phase 2: word of a band on the road (cause "band").
            ["warn.desc_band"] = "{=cwe_wq_warn_desc_band}{G} wants {T} at {THERE} warned that a band of {N} is on the road.",
            ["warn.brief_band"] = "{=cwe_wq_warn_brief_band}There's a band on the road, {N} of them, and {THERE} has carts out. If someone gets there first, they'll keep them in.",
            ["warn.accepted_band"] = "{=cwe_wq_warn_accepted_band}Go now, and keep your eyes on the woods.",
            ["warn.log_start_band"] = "{=cwe_wq_warn_log_band}{G} wants {T} at {THERE}, {WAY}, warned that a band is on the road.",
            ["warn.note_band"] = "{=cwe_wq_warn_note_band}Warn {T} at {THERE} that a band is on the road.",
            ["warn.p_warn_band"] = "{=cwe_wq_warn_p_warn_band}There's a band on the road, not far. I was sent to warn you.",
            ["warn.n_warn_band"] = "{=cwe_wq_warn_n_warn_band}Then the carts stay in, and the men go out together. My thanks.",
            ["warn.done_band"] = "{=cwe_wq_warn_done_band}You warned {T} at {THERE} that a band was on the road.",
            ["warn.chron_done_band"] = "{=cwe_wq_warn_chron_band}{THERE} had word of the band on the road, and kept its carts in.",
            ["warn.gone_band"] = "{=cwe_wq_warn_gone_band}The band has gone from the road, and the warning isn't needed now.",
            // R-126: grain for a burned village.
            ["relief.title"] = "{=cwe_wq_relief_title}Bread for {TOWN} after the raid",
            ["relief.desc"] = "{=cwe_wq_relief_desc}{TOWN} was burned, and {G} needs {N} loads of grain to see the village through.",
            ["relief.brief"] = "{=cwe_wq_relief_brief}You can see what they left us. The stores went with the roofs. If we can eat until the next harvest, we can build again.",
            ["relief.explain"] = "{=cwe_wq_relief_explain}Bring {N} loads of grain. I can only pay you {GOLD} denars, which is what it costs, not what it's worth. We'll remember the rest.",
            ["relief.accepted"] = "{=cwe_wq_relief_accepted}Thank you. Bring it to me; I'll see it's shared fairly.",
            ["relief.discuss"] = "{=cwe_wq_relief_discuss}Have you brought the grain?",
            ["relief.log_start"] = "{=cwe_wq_relief_log}{TOWN} was burned. {G} will pay {GOLD} denars for {N} loads of grain.",
            ["relief.note"] = "{=cwe_wq_relief_note}Bring {N} loads of grain to {G} at {TOWN}.",
            ["relief.p_deliver"] = "{=cwe_wq_relief_p_deliver}I've brought the grain: {N} loads.",
            ["relief.n_deliver"] = "{=cwe_wq_relief_n_deliver}Then nobody here will starve this winter. We won't forget who brought it.",
            ["relief.done"] = "{=cwe_wq_relief_done}You brought {N} loads of grain to burned {TOWN}.",
            ["relief.chron_done"] = "{=cwe_wq_relief_chron}When {TOWN} was burned, {WHO_RIDER_LC} brought it grain enough to see the winter out.",
            ["relief.rumour"] = "{=cwe_wq_relief_rumour}They say {G} at {TOWN} is begging grain for the village after the raid.",
            // Any of them.
            ["any.giver_gone"] = "{=cwe_ws_any_giver_gone}{G} is dead, and nobody at {HOME} knows anything about your errand. There's nothing more to do.",
            ["any.owner"] = "{=cwe_ws_any_owner}{HOME} has new masters. It's the same streets, and you still have your errand.",
            ["any.off"] = "{=cwe_ws_any_off}This matter has been left behind.",
        };

        public static int WordCount => Words.Count;

        /// <summary>A template's sentence filled from the case's facts.</summary>
        public static TaleWorlds.Localization.TextObject Say(string key, QuestCase c)
        {
            // a variant of the line for this case (R-126: what stands in the way), for its cause (phase 2: a band seen, not a robbery), else the line itself
            string text = null;
            if (c.Variant != null && c.Cause != null) Words.TryGetValue(key + "_" + c.Variant + "_" + c.Cause, out text);
            if (text == null && c.Variant != null) Words.TryGetValue(key + "_" + c.Variant, out text);
            if (text == null && c.Cause != null) Words.TryGetValue(key + "_" + c.Cause, out text);
            if (text == null && !Words.TryGetValue(key, out text)) text = "{=!}" + key;
            var t = new TaleWorlds.Localization.TextObject(text);
            Settlement home = Hero.Find(c.ReportTo ?? "")?.CurrentSettlement ?? Hero.Find(c.ReportTo ?? "")?.HomeSettlement;
            string why = c.Why ?? "";
            Vec2 way = c.There != null && Settlement.Find(c.There) is Settlement there ? there.Position.ToVec2() : new Vec2(c.X, c.Y);
            t.SetTextVariable("G", c.ReportToName ?? c.GiverName ?? "");
            t.SetTextVariable("T", c.TargetName ?? "");
            t.SetTextVariable("THERE", c.ThereName ?? "");
            t.SetTextVariable("O", c.OtherName ?? "");
            t.SetTextVariable("HOME", home?.Name?.ToString() ?? c.SubjectName ?? "");
            t.SetTextVariable("TOWN", c.SubjectName ?? "");
            t.SetTextVariable("REALM", c.RealmName ?? "");
            t.SetTextVariable("WHO", c.AboutName ?? "");
            t.SetTextVariable("WHY", why);
            t.SetTextVariable("WHY_CAP", why.Length > 0 ? char.ToUpperInvariant(why[0]) + why.Substring(1) : "");
            t.SetTextVariable("N", c.Amount.ToString());
            t.SetTextVariable("GOLD", c.Gold.ToString());
            t.SetTextVariable("WAY", QuestScribe.WayTo(way));
            string rider = PlayerAsSeen();
            t.SetTextVariable("WHO_RIDER", rider);
            t.SetTextVariable("WHO_RIDER_LC", Clan.PlayerClan != null && Clan.PlayerClan.Renown >= 150f || rider.Length == 0 ? rider : char.ToLowerInvariant(rider[0]) + rider.Substring(1));
            ItemObject item = c.Item == null ? null : MBObjectManager.Instance.GetObject<ItemObject>(c.Item);
            t.SetTextVariable("ITEM", item?.Name?.ToString() ?? "");
            t.SetTextVariable("BY", c.Cause == "warloss" ? Chronicle.T("{=cwe_wq_by_war}the men of {REALM}", ("REALM", c.RealmName ?? "")) : Chronicle.T("{=cwe_wq_by_bandits}bandits"));
            t.SetTextVariable("O_NOTE", c.Other != null && key == "letter.note" ? Say("letter.o_note", new QuestCase { ReportTo = c.ReportTo, OtherName = c.OtherName, SubjectName = c.SubjectName }).ToString() : "");
            t.SetTextVariable("O_NOTE_BIRTH", c.Other != null && key == "birth.note" ? Say("birth.o_note", new QuestCase { ReportTo = c.ReportTo, OtherName = c.OtherName, SubjectName = c.SubjectName }).ToString() : "");
            t.SetTextVariable("TOLD", key == "witness.n_ask" ? WitnessTold(c) : "");
            return t;
        }

        /// <summary>A hired hand, unless the player has made a name (a chronicler's line).</summary>
        private static string PlayerAsSeen() =>
            Clan.PlayerClan != null && Clan.PlayerClan.Renown >= 150f ? Hero.MainHero?.Name?.ToString() ?? "" : Chronicle.T("{=cwe_ws_rider}A hired rider nobody could name afterwards");

        /// <summary>What the witness saw, from how it really happened.</summary>
        private static string WitnessTold(QuestCase c)
        {
            switch (c.Why)
            {
                case "DiedInBattle": return Chronicle.T("{=cwe_ws_told_battle}It was in the fight, right enough. I saw the horse come back without a rider, and then I saw what the crows were at.");
                case "Executed":
                case "ExecutionAfterMapEvent": return Chronicle.T("{=cwe_ws_told_exec}There was no fight in it. They did it in the open, in the morning, with people made to watch.");
                case "Murdered": return Chronicle.T("{=cwe_ws_told_murder}That was no accident, whatever they're saying in the towns. Ask who was first to the spot, and who didn't seem surprised.");
                default: return Chronicle.T("{=cwe_ws_told_other}I saw less than people think I did. But I saw how they carried the body away.");
            }
        }
    }

    /// <summary>
    /// Matches what is happening to what could arise. Openings pile up from events and lapse by themselves; once a day at most a few become native issues on a notable, so they sit in
    /// the "has a task" tag, the notice boards and the J screen like any other work. Near the player first, because a job nobody can reach is no story; but the rumour of it starts where
    /// it is, and a job far away simply goes undone.
    /// </summary>
    internal static class ArisingDirector
    {
        public static int Offered { get; private set; }
        public static int Lapsed { get; private set; }
        /// <summary>R-126: jobs put together from parts this session (the "world quest:" lines).</summary>
        public static int WorldQuestsOffered { get; private set; }
        public static string LastOffer { get; private set; } = "";

        public static void OnEvent(StoryData d, WorldEvent e)
        {
            foreach (Opening o in ArisingTemplates.OpeningsFor(e))
            {
                d.Openings.RemoveAll(x => x.Template == o.Template && x.Realm == o.Realm && x.Subject == o.Subject && x.About == o.About && x.Party == o.Party);
                d.Openings.Add(o);
            }
            if (d.Openings.Count > 60) d.Openings.RemoveRange(0, d.Openings.Count - 60);
        }

        public static int Standing() => Campaign.Current?.IssueManager?.Issues?.Values.Count(i => i is ArisingIssue) ?? 0;

        // ---------------------------------------------------------------- R-126 phase 2: pacing (world_quests_pacing)

        /// <summary>This session's last offer, and its clock (seconds of play since the session began). Not saved: a load is a new session.</summary>
        private static readonly PaceState Pace = new PaceState();
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        private static double _nextSummary;
        internal static double PlaySeconds => Clock.Elapsed.TotalSeconds;
        internal static string LastShell => Pace.LastShell;

        /// <summary>A new campaign or a load (WorldStoryBehavior.RegisterEvents): the first offer waits for nothing again.</summary>
        public static void NewSession()
        {
            Pace.Any = false;
            Pace.LastShell = null;
            Clock.Restart();
            _nextSummary = 0;
        }

        /// <summary>Our jobs of one cause kind standing now.</summary>
        private static int StandingOf(string cause)
        {
            var issues = Campaign.Current?.IssueManager?.Issues;
            if (issues == null || cause == null) return 0;
            int n = 0;
            foreach (IssueBase i in issues.Values)
                if (i is ArisingIssue a && a.Case.Cause == cause) n++;
            return n;
        }

        private static PaceRules Rules()
        {
            int cap = BattleSettings.WorldStoryQuestCap;
            return new PaceRules
            {
                Cap = cap, FarSlots = Math.Max(1, cap - 2), SameCause = 2,
                SpaceHours = BattleSettings.WorldQuestsSpaceHours, SpaceSeconds = BattleSettings.WorldQuestsSpaceMinutes * 60.0,
            };
        }

        /// <summary>May this opening be offered now? Always with world_quests_pacing off (the old gaps hold).</summary>
        private static bool Paced(Opening o, bool reported, out string why)
        {
            why = null;
            if (!BattleSettings.WorldQuestsPacing) return true;
            bool near = o.Local && ArisingTemplates.FromPlayer(o) <= ArisingTemplates.NearRange;
            return QuestPacing.MayOffer(Rules(), Pace, near, reported, Standing(), StandingOf(o.Cause), CampaignTime.Now.ToHours, PlaySeconds, out why);
        }

        // ---------------------------------------------------------------- R-126 phase 2: causes near the player, true now (world_quests_near)

        /// <summary>A band's opening lives this many hours past the hour it was last in sight of a place; a band or a village is offered once in
        /// <see cref="OfferedHours"/> (also after nothing came of it, for <see cref="TriedHours"/>).</summary>
        private const double BandHours = 3, LootedHours = 24, OfferedHours = 72, TriedHours = 12;

        /// <summary>Each campaign hour: a bandit band of three or more, free on the map within the near range, in sight of a village or town at
        /// peace with the player that has a free notable (that place has seen them, so its notable knows); a looted village within the near
        /// range. Each becomes an opening, or refreshes its own. Plain loops: hourly, never per frame.</summary>
        private static void NearNow(StoryData d, double now)
        {
            MobileParty me = MobileParty.MainParty;
            if (me == null) return;
            Vec2 at = me.Position.ToVec2();
            float near = ArisingTemplates.NearRange, sight = KnowledgeBehavior.WitnessSettlementRange;
            float placeReach = (near + sight) * (near + sight), near2 = near * near, sight2 = sight * sight;
            Places.Clear();
            int looted = 0, bands = 0;
            foreach (Settlement s in Settlement.All)
            {
                if (s == null || !(s.IsVillage || s.IsTown)) continue;
                float d2 = (s.Position.ToVec2() - at).LengthSquared;
                if (d2 > placeReach || !ArisingTemplates.CanGive(s)) continue;
                Places.Add(s);
                if (s.IsVillage && d2 <= near2 && s.Village.VillageState == Village.VillageStates.Looted && AddLooted(d, s, now)) looted++;
            }
            if (Places.Count > 0)
            {
                foreach (MobileParty p in MobileParty.All)
                {
                    if (p == null || !p.IsBandit || !p.IsActive || p.MapEvent != null || p.CurrentSettlement != null) continue;
                    Vec2 pp = p.Position.ToVec2();
                    if ((pp - at).LengthSquared > near2 || (p.MemberRoster?.TotalManCount ?? 0) < 3) continue;
                    Settlement seenBy = null;
                    float best = sight2;
                    foreach (Settlement s in Places)
                    {
                        float d2 = (s.Position.ToVec2() - pp).LengthSquared;
                        if (d2 <= best) { best = d2; seenBy = s; }
                    }
                    if (seenBy != null && AddBand(d, p, seenBy, now)) bands++;
                }
            }
            if (now < _nextSummary) return;
            _nextSummary = now + 6;
            int nearOpen = 0, farOpen = 0;
            foreach (Opening o in d.Openings)
                if (o.Local) { if (ArisingTemplates.FromPlayer(o) <= near) nearOpen++; else farOpen++; }
            Log.Info($"world quests: near you now ({BattleSettings.WorldQuestsNearKm:F0} km): {bands} band(s) in sight of a place, {looted} looted village(s), {Places.Count} place(s) that could ask; " +
                     $"openings {nearOpen} near, {farOpen} far; {Standing()} standing; {PlaySeconds / 60:F1} min of play");
            List<string> stale = d.Stamps.Where(kv => kv.Key.StartsWith("offered:") && kv.Value < now).Select(kv => kv.Key).ToList();
            foreach (string k in stale) d.Stamps.Remove(k);
        }

        private static readonly List<Settlement> Places = new List<Settlement>();

        /// <summary>A band's opening, new or refreshed: the place that saw it first keeps the job (its key stays the same).</summary>
        private static bool AddBand(StoryData d, MobileParty p, Settlement seenBy, double now)
        {
            string id = p.StringId;
            if (d.Stamps.TryGetValue("offered:band:" + id, out double until) && now < until) return false;
            Vec2 pp = p.Position.ToVec2();
            foreach (Opening x in d.Openings)
            {
                if (x.Cause != "band" || x.Party != id) continue;
                x.Until = now + BandHours;
                x.X = pp.x;
                x.Y = pp.y;
                return true;
            }
            d.Openings.Add(BandOpening(p, seenBy, now, null));
            return true;
        }

        /// <summary>The opening for a band seen by a place: a hunt (or a warn, by the parts), and the lonely stretch it holds, if S5's land has one there.</summary>
        internal static Opening BandOpening(MobileParty p, Settlement seenBy, double now, string giver)
        {
            Vec2 pp = p.Position.ToVec2();
            return new Opening
            {
                Template = ArisingTemplates.Hunt, Cause = "band", Local = true, Party = p.StringId, Subject = seenBy.StringId, SubjectName = seenBy.Name?.ToString(),
                Realm = (p.MapFaction as Kingdom)?.StringId, Why = "band", Since = now, Until = now + BandHours, X = pp.x, Y = pp.y, Giver = giver, Lead = StretchNear(pp),
            };
        }

        /// <summary>A looted village's opening (the cause of a raid, seen after it): grain, once in three days, and not beside a raid's own.</summary>
        private static bool AddLooted(StoryData d, Settlement v, double now)
        {
            if (d.Stamps.TryGetValue("offered:looted:" + v.StringId, out double until) && now < until) return false;
            foreach (Opening x in d.Openings)
                if (x.Cause == "raided" && x.Subject == v.StringId) return false;
            Vec2 vp = v.Position.ToVec2();
            d.Openings.Add(new Opening
            {
                Template = ArisingTemplates.Relief, Cause = "raided", Local = true, Subject = v.StringId, SubjectName = v.Name?.ToString(), Why = "looted",
                Since = now, Until = now + LootedHours, X = vp.x, Y = vp.y,
            });
            return true;
        }

        /// <summary>A lonely stretch of S5's land (a wayside "lurk" find, land_meetings) within 400 m of a band, as scene metres "x,y"; null when the
        /// world has none there. Read through Wayside.Planned's kind and road point only.</summary>
        private static string StretchNear(Vec2 map)
        {
            IReadOnlyList<Wayside.Find> plan = Wayside.Planned;
            if (plan == null) return null;
            Vec2 at = LivingWorld.MapToScene(map);
            Wayside.Find best = null;
            float bestD = 400f * 400f;
            foreach (Wayside.Find f in plan)
            {
                if (f == null || f.Kind != "lurk") continue;
                float d2 = (f.Road - at).LengthSquared;
                if (d2 <= bestD) { bestD = d2; best = f; }
            }
            return best == null ? null : string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F0},{1:F0}", best.Road.x, best.Road.y);
        }

        /// <summary>What the player knows of near an opening (heard of, or a band they were in sight of): such an opening sorts first among its tier.</summary>
        private static bool HeardOf(StoryData d, Opening o, List<Fact> known)
        {
            if (o.Party != null && d.Seen != null && d.Seen.ContainsKey(o.Party)) return true;
            float r2 = KnowledgeBehavior.WitnessSettlementRange * KnowledgeBehavior.WitnessSettlementRange;
            var at = new Vec2(o.X, o.Y);
            foreach (Fact f in known)
                if ((new Vec2(f.X, f.Y) - at).LengthSquared <= r2) return true;
            return false;
        }

        /// <summary>The player's news of bandits, raids and battles from the last three days.</summary>
        private static List<Fact> KnownNow(double now)
        {
            var list = new List<Fact>();
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || !KnowledgeBehavior.Active) return list;
            foreach (Fact f in k.Facts)
                if (f.PlayerKnows && now - f.When <= 72 && (f.Kind == FactKind.Bandits || f.Kind == FactKind.Raid || f.Kind == FactKind.Battle)) list.Add(f);
            return list;
        }

        public static void Daily(StoryData d)
        {
            double now = CampaignTime.Now.ToHours;
            int before = d.Openings.Count;
            d.Openings.RemoveAll(o => o.Until < now || !ArisingTemplates.StillMatters(o.Template, o.Subject, o.Realm, o.Party, o.Contest, 0, out _));
            Lapsed += before - d.Openings.Count;
            if (d.Openings.Count == 0 || Standing() >= BattleSettings.WorldStoryQuestCap) return;
            if (d.Stamps.TryGetValue("quest", out double next) && now < next) return;
            if (Sim.QuestWarmRules.OfferWaits(BattleSettings.WorldQuestsWarm, WorldQuestsWarm.Started, WorldQuestsWarm.Done)) return;   // (R-126: not cold; the next day tries)
            Vec2 me = MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Zero;
            string last = d.Stamps.Keys.FirstOrDefault(k => k.StartsWith("lastquest:"));
            // nearest first, the last template pushed back (Sim/QuestDirectorRules: exactly this with no salt); causes near the player go hourly
            List<Opening> pool = d.Openings.Where(o => !o.Local).ToList();
            foreach (Opening o in Ordered(pool, me, last?.Substring("lastquest:".Length), x => x.Template).Take(6).ToList())
            {
                string kind = o.Template;   // (the opening's own kind: a plan may carry it in another shell)
                if (!Paced(o, false, out string held)) { if (held != QuestPacing.SameCause) return; continue; }   // (phase 2: it stays open)
                d.Openings.Remove(o);
                if (!Offer(o, out string why))
                {
                    Log.Info($"world story: nothing came of {o.Template} near {o.SubjectName ?? o.RealmName}: {why}");
                    continue;
                }
                d.Stamps["quest"] = now + BattleSettings.WorldStoryQuestGapDays * 24;
                if (last != null) d.Stamps.Remove(last);
                d.Stamps["lastquest:" + kind] = now;
                return;
            }
        }

        /// <summary>The openings in the order to try them (Sim/QuestDirectorRules), the kind offered last pushed back. With tiers (phase 2's pacing):
        /// near and heard of first, then near, then far.</summary>
        private static IEnumerable<Opening> Ordered(List<Opening> pool, Vec2 me, string lastKind, Func<Opening, string> kindOf, List<int> tiers = null)
        {
            List<int> order = QuestDirectorRules.Order(pool.Select(o => (new Vec2(o.X, o.Y) - me).Length).ToList(), pool.Select(kindOf).ToList(),
                pool.Select(ArisingTemplates.OpeningKey).ToList(), lastKind, QuestSalt.Now, tiers);
            return order.Select(i => pool[i]);
        }

        /// <summary>R-126 (world_quests): each campaign hour, a cause near the player (a robbery, a battle of the war, a raid) may become a job,
        /// half a day after the last such job (world_quests_local_gap_days), within the same cap. Its openings lapse after three or four days.
        /// Phase 2: the causes true now come in first (world_quests_near), the bands the player sees are kept (world_quests_report), and with
        /// world_quests_pacing the spacing, the near tier and the kept slots replace the half-day gap.</summary>
        public static void Hourly(StoryData d)
        {
            if (!BattleSettings.WorldQuests) return;
            double now = CampaignTime.Now.ToHours;
            long perf = Perf.Start();   // vc14 (R-126, vc13 R1's 109 ms frame): the three pieces timed by name
            if (BattleSettings.WorldQuestsReport) QuestReports.Hourly(d, now);
            if (BattleSettings.WorldQuestsNear) NearNow(d, now);
            Perf.Add("WorldQuests.scan", perf);
            if (d.Openings.Count == 0) return;
            int before = d.Openings.Count;
            d.Openings.RemoveAll(o => o.Local && o.Until < now);
            Lapsed += before - d.Openings.Count;
            List<Opening> pool = d.Openings.Where(o => o.Local).ToList();
            if (pool.Count == 0 || Standing() >= BattleSettings.WorldStoryQuestCap) return;
            bool paced = BattleSettings.WorldQuestsPacing;
            if (!paced && d.Stamps.TryGetValue("quest_local", out double next) && now < next) return;
            if (Sim.QuestWarmRules.OfferWaits(BattleSettings.WorldQuestsWarm, WorldQuestsWarm.Started, WorldQuestsWarm.Done)) return;   // (R-126: not cold; the next hour tries)
            perf = Perf.Start();
            Vec2 me = MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Zero;
            string last = d.Stamps.Keys.FirstOrDefault(k => k.StartsWith("lastlocal:"));
            List<int> tiers = null;
            if (paced)
            {
                List<Fact> known = KnownNow(now);
                float near = ArisingTemplates.NearRange;
                tiers = pool.Select(o => QuestPacing.Tier(ArisingTemplates.FromPlayer(o) <= near, HeardOf(d, o, known))).ToList();
            }
            List<Opening> ordered = Ordered(pool, me, last?.Substring("lastlocal:".Length), x => x.Cause, tiers).Take(6).ToList();
            Perf.Add("WorldQuests.choose", perf);
            foreach (Opening o in ordered)
            {
                if (!Paced(o, false, out string held))
                {
                    if (held == QuestPacing.Cap || held == QuestPacing.SpacePlay || held == QuestPacing.SpaceCampaign) return;   // (the same for every one)
                    continue;   // (kept for near, or enough of its kind: another may still go)
                }
                d.Openings.Remove(o);
                perf = Perf.Start();
                bool offered = Offer(o, out string why);
                Perf.Add("WorldQuests.offer", perf);
                if (!offered)
                {
                    Log.Info($"world quests: nothing came of {o.Cause} near {o.SubjectName}: {why}");
                    Tried(d, o, now, TriedHours);
                    continue;
                }
                Tried(d, o, now, OfferedHours);
                d.Stamps["quest_local"] = now + BattleSettings.WorldQuestsLocalGapDays * 24;
                if (last != null) d.Stamps.Remove(last);
                d.Stamps["lastlocal:" + o.Cause] = now;
                return;
            }
        }

        /// <summary>A band or a looted village is not opened again for a while: after its job, or after nothing came of it.</summary>
        private static void Tried(StoryData d, Opening o, double now, double hours)
        {
            if (o.Cause == "band" && o.Party != null) d.Stamps["offered:band:" + o.Party] = now + hours;
            else if (o.Why == "looted" && o.Subject != null) d.Stamps["offered:looted:" + o.Subject] = now + hours;
        }

        /// <summary>R-126 phase 2 (world_quests_report): the player told a notable of a band they saw. A hunt with that notable as the giver, now,
        /// if a slot is open (the spacing doesn't apply: the player asked). False: no job (the notable thanks them instead).</summary>
        internal static bool OfferReported(StoryData d, MobileParty band, Hero notable, out QuestCase made)
        {
            made = null;
            double now = CampaignTime.Now.ToHours;
            Settlement s = notable?.CurrentSettlement;
            if (band == null || s == null || !ArisingTemplates.IsFree(notable)) return false;
            Opening o = BandOpening(band, s, now, notable.StringId);
            if (!Paced(o, true, out string held))
            {
                Log.Info($"world quests: the player told {notable.Name} of {band.Name}: no job ({held})");
                return false;
            }
            if (!Offer(o, out string why, ArisingTemplates.Hunt) || (made = LastCase)?.Giver != notable.StringId)
            {
                Log.Info($"world quests: the player told {notable.Name} of {band.Name}: no job ({why ?? "another took it"})");
                made = null;
                return false;
            }
            d.Openings.RemoveAll(x => x.Cause == "band" && x.Party == band.StringId);
            Tried(d, o, now, OfferedHours);
            return true;
        }

        /// <summary>The case of the last job offered (the report's answer reads it).</summary>
        private static QuestCase LastCase;

        /// <summary>An opening becomes a native issue on the notable cast for it (tests call this too). With world_quests on, the quest is put
        /// together from parts first (Sim/QuestParts): the cause's facts as they are now, the plans in the campaign's salted order, and the
        /// first plan someone can be cast for. Phase 2's pacing puts the last shell offered at the back; a report wants its shell first.</summary>
        internal static bool Offer(Opening o, out string why, string first = null)
        {
            why = null;
            if (!BattleSettings.WorldQuests || o.Cause == null) return OfferAs(o, null, out why);
            QuestCause cause = ArisingTemplates.CauseOf(o);
            List<QuestPlan> plans = QuestParts.Compose(cause, QuestSalt.Now);
            if (plans.Count == 0) { why = "no quest part fits what is known of it"; return false; }
            if (first != null) plans = plans.Where(p => p.Shell == first).ToList();
            else if (BattleSettings.WorldQuestsPacing) plans = QuestPacing.ShellOrder(plans.Select(p => p.Shell).ToList(), Pace.LastShell).Select(i => plans[i]).ToList();
            if (plans.Count == 0) { why = "no " + first + " fits what is known of it"; return false; }
            string was = o.Template;
            foreach (QuestPlan p in plans)
            {
                o.Template = p.Shell;
                if (OfferAs(o, p, out why)) return true;
            }
            o.Template = was;
            return false;
        }

        private static bool OfferAs(Opening o, QuestPlan plan, out string why)
        {
            why = null;
            if (!ArisingTemplates.TryCast(o, out QuestCase c)) { why = "no one to ask"; return false; }
            if (plan != null)
            {
                c.Cause = plan.Cause;
                c.CauseId = plan.CauseId;
                c.Want = plan.Want;
                c.Obstacle = plan.Obstacle;
                c.Ways = string.Join("/", plan.Ways);
            }
            Hero giver = Hero.Find(c.Giver);
            float days = Math.Max(3f, (float)(o.Until - CampaignTime.Now.ToHours) / 24f);
            var data = new PotentialIssueData((in PotentialIssueData p, Hero h) => new ArisingIssue(h, c, days), typeof(ArisingIssue), IssueBase.IssueFrequency.Common);
            if (!Campaign.Current.IssueManager.CreateNewIssue(in data, giver)) { why = "the issue manager refused"; return false; }
            Offered++;
            LastCase = c;
            LastOffer = $"{c.Template}: {c.GiverName} at {giver.CurrentSettlement?.Name}";
            Log.Info($"world story: a job arises: {LastOffer}: {ArisingTemplates.Say(c.Template + ".desc", c)}");
            if (plan != null)
            {
                WorldQuestsOffered++;
                Log.Info($"world quest: {c.Template} ({plan}) from {plan.Cause} {plan.CauseId}, day {CampaignTime.Now.ToDays:F1}, {(new Vec2(o.X, o.Y) - (MobileParty.MainParty?.Position.ToVec2() ?? Vec2.Zero)).Length * LivingWorld.Scale:F0} m from the player" +
                         (BattleSettings.WorldQuestsPacing ? $", at {PlaySeconds / 60:F1} min of play" : "") + (c.Reported ? " (reported)" : ""));
            }
            if (BattleSettings.WorldQuestsPacing) QuestPacing.Offered(Pace, CampaignTime.Now.ToHours, PlaySeconds, c.Template);
            Fact rumour = Rumour(c, giver);
            if (BattleSettings.WorldQuestsNear && !c.Reported) Tell(c, giver, rumour);
            return true;
        }

        /// <summary>Word of the job starts where the job is, and travels as news does.</summary>
        private static Fact Rumour(QuestCase c, Hero giver)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            Settlement s = giver.CurrentSettlement;
            if (k == null || !KnowledgeBehavior.Active || s == null) return null;
            var f = new Fact { Kind = FactKind.Rumour, Importance = Importance.Local, Text = ArisingTemplates.Say(c.Template + ".rumour", c).ToString(), Settlement = s.StringId, X = s.Position.ToVec2().x, Y = s.Position.ToVec2().y };
            return k.Add(f) ?? f;
        }

        /// <summary>R-126 phase 2: a job near the player is heard of on the road: the rumour is theirs (from passers-by), one line says so, and
        /// the giver's place, and the stretch the band holds if there is one, are pencilled on their map. Never a marker; nothing when the giver's
        /// place is beyond the near range.</summary>
        private static void Tell(QuestCase c, Hero giver, Fact rumour)
        {
            Settlement s = giver?.CurrentSettlement;
            MobileParty me = MobileParty.MainParty;
            if (s == null || me == null || (s.Position.ToVec2() - me.Position.ToVec2()).Length > ArisingTemplates.NearRange) return;
            if (rumour != null) KnowledgeBehavior.Instance?.PlayerLearn(rumour, "passers-by");
            WorldMap.TravelFamiliarityBehavior pins = WorldMap.TravelFamiliarityBehavior.Instance;
            pins?.AddPin(LivingWorld.MapToScene(s.Position.ToVec2()));
            bool lead = TryLead(c.Lead, out Vec2 stretch);
            if (lead) pins?.AddPin(stretch);
            string said = ArisingTemplates.Say(c.Template + ".rumour", c).ToString();
            string line = lead
                ? Chronicle.T("{=cwe_wq_tell_lead}Word on the road: {RUMOUR} They hold the stretch where the trees close in. Both are pencilled on your map.", ("RUMOUR", said))
                : Chronicle.T("{=cwe_wq_tell}Word on the road: {RUMOUR} It's pencilled on your map.", ("RUMOUR", said));
            InformationManager.DisplayMessage(new InformationMessage(line, Colors.Yellow));
            Log.Info($"world quests: the player hears of it on the road ({c.Template} from {c.Cause}): {said}{(lead ? " (and the stretch)" : "")}");
        }

        /// <summary>A lead's scene point ("x,y").</summary>
        internal static bool TryLead(string lead, out Vec2 at)
        {
            at = Vec2.Invalid;
            string[] p = (lead ?? "").Split(',');
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (p.Length != 2 || !float.TryParse(p[0], System.Globalization.NumberStyles.Float, inv, out float x) || !float.TryParse(p[1], System.Globalization.NumberStyles.Float, inv, out float y)) return false;
            at = new Vec2(x, y);
            return true;
        }
    }
}
