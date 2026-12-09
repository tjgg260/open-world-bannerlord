using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Camp
{
    /// <summary>
    /// Settlement visits and musters as camps (battle_settings party_visit_camps; tools/design/ARMY_MOVEMENT.md section 5, items 2 and 2b).
    /// The user, 2026-11-04: "when an AI party arrives at a town or castle or village, the companions and hero characters should enter but
    /// the army should make a camp outside". Only what the world shows changes: on the campaign the party is in the settlement as ever
    /// (food, recruits, a siege's count), so saves and balance are untouched.
    /// <list type="bullet">
    /// <item><b>Who.</b> A lord's party or an army (its members camp with their leader, numbered together), in a town, castle or village. Caravans
    /// and villagers still go to the market (party_arrivals).</item>
    /// <item><b>Where.</b> A field outside the gate, by party_camp's site rules (clear ground off the road, out of the settlement), the street
    /// running out from the gate. The heroes go in to the keep (PartyPresence: the lord's hall door; a village's square).</item>
    /// <item><b>How long.</b> A short stay is a rest by the road: knots of men sitting, the pack train on a picket line, no tents, no fires. Past
    /// party_visit_rest_hours game hours, or once it is evening, the camp is pitched properly (tents, fires, sentries).</item>
    /// <item><b>An enemy near</b> (a party at war within <see cref="EnemyUnits"/> map units, a siege, a raid): no camp, the men go in through
    /// the gate as any party entering (PartyPresence's Dismiss, party_arrivals).</item>
    /// <item><b>Leaving:</b> the camp is struck (props out of view, as at dawn), the heroes come out of the gate, the column forms.</item>
    /// <item><b>Muster:</b> an army leader holding while it waits for its members (Army.IsWaitingForArmyMembers) camps where he holds, his
    /// members in the same camp as they come in.</item>
    /// </list>
    /// At most <see cref="AiCampsBehavior.MaxHeld"/> camps of all kinds, within ShowMetres of the player, props in at party_camp's rate: party_camp's
    /// frame budget. A stay's start is not saved: after a load it counts from then.
    /// </summary>
    public partial class AiCamps
    {
        public static bool VisitsOn => BattleSettings.PartyVisitCamps;

        /// <summary>Map units round a settlement (or a muster) inside which an enemy party of at least <see cref="EnemyMen"/> sends the men in:
        /// 150 m in this world. (camp_ai's 6 units is 300 m here: a town's roads carry enemy bands within that all day, and run 20261105_152632's
        /// camp was struck by one passing before a tent went up.)</summary>
        public const float EnemyUnits = 3f;
        private const int EnemyMen = 5;
        /// <summary>Metres out from the gate: a camp's field, a rest's place by the road.</summary>
        private const float CampOut = 75f, RestOut = 35f;

        private static readonly Dictionary<string, double> VisitSince = new Dictionary<string, double>();
        private static readonly Dictionary<MobileParty, (float At, bool Near)> EnemyLook = new Dictionary<MobileParty, (float, bool)>();

        // ---- tests and logs
        public static int VisitsPitched { get; private set; }
        public static int VisitsUpgraded { get; private set; }
        public static int VisitsBroken { get; private set; }

        public static string VisitKey(MobileParty host) => "visit:" + host.StringId;

        /// <summary>Tests (play:visitcamps): the stay began this many game hours earlier than it did (a real-time test cannot wait four
        /// game hours; what the camp does when the stay runs long is still the code's own).</summary>
        internal static void TestAgeStay(MobileParty host, double hours)
        {
            if (host != null && VisitSince.ContainsKey(host.StringId)) VisitSince[host.StringId] -= hours;
        }

        /// <summary>Tests: the camp this host's men stand in now (a rest or a camp), or null.</summary>
        internal Site VisitSiteRaw(MobileParty host) => host != null && _sites.TryGetValue(VisitKey(host), out Site s) ? s : null;

        /// <summary>The party whose camp this party's men belong in now (itself, or its army's leader), or null: they walk as ever. In a
        /// settlement: a lord's party or army in a town, castle or village, no siege, raid or enemy near. Out of one: an army's leader holding
        /// while it waits for its members (the muster).</summary>
        public static MobileParty CampHost(MobileParty p)
        {
            if (!VisitsOn || p == null || !p.IsActive || p == MobileParty.MainParty || p.MapEvent != null || p.IsCurrentlyAtSea) return null;
            MobileParty host = p.AttachedTo ?? p;
            if (host == MobileParty.MainParty || !host.IsActive || !host.IsLordParty || host.MapEvent != null) return null;
            Settlement s = host.CurrentSettlement;
            if (s != null)
            {
                if (!(s.IsTown || s.IsCastle || s.IsVillage) || s.IsUnderSiege || s.IsUnderRaid) return null;
                return EnemyNear(host, s.Position.ToVec2()) ? null : host;
            }
            if (p.CurrentSettlement != null) return null;
            Army army = host.Army;
            if (army == null || army.LeaderParty != host || host.IsMoving || !army.IsWaitingForArmyMembers()) return null;
            return EnemyNear(host, host.Position.ToVec2()) ? null : host;
        }

        /// <summary>A party at war with the host within EnemyUnits of the place (looked up once every 2 s a host).</summary>
        private static bool EnemyNear(MobileParty host, Vec2 at)
        {
            float now = Mission.Current?.CurrentTime ?? 0f;
            if (EnemyLook.TryGetValue(host, out var seen) && now - seen.At < 2f && now >= seen.At) return seen.Near;
            bool near = false;
            IFaction mine = host.MapFaction;
            if (mine != null)
            {
                var data = MobileParty.StartFindingLocatablesAroundPosition(at, EnemyUnits);
                for (MobileParty x = MobileParty.FindNextLocatable(ref data); x != null; x = MobileParty.FindNextLocatable(ref data))
                {
                    if (x == host || !x.IsActive || x.CurrentSettlement != null || x.MapFaction == null || x.MemberRoster.TotalHealthyCount < EnemyMen) continue;
                    if (x.MapFaction.IsAtWarWith(mine)) { near = true; break; }
                }
            }
            if (EnemyLook.Count > 200) EnemyLook.Clear();
            EnemyLook[host] = (now, near);
            return near;
        }

        /// <summary>The visit or muster camp this party's men have their places in (none while it is struck).</summary>
        public Site VisitSiteOf(MobileParty p)
        {
            MobileParty host = CampHost(p);
            return host != null && _sites.TryGetValue(VisitKey(host), out Site s) && !s.Striking ? s : null;
        }

        /// <summary>Where a visiting host's men stand: its camp's middle once pitched, before that a field outside the gate (outward: the way out
        /// from the gate). A muster: where its leader holds. Invalid: no gate known, so no camp.</summary>
        public Vec2 VisitAnchor(MobileParty host, out Vec2 outward)
        {
            outward = new Vec2(0f, 1f);
            if (host == null) return Vec2.Invalid;
            if (_sites.TryGetValue(VisitKey(host), out Site s) && !s.Striking)
            {
                outward = s.Along;
                return s.Centre;
            }
            Settlement set = host.CurrentSettlement;
            if (set == null) return LivingWorld.MapToScene(host.Position.ToVec2());
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            if (presence == null || !presence.GateOf(set, out Vec2 centre, out Vec2 gate) || (gate - centre).LengthSquared < 1f) return Vec2.Invalid;
            outward = (gate - centre).Normalized();
            return gate + outward * (LongStay(host) ? CampDistance(set, gate) : RestOut);
        }

        /// <summary>Metres out from the gate for a camp with tents: at least CampOut, and past the settlement's own ground (Law.SettlementHere,
        /// 250 m round its middle), where party_camp's site rule refuses every tent (run 20261105_124801: a camp 75 m out had 0 tents).</summary>
        private static float CampDistance(Settlement s, Vec2 gate)
        {
            float fromMiddle = (gate - LivingWorld.MapToScene(s.Position.ToVec2())).Length;
            return Math.Max(CampOut, 280f - fromMiddle);
        }

        /// <summary>The stay has run long enough for tents: party_visit_rest_hours since it began, or the evening (or dark) come.</summary>
        private static bool LongStay(MobileParty host)
        {
            double now = CampaignTime.Now.ToHours;
            if (!VisitSince.TryGetValue(host.StringId, out double since)) since = now;
            return now - since >= BattleSettings.PartyVisitRestHours || Weather.Darkness.IsDark || (Routines.RoutineClock.Known && Routines.RoutineClock.Phase == Routines.DayPhase.Evening);
        }

        private static bool VisitWanted(Site s) => CampHost(s.Party) == s.Party;

        /// <summary>Each second for a standing visit camp: who of the army is in it, and a rest that has run long pitched as a camp. Returns the
        /// site to live on with (null: replaced, the new one lives from the next second).</summary>
        private Site KeepVisit(Site s, Party.PartyPresence presence)
        {
            Members(s, presence);
            if (!s.Rest || !LongStay(s.Party)) return s;
            Vec2 at = s.Party.CurrentSettlement != null && Settlements.SettlementPresence.Instance != null &&
                      Settlements.SettlementPresence.Instance.GateOf(s.Party.CurrentSettlement, out Vec2 centre, out Vec2 gate) ? gate + s.Along * CampDistance(s.Party.CurrentSettlement, gate) : s.Centre;
            PackSite(s);   // (a rest has no props: the men stand up and walk to their places in the camp)
            Site camp = PitchVisit(s.Party, at, s.Along, false);
            _sites[s.Id] = camp;
            VisitsUpgraded++;
            Log.Info($"ai camps: {s.Party.Name} stays on at {s.Party.CurrentSettlement?.Name.ToString() ?? "its muster"}: the rest becomes a camp ({camp.Tents} tents, {camp.Fires.Count} fires)");
            return null;
        }

        /// <summary>The army's parties shown in the camp, leader first, each with its first place among them all.</summary>
        private static void Members(Site s, Party.PartyPresence presence)
        {
            s.Order.Clear();
            s.Offsets.Clear();
            int k = 0;
            foreach (MobileParty m in new[] { s.Party }.Concat(s.Party.AttachedParties))
            {
                if (m == null || !m.IsActive) continue;
                s.Order.Add(m);
                s.Offsets[m] = k;
                k += presence.ShownOf(m);
            }
            s.Total = k;
        }

        /// <summary>Each second: a camp for each host the world shows camped near the player, within the cap; stays that ended forgotten.</summary>
        private void UpdateVisits(Party.PartyPresence presence, Vec2 here)
        {
            var hosts = presence.CampHostsShown();
            var ids = new HashSet<string>(hosts.Select(h => h.StringId));
            foreach (string id in VisitSince.Keys.ToList()) if (!ids.Contains(id)) VisitSince.Remove(id);
            foreach (MobileParty host in hosts)
            {
                if (!VisitSince.ContainsKey(host.StringId)) VisitSince[host.StringId] = CampaignTime.Now.ToHours;
                string key = VisitKey(host);
                if (_sites.ContainsKey(key)) continue;
                if (_sites.Count >= AiCampsBehavior.MaxHeld) break;
                int shown = presence.ShownOf(host) + host.AttachedParties.Sum(m => presence.ShownOf(m));
                if (shown < 4) continue;
                Vec2 at = VisitAnchor(host, out Vec2 outward);
                if (!at.IsValid || (at - here).Length > ShowMetres) continue;
                Site site = PitchVisit(host, at, outward, !LongStay(host));
                _sites[key] = site;
                Members(site, presence);
                VisitsPitched++;
                Log.Info($"ai camps: {host.Name} {(host.CurrentSettlement != null ? $"visits {host.CurrentSettlement.Name}" : "musters its army")}: " +
                         $"{(site.Rest ? "a rest by the road" : $"a camp, {site.Tents} tents ({site.Refused} spots refused), {site.Fires.Count} fires")} at ({site.Centre.x:F0},{site.Centre.y:F0}) " +
                         $"for {site.Total} men shown; its heroes {(host.CurrentSettlement != null ? "go in" : "stay with the men")}");
            }
        }

        /// <summary>A visit's or a muster's camp: a rest (knots of men by the road, the picket line, no props) or party_camp's camp, its street
        /// running out from the gate.</summary>
        private Site PitchVisit(MobileParty host, Vec2 at, Vec2 outward, bool rest)
        {
            int healthy = host.MemberRoster.TotalHealthyCount + host.AttachedParties.Sum(m => m.MemberRoster.TotalHealthyCount);
            Site site;
            if (rest)
            {
                site = new Site { Id = VisitKey(host), Party = host, Centre = at, Along = outward, Reach = 14f };
                Vec2 side = outward.RightVec();
                int knots = Math.Max(1, Math.Min(4, (healthy + 29) / 30));
                for (int i = 0; i < knots; i++) site.Fires.Add(at + side * ((i % 2 == 0 ? 1f : -1f) * (10f + 3f * (i / 2))) + outward * (6f * (i / 2)));
                site.Picket = at + side * 18f;
            }
            else site = Pitch(host, at, healthy, outward);
            site.Id = VisitKey(host);
            site.Visit = true;
            site.Rest = rest;
            return site;
        }
    }
}
