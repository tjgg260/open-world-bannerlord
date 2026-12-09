using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Properties;
using CalradiaWorldEngine.Gameplay.Realm;
using CalradiaWorldEngine.Gameplay.Save;
using CalradiaWorldEngine.Gameplay.Settlements;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Workshops;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.ViewModelCollection.EscapeMenu;
using TaleWorlds.MountAndBlade.ViewModelCollection.Inquiries;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Realm and people, parity phase 5 (tools/design/VANILLA_PARITY_AUDIT.md): one word an item, every check one line. What a word sets up (a clan's rank, a spouse, an offer
    /// made, a track laid, an army's halt) is the campaign's to make rarely and isn't what it proves; the step being proved runs by itself and is only watched:
    /// <list type="bullet">
    /// <item>play:tidings: a mercenary offer reaches a player in a town's streets, a vassal offer one indoors, a vote one in the open, the messenger calling after one who rides away.</item>
    /// <item>play:deathheir (old age, resting in a town), play:deathjudged (a judged execution in a town), play:deathcaptor (a captor's execution), then
    /// play:deathgameover (no heir; last on its line: the world ends).</item>
    /// <item>play:workers, play:armyvisit, play:tracks, play:campaignoptions, play:retire; play:retireend (nobody named; last on its line: the world ends).</item>
    /// </list>
    /// </summary>
    public partial class AutoTestPlay
    {
        /// <summary>A switch on for a word, off at its end.</summary>
        private static void WordSwitch(string key, bool on) => BattleSettings.Override(key, on ? "1" : "0");

        private static string MenuId => Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none";

        private IEnumerable<float> InTheOpenHere()
        {
            foreach (float w in ProofLeave()) yield return w;
            GoHome();
            yield return 2f;
        }

        /// <summary>Walks to a settlement's centre (it streams first, before its gate) and leaves the walk-in to SettlementPresence: no Enter here.</summary>
        private IEnumerable<float> WalkInto(Settlement s)
        {
            SettlementPresence presence = SettlementPresence.Instance;
            if (!presence.GateOf(s, out Vec2 centre, out Vec2 gate)) yield break;
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 30f));
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            for (int i = 0; i < 180 && loader != null && loader.Streamed && !loader.StreamComplete(s.StringId); i++) yield return 1f;
            _world.MainAgent.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 40 && presence.Inside != s; i++) yield return 0.5f;
        }

        private IEnumerable<float> WalkOutOf(Settlement s)
        {
            SettlementPresence presence = SettlementPresence.Instance;
            if (!presence.GateOf(s, out Vec2 centre, out Vec2 gate)) yield break;
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 150f));
            for (int i = 0; i < 20 && presence.Inside == s; i++) yield return 0.5f;
        }

        // ---------------------------------------------------------------- 1. tidings

        private IEnumerable<float> TidingsTest()
        {
            float indoors0 = Couriers.IndoorsSeconds, catch0 = Couriers.CatchSeconds, later0 = Couriers.LaterSeconds;
            WordSwitch("realm_tidings", true);
            Couriers.IndoorsSeconds = 15f;
            Couriers.CatchSeconds = 45f;
            Couriers.LaterSeconds = 15f;
            SettlementPresence presence = SettlementPresence.Instance;
            NoticeView panel = NoticeView.Current;
            Couriers c = Couriers.Instance;
            var offers = Campaign.Current.GetCampaignBehavior<VassalAndMercenaryOfferCampaignBehavior>();
            Check(presence != null && panel != null && panel.FailedWhy == null && c != null && offers != null, $"the world's pieces: panel {panel?.FailedWhy ?? "built"}, couriers {(c != null ? "there" : "MISSING")}");
            if (presence == null || panel == null || c == null || offers == null) yield break;
            GoHome();
            yield return 2f;
            for (int i = 0; i < 10 && Clan.PlayerClan.Tier < 3; i++) Clan.PlayerClan.AddRenown(200f, false);
            if (Clan.PlayerClan.Kingdom != null) { NativeCalls.LeaveKingdom(Clan.PlayerClan); yield return 1f; }
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && s.MapFaction is Kingdom kk && !kk.IsEliminated && !kk.IsAtWarWith(Clan.PlayerClan));
            Kingdom k = (Kingdom)town.MapFaction;
            GameStateManager gsm = Game.Current.GameStateManager;

            // A mercenary offer in a town's streets: the messenger comes in (before: he waited for the player to leave the settlement).
            foreach (float w in ProofEnter(town)) yield return w;
            Check(presence.Inside == town, $"in the streets of {town.Name}");
            int sent0 = c.Sent;
            offers.CreateMercenaryOffer(k);
            for (int i = 0; i < 40 && c.Sent == sent0; i++) yield return 0.5f;
            Check(c.Sent > sent0 && c.Active != null && presence.Inside == town, $"a messenger comes into the streets with the mercenary offer ({c.Active?.Sender}; quiet {KingdomBuild.Quiet()}, menu {MenuId})");
            if (c.Active != null)
            {
                Agent m = c.Active.Agent;
                float waited = 0f;
                while (waited < 90f && m.IsActive() && (m.Position.AsVec2 - _world.MainAgent.Position.AsVec2).Length > Couriers.ArriveMetres + 1f)
                {
                    yield return 1f;
                    waited += 1f;
                }
                float gap = (m.Position.AsVec2 - _world.MainAgent.Position.AsVec2).Length;
                Check(gap <= Couriers.ArriveMetres + 1f, $"he reaches the player in {waited:F0} s ({gap:F1} m off)");
                string prompt = InteractionHub.Instance?.Prompt(m);
                Check(prompt != null, $"the prompt on him: \"{prompt}\"");
                PopupCloser.Suspended = true;
                InteractionHub.Instance?.TryInteract(m);
                for (int i = 0; i < 12 && PopupCloser.Active == null; i++) yield return 0.5f;
                PopUpBaseVM vm = PopupCloser.Active;
                Check(vm != null, $"native's offer pop-up: \"{vm?.TitleText}\"");
                vm?.ExecuteAffirmativeAction();
                PopupCloser.Suspended = false;
                yield return 2f;
                Check(Clan.PlayerClan.Kingdom == k && Clan.PlayerClan.IsUnderMercenaryService, $"accepted where they stand: a mercenary of {k.Name} ({Clan.PlayerClan.Kingdom?.Name})");
            }
            NativeCalls.LeaveKingdom(Clan.PlayerClan);
            yield return 2f;

            // A vassal offer indoors: at the door after a while, "Later" brings him again, and hearing him says who to seek.
            Interiors.EnterResult entered = Interiors.Interiors.Enter(town.StringId, "tavern");
            for (int i = 0; i < 60 && !Interiors.Interiors.IsInside; i++) yield return 1f;
            Check(Interiors.Interiors.IsInside, $"indoors, {town.Name}'s tavern ({entered})");
            int calls0 = c.Calls;
            PopupCloser.Suspended = true;
            offers.CreateVassalOffer(k);
            for (int i = 0; i < 60 && c.Calls == calls0; i++) yield return 1f;
            PopUpBaseVM door = PopupCloser.Active;
            Check(c.Calls > calls0 && c.Sent == sent0 + 1 && door != null && c.LastCall.Contains("at the door"), $"at the door: \"{c.LastCall}\", pop-up \"{door?.TitleText}\"");
            int calls1 = c.Calls;
            door?.ExecuteNegativeAction();
            yield return 1f;
            Check(c.LaterCount == 1, $"\"Later\" sends him again ({c.LaterCount} waiting)");
            for (int i = 0; i < 60 && c.Calls == calls1; i++) yield return 1f;
            door = PopupCloser.Active;
            Check(c.Calls > calls1 && door != null, $"he comes again, after {Couriers.LaterSeconds:F0} s and the door's wait");
            door?.ExecuteAffirmativeAction();
            for (int i = 0; i < 12 && PopupCloser.Active == null; i++) yield return 0.5f;
            PopUpBaseVM seek = PopupCloser.Active;
            string ruler = k.Leader?.Name?.ToString() ?? "?";
            Check(seek != null && (seek as SingleQueryPopUpVM)?.PopUpLabel?.Contains(ruler) == true, $"hearing him names who to seek: \"{(seek as SingleQueryPopUpVM)?.PopUpLabel}\"");
            seek?.ExecuteAffirmativeAction();
            PopupCloser.Suspended = false;
            yield return 1f;
            if (Interiors.Interiors.IsInside) Interiors.Interiors.Exit();
            yield return 1f;
            foreach (float w in InTheOpenHere()) yield return w;

            // A vote in the open: native's notice gets a messenger; he opens the kingdom screen on it.
            ChangeKingdomAction.ApplyByJoinToKingdom(Clan.PlayerClan, k);
            yield return 2f;
            Check(Clan.PlayerClan.Kingdom == k && !Clan.PlayerClan.IsUnderMercenaryService, $"a vassal of {k.Name}");
            Clan sponsor = k.Clans.FirstOrDefault(x => x != Clan.PlayerClan && x != k.RulingClan && !x.IsEliminated) ?? k.RulingClan;
            List<PolicyObject> policies = PolicyObject.All.Where(p => !k.ActivePolicies.Contains(p)).Take(2).ToList();
            KingdomDecision vote = new KingdomPolicyDecision(sponsor, policies[0]);
            sent0 = c.Sent;
            k.AddDecision(vote, true);
            for (int i = 0; i < 40 && c.Sent == sent0; i++) yield return 0.5f;
            Check(c.Sent > sent0 && c.Active != null, $"a messenger comes with the vote ({(c.Active == null ? "none" : NoticeView.Title(c.Active.Item))}; panel {panel.Items.Count()} notices)");
            if (c.Active != null)
            {
                Agent m = c.Active.Agent;
                for (int i = 0; i < 90 && m.IsActive() && (m.Position.AsVec2 - _world.MainAgent.Position.AsVec2).Length > Couriers.ArriveMetres + 1f; i++) yield return 1f;
                InteractionHub.Instance?.TryInteract(m);
                for (int i = 0; i < 10 && !(gsm.ActiveState is KingdomState); i++) yield return 0.5f;
                Check(gsm.ActiveState is KingdomState, $"hearing him opens the kingdom screen on the vote ({gsm.ActiveState?.GetType().Name})");
                if (gsm.ActiveState is KingdomState) gsm.PopState();
                yield return 2f;
            }
            if (k.UnresolvedDecisions.Contains(vote)) k.RemoveDecision(vote);
            for (int i = 0; i < 40 && c.Active != null; i++) yield return 0.5f;

            // A vote while riding away: he keeps up out of sight, and calls out when he can't reach the player.
            KingdomDecision vote2 = new KingdomPolicyDecision(sponsor, policies[1]);
            sent0 = c.Sent;
            int ups0 = c.CatchUps;
            calls0 = c.Calls;
            PopupCloser.Suspended = true;
            k.AddDecision(vote2, true);
            for (int i = 0; i < 40 && c.Sent == sent0; i++) yield return 0.5f;
            Vec2 way = new Vec2(1f, 0f);
            Vec2 start = _world.MainAgent.Position.AsVec2;
            for (int i = 0; i < 70 && c.Calls == calls0; i++)
            {
                // (Ten metres a second, as a rider; turning back before the world's far edge.)
                Vec2 next = start + way * (10f * (i % 40));
                _world.MainAgent.TeleportToPosition(Ground(next));
                yield return 1f;
            }
            PopUpBaseVM called = PopupCloser.Active;
            Check(c.Calls > calls0 && called != null && c.LastCall.Contains("calls after you"), $"not reached in {Couriers.CatchSeconds:F0} s he calls out: \"{c.LastCall}\" (kept up {c.CatchUps - ups0} times)");
            called?.ExecuteNegativeAction();
            PopupCloser.Suspended = false;
            yield return 1f;
            Check(WorldRunning() && OpenWorldCampaignContext.Current != null && !OpenWorldCampaignContext.Current.TimeHeld, $"the world runs on (time held {OpenWorldCampaignContext.Current?.TimeHeld}, menu {MenuId})");
            if (k.UnresolvedDecisions.Contains(vote2)) k.RemoveDecision(vote2);
            NativeCalls.LeaveKingdom(Clan.PlayerClan);
            Couriers.IndoorsSeconds = indoors0;
            Couriers.CatchSeconds = catch0;
            Couriers.LaterSeconds = later0;
            WordSwitch("realm_tidings", false);
            GoHome();
        }

        // ---------------------------------------------------------------- 2. death and heirs

        /// <summary>A spouse for the main hero, who joins the clan: the one heir a new campaign's clan has.</summary>
        private Hero GiveHeir()
        {
            WordSwitch("death_fixes", true);   // (every death word; off in the shipping profile until they pass)
            Hero main = Hero.MainHero;
            var model = Campaign.Current.Models.MarriageModel;
            Hero spouse = main.Spouse != null && main.Spouse.IsAlive ? main.Spouse : Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h.IsFemale != main.IsFemale && h.Spouse == null && !h.IsPrisoner &&
                h.Age >= 18f && h.Age < 45f && h.Clan != null && h.Clan != Clan.PlayerClan && h.Clan.Leader != h && h.PartyBelongedTo == null && model.IsCoupleSuitableForMarriage(main, h));
            if (spouse != null && main.Spouse != spouse) MarriageAction.Apply(main, spouse, false);
            return spouse;
        }

        /// <summary>From the death to the list: its scene shown and closed as a click would, the list up, the world still. The step the freeze came from: the player stands in a
        /// town's area throughout, and must not be walked into it again.</summary>
        private IEnumerable<float> ToTheList(string tag, Hero dying, int deaths0)
        {
            OpenWorldCampaignContext ctx = OpenWorldCampaignContext.Current;
            ConversationManager cm = Campaign.Current.ConversationManager;
            bool scene = false, talk = false;
            for (int i = 0; i < 90 && !(PopupCloser.Active is MultiSelectionQueryPopUpVM); i++)
            {
                if (MBInformationManager.GetIsAnySceneNotificationActive() == true)
                {
                    scene = true;
                    Record($"  [{tag}] the scene over the world: \"{MBInformationManager.GetActiveSceneNotificationData()?.TitleText}\"");
                    yield return 3f;
                    MBInformationManager.HideSceneNotification();
                }
                else if (cm.IsConversationInProgress)
                {
                    talk = true;
                    if (cm.CurOptions != null && cm.CurOptions.Count > 0) cm.DoOption(0);
                    else cm.ContinueConversation();
                }
                yield return 0.7f;
            }
            Check(DeathHandover.Deaths > deaths0, $"[{tag}] the hero's death ran: {DeathHandover.LastDeath} ({DeathHandover.Deaths - deaths0}; scene {scene}, talk {talk})");
            Check(FamilyPopups.HeirPending && PopupCloser.Active is MultiSelectionQueryPopUpVM, $"[{tag}] the heir's list is up ({PopupCloser.Active?.TitleText}), pending {FamilyPopups.HeirPending}");
            Check(ctx != null && ctx.TimeHeld, $"[{tag}] campaign time held while it's up");
            double h0 = CampaignTime.Now.ToHours;
            yield return 4f;
            SettlementPresence presence = SettlementPresence.Instance;
            Check(presence.Inside == null && PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null,
                $"[{tag}] the dying hero isn't walked in again: in {presence.Inside?.Name?.ToString() ?? "nothing"}, encounter {(PlayerEncounter.Current != null ? "OPEN" : "none")}, menu {MenuId}");
            Check(Math.Abs(CampaignTime.Now.ToHours - h0) < 0.001, $"[{tag}] the date stands: {h0:F3} -> {CampaignTime.Now.ToHours:F3} h");
            Check(SaveService.Blocker() != null, $"[{tag}] no save of a dying hero's world: {SaveService.Blocker()}");
        }

        /// <summary>The list answered as clicks do: the heir, "are you sure", yes; then all the ways the campaign could be left stuck.</summary>
        private IEnumerable<float> PickHeirAndGoOn(string tag, Hero heir, Hero dying)
        {
            OpenWorldCampaignContext ctx = OpenWorldCampaignContext.Current;
            var list = PopupCloser.Active as MultiSelectionQueryPopUpVM;
            var line = list?.InquiryElements.FirstOrDefault(e => e.InquiryElement.Identifier == heir);
            Check(line != null, $"[{tag}] {heir?.Name} on the list: {string.Join(", ", list?.InquiryElements.Select(e => e.Text) ?? new string[0])}");
            if (line == null) yield break;
            line.IsSelected = true;
            yield return 0.5f;
            list.ExecuteAffirmativeAction();
            for (int i = 0; i < 10 && !(PopupCloser.Active is SingleQueryPopUpVM); i++) yield return 0.5f;
            Check(PopupCloser.Active is SingleQueryPopUpVM, $"[{tag}] native's \"are you sure\": \"{(PopupCloser.Active as SingleQueryPopUpVM)?.PopUpLabel}\"");
            PopupCloser.Active?.ExecuteAffirmativeAction();
            PopupCloser.Suspended = false;
            for (int i = 0; i < 20 && _world.MainAgent?.Character != heir.CharacterObject; i++) yield return 0.5f;
            Check(Hero.MainHero == heir && dying.IsDead, $"[{tag}] {heir.Name} plays on, {dying.Name} is dead (main {Hero.MainHero?.Name}, {dying.HeroState})");
            Check(MobileParty.MainParty?.LeaderHero == heir && MobileParty.MainParty.IsActive, $"[{tag}] the main party is the heir's: {MobileParty.MainParty?.Name}, leader {MobileParty.MainParty?.LeaderHero?.Name}, active {MobileParty.MainParty?.IsActive}");
            Check(_world.MainAgent != null && _world.MainAgent.IsActive() && _world.MainAgent.Character == heir.CharacterObject && _world.MainAgent.IsPlayerControlled, $"[{tag}] the player's agent is the heir's ({_world.MainAgent?.Name})");
            Check(!FamilyPopups.HeirPending && !Interiors.Interiors.IsInside, $"[{tag}] nothing pending, not left in an interior");
            yield return 3f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(menu == null || SettlementPresence.IsHiddenVisitMenu(menu), $"[{tag}] no menu held over the world: {MenuId}");
            Check(ctx != null && !ctx.TimeHeld, $"[{tag}] campaign time runs ({(ctx != null ? ctx.TimeHeld.ToString() : "no context")})");
            double h0 = CampaignTime.Now.ToHours;
            int hourly0 = CampaignHeartbeat.HourlyBeats;
            foreach (float w in WaitDays(0.3, 60.0)) yield return w;
            Check(CampaignTime.Now.ToHours > h0 + 1.0 && CampaignHeartbeat.HourlyBeats > hourly0, $"[{tag}] the campaign goes on: {h0:F1} -> {CampaignTime.Now.ToHours:F1} h, {CampaignHeartbeat.HourlyBeats - hourly0} hourly ticks; {CampaignHeartbeat.Report}");
            string no = SaveService.Blocker();
            Check(no == null, $"[{tag}] a save may be made again: {no ?? "yes"}");
            if (no == null)
            {
                string name = $"cwe_test_auto_heir{SaveService.TestAutoSaves.Count + 1}_{System.Diagnostics.Process.GetCurrentProcess().Id}";
                SaveService.TestAutoSaves.Add(name);
                SaveService.SaveAs(name);
                for (int i = 0; i < 30 && SaveService.IsSaving; i++) yield return 0.5f;
                Check(MBSaveLoad.IsSaveGameFileExists(name), $"[{tag}] saved with the heir as main hero ({name})");
            }
            Check(WorldRunning(), $"[{tag}] the world runs on");
        }

        private IEnumerable<float> DeathHeirTest()
        {
            Hero dying = Hero.MainHero;
            Hero heir = GiveHeir();
            Check(heir != null && Clan.PlayerClan.GetHeirApparents().ContainsKey(heir), $"an heir: {heir?.Name}, spouse of {dying.Name} ({Clan.PlayerClan.GetHeirApparents().Count} on the clan's list)");
            if (heir == null) yield break;
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(Clan.PlayerClan));
            foreach (float w in ProofEnter(town)) yield return w;
            Check(SettlementPresence.Instance.Inside == town, $"in {town.Name}");
            // The illness's last day (native's own count, AgingCampaignBehavior.DailyTickHero); the day's tick does the rest.
            Campaign.Current.MainHeroIllDays = 3;
            dying.HitPoints = 1;
            int deaths0 = DeathHandover.Deaths;
            PopupCloser.Suspended = true;
            // (Held down: a party's healing would otherwise have them on their feet again before the day's tick.)
            foreach (float w in WaitDays(4.0, 150.0, () => { if (dying.IsAlive) dying.HitPoints = 1; return DeathHandover.Deaths > deaths0; })) yield return w;
            foreach (float w in ToTheList("old age", dying, deaths0)) yield return w;
            Check(DeathHandover.LastDeath == nameof(KillCharacterAction.KillCharacterActionDetail.DiedOfOldAge), $"[old age] of old age: {DeathHandover.LastDeath}");
            foreach (float w in PickHeirAndGoOn("old age", heir, dying)) yield return w;
            PopupCloser.Suspended = false;
        }

        private IEnumerable<float> DeathJudgedTest()
        {
            Hero dying = Hero.MainHero;
            Hero heir = GiveHeir();
            Check(heir != null && Clan.PlayerClan.GetHeirApparents().ContainsKey(heir), $"an heir: {heir?.Name}");
            if (heir == null) yield break;
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(Clan.PlayerClan));
            foreach (float w in ProofEnter(town)) yield return w;
            Check(SettlementPresence.Instance.Inside == town, $"in {town.Name}");
            IFaction realm = town.MapFaction;
            // Native's judgement (Society/Law opens it the same way after an arrest): a severe rating and no coin to pay with.
            ChangeCrimeRatingAction.Apply(realm, 75f - realm.MainHeroCrimeRating);
            if (dying.Gold > 0) GiveGoldAction.ApplyBetweenCharacters(dying, null, dying.Gold);
            GameMenu.SwitchToMenu("town_inside_criminal");
            yield return 2f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(MenuId == "town_inside_criminal", $"native's judgement over the world: {MenuId}");
            int deaths0 = DeathHandover.Deaths;
            PopupCloser.Suspended = true;
            bool ran = NativeMenuOption.Run(menu, "criminal_inside_menu_give_your_life", out string why);
            Check(ran, $"\"You will be executed\": {why ?? "taken"}");
            foreach (float w in ToTheList("judged", dying, deaths0)) yield return w;
            foreach (float w in PickHeirAndGoOn("judged", heir, dying)) yield return w;
            PopupCloser.Suspended = false;
            ChangeCrimeRatingAction.Apply(realm, -realm.MainHeroCrimeRating);
        }

        private IEnumerable<float> DeathCaptorTest()
        {
            Hero dying = Hero.MainHero;
            Hero heir = GiveHeir();
            Check(heir != null && Clan.PlayerClan.GetHeirApparents().ContainsKey(heir), $"an heir: {heir?.Name}");
            if (heir == null) yield break;
            foreach (float w in InTheOpenHere()) yield return w;
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            MobileParty captor = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.MapEvent == null && p.CurrentSettlement == null && !p.IsCurrentlyAtSea &&
                    p.MapFaction != dying.MapFaction && p.LeaderHero.Clan != Clan.PlayerClan).OrderBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            Check(captor != null, $"a lord to be taken by: {captor?.Name}");
            if (captor == null) yield break;
            if (!captor.MapFaction.IsAtWarWith(dying.MapFaction)) DeclareWarAction.ApplyByDefault(dying.MapFaction, captor.MapFaction);
            yield return 1f;
            // His sentence (ExecutionCampaignBehavior rolls it on capture, by the player's relation and traits): set; the line, the blow and all after it are native's.
            var executions = Campaign.Current.GetCampaignBehavior<ExecutionCampaignBehavior>();
            int deaths0 = DeathHandover.Deaths, freed0 = DeathHandover.ScenesFreed;
            PopupCloser.Suspended = true;
            TakePrisonerAction.Apply(captor.Party, dying);
            AccessTools.Field(typeof(ExecutionCampaignBehavior), "_isMainHeroExecuted").SetValue(executions, true);
            for (int i = 0; i < 30 && !Campaign.Current.ConversationManager.IsConversationInProgress && DeathHandover.Deaths == deaths0; i++)
            {
                // (The menu may be up already: his talk comes when one opens, as native's OnGameMenuOpened has it.)
                if (i == 4 && Campaign.Current.CurrentMenuContext != null) GameMenu.SwitchToMenu(MenuId);
                yield return 0.5f;
            }
            Check(Campaign.Current.ConversationManager.IsConversationInProgress, $"the captor's talk in the world (with {OpenWorldConversations.Instance?.LastPartner}, menu {MenuId})");
            foreach (float w in ToTheList("captor", dying, deaths0)) yield return w;
            Check(DeathHandover.LastDeath == nameof(KillCharacterAction.KillCharacterActionDetail.Executed), $"[captor] executed: {DeathHandover.LastDeath}");
            Check(DeathHandover.ScenesFreed > freed0, $"[captor] the execution's scene isn't left at the head of the queue ({DeathHandover.ScenesFreed - freed0} freed)");
            Check(!PlayerCaptivity.IsCaptive, "[captor] captivity over");
            foreach (float w in PickHeirAndGoOn("captor", heir, dying)) yield return w;
            PopupCloser.Suspended = false;
        }

        /// <summary>No heir: native's pop-up over the world, then its game over screen. Last on its line: the world ends here.</summary>
        private IEnumerable<float> DeathGameOverTest()
        {
            WordSwitch("death_fixes", true);
            OpenWorldCampaignContext ctx = OpenWorldCampaignContext.Current;
            Check(Clan.PlayerClan.GetHeirApparents().Count == 0, $"no heir ({Clan.PlayerClan.GetHeirApparents().Count} on the list; a new campaign's clan has none)");
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(Clan.PlayerClan));
            foreach (float w in ProofEnter(town)) yield return w;
            PopupCloser.Suspended = true;
            KillCharacterAction.ApplyByMurder(Hero.MainHero);
            for (int i = 0; i < 40 && (PopupCloser.Active == null || MBInformationManager.GetIsAnySceneNotificationActive() == true); i++)
            {
                if (MBInformationManager.GetIsAnySceneNotificationActive() == true) MBInformationManager.HideSceneNotification();
                yield return 0.5f;
            }
            PopUpBaseVM vm = PopupCloser.Active;
            Check(DeathHandover.GameOver && vm != null, $"native's \"Clan Destroyed\": \"{vm?.TitleText}\", game over {DeathHandover.GameOver}");
            Check(ctx != null && ctx.TimeHeld, "campaign time held under it");
            yield return 4f;
            SettlementPresence presence = SettlementPresence.Instance;
            Check(presence.Inside == null && PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null, $"nothing walked into under it: in {presence.Inside?.Name?.ToString() ?? "nothing"}, menu {MenuId}");
            Check(SaveService.Blocker() != null, $"no save of the end: {SaveService.Blocker()}");
            GameStateManager gsm = Game.Current.GameStateManager;
            vm?.ExecuteAffirmativeAction();
            PopupCloser.Suspended = false;
            for (int i = 0; i < 40 && !(gsm.ActiveState is GameOverState); i++) yield return 0.5f;
            Check(gsm.ActiveState is GameOverState, $"native's game over screen: {gsm.ActiveState?.GetType().Name}");
            Check(OpenWorldCampaignContext.Current == null, $"the world has gone with it ({(OpenWorldCampaignContext.Current != null ? "STILL UP" : "gone")}; {GameplayPatches_Blocked()} EndMission calls kept off)");
        }

        private static int GameplayPatches_Blocked() => Patches.GameplayPatches.BlockedEndMissions;

        // ---------------------------------------------------------------- 3. workshops

        private IEnumerable<float> WorkersTest()
        {
            WordSwitch("workshop_workers", true);
            WorkshopWorkers workers = WorkshopWorkers.Instance;
            Check(workers != null, $"the workers' system ({(workers != null ? "there" : "MISSING")})");
            if (workers == null) yield break;
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(Clan.PlayerClan) && s.Town.Workshops.Any(w => w?.WorkshopType != null && !w.WorkshopType.IsHidden && w.Owner != Hero.MainHero));
            Workshop shop = town?.Town.Workshops.First(w => w?.WorkshopType != null && !w.WorkshopType.IsHidden && w.Owner != Hero.MainHero);
            Check(shop != null, $"a workshop to own: {shop?.Name} of {town?.Name}, {shop?.WorkshopType?.Name}");
            if (shop == null) yield break;
            Hero owner0 = shop.Owner;
            WorkshopType type0 = shop.WorkshopType;
            // (By day: they work by day, and the foreman is placed as the town's people are, on walking in by day.)
            if (!CampaignTime.Now.IsDayTime) foreach (float w in WaitDays(1.0, 60.0, () => CampaignTime.Now.IsDayTime)) yield return w;
            Check(CampaignTime.Now.IsDayTime, $"by day ({CampaignTime.Now})");
            Hero.MainHero.ChangeHeroGold(100000);
            ChangeOwnerOfWorkshopAction.ApplyByPlayerBuying(shop);
            yield return 1f;
            Check(shop.Owner == Hero.MainHero, $"{shop.Name} is the player's");
            foreach (float w in ProofEnter(town)) yield return w;
            Check(SettlementPresence.Instance.Inside == town, $"in {town.Name}");
            // (They come out of sight only; whether the test's camera happens to face the quarter isn't what's proved. Eyes: the checklist.)
            Party.PartyPresence.TestIgnoreView = true;
            for (int i = 0; i < 60 && workers.CrewOf(shop).Count() < WorkshopWorkers.Hands + 1; i++) yield return 1f;
            Party.PartyPresence.TestIgnoreView = false;
            List<Agent> crew = workers.CrewOf(shop).ToList();
            Check(crew.Count >= WorkshopWorkers.Hands + 1, $"its people are out: {crew.Count} at the quarter ({workers.LastReport})");
            Check(workers.QuarterOf(shop, out Vec3 at, out float radius), $"its quarter in the world data: ({at.x:F0},{at.y:F0}), {radius:F0} m");
            float far = crew.Count > 0 ? crew.Max(a => (a.Position.AsVec2 - at.AsVec2).Length) : -1f;
            Check(crew.Count > 0 && far <= radius + 6f, $"they stand at its place, none over {far:F0} m from its middle ({radius:F0} m quarter)");
            for (int i = 0; i < 90 && workers.ForemanOf(shop) == null; i++) yield return 1f;
            Agent foreman = workers.ForemanOf(shop);
            Check(foreman != null, $"the foreman, the tag {shop.Tag} on him: {foreman?.Name}");
            for (int i = 0; i < 90 && foreman != null && workers.ForemenAtPost == 0; i++) yield return 1f;
            Check(workers.ForemenAtPost > 0, $"he is at his post ({(foreman == null ? "-" : (foreman.Position.AsVec2 - at.AsVec2).Length.ToString("F0"))} m from its middle)");
            if (foreman != null)
            {
                bool talking = OpenWorldConversations.Instance != null && OpenWorldConversations.Instance.StartTalk(foreman);
                yield return 2f;
                ConversationManager cm = Campaign.Current.ConversationManager;
                Check(talking && cm.IsConversationInProgress, $"talking to him");
                cm.ContinueConversation();
                yield return 1f;
                Check(cm.CurOptions != null && cm.CurOptions.Count > 0, $"native's owner talk: {string.Join(" | ", cm.CurOptions?.Select(o => o.Id) ?? new string[0])}");
                if (cm.IsConversationInProgress) cm.EndConversation();
                yield return 1f;
            }
            ChangeOwnerOfWorkshopAction.ApplyByPlayerSelling(shop, owner0, type0);
            for (int i = 0; i < 20 && workers.CrewOf(shop).Any(); i++) yield return 1f;
            Check(!workers.CrewOf(shop).Any(), $"sold, they go ({workers.LeavingNow} walking off)");
            WordSwitch("workshop_workers", false);
            foreach (float w in ProofLeave()) yield return w;
            GoHome();
        }

        // ---------------------------------------------------------------- 4. in an army

        private IEnumerable<float> ArmyVisitTest()
        {
            WordSwitch("army_visits", true);
            SettlementPresence presence = SettlementPresence.Instance;
            OpenWorldCampaignContext ctx = OpenWorldCampaignContext.Current;
            GoHome();
            yield return 2f;
            MobileParty mp = MobileParty.MainParty;
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && s.MapFaction is Kingdom);
            Kingdom k = (Kingdom)town.MapFaction;
            if (Clan.PlayerClan.Kingdom != k)
            {
                if (Clan.PlayerClan.Kingdom != null) { NativeCalls.LeaveKingdom(Clan.PlayerClan); yield return 1f; }
                ChangeKingdomAction.ApplyByJoinToKingdom(Clan.PlayerClan, k);
                yield return 1f;
            }
            Settlement other = NearestSettlement(s => s.IsTown && s != town && !s.IsUnderSiege && s.MapFaction == k) ?? NearestSettlement(s => s.IsCastle && s.MapFaction == k && !s.IsUnderSiege);
            Vec2 here = mp.Position.ToVec2();
            MobileParty lord = MobileParty.AllLordParties.Where(p => p.IsActive && p.MapFaction == k && p.LeaderHero != null && p.Army == null && p.MapEvent == null && !p.IsCurrentlyAtSea && p.LeaderHero.Clan != Clan.PlayerClan)
                .OrderBy(p => p.CurrentSettlement != null).ThenBy(p => (p.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
            Army army = lord == null ? null : NativeCalls.CreateArmyFor(lord.LeaderHero);
            Check(army != null, $"a lord's army to march with: {lord?.Name}");
            if (army == null) yield break;
            lord.Ai.SetDoNotMakeNewDecisions(true);
            if (lord.CurrentSettlement != null) LeaveSettlementAction.ApplyForParty(lord);
            lord.Position = new CampaignVec2(here + new Vec2(0.03f, 0.03f), true);
            mp.Army = army;   // (joining by talk is play:followarmy's)
            for (int i = 0; i < 20 && mp.AttachedTo == null; i++) yield return 1f;
            Check(mp.AttachedTo == lord, $"the main party is attached to {mp.AttachedTo?.Name}");

            // A walk into a town the army isn't in: told, not let in.
            int told0 = ArmyVisits.Told;
            if (other != null && presence.GateOf(other, out Vec2 otherCentre, out _))
            {
                // (A short step: the leash counts out there.)
                _world.MainAgent.TeleportToPosition(Ground(otherCentre));
                for (int i = 0; i < 12 && ArmyVisits.Told == told0; i++) yield return 0.5f;
                Check(presence.Inside == null && ArmyVisits.Told > told0 && mp.Army == army, $"{other.Name}, the army on the march: not entered, told once (in {presence.Inside?.Name?.ToString() ?? "nothing"}; {ArmyVisits.LastRefusal})");
                GoHome();
                yield return 2f;
            }

            // The army halts in a town: the member walks in, by the army's own menu.
            lord.Position = town.GatePosition;
            mp.Position = town.GatePosition;
            yield return 1f;
            EnterSettlementAction.ApplyForParty(lord, town);
            for (int i = 0; i < 20 && MenuId != "army_wait_at_settlement"; i++) yield return 0.5f;
            Check(lord.CurrentSettlement == town && MenuId == "army_wait_at_settlement" && SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext),
                $"the army halts in {town.Name}: army's menu {MenuId}, unseen; the main party in {mp.CurrentSettlement?.Name?.ToString() ?? "nothing"}");
            int entered0 = ArmyVisits.Entered;
            foreach (float w in WalkInto(town)) yield return w;
            Check(presence.Inside == town && ArmyVisits.Entered > entered0, $"walked in by itself: in {presence.Inside?.Name?.ToString() ?? "nothing"} ({ArmyVisits.LastRefusal})");
            Check(MenuId == NativeMenuAction.VisitMenu(town) && SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext), $"the town's menu, unseen: {MenuId}");
            Check(Settlement.CurrentSettlement == town && mp.Army == army, $"native's context: {Settlement.CurrentSettlement?.Name}, still in the army");
            Check(ctx != null && !ctx.TimeHeld, $"time runs in the streets (held {ctx?.TimeHeld})");
            double h0 = CampaignTime.Now.ToHours;
            yield return 5f;
            Check(CampaignTime.Now.ToHours > h0, $"the date moves: {h0:F3} -> {CampaignTime.Now.ToHours:F3} h");

            // Out: "Return to Army", not Leave.
            int returned0 = ArmyVisits.Returned;
            foreach (float w in WalkOutOf(town)) yield return w;
            Check(presence.Inside == null && ArmyVisits.Returned > returned0, $"walked out: Return to Army ran ({ArmyVisits.Returned - returned0}), in {presence.Inside?.Name?.ToString() ?? "nothing"}");
            Check(mp.Army == army && mp.AttachedTo == lord && MenuId == "army_wait_at_settlement" && SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext), $"with the army again: attached {mp.AttachedTo?.Name}, menu {MenuId}, unseen");
            Check(ctx != null && !ctx.TimeHeld, $"time runs (held {ctx?.TimeHeld})");

            // In again, and the army marches on: the visit ends with it.
            foreach (float w in WalkInto(town)) yield return w;
            Check(presence.Inside == town, $"in {town.Name} again");
            LeaveSettlementAction.ApplyForParty(lord);
            for (int i = 0; i < 20 && presence.Inside != null; i++) yield return 0.5f;
            Check(presence.Inside == null && mp.Army == army, $"the army marches on: the visit over, still in it ({presence.Inside?.Name?.ToString() ?? "nothing"}, encounter {(PlayerEncounter.Current != null ? "OPEN" : "none")}, menu {MenuId})");
            yield return 2f;
            MenuContext left = Campaign.Current.CurrentMenuContext;
            Check(left == null || SettlementPresence.IsHiddenVisitMenu(left), $"no menu held over the world: {MenuId}");

            // The player leads an army: as anyone, the army's parties in and out with them.
            mp.Army = null;
            yield return 1f;
            NativeCalls.DisbandArmy(army);
            yield return 1f;
            GoHome();
            yield return 2f;
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, 1000f);
            Army mine = NativeCalls.CreateArmyFor(Hero.MainHero);
            Check(mine != null && mp.Army == mine && mine.LeaderParty == mp, $"the player's army: {mine?.Name}");
            if (mine != null)
            {
                lord.Army = mine;
                lord.Position = mp.Position;
                for (int i = 0; i < 20 && lord.AttachedTo != mp; i++) yield return 1f;
                foreach (float w in WalkInto(town)) yield return w;
                Check(presence.Inside == town && lord.CurrentSettlement == town, $"leading it: walked into {town.Name} by itself, its party with them ({lord.CurrentSettlement?.Name?.ToString() ?? "outside"}; attached {lord.AttachedTo?.Name})");
                foreach (float w in WalkOutOf(town)) yield return w;
                Check(presence.Inside == null && mp.CurrentSettlement == null, $"and out by itself (in {mp.CurrentSettlement?.Name?.ToString() ?? "nothing"}, encounter {(PlayerEncounter.Current != null ? "OPEN" : "none")})");
                NativeCalls.DisbandArmy(mine);
            }
            lord.Ai.SetDoNotMakeNewDecisions(false);
            WordSwitch("army_visits", false);
            yield return 2f;
            GoHome();
        }

        // ---------------------------------------------------------------- 5. retirement

        private IEnumerable<float> ToTheHermit(RetirementPlace place)
        {
            Settlement retreat = Settlement.Find(RetirementPlace.RetreatId);
            Check(retreat != null, $"The Retreat in this campaign: {retreat?.Name}");
            if (retreat == null) yield break;
            Vec2 spot = LivingWorld.MapToScene(retreat.Position.ToVec2());
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
            _world.MainAgent.TeleportToPosition(Ground(spot + new Vec2(120f, 0f)));
            Party.PartyPresence.TestIgnoreView = true;
            for (int i = 0; i < 60 && (place.Hermit == null || !place.Hermit.IsActive()); i++) yield return 1f;
            Party.PartyPresence.TestIgnoreView = false;
            Check(place.Hermit != null && place.Hermit.IsActive(), $"the hermit where the map puts it: {place.Hermit?.Name}, {(place.Hermit == null ? "-" : (place.Hermit.Position.AsVec2 - spot).Length.ToString("F0"))} m from the map's spot");
            if (place.Hermit == null) yield break;
            _world.MainAgent.TeleportToPosition(place.Hermit.Position + new Vec3(2f, 0f, 0.2f));
            yield return 2f;
            string prompt = InteractionHub.Instance?.Prompt(place.Hermit);
            Check(prompt != null, $"the prompt on him: \"{prompt}\"");
            bool talking = InteractionHub.Instance?.TryInteract(place.Hermit) == true;
            yield return 1.5f;
            Check(talking && Campaign.Current.ConversationManager.IsConversationInProgress, "native's talk with him");
        }

        /// <summary>Through the hermit's talk by line ids; the last word's pop-up left up. The name of the choice at the last step: a hero's or the end's.</summary>
        private IEnumerable<float> TalkThrough(Func<ConversationSentenceOption, bool> last)
        {
            ConversationManager cm = Campaign.Current.ConversationManager;
            string[] way = { "player_answer_hermit_start_1", "player_accept_or_decline_2" };
            for (int step = 0; step < 30 && cm.IsConversationInProgress && !InformationManager.IsAnyInquiryActive(); step++)
            {
                List<ConversationSentenceOption> options = cm.CurOptions ?? new List<ConversationSentenceOption>();
                if (options.Count == 0)
                {
                    cm.ContinueConversation();
                    yield return 0.7f;
                    continue;
                }
                int pick = options.FindIndex(o => way.Contains(o.Id));
                if (pick < 0) pick = options.FindIndex(o => last(o));
                Record($"  [hermit] {string.Join(" | ", options.Select(o => $"{o.Id}: {o.Text}"))} -> {(pick >= 0 ? options[pick].Id : "NONE")}");
                if (pick < 0) { Fail("  FAIL [hermit] no line to take"); cm.EndConversation(); yield break; }
                cm.DoOption(pick);
                yield return 0.7f;
            }
        }

        private IEnumerable<float> RetireTest()
        {
            WordSwitch("retirement_place", true);
            RetirementPlace place = RetirementPlace.Instance;
            Check(place != null, "the Retreat's system");
            if (place == null) yield break;
            Hero old = Hero.MainHero;
            Hero heir = GiveHeir();
            Check(heir != null && Clan.PlayerClan.GetHeirApparents().ContainsKey(heir), $"an heir: {heir?.Name}");
            if (heir == null) yield break;
            int blocked0 = Patches.GameplayPatches.BlockedEndMissions, decided0 = RetirementPlace.Decided;
            PopupCloser.Suspended = true;
            foreach (float w in ToTheHermit(place)) yield return w;
            foreach (float w in TalkThrough(o => o.Text?.ToString().Contains(heir.FirstName?.ToString() ?? heir.Name.ToString()) == true)) yield return w;
            for (int i = 0; i < 10 && PopupCloser.Active == null; i++) yield return 0.5f;
            PopUpBaseVM vm = PopupCloser.Active;
            Check(vm != null, $"native's \"will retire\": \"{(vm as SingleQueryPopUpVM)?.PopUpLabel}\"");
            vm?.ExecuteAffirmativeAction();
            PopupCloser.Suspended = false;
            for (int i = 0; i < 20 && Campaign.Current.ConversationManager.IsConversationInProgress; i++) { Campaign.Current.ConversationManager.ContinueConversation(); yield return 0.7f; }
            for (int i = 0; i < 20 && _world.MainAgent?.Character != heir.CharacterObject; i++) yield return 0.5f;
            Check(RetirementPlace.Decided > decided0, $"the hermit's yes taken in the world: {RetirementPlace.LastDecision}");
            Check(Patches.GameplayPatches.BlockedEndMissions == blocked0, $"his EndMission never reached ({Patches.GameplayPatches.BlockedEndMissions - blocked0} blocked)");
            Check(Hero.MainHero == heir && old.IsDisabled, $"{heir.Name} plays on, {old.Name} retired ({old.HeroState}; main {Hero.MainHero?.Name})");
            Check(_world.MainAgent != null && _world.MainAgent.IsActive() && _world.MainAgent.Character == heir.CharacterObject, $"the player's agent is the heir's ({_world.MainAgent?.Name})");
            yield return 3f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(menu == null || SettlementPresence.IsHiddenVisitMenu(menu), $"no menu held over the world: {MenuId}");
            double h0 = CampaignTime.Now.ToHours;
            yield return 5f;
            Check(OpenWorldCampaignContext.Current != null && !OpenWorldCampaignContext.Current.TimeHeld && CampaignTime.Now.ToHours > h0 && WorldRunning(), $"the campaign goes on: {h0:F3} -> {CampaignTime.Now.ToHours:F3} h");
            WordSwitch("retirement_place", false);
            GoHome();
        }

        /// <summary>Nobody named: the end of the game. Last on its line: the world ends here.</summary>
        private IEnumerable<float> RetireEndTest()
        {
            WordSwitch("retirement_place", true);
            RetirementPlace place = RetirementPlace.Instance;
            Check(place != null, "the Retreat's system");
            if (place == null) yield break;
            PopupCloser.Suspended = true;
            foreach (float w in ToTheHermit(place)) yield return w;
            foreach (float w in TalkThrough(o => o.Id == "hermit_player_select_heir_2")) yield return w;
            for (int i = 0; i < 10 && PopupCloser.Active == null; i++) yield return 0.5f;
            PopUpBaseVM vm = PopupCloser.Active;
            Check(vm != null, $"native's \"your game will end\": \"{(vm as SingleQueryPopUpVM)?.PopUpLabel}\"");
            vm?.ExecuteAffirmativeAction();
            PopupCloser.Suspended = false;
            GameStateManager gsm = Game.Current.GameStateManager;
            for (int i = 0; i < 40 && !(gsm.ActiveState is GameOverState); i++)
            {
                if (Campaign.Current.ConversationManager.IsConversationInProgress) Campaign.Current.ConversationManager.ContinueConversation();
                yield return 0.7f;
            }
            Check(gsm.ActiveState is GameOverState, $"native's game over screen: {gsm.ActiveState?.GetType().Name}");
            Check(OpenWorldCampaignContext.Current == null, "the world has gone with it");
        }

        // ---------------------------------------------------------------- 6. tracks

        private IEnumerable<float> TracksTest()
        {
            WordSwitch("party_tracks", true);
            PartyTracks tracks = PartyTracks.Instance;
            var behaviour = Campaign.Current.GetCampaignBehavior<IMapTracksCampaignBehavior>() as MapTracksCampaignBehavior;
            Check(tracks != null && behaviour != null, "the tracks' systems");
            if (tracks == null || behaviour == null) yield break;
            foreach (float w in InTheOpenHere()) yield return w;
            Agent me = _world.MainAgent;
            Hero scout = MobileParty.MainParty.EffectiveScout;
            Check(scout != null, $"the party's scout: {scout?.Name}");
            int skill0 = scout.GetSkillValue(DefaultSkills.Scouting);
            scout.SetSkillValue(DefaultSkills.Scouting, 0);
            Vec2 ground = me.Position.AsVec2 + new Vec2(45f, 10f);
            Vec2 dir = new Vec2(0.6f, 0.8f);
            MobileParty who = MobileParty.AllLordParties.Where(p => p.IsActive && p.LeaderHero != null && p.MemberRoster.TotalManCount >= 10).OrderByDescending(p => p.MemberRoster.TotalManCount).First();
            Track Lay()
            {
                behaviour.AddTrack(who, new CampaignVec2(LivingWorld.SceneToMap(ground), true), dir);
                Track t = AccessTools.Field(typeof(MapTracksCampaignBehavior), "_allTracks").GetValue(behaviour) is List<Track> all ? all.LastOrDefault() : null;
                if (t != null)
                {
                    // (Large and fresh, so day or night the native roll passes at this skill.)
                    t.NumberOfAllMembers = 200;
                    t.NumberOfMenWithHorse = 150;
                    t.Life = 24f;
                }
                return t;
            }

            // No Scouting: native detects nothing, and nothing lies on the ground.
            Track unseen = Lay();
            Check(unseen != null, $"a track laid by {who.Name}, native's AddTrack, 45 m off");
            if (unseen == null) yield break;
            double wall = 45.0;
            DateTime until = DateTime.Now.AddSeconds(wall);
            while (DateTime.Now < until) yield return 2f;
            Check(!unseen.IsDetected && tracks.MarksShown == 0, $"with no Scouting: not detected ({unseen.IsDetected}), {tracks.MarksShown} marks");

            // With it: native's own quarter-hour detection, and the mark follows.
            scout.SetSkillValue(DefaultSkills.Scouting, 150);
            for (int i = 0; i < 120 && !unseen.IsDetected; i++) yield return 1f;
            Check(unseen.IsDetected, $"native detects it by itself at Scouting 150 ({CampaignTime.Now})");
            for (int i = 0; i < 20 && tracks.MarksShown == 0; i++) yield return 0.5f;
            bool marked = tracks.MarkOf(unseen, out Vec2 at, out TaleWorlds.Engine.GameEntity entity);
            Check(marked && entity != null && (at - ground).Length < 3f, $"the mark on the ground where it lies: ({at.x:F0},{at.y:F0}), {(marked ? (at - ground).Length : -1f):F1} m off the track");
            if (marked && entity != null)
            {
                Vec3 f = entity.GetGlobalFrame().rotation.f;
                Check(new Vec2(f.x, f.y).Normalized().DotProduct(Vec2.FromRotation(unseen.Direction)) > 0.95f, $"along the way the party went ({f.x:F1},{f.y:F1})");
            }
            int notices0 = tracks.Notices, reads0 = tracks.Reads;
            Check(tracks.Reads == reads0 && tracks.Notices == notices0, "not read from afar");
            foreach (float w in MountTrace.Dismount(me, Record)) yield return w;
            me.TeleportToPosition(Ground(ground + new Vec2(2f, 0f)));
            for (int i = 0; i < 20 && tracks.Reads == reads0; i++) yield return 0.5f;
            Check(tracks.Notices > notices0, $"noticed coming near ({tracks.Notices - notices0})");
            Check(tracks.Reads > reads0 && !string.IsNullOrEmpty(tracks.LastRead), $"read standing over them: {tracks.LastRead}");
            // Gone when native lets them go.
            unseen.Life = 0f;
            for (int i = 0; i < 20 && tracks.MarksShown > 0; i++) yield return 0.5f;
            Check(tracks.MarksShown == 0, $"gone when the track has expired ({tracks.MarksShown})");
            scout.SetSkillValue(DefaultSkills.Scouting, skill0);
            WordSwitch("party_tracks", false);
            GoHome();
        }

        // ---------------------------------------------------------------- 7. campaign options

        private IEnumerable<float> CampaignOptionsTest()
        {
            WordSwitch("campaign_options_menu", true);
            CampaignOptionsView view = CampaignOptionsView.Instance;
            MissionEscapeMenuView escape = _world.GetMissionBehavior<MissionEscapeMenuView>();
            OpenWorldCampaignContext ctx = OpenWorldCampaignContext.Current;
            Check(view != null && escape != null, $"the view and the Esc menu ({view != null}, {escape != null})");
            if (view == null || escape == null) yield break;
            escape.OnEscape();
            yield return 1f;
            Check(escape.IsActive, "the Esc menu open");
            var items = AccessTools.Method(escape.GetType(), "GetEscapeMenuItems").Invoke(escape, null) as List<EscapeMenuItemVM>;
            EscapeMenuItemVM item = items?.FirstOrDefault(i => i.ActionText == new TaleWorlds.Localization.TextObject("{=PXT6aA4J}Campaign Options").ToString());
            Check(item != null, $"its items: {string.Join(", ", items?.Select(i => i.ActionText) ?? new string[0])}");
            if (item == null) { escape.OnEscape(); yield break; }
            item.ExecuteAction();
            yield return 1.5f;
            Check(CampaignOptionsView.IsUp && !escape.IsActive, $"native's panel over the world ({CampaignOptionsView.Opened} opened; the Esc menu {(escape.IsActive ? "STILL UP" : "closed")})");
            double held0 = CampaignTime.Now.ToHours;
            yield return 3f;
            Check(Math.Abs(CampaignTime.Now.ToHours - held0) < 0.0005, $"the world stands under it: {held0:F4} -> {CampaignTime.Now.ToHours:F4} h");
            var options = view.ViewModel?.OptionsController?.Options;
            Check(options != null && options.Count >= 8, $"its options: {string.Join(", ", options?.Select(o => o.OptionData.GetIdentifier()) ?? new string[0])}");
            ICampaignOptionData damage = options?.Select(o => o.OptionData).FirstOrDefault(o => o.GetIdentifier() == "PlayerTroopsReceivedDamage");
            ICampaignOptionData death = options?.Select(o => o.OptionData).FirstOrDefault(o => o.GetIdentifier() == "BattleDeath");
            Check(damage != null && death != null, "the troops' damage and battle death among them");
            float damage0 = damage?.GetValue() ?? 0f;
            CampaignOptions.Difficulty death0 = CampaignOptions.BattleDeath;
            if (damage != null)
            {
                damage.SetValue(0f);
                Check(CampaignOptions.PlayerTroopsReceivedDamage == CampaignOptions.Difficulty.VeryEasy, $"an option bites: the troops' damage {CampaignOptions.PlayerTroopsReceivedDamage}, model {Campaign.Current.Models.DifficultyModel.GetPlayerTroopsReceivedDamageMultiplier():F2}");
                damage.SetValue(damage0);
            }
            view.ViewModel?.ExecuteDone();
            yield return 1.5f;
            Check(!CampaignOptionsView.IsUp && CampaignOptionsView.Closed > 0, $"Done closes it ({CampaignOptionsView.Closed})");
            double h0 = CampaignTime.Now.ToHours;
            yield return 5f;
            Check(ctx != null && !ctx.TimeHeld && CampaignTime.Now.ToHours > h0 && WorldRunning(), $"the world runs again: {h0:F3} -> {CampaignTime.Now.ToHours:F3} h");
            Check(CampaignOptions.BattleDeath == death0, $"battle death untouched: {CampaignOptions.BattleDeath}");
            WordSwitch("campaign_options_menu", false);
        }
    }
}
