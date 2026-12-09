using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Tests;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.KingdomClan
{
    /// <summary>
    /// Phase 4 play tests (AutoTestPlay "play:&lt;feature&gt;"; not yet smoke-tested). Run with battle_settings.txt
    /// phase4_fixes=1 and phase4_build=1 (both read at start-up): "livingnew town_EN1 1 play:phase4" runs them in this
    /// order, each building on the last (none is in "all": they change the player's allegiance):
    /// <list type="bullet">
    /// <item>notices: a mercenary offer reaches the notice panel and a messenger brings it; hearing him opens the native
    /// pop-up.</item>
    /// <item>mercenary: joining a kingdom as a mercenary by talking to one of its lords (native lines).</item>
    /// <item>vassal: swearing the oath to its ruler (native lines).</item>
    /// <item>council: a policy vote; the ruler's council line opens the kingdom screen; the map-screen action check
    /// passes in the world (fix 1).</item>
    /// <item>armycall: calling a lord into the player's army by talk; he joins, attaches and walks behind the player
    /// (ArmyColumn); the army key's screen opens and closes; the army is disbanded.</item>
    /// <item>followarmy: joining a lord's army by talk (native); the campaign moves the player's party; straying 400 m
    /// for 30 s leaves it (ArmyMembership).</item>
    /// <item>fief: a town given to the player; a companion made its governor by talk; the governor's town management
    /// overlay over the world; relieved and back in the party.</item>
    /// <item>clanparty: a companion leads a party of their own by talk, then brings it back into the main party.</item>
    /// <item>courtship: the native courtship lines with an unmarried lord (soft: the romance level is recorded).</item>
    /// </list>
    /// Native option ids and texts are matched by keyword; every option list is recorded, so a miss shows what the
    /// conversation offered.
    /// </summary>
    public sealed class AutoTestKingdom
    {
        public static readonly string[] Phase4 = { "notices", "mercenary", "vassal", "council", "armycall", "followarmy", "fief", "clanparty", "courtship" };

        public static bool Handles(string feature) => Phase4.Contains(feature);

        private readonly Mission _world;
        private readonly Action<bool, string> _check;
        private readonly Action<string> _record;
        private readonly List<string> _taken = new List<string>();

        public AutoTestKingdom(Mission world, Action<bool, string> check, Action<string> record)
        {
            _world = world;
            _check = check;
            _record = record;
        }

        public IEnumerable<float> Run(string feature)
        {
            _record($"  phase4_fixes {KingdomLayer.Enabled}, phase4_build {KingdomBuild.Enabled}, couriers {BattleSettings.Phase4Couriers}");
            if (!KingdomLayer.Enabled) _check(false, "phase4_fixes=1 is needed (battle_settings.txt, read at start-up)");
            bool needsBuild = feature != "mercenary" && feature != "vassal" && feature != "followarmy" && feature != "courtship";
            if (needsBuild && !KingdomBuild.Enabled)
            {
                _check(false, "phase4_build=1 is needed for this feature");
                yield break;
            }
            IEnumerable<float> steps;
            switch (feature)
            {
                case "notices": steps = Notices(); break;
                case "mercenary": steps = Mercenary(); break;
                case "vassal": steps = Vassal(); break;
                case "council": steps = Council(); break;
                case "armycall": steps = ArmyCall(); break;
                case "followarmy": steps = FollowArmy(); break;
                case "fief": steps = Fief(); break;
                case "clanparty": steps = ClanParty(); break;
                case "courtship": steps = Courtship(); break;
                default: steps = Enumerable.Empty<float>(); break;
            }
            foreach (float w in steps) yield return w;
            _check(WorldRunning(), "the world is still running");
        }

        // ---------------------------------------------------------------- features

        private IEnumerable<float> Notices()
        {
            if (Clan.PlayerClan.Kingdom != null)
            {
                NativeCalls.LeaveKingdom(Clan.PlayerClan);
                _record($"  left {Clan.PlayerClan.Kingdom?.Name.ToString() ?? "the kingdom"} first (an offer goes to clans without one)");
                yield return 1f;
            }
            RaiseClan(3);
            // (Out in the open: a messenger waits while the player is in a settlement -- integration runs left them in
            // Epicrotea after the steps before, and none came.)
            foreach (float w in InTheOpen()) yield return w;
            NoticeView panel = NoticeView.Current;
            _check(panel != null && panel.FailedWhy == null, $"notice panel on the mission screen ({panel?.FailedWhy ?? "built"})");
            if (panel == null) yield break;
            Kingdom k = NearestKingdom();
            var behaviour = Campaign.Current.GetCampaignBehavior<VassalAndMercenaryOfferCampaignBehavior>();
            int received = panel.Received, sent = Couriers.Instance?.Sent ?? 0;
            behaviour?.CreateMercenaryOffer(k);
            _record($"  {k.Name} offers a mercenary contract (CreateMercenaryOffer {(behaviour != null ? "called" : "-- behaviour NOT FOUND")})");
            yield return 3f;
            object item = panel.Items.LastOrDefault();
            _check(panel.Received > received && item != null, $"the offer is on the panel: {panel.Received - received} new ({item?.GetType().Name} \"{NoticeView.Title(item)}\")");
            if (item == null) yield break;
            if (!BattleSettings.Phase4Couriers)
            {
                _record("  couriers off: the notice opened from the panel");
                PopupCloser.Suspended = true;
                panel.Execute(item);
            }
            else
            {
                for (int i = 0; i < 60 && (Couriers.Instance?.Sent ?? 0) == sent; i++) yield return 0.5f;
                Couriers c = Couriers.Instance;
                _check(c != null && c.Sent > sent && c.Active != null, $"a messenger was sent ({c?.Active?.Sender}; quiet {KingdomBuild.Quiet()}, in {MobileParty.MainParty.CurrentSettlement?.Name}, " +
                                                                       $"indoors {Interiors.Interiors.IsInside}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId}, inquiry {InformationManager.IsAnyInquiryActive()})");
                if (c?.Active == null) yield break;
                Agent m = c.Active.Agent;
                float waited = 0f;
                while (waited < 60f && m.IsActive() && (m.Position.AsVec2 - _world.MainAgent.Position.AsVec2).Length > Couriers.ArriveMetres + 1f)
                {
                    yield return 1f;
                    waited += 1f;
                }
                float gap = (m.Position.AsVec2 - _world.MainAgent.Position.AsVec2).Length;
                _check(gap <= Couriers.ArriveMetres + 1f, $"he walked up to the player in {waited:F0} s ({gap:F1} m off)");
                string prompt = InteractionHub.Instance?.Prompt(m);
                _check(prompt != null, $"prompt \"{prompt}\"");
                PopupCloser.Suspended = true;
                InteractionHub.Instance?.TryInteract(m);
            }
            yield return 2f;
            _check(InformationManager.IsAnyInquiryActive(), $"the native offer pop-up is up ({PopupCloser.Active?.TitleText})");
            _record("  answered: " + (PopupCloser.CloseOne() ?? "nothing to answer"));
            PopupCloser.Suspended = false;
            yield return 3f;
            _record($"  notice still on the panel: {panel.Items.Contains(item)}");
        }

        private IEnumerable<float> Mercenary()
        {
            if (Clan.PlayerClan.Kingdom != null)
            {
                NativeCalls.LeaveKingdom(Clan.PlayerClan);
                yield return 1f;
            }
            RaiseClan(2);
            Kingdom k = NearestKingdom();
            Hero lord = k.Clans.SelectMany(c => c.Heroes).Where(h => h.IsLord && h != k.Leader && h.IsAlive && !h.IsPrisoner && h.PartyBelongedTo != null).OrderByDescending(h => h.Clan.Tier).FirstOrDefault() ?? k.Leader;
            ChangeRelationAction.ApplyPlayerRelation(lord, 30, false, false);
            foreach (float w in TalkTo(lord, "mercenary", "discussions_3", "service", "sword", "agree", "accept", "yes", "deal")) yield return w;
            _check(Clan.PlayerClan.Kingdom == k && Clan.PlayerClan.IsUnderMercenaryService, $"a mercenary of {k.Name} by talking to {lord.Name}: kingdom {Clan.PlayerClan.Kingdom?.Name}, mercenary {Clan.PlayerClan.IsUnderMercenaryService}");
        }

        private IEnumerable<float> Vassal()
        {
            RaiseClan(3);
            Kingdom k = Clan.PlayerClan.Kingdom ?? NearestKingdom();
            Hero ruler = k.Leader;
            ChangeRelationAction.ApplyPlayerRelation(ruler, 30, false, false);
            foreach (float w in TalkTo(ruler, "vassal", "oath", "ready", "swear", "fealty", "pledge", "discussions_3", "service", "agree", "accept", "yes", "*first")) yield return w;
            _check(Clan.PlayerClan.Kingdom == k && !Clan.PlayerClan.IsUnderMercenaryService, $"a vassal of {k.Name} by the oath to {ruler.Name}: kingdom {Clan.PlayerClan.Kingdom?.Name}, mercenary {Clan.PlayerClan.IsUnderMercenaryService}");
            // The first oath's rewards (LordConversationsCampaignBehavior.ReceiveVassalRewards): troops to take, on the native
            // party screen over the world. Taken (Done), back to the world.
            yield return 2f;
            for (int i = 0; i < 4; i++)
            {
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is PartyState)
                {
                    _record("  the vassal's rewards: the native party screen over the world (troops to take) -- taken");
                    Helpers.PartyScreenHelper.CloseScreen(false, false);
                }
                else if (top is InventoryState)
                {
                    _record("  the vassal's rewards: the native inventory screen over the world (gear to take) -- taken");
                    Helpers.InventoryScreenHelper.CloseScreen(false);
                }
                else break;
                yield return 2f;
            }
        }

        private IEnumerable<float> Council()
        {
            Kingdom k = Clan.PlayerClan.Kingdom;
            if (k == null)
            {
                _check(false, "the player is in no kingdom (run vassal first)");
                yield break;
            }
            PolicyObject policy = PolicyObject.All.FirstOrDefault(p => !k.ActivePolicies.Contains(p));
            int received = NoticeView.Current?.Received ?? 0;
            KingdomDecision d = policy == null ? null : NativeCalls.ProposePolicy(k, policy);
            _record($"  proposed {policy?.Name}: {d?.GetSupportTitle()}");
            yield return 3f;
            _record($"  notices since: {(NoticeView.Current?.Received ?? 0) - received}");
            object enabled = MapActionEnabled(out string reason);
            _check(enabled is bool b && b, $"map-screen actions allowed from the world (fix 1): {enabled ?? "check not found"} {reason}");
            foreach (float w in TalkTo(k.Leader, "counsel", "realm")) yield return w;
            yield return 2f;
            GameStateManager gsm = Game.Current.GameStateManager;
            _check(gsm.ActiveState is KingdomState, $"the council opened the kingdom screen (active state {gsm.ActiveState?.GetType().Name})");
            if (gsm.ActiveState is KingdomState) gsm.PopState();
            yield return 2f;
            if (d != null && k.UnresolvedDecisions.Contains(d)) k.RemoveDecision(d);
        }

        private IEnumerable<float> ArmyCall()
        {
            Kingdom k = Clan.PlayerClan.Kingdom;
            if (k == null || Clan.PlayerClan.IsUnderMercenaryService)
            {
                _check(false, "the player is no vassal (run vassal first)");
                yield break;
            }
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, 500f);
            // (Out in the open: an army whose leader is in a settlement takes its parties in with him, and nothing walks --
            // integration run 20261018_081124: 0 of 0 men.)
            foreach (float w in InTheOpen()) yield return w;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty lordParty = MobileParty.AllLordParties.Where(p => p.IsActive && p.MapFaction == k && p.LeaderHero != null && p.LeaderHero != k.Leader &&
                                                                          p.Army == null && p.MapEvent == null && !p.IsCurrentlyAtSea && p.LeaderHero.Clan != Clan.PlayerClan)
                .OrderBy(p => p.CurrentSettlement != null)   // (one out in the open first: Belithor's, called from inside Epicrotea, never showed)
                .ThenBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (lordParty == null)
            {
                _check(false, "no lord of the realm free to call");
                yield break;
            }
            _check(NativeCalls.CanPlayerCreateArmy(out var why), $"CanPlayerCreateArmy in the world: {why}");
            foreach (float w in TalkTo(lordParty.LeaderHero, "banner")) yield return w;
            yield return 2f;
            Army army = MobileParty.MainParty.Army;
            _check(army != null && lordParty.Army == army, $"{lordParty.Name} called: player's army {(army != null ? "up" : "NONE")}, theirs {(lordParty.Army == army ? "the same" : "other")}, influence {Clan.PlayerClan.Influence:F0}");
            if (army == null) yield break;
            // Brought close: the native army attaches a member once it reaches the leader.
            lordParty.Position = new CampaignVec2(MobileParty.MainParty.Position.ToVec2() + new Vec2(0.04f, 0.04f), true);
            for (int i = 0; i < 30 && lordParty.AttachedTo != MobileParty.MainParty; i++) yield return 1f;
            _check(lordParty.AttachedTo == MobileParty.MainParty, $"attached to the player's party: {lordParty.AttachedTo?.Name}");
            // The player walks on; the block should follow behind -- behind the way they actually went (a walk blocked by
            // a wall went nowhere, and the look direction said nothing of the column's heading).
            Agent me = _world.MainAgent;
            // The walk under AI control for its 20 s: a scripted move leaves a player-controlled rider where they are (the
            // steps before put them on a horse: walked 0 m of 40, integration run 20261018_120200). And the column's men
            // may come up in view for it (they wait for the camera to look away, and the block stands on the player: 0
            // of 144 came, run 20261018_142819) -- this checks where the block walks, not how it appears.
            me.Controller = AgentControllerType.AI;
            Party.PartyPresence.TestIgnoreView = true;
            yield return 3f;
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 start = me.Position.AsVec2;
            // The way with the longest clear navmesh run of the eight (straight ahead walked 0 m outside Epicrotea's gate).
            Vec3 end = me.Position;
            for (int w8 = 0; w8 < 8; w8++)
            {
                Vec2 dir = w8 == 0 ? fwd : new Vec2(MathF.Cos(w8 * MathF.PI / 4f), MathF.Sin(w8 * MathF.PI / 4f));
                var from = new TaleWorlds.Engine.WorldPosition(_world.Scene, me.Position);
                Vec3 got = _world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, start + dir * 40f);
                if (got.IsValid && (got.AsVec2 - start).Length > (end.AsVec2 - start).Length + 5f) { end = got; fwd = dir; }
            }
            var wp = new TaleWorlds.Engine.WorldPosition(_world.Scene, end);
            me.SetScriptedPosition(ref wp, false);
            yield return 20f;
            me.DisableScriptedMovement();
            me.Controller = AgentControllerType.Player;
            Party.PartyPresence.TestIgnoreView = false;
            Vec2 walked = me.Position.AsVec2 - start;
            if (walked.Length > 5f) fwd = walked.Normalized();
            _record($"  the player walked {walked.Length:F0} m of {(end.AsVec2 - start).Length:F0} m planned (mounted {me.HasMount}, controller {me.Controller}, " +
                    $"lock {me.MovementLockedState}, speed limit {me.GetMaximumSpeedLimit():F1}, state {me.State})");
            var ppr = Party.PartyPresence.Instance;
            _record($"  presence: {lordParty.Name} allowed {ppr?.WantedOf(lordParty)}; " + string.Join(" | ", ppr?.Report().Where(r => r.Contains(lordParty.Name.ToString()) || r.Contains(MobileParty.MainParty.Name.ToString())).Take(3) ?? Enumerable.Empty<string>()));
            var men = Party.PartyPresence.Instance?.MenOf(lordParty).ToList() ?? new List<Agent>();
            int behind = men.Count(a => Vec2.DotProduct(a.Position.AsVec2 - me.Position.AsVec2, fwd) < 0f);
            float mean = men.Select(a => (a.Position.AsVec2 - me.Position.AsVec2).Length).DefaultIfEmpty(-1f).Average();
            _check(men.Count > 0 && behind * 2 >= men.Count, $"{lordParty.Name}'s block walks behind the player: {behind} of {men.Count} men behind, {mean:F0} m on average; " +
                   $"{lordParty.Name} in {lordParty.CurrentSettlement?.Name.ToString() ?? "no settlement"}, the player in {MobileParty.MainParty.CurrentSettlement?.Name.ToString() ?? "no settlement"}, " +
                   $"its campaign place {(LivingWorld.MapToScene(lordParty.Position.ToVec2()) - me.Position.AsVec2).Length:F0} m from the player");
            ArmyManagementView view = ArmyManagementView.Current;
            bool opened = view != null && view.TryOpen();
            yield return 2f;
            _check(opened && view.IsOpen, $"army management over the world (army key {BattleSettings.ArmyKey})");
            view?.Close();
            yield return 1f;
            NativeCalls.DisbandArmy(army);
            yield return 2f;
            _check(MobileParty.MainParty.Army == null, "the army disbanded");
        }

        private IEnumerable<float> FollowArmy()
        {
            Kingdom k = Clan.PlayerClan.Kingdom;
            if (k == null)
            {
                _check(false, "the player is in no kingdom (run mercenary or vassal first)");
                yield break;
            }
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty lordParty = MobileParty.AllLordParties.Where(p => p.IsActive && p.MapFaction == k && p.LeaderHero != null && p.Army == null && p.MapEvent == null &&
                                                                          !p.IsCurrentlyAtSea && p.CurrentSettlement == null && p.LeaderHero.Clan != Clan.PlayerClan)
                .OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            Army army = lordParty == null ? null : NativeCalls.CreateArmyFor(lordParty.LeaderHero);
            if (army == null)
            {
                _check(false, $"no army to follow ({lordParty?.Name})");
                yield break;
            }
            lordParty.Position = new CampaignVec2(here + new Vec2(0.03f, 0.03f), true);
            lordParty.Ai.SetDoNotMakeNewDecisions(true);
            yield return 2f;
            foreach (float w in TalkTo(lordParty.LeaderHero, "army", "join", "follow", "ride with", "agree", "yes")) yield return w;
            bool byTalk = MobileParty.MainParty.Army == army;
            _check(byTalk, $"joined {lordParty.LeaderHero.Name}'s army by talk");
            if (!byTalk) MobileParty.MainParty.Army = army;   // the rest of the test still runs
            for (int i = 0; i < 20 && MobileParty.MainParty.AttachedTo == null; i++) yield return 1f;
            _check(MobileParty.MainParty.AttachedTo == lordParty, $"the main party is attached to {MobileParty.MainParty.AttachedTo?.Name}");
            lordParty.Ai.SetDoNotMakeNewDecisions(false);
            // Stray: 400 m off for longer than the leash.
            Agent me = _world.MainAgent;
            Vec2 off = me.Position.AsVec2 + new Vec2(400f, 0f);
            var from = new TaleWorlds.Engine.WorldPosition(_world.Scene, me.Position);
            me.TeleportToPosition(_world.Scene.GetLastPointOnNavigationMeshFromWorldPositionToDestination(ref from, off));
            yield return ArmyMembership.LeashSeconds + 5f;
            _check(MobileParty.MainParty.Army == null, $"straying {ArmyMembership.LeashSeconds:F0} s left the army (army {(MobileParty.MainParty.Army == null ? "none" : "STILL")})");
            if (MobileParty.MainParty.Army != null) MobileParty.MainParty.Army = null;
        }

        private IEnumerable<float> Fief()
        {
            Settlements.SettlementPresence presence = Settlements.SettlementPresence.Instance;
            Hero companion = Companion();
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            Settlement town = Settlement.All.Where(s => s.IsTown && !s.IsUnderSiege).OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            if (presence == null || companion == null || town == null)
            {
                _check(false, $"setup: presence {presence != null}, companion {companion?.Name}, town {town?.Name}");
                yield break;
            }
            if (town.OwnerClan != Clan.PlayerClan) NativeCalls.GiveSettlement(town, Hero.MainHero);
            _check(town.OwnerClan == Clan.PlayerClan, $"{town.Name} belongs to the player's clan");
            // Into the town (a visit, as walking through the gate does).
            if (presence.GateOf(town, out Vec2 centre, out Vec2 gate)) _world.MainAgent.TeleportToPosition(Ground(gate + (centre - gate).Normalized() * 20f));
            yield return 5f;
            if (Settlement.CurrentSettlement != town) presence.Enter(town);
            for (int i = 0; i < 10 && Settlement.CurrentSettlement != town; i++) yield return 1f;
            _check(Settlement.CurrentSettlement == town, $"in {town.Name} (current settlement {Settlement.CurrentSettlement?.Name})");
            foreach (float w in TalkToCompanion(companion, "govern")) yield return w;
            _check(town.Town.Governor == companion, $"{companion.Name} governs {town.Name} (governor {town.Town.Governor?.Name})");
            int opened = TownManagement.Opened;
            foreach (float w in TalkToCompanion(companion, "affairs")) yield return w;
            for (int i = 0; i < 10 && TownManagement.Opened == opened; i++) yield return 1f;
            var ctx = OpenWorldMenuView.Instance?.MenuViewContext;
            _check(TownManagement.Opened > opened, $"town management over the world ({string.Join(", ", ctx?.MenuViews.Select(v => v.GetType().Name) ?? new string[0])})");
            _record($"  closed by its own close: {NativeCalls.CloseTownManagement(ctx)}");
            yield return 2f;
            _check(!TownManagement.ShowsVisitMenu && OpenWorldMenuView.Instance?.MenuViewContext == null, $"back to the world, the visit menu unseen ({TownManagement.LastClose})");
            foreach (float w in TalkToCompanion(companion, "relieving")) yield return w;
            yield return 2f;
            _check(town.Town.Governor == null && companion.PartyBelongedTo == MobileParty.MainParty, $"relieved: governor {town.Town.Governor?.Name.ToString() ?? "none"}, {companion.Name} in {companion.PartyBelongedTo?.Name}");
            // Out of the town before the visit ends, or the walk-in starts it again and the next step's clean-up forces the
            // encounter shut (the generic town_outside menu then threw in its init: the game went down after fief).
            if (presence.GateOf(town, out Vec2 tc, out Vec2 tg))
            {
                // Straight there: a navmesh line from inside the town stops at its walls (the player stayed in).
                Vec2 outside = tg + (tg - tc).Normalized() * 250f;
                _world.MainAgent.TeleportToPosition(new Vec3(outside.x, outside.y, _world.Scene.GetTerrainHeight(outside, true) + 0.3f));
                yield return 2f;
            }
            if (presence.Inside == town) presence.Leave();
            for (int i = 0; i < 10 && (PlayerEncounter.Current != null || Settlement.CurrentSettlement != null); i++) yield return 0.5f;
            _check(PlayerEncounter.Current == null && Settlement.CurrentSettlement == null, $"walked out of {town.Name} (encounter {(PlayerEncounter.Current != null ? "open" : "closed")})");
        }

        private IEnumerable<float> ClanParty()
        {
            RaiseClan(3);
            Hero companion = Companion();
            if (companion == null)
            {
                _check(false, "no companion to hire");
                yield break;
            }
            _record($"  commander limit {Clan.PlayerClan.WarPartyLimit}, war parties {Clan.PlayerClan.WarPartyComponents.Count}");
            foreach (float w in TalkToCompanion(companion, "party of your own")) yield return w;
            yield return 2f;
            MobileParty theirs = companion.PartyBelongedTo;
            _check(theirs != null && theirs != MobileParty.MainParty && theirs.LeaderHero == companion, $"{companion.Name} leads {theirs?.Name}");
            if (theirs == null || theirs == MobileParty.MainParty) yield break;
            theirs.MemberRoster.AddToCounts(companion.Culture.BasicTroop, 5);
            foreach (float w in TalkToCompanion(companion, "ride with me again")) yield return w;
            yield return 2f;
            _check(companion.PartyBelongedTo == MobileParty.MainParty && !theirs.IsActive, $"folded back in: {companion.Name} in {companion.PartyBelongedTo?.Name}, old party {(theirs.IsActive ? "STILL ACTIVE" : "gone")}");
        }

        private IEnumerable<float> Courtship()
        {
            Hero match = Hero.AllAliveHeroes.Where(h => h.IsLord && !h.IsChild && h.Spouse == null && !h.IsPrisoner && h.Clan != Clan.PlayerClan && h.Clan?.Leader != h &&
                                                        Campaign.Current.Models.MarriageModel.IsCoupleSuitableForMarriage(Hero.MainHero, h))
                .OrderByDescending(h => h.Clan?.Tier ?? 0).FirstOrDefault();
            if (match == null)
            {
                _check(false, "nobody suitable to court");
                yield break;
            }
            ChangeRelationAction.ApplyPlayerRelation(match, 20, false, false);
            object before = RomanticLevel(match);
            foreach (float w in TalkTo(match, "romance", "court", "favor", "suitor", "admire", "marri", "flirt")) yield return w;
            object after = RomanticLevel(match);
            _record($"  romantic level with {match.Name}: {before} -> {after} (soft: a persuasion may need more talks)");
            _check(!Campaign.Current.ConversationManager.IsConversationInProgress, "the courtship talk ended in the world");
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>The hero in front of the player, talked to: options matched by id or text, in the order given.</summary>
        private IEnumerable<float> TalkTo(Hero h, params string[] want)
        {
            Agent me = _world.MainAgent;
            Agent a = SpawnInFront(h.CharacterObject, me, 2f);
            yield return 1f;
            bool started = OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(a);
            if (!started)
            {
                _check(false, $"could not talk to {h.Name}");
                a.FadeOut(true, true);
                yield break;
            }
            yield return 1f;
            foreach (float w in Converse(h.Name.ToString(), want)) yield return w;
            yield return 1f;
            a.FadeOut(true, true);
        }

        /// <summary>A companion: the agent walking in the column if there is one, else one spawned in front.</summary>
        private IEnumerable<float> TalkToCompanion(Hero h, params string[] want)
        {
            Agent me = _world.MainAgent;
            Agent shown = _world.Agents.FirstOrDefault(x => x.IsActive() && x.Character == h.CharacterObject && (x.Position - me.Position).Length < 30f);
            if (shown == null)
            {
                foreach (float w in TalkTo(h, want)) yield return w;
                yield break;
            }
            shown.TeleportToPosition(me.Position + me.LookDirection * 2f);
            yield return 1f;
            if (OpenWorldConversations.Instance?.StartTalk(shown) != true) { _check(false, $"could not talk to {h.Name}"); yield break; }
            yield return 1f;
            foreach (float w in Converse(h.Name.ToString(), want)) yield return w;
        }

        private IEnumerable<float> Converse(string tag, string[] want)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            string[] leave = { "player_is_leaving_neutral_or_friendly", "player_is_leaving_enemy_polite" };
            var used = new HashSet<string>();
            for (int step = 0; step < 40 && cm.IsConversationInProgress; step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0)
                {
                    cm.ContinueConversation();
                    yield return 0.7f;
                    continue;
                }
                int pick = -1;
                foreach (string w in want)
                {
                    pick = options.FindIndex(o => o.IsClickable && !used.Contains(o.Id + o.Text) && Matches(o, w));
                    if (pick >= 0) break;
                }
                if (pick < 0) pick = options.FindIndex(o => leave.Contains(o.Id) || (o.Id != null && (o.Id.Contains("leave") || o.Id.Contains("nevermind") || o.Id.Contains("goodbye"))));
                // "*first": with no match and no way out, the first option (the oath's lines have bare numeric ids and the
                // decline comes last); never where a leave option exists (back at the main options it took a quest).
                if (pick < 0 && want.Contains("*first")) pick = 0;
                if (pick < 0) pick = options.Count - 1;
                ConversationSentenceOption chosen = options[pick];
                used.Add(chosen.Id + chosen.Text);
                _taken.Add(chosen.Id);
                _record($"  [{tag}] {string.Join(" | ", options.Select(o => $"{o.Id}{(o.IsClickable ? "" : " (greyed)")}: {o.Text}"))} -> {chosen.Id}");
                cm.DoOption(pick);
                yield return 0.7f;
            }
            if (cm.IsConversationInProgress)
            {
                _check(false, $"[{tag}] conversation still going after 40 steps; ended by hand");
                cm.EndConversation();
            }
            yield return 1f;
            // Anything a pop-up asked on the way (a contract's terms, a name) is answered by the test pop-up closer.
            for (int i = 0; i < 5 && InformationManager.IsAnyInquiryActive(); i++) yield return 1f;
        }

        private static bool Matches(ConversationSentenceOption o, string w) =>
            (o.Id != null && o.Id.IndexOf(w.Replace(' ', '_'), StringComparison.OrdinalIgnoreCase) >= 0) ||
            (o.Text != null && o.Text.ToString().IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);

        private Agent SpawnInFront(CharacterObject c, Agent me, float distance)
        {
            Vec2 fwd = me.LookDirection.AsVec2.LengthSquared > 0.01f ? me.LookDirection.AsVec2.Normalized() : new Vec2(0f, 1f);
            Vec2 p = me.Position.AsVec2 + fwd * distance;
            Vec3 at = new Vec3(p.x, p.y, Math.Max(me.Position.z, _world.Scene.GetTerrainHeight(p, true)));
            Vec2 dir = -fwd;
            Agent a = _world.SpawnAgent(new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c)).InitialPosition(in at).InitialDirection(in dir)
                .NoHorses(true).CivilianEquipment(true).Controller(AgentControllerType.AI));
            me.LookDirection = new Vec3(fwd.x, fwd.y, 0f);
            return a;
        }

        /// <summary>The player out in the open: out of any settlement visit or interior, 250 m outside the gate of a town or
        /// castle they are within 400 m of.</summary>
        private IEnumerable<float> InTheOpen()
        {
            var presence = Settlements.SettlementPresence.Instance;
            Agent me = _world.MainAgent;
            if (presence == null || me == null) yield break;
            Vec2 at = me.Position.AsVec2;
            foreach (Settlement s in Settlement.All.Where(x => x.IsFortification).OrderBy(x => (LivingWorld.MapToScene(x.Position.ToVec2()) - at).LengthSquared).Take(3))
            {
                if (!presence.GateOf(s, out Vec2 tc, out Vec2 tg) || (tc - at).Length > 400f) continue;
                Vec2 outside = tg + (tg - tc).Normalized() * 250f;
                me.TeleportToPosition(new Vec3(outside.x, outside.y, _world.Scene.GetTerrainHeight(outside, true) + 0.3f));
                _record($"  out in the open: 250 m outside {s.Name}'s gate");
                yield return 2f;
                break;
            }
            if (presence.Inside != null) presence.Leave();
            for (int i = 0; i < 10 && (PlayerEncounter.Current != null || MobileParty.MainParty.CurrentSettlement != null || Interiors.Interiors.IsInside); i++) yield return 0.5f;
            if (MobileParty.MainParty.CurrentSettlement != null || Interiors.Interiors.IsInside)
                _record($"  still in {MobileParty.MainParty.CurrentSettlement?.Name} (indoors {Interiors.Interiors.IsInside})");
        }

        private Vec3 Ground(Vec2 p) => new Vec3(p.x, p.y, _world.Scene.GetTerrainHeight(p, true));

        private static void RaiseClan(int tier)
        {
            for (int i = 0; i < 10 && Clan.PlayerClan.Tier < tier; i++) Clan.PlayerClan.AddRenown(200f, false);
        }

        private static Kingdom NearestKingdom()
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            return (Kingdom)Settlement.All.Where(s => s.IsTown && s.MapFaction is Kingdom kk && !kk.IsEliminated)
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).First().MapFaction;
        }

        private Hero Companion()
        {
            Hero c = Clan.PlayerClan.Companions.FirstOrDefault(h => h.PartyBelongedTo == MobileParty.MainParty && !h.IsWounded);
            if (c != null) return c;
            Hero w = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.CompanionOf == null && h.PartyBelongedTo == null && !h.IsPrisoner);
            if (w == null) return null;
            AddCompanionAction.Apply(Clan.PlayerClan, w);
            AddHeroToPartyAction.Apply(w, MobileParty.MainParty, false);
            _record($"  {w.Name} joined as a companion");
            return w;
        }

        /// <summary>CampaignUIHelper.GetMapScreenActionIsEnabledWithReason, called as the kingdom screen calls it.</summary>
        private static object MapActionEnabled(out string reason)
        {
            bool r = TaleWorlds.CampaignSystem.ViewModelCollection.CampaignUIHelper.GetMapScreenActionIsEnabledWithReason(out TextObject why);
            reason = why?.ToString() ?? "";
            return r;
        }

        private static object RomanticLevel(Hero h)
        {
            try { return Romance.GetRomanticLevel(Hero.MainHero, h); }
            catch (Exception e) { return e.GetType().Name; }
        }

        private bool WorldRunning() =>
            Mission.Current == _world && !_world.MissionEnded && Game.Current.GameStateManager.ActiveState is MissionState ms && ms.CurrentMission == _world;
    }
}
