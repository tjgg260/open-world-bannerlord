using System;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Compat.Diplomacy;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// Compat workstream 8, Diplomacy D2 (tools/design/COMPAT_DIPLOMACY.md; compat_diplomacy_envoys): the envoy Diplomacy's
    /// "send a messenger" sends, as a hired rider party on our roads under a white banner (Diplomacy's own messenger is an
    /// invisible point that waits for the campaign map state, which our world never is). At the lord, DiplomacyRules decides:
    /// he rides to the player to parley (held to it as a summoned party, released at HoldUntil, sooner once he has reached the
    /// player), or the envoy brings back where he can be found. The envoy's return is the shipped hired-rider return.
    /// </summary>
    internal static partial class Couriers
    {
        public const string EnvoyKind = "envoy";
        public static int EnvoysSent { get; private set; }
        public static int ParleysRidden { get; private set; }

        /// <summary>Diplomacy's send, carried by our rider. Null (with why) when no rider can go: Diplomacy's own messenger then runs.</summary>
        public static Errand SendEnvoy(Hero target, out string why)
        {
            why = "";
            if (!On || target == null || !target.IsAlive || target == Hero.MainHero || MobileParty.MainParty == null) { why = "no envoy can go"; return null; }
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            // R-160 delta (living_letters_any_bearer): the envoy comes from the same pool as letters -- a lord's man of the player's realm
            // when one is a friend (no favour asked: Diplomacy's send is not his), else one of the player's own men. Never a companion.
            Hero lender = BattleSettings.LivingLettersAnyBearer ? EnvoyLender(target) : null;
            string called = lender != null ? LetterRules.Called(LetterRules.ByLordsMan, null, null, lender.Name.ToString(), null) : "one of your men";
            Errand e = Send(EnvoyKind, LogFacts.Nearest(me), me, Hero.MainHero.Name.ToString(), x => { x.Target = target.StringId; x.Letter = EnvoyKind; x.BearerName = called; x.BearerOwner = lender?.StringId; });
            if (e == null) { why = "no rider could be found"; return null; }
            EnvoysSent++;
            LastReport = $"an envoy ({called}) rides to {target.Name} under a white banner";
            Say(lender != null ? $"{lender.Name}'s man rides for {target.Name} under a white banner, as your envoy." : $"Your envoy rides for {target.Name} under a white banner.");
            Log.Info($"couriers: envoy #{e.Id} to {target.Name} ({(LogFacts.WhereIs(target) - me).Length:F0} units)");
            return e;
        }

        /// <summary>A lord of the player's realm (not his clan, not the recipient) who is his friend: the nearest.</summary>
        private static Hero EnvoyLender(Hero target)
        {
            if (!(Hero.MainHero?.MapFaction is Kingdom realm) || MobileParty.MainParty == null) return null;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            return realm.Clans.SelectMany(c => c.Heroes).Where(h => h.IsLord && h.IsAlive && !h.IsPrisoner && !h.IsChild && h != target && h != Hero.MainHero && h.Clan != Clan.PlayerClan
                                          && h.GetRelationWithPlayer() >= LetterRules.LendRelation)
                              .OrderBy(h => (LogFacts.WhereIs(h) - me).LengthSquared).FirstOrDefault();
        }

        /// <summary>A party carrying the player's envoy (PartyPresence: a white banner at its head).</summary>
        internal static bool IsEnvoyParty(MobileParty p)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (p == null || k == null) return false;
            foreach (Errand e in k.Errands) if (e.Kind == EnvoyKind && e.Party == p.StringId) return true;
            return false;
        }

        private static Banner _white;

        /// <summary>A plain banner in the palette's lightest colour (no white in the palette: its lightest is used).</summary>
        internal static Banner WhiteBanner
        {
            get
            {
                if (_white != null) return _white;
                try
                {
                    int best = -1, bestLight = -1;
                    foreach (var kv in BannerManager.Instance.ReadOnlyColorPalette)
                    {
                        uint c = kv.Value.Color;
                        int light = (int)((c >> 16) & 0xFF) + (int)((c >> 8) & 0xFF) + (int)(c & 0xFF);
                        if (light > bestLight) { bestLight = light; best = kv.Key; }
                    }
                    if (best >= 0) _white = Banner.CreateOneColoredEmptyBanner(best);
                }
                catch (Exception ex) { Log.Info($"couriers: no white banner: {ex.GetType().Name}: {ex.Message}"); }
                return _white;
            }
        }

        /// <summary>Every half second, outbound: after the lord, and the parley at arrival.</summary>
        private static void EnvoyTick(KnowledgeBehavior k, Errand e, MobileParty p)
        {
            if (p.MapEvent != null) return;
            Vec2 at = p.Position.ToVec2();
            Hero to = Hero.Find(e.Target ?? "");
            switch (Whereabouts(to, out MobileParty party, out Settlement place))
            {
                case LetterRules.Reach.Party:
                    float d = (party.Position.ToVec2() - at).Length;
                    if (d < ArriveRange) EnvoyArrive(e, p, to);
                    else if (d < ChaseRange) p.SetMoveGoToPoint(party.Position, MobileParty.NavigationType.Default);
                    break;
                case LetterRules.Reach.Settlement:
                    if ((GateOf(place) - at).Length < ArriveRange || (place.Position.ToVec2() - at).Length < ArriveRange + 1.5f) EnvoyArrive(e, p, to);
                    break;
                default:
                    e.Answer = DiplomacyRules.Report(to != null && to.IsPrisoner ? DiplomacyRules.Parley.Captive : DiplomacyRules.Parley.Refuses,
                        to?.Name?.ToString() ?? "The lord", HeShe(to), null, null);
                    if (to == null || !to.IsAlive) e.Answer = LetterRules.Undelivered(to?.Name?.ToString() ?? "him", false, false);
                    EnvoyHome(e, p);
                    break;
            }
        }

        private static void EnvoySteer(Errand e, MobileParty p)
        {
            switch (Whereabouts(Hero.Find(e.Target ?? ""), out MobileParty party, out Settlement place))
            {
                case LetterRules.Reach.Party: p.SetMoveGoToPoint(party.Position, MobileParty.NavigationType.Default); break;
                case LetterRules.Reach.Settlement:
                    p.SetMoveGoToPoint(place.GatePosition.IsValid() ? place.GatePosition : new CampaignVec2(place.Position.ToVec2(), true), MobileParty.NavigationType.Default);
                    break;
            }
        }

        /// <summary>At the lord: he rides to parley, or the envoy carries back where he can be found.</summary>
        private static void EnvoyArrive(Errand e, MobileParty p, Hero to)
        {
            Arrivals++;
            MobileParty led = to.PartyBelongedTo != null && to.PartyBelongedTo.LeaderHero == to && to.PartyBelongedTo != MobileParty.MainParty ? to.PartyBelongedTo : null;
            DiplomacyRules.Parley parley = DiplomacyRules.Decide(to.IsPrisoner, led != null, led?.SiegeEvent != null || led?.BesiegedSettlement != null,
                led?.Army != null, led?.MapEvent != null, (int)to.GetRelationWithPlayer());
            string place = led?.BesiegedSettlement?.Name?.ToString() ?? to.CurrentSettlement?.Name?.ToString() ?? to.HomeSettlement?.Name?.ToString();
            e.Answer = DiplomacyRules.Report(parley, to.Name.ToString(), HeShe(to), place, led?.Army?.LeaderParty?.LeaderHero?.Name?.ToString());
            if (parley == DiplomacyRules.Parley.Rides)
            {
                MobileParty main = MobileParty.MainParty;
                float away = (led.Position.ToVec2() - main.Position.ToVec2()).Length;
                double hold = DiplomacyRules.HoldHours(away, Math.Max(1f, led.Speed));
                led.Ai.SetDoNotMakeNewDecisions(true);
                led.SetMoveEscortParty(main, MobileParty.NavigationType.Default, false);
                e.HeldParty = led.StringId;
                e.HoldUntil = CampaignTime.Now.ToHours + hold;
                // A truce of parley while at war: no one falls on him on the way.
                if (led.MapFaction != null && Hero.MainHero.MapFaction != null && led.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction))
                    led.IgnoreByOtherPartiesTill(CampaignTime.HoursFromNow((float)hold));
                ParleysRidden++;
            }
            LastReport = $"envoy #{e.Id} reached {to.Name}: {parley}";
            Log.Info($"couriers: {LastReport} -- {e.Answer}");
            EnvoyHome(e, p);
        }

        private static void EnvoyHome(Errand e, MobileParty p)
        {
            e.Arrived = CampaignTime.Now.ToHours;
            e.Returning = true;
            e.Searching = false;
            Vec2 me = MobileParty.MainParty.Position.ToVec2();
            e.LastX = me.x;
            e.LastY = me.y;
            Steer(e, p);
        }

        /// <summary>Hourly: a lord who has ridden up to the player stays a few hours for the talk, then goes back to his own business.</summary>
        private static void EnvoyHeld(Errand e, MobileParty held, double now)
        {
            if (e.Kind != EnvoyKind || held == null || e.HeldParty == null || MobileParty.MainParty == null) return;
            if ((held.Position.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length < 3f) e.HoldUntil = Math.Min(e.HoldUntil, now + 6);
        }
    }
}
