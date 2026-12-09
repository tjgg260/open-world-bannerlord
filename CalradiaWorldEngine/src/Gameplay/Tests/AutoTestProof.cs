using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Combat;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using CalradiaWorldEngine.Gameplay.KingdomClan;
using CalradiaWorldEngine.Gameplay.Looting;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Pacing;
using CalradiaWorldEngine.Gameplay.Quests;
using CalradiaWorldEngine.Gameplay.Realm;
using CalradiaWorldEngine.Gameplay.Settlements;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.CraftingSystem;
using TaleWorlds.CampaignSystem.Extensions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Election;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Buildings;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// The proof sweep (VANILLA_PARITY_AUDIT phase 2, section "Proof tests"): small words with hard checks, each on one log line,
    /// for what was built and never seen working. The perf lane runs them, in batches under 15 minutes of game time. Issue
    /// types are in AutoTestProofIssues. "livingnew town_EN1 1 play:&lt;word&gt; realpace".
    /// </summary>
    public partial class AutoTestPlay
    {
        // ---------------------------------------------------------------- shared

        private static T QF<T>(object o, string field)
        {
            object v = o == null ? null : AccessTools.Field(o.GetType(), field)?.GetValue(o);
            return v is T t ? t : default(T);
        }

        private static void SetQF(object o, string field, object value) => AccessTools.Field(o.GetType(), field)?.SetValue(o, value);

        /// <summary>A private method by name (a quest's own step), with the arguments given; false and logged when it isn't there.</summary>
        private bool Poke(object o, string method, params object[] args)
        {
            try
            {
                System.Reflection.MethodInfo m = AccessTools.GetDeclaredMethods(o.GetType()).FirstOrDefault(x => x.Name == method && x.GetParameters().Length == args.Length);
                if (m == null) { Record($"  (no {o.GetType().Name}.{method}/{args.Length})"); return false; }
                m.Invoke(o, args);
                return true;
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                Record($"  ({o.GetType().Name}.{method} threw {inner.GetType().Name}: {inner.Message})");
                return false;
            }
        }

        /// <summary>A step run so one that throws or hangs fails its own case, not the word: the enumerator moved here so the
        /// exception can be caught (a yield can't sit in a try with a catch).</summary>
        private IEnumerable<float> Guarded(string what, float seconds, IEnumerable<float> steps, Action<string> failed = null)
        {
            DateTime until = DateTime.Now.AddSeconds(seconds);
            using (IEnumerator<float> e = steps.GetEnumerator())
            {
                while (true)
                {
                    bool more;
                    float w = 0f;
                    try
                    {
                        more = e.MoveNext();
                        if (more) w = e.Current;
                    }
                    catch (Exception x)
                    {
                        string line = $"{what}: exception {x.GetType().Name}: {x.Message}";
                        Record("  " + line + " @ " + x.StackTrace?.Split('\n').FirstOrDefault()?.Trim());
                        if (failed != null) failed(line); else Fail("  FAIL " + line);
                        yield break;
                    }
                    if (!more) yield break;
                    if (DateTime.Now > until)
                    {
                        string line = $"{what}: not done in {seconds:F0} s";
                        if (failed != null) failed(line); else Fail("  FAIL " + line);
                        yield break;
                    }
                    yield return w;
                }
            }
        }

        private Settlement NearestSettlement(Func<Settlement, bool> ok)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            SettlementPresence presence = SettlementPresence.Instance;
            return Settlement.All.Where(s => ok(s) && (presence == null || presence.GateOf(s, out _, out _)))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
        }

        /// <summary>The player in a settlement's visit, as walking in does: before its gate while it streams, then at its centre;
        /// a neutral castle's bribe paid by the test switch. The party is out of any other visit first.</summary>
        private IEnumerable<float> ProofEnter(Settlement s)
        {
            SettlementPresence presence = SettlementPresence.Instance;
            if (presence == null || s == null || presence.Inside == s) yield break;
            if (presence.Inside != null) foreach (float w in ProofLeave()) yield return w;
            if (s.IsCastle) BattleSettings.Override("castle_bribe_auto", "1");
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;
            if (!presence.GateOf(s, out Vec2 centre, out Vec2 gate))
            {
                Record($"  (no gate of {s.Name} in the world: entered directly)");
                presence.Enter(s);
                yield return 2f;
                yield break;
            }
            Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
            _world.MainAgent.TeleportToPosition(Ground(gate + outward * 30f));
            NativeSettlementLoader loader = _world.GetMissionBehavior<NativeSettlementLoader>();
            for (int i = 0; i < 180 && loader != null && loader.Streamed && !loader.StreamComplete(s.StringId); i++) yield return 1f;
            _world.MainAgent.TeleportToPosition(Ground(centre));
            for (int i = 0; i < 30 && presence.Inside != s; i++) yield return 0.5f;
            if (presence.Inside != s) presence.Enter(s);
            for (int i = 0; i < 10 && presence.Inside != s; i++) yield return 0.5f;
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { Campaign.Current.ConversationManager.EndConversation(); yield return 1f; }
            yield return 1f;
        }

        /// <summary>Out of the visit by walking out of the gate (a Leave while the player stands inside only starts it again).</summary>
        private IEnumerable<float> ProofLeave()
        {
            SettlementPresence presence = SettlementPresence.Instance;
            Settlement inside = presence?.Inside;
            if (inside == null) yield break;
            if (presence.GateOf(inside, out Vec2 centre, out Vec2 gate))
            {
                Vec2 outward = (gate - centre).LengthSquared > 1f ? (gate - centre).Normalized() : new Vec2(1f, 0f);
                _world.MainAgent?.TeleportToPosition(Ground(gate + outward * 150f));
            }
            for (int i = 0; i < 12 && presence.Inside != null; i++) yield return 0.5f;
            if (presence.Inside != null) presence.Leave();
            for (int i = 0; i < 6 && presence.Inside != null; i++) yield return 0.5f;
        }

        /// <summary>A native wait from here: T in a settlement is the visit's wait, in the field the camp.</summary>
        private IEnumerable<float> WaitDays(double days, double wallSeconds, Func<bool> until = null)
        {
            string refused = CampRest.TryRest();
            yield return 1f;
            if (refused != null) { Record($"  (no wait: {refused})"); yield break; }
            double d0 = CampaignTime.Now.ToDays;
            DateTime wall = DateTime.Now.AddSeconds(wallSeconds);
            while (DateTime.Now < wall && CampaignTime.Now.ToDays - d0 < days && (until == null || !until()))
            {
                // A wait that ended by itself (a threat, the camp's morning): again.
                MenuContext now = Campaign.Current.CurrentMenuContext;
                if (now?.GameMenu?.IsWaitActive != true && !Campaign.Current.ConversationManager.IsConversationInProgress && (now == null || SettlementPresence.IsHiddenVisitMenu(now)) && Game.Current.GameStateManager.ActiveState is MissionState) CampRest.TryRest();
                yield return 1f;
            }
            Record($"  waited {CampaignTime.Now.ToDays - d0:F2} days of {days:F2} ({CampaignTime.Now}); {CampaignHeartbeat.Report}");
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            if (menu?.GameMenu?.IsWaitActive == true)
            {
                int leave = NativeMenuOption.IndexOf(menu, "wait_leave");
                if (leave < 0) leave = menu.GameMenu.GetLeaveMenuOptionIndex(Game.Current, menu);
                if (leave >= 0) menu.InvokeConsequence(leave);
                yield return 1.5f;
            }
        }

        private static int RosterCount(TaleWorlds.CampaignSystem.Roster.ItemRoster roster) => roster.Sum(e => e.Amount);

        /// <summary>Goods handed to the party as a trip to a market ends: what the inventory screen's Done tells the quests that count them.</summary>
        private void GiveItems(ItemObject item, int n)
        {
            if (item == null || n <= 0) return;
            MobileParty.MainParty.ItemRoster.AddToCounts(item, n);
            CampaignEventDispatcher.Instance.OnPlayerInventoryExchange(new List<(ItemRosterElement, int)> { (new ItemRosterElement(item, n), 0) }, new List<(ItemRosterElement, int)>(), false);
        }

        /// <summary>One buy and one sell through native's trade screen on the settlement's market, Done as a player would.</summary>
        private IEnumerable<float> ProofTrade(Settlement s, ItemObject buy, int buyN, ItemObject sell, int sellN)
        {
            GameStateManager gsm = Game.Current.GameStateManager;
            InventoryScreenHelper.OpenScreenAsTrade(s.ItemRoster, s.SettlementComponent);
            for (int i = 0; i < 20 && !(gsm.ActiveState is InventoryState); i++) yield return 0.5f;
            InventoryLogic logic = InventoryScreenHelper.GetActiveInventoryState()?.InventoryLogic;
            Check(logic != null, $"the trade screen over the world at {s.Name} (state {gsm.ActiveState?.GetType().Name})");
            if (logic == null) yield break;
            yield return 1f;
            if (buy != null)
            {
                ItemRosterElement from = logic.GetElementsInRoster(InventoryLogic.InventorySide.OtherInventory).FirstOrDefault(e => e.EquipmentElement.Item == buy);
                logic.AddTransferCommand(TransferCommand.Transfer(Math.Min(buyN, from.Amount), InventoryLogic.InventorySide.OtherInventory, InventoryLogic.InventorySide.PlayerInventory, from, EquipmentIndex.None, EquipmentIndex.None, CharacterObject.PlayerCharacter));
            }
            if (sell != null)
            {
                ItemRosterElement from = logic.GetElementsInRoster(InventoryLogic.InventorySide.PlayerInventory).FirstOrDefault(e => e.EquipmentElement.Item == sell);
                logic.AddTransferCommand(TransferCommand.Transfer(Math.Min(sellN, from.Amount), InventoryLogic.InventorySide.PlayerInventory, InventoryLogic.InventorySide.OtherInventory, from, EquipmentIndex.None, EquipmentIndex.None, CharacterObject.PlayerCharacter));
            }
            yield return 1f;
            InventoryScreenHelper.CloseScreen(false);   // Done
            for (int i = 0; i < 20 && !(gsm.ActiveState is MissionState); i++) yield return 0.5f;
        }

        /// <summary>As DriveEncounter, taking what's offered: every prisoner and every item (a Done with nothing moved leaves them).</summary>
        private IEnumerable<float> DriveEncounterTaking(Func<bool> until, List<string> seen)
        {
            for (int i = 0; i < 24; i++)
            {
                if (until != null && until()) yield break;
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState)
                {
                    seen.Add("loot screen");
                    InventoryLogic logic = InventoryScreenHelper.GetActiveInventoryState()?.InventoryLogic;
                    if (logic != null)
                        logic.AddTransferCommands(logic.GetElementsInRoster(InventoryLogic.InventorySide.OtherInventory).ToList()
                            .Select(e => TransferCommand.Transfer(e.Amount, InventoryLogic.InventorySide.OtherInventory, InventoryLogic.InventorySide.PlayerInventory, e, EquipmentIndex.None, EquipmentIndex.None, CharacterObject.PlayerCharacter)));
                    yield return 0.5f;
                    InventoryScreenHelper.CloseScreen(false);
                    yield return 2f;
                    continue;
                }
                if (top is PartyState)
                {
                    seen.Add("prisoner screen");
                    PartyScreenLogic logic = PartyScreenHelper.GetActivePartyState()?.PartyScreenLogic;
                    if (logic != null)
                    {
                        var all = new PartyScreenLogic.PartyCommand();
                        all.FillForTransferAllTroops(PartyScreenLogic.PartyRosterSide.Left, PartyScreenLogic.TroopType.Prisoner);
                        logic.AddCommand(all);
                    }
                    yield return 0.5f;
                    PartyScreenHelper.CloseScreen(true, false);
                    yield return 2f;
                    continue;
                }
                if (Campaign.Current.ConversationManager.IsConversationInProgress) { seen.Add("conversation"); foreach (float w in DriveConversation("aftermath")) yield return w; continue; }
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null) { if (top is MissionState) yield break; yield return 1f; continue; }
                int n = Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu);
                var ok = Enumerable.Range(0, n).Where(k => Campaign.Current.GameMenuManager.GetMenuOptionConditionsHold(menu, k)).ToList();
                int pick = ok.OrderBy(k => { string id = Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString; return id.Contains("continue") ? 0 : id.Contains("capture") ? 1 : id.Contains("leave") ? 2 : 3; }).DefaultIfEmpty(-1).First();
                if (pick < 0) { yield return 1f; continue; }
                seen.Add($"menu {menu.GameMenu.StringId}: {Campaign.Current.GameMenuManager.GetVirtualMenuOptionText(menu, pick)}");
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
        }

        /// <summary>The fight's enemy struck down, a few a second, by OpenWorldBattles' own list (waiting men included).</summary>
        private IEnumerable<float> StrikeDownEnemies(float seconds, int perSecond = 8)
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            for (float t = 0f; t < seconds && OpenWorldCampaignContext.InPlayerFight; t += 1f)
            {
                if (Battle.BattleHudView.Instance?.EndPanelUp == true) yield break;   // (the fight is over under its results panel: nobody left to strike, and the caller closes it)
                foreach (Agent a in (battles?.PlayerFightEnemies() ?? new List<Agent>()).Take(perSecond).ToList())
                {
                    // (Not one already fading out: a cheat blow on him threw in native's CheckToDropFlaggedItem and the same throw in
                    // Mission.OnTick took the game down -- fieldmorale_off with live's settings, run 20261106_144043.)
                    try { if (a.IsActive() && !a.IsFadingOut() && !WieldIndexGuard.Gone(a)) _world.KillAgentCheat(a); }
                    catch (Exception e) { Record($"  (a cheat blow failed: {e.GetType().Name}: {WieldIndexGuard.Describe(a)})"); }
                }
                yield return 1f;
            }
        }

        // ---------------------------------------------------------------- the heartbeat

        /// <summary>
        /// play:heartbeat: a waited day beats clean; then a CampaignEvents.TickEvent handler that throws (what happened on 10-18) must
        /// be logged as hourly and then daily ticks STOPPED while the date moves; the handler gone, the ticks are logged back.
        /// </summary>
        private IEnumerable<float> HeartbeatTest()
        {
            Check(CampaignHeartbeat.Enabled, $"campaign_heartbeat on ({CampaignHeartbeat.Report})");
            if (!CampaignHeartbeat.Enabled) yield break;
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction));
            foreach (float w in ProofEnter(town)) yield return w;
            int days0 = CampaignHeartbeat.DailyBeats, hours0 = CampaignHeartbeat.HourlyBeats, checks0 = CampaignHeartbeat.Checks;
            foreach (float w in WaitDays(1.2, 150.0)) yield return w;
            Check(CampaignHeartbeat.DailyBeats > days0 && CampaignHeartbeat.HourlyBeats > hours0 + 10 && CampaignHeartbeat.Checks > checks0 && CampaignHeartbeat.Healthy,
                  $"a waited day beats clean: {CampaignHeartbeat.Report}");
            int hourStops = CampaignHeartbeat.HourlyStops, dayStops = CampaignHeartbeat.DailyStops;
            Action<float> thrower = _ => throw new InvalidOperationException("heartbeat test: a tick handler that throws");
            CampaignEvents.TickEvent.AddNonSerializedListener(this, thrower);
            Record("  a throwing tick handler in; the date should move and nothing tick");
            foreach (float w in WaitDays(2.0, 300.0, () => CampaignHeartbeat.DailyStops > dayStops)) yield return w;
            CampaignEvents.TickEvent.ClearListeners(this);
            Check(CampaignHeartbeat.HourlyStops > hourStops, $"hourly ticks logged STOPPED: {CampaignHeartbeat.Report}");
            Check(CampaignHeartbeat.DailyStops > dayStops, $"daily ticks logged STOPPED: {CampaignHeartbeat.Report}");
            foreach (float w in WaitDays(1.5, 150.0, () => CampaignHeartbeat.Healthy)) yield return w;
            for (int i = 0; i < 24 && !CampaignHeartbeat.Healthy; i++) yield return 1f;
            Check(CampaignHeartbeat.Healthy, $"the handler gone, ticks logged back: {CampaignHeartbeat.Report}");
            foreach (float w in ProofLeave()) yield return w;
        }

        // ---------------------------------------------------------------- a 300-man field battle

        /// <summary>
        /// play:proofbattle: 170 of the player's against 130 bandits and hired men, in place, played to its end with no cheat blow:
        /// the order bar by its own key (SiegeOrdersCheck's path), Hold and Charge by the order controller; then victory, the
        /// loot (field or screen), prisoners taken, XP (hero and troops), renown; back in the world on foot and unharmed.
        /// </summary>
        private IEnumerable<float> ProofBattle()
        {
            OpenWorldBattles battles = _world.GetMissionBehavior<OpenWorldBattles>();
            LootField field = LootField.Instance;
            if (battles == null || _world.MainAgent == null) { Fail("no battles or no player"); yield break; }
            GoHome();
            yield return 2f;
            MobileParty.MainParty.MemberRoster.RemoveIf(e => e.Character != CharacterObject.PlayerCharacter && !e.Character.IsHero);
            FillParty(MobileParty.MainParty, 170, 0.2f);
            CharacterObject better = CharacterObject.All.FirstOrDefault(c => !c.IsHero && !c.IsMounted && c.Tier == 3 && c.Culture == Hero.MainHero.Culture && c.Occupation == Occupation.Soldier);
            if (better != null) MobileParty.MainParty.MemberRoster.AddToCounts(better, 40);
            Hero.MainHero.HitPoints = Hero.MainHero.MaxHitPoints;
            yield return 10f;   // (the column comes up)
            MobileParty enemy = BringBandits(100);
            if (enemy == null) { Fail("no bandits on the map"); yield break; }
            CharacterObject soldier = CharacterObject.All.FirstOrDefault(c => !c.IsHero && !c.IsMounted && c.Tier == 3 && c.Occupation == Occupation.Soldier);
            CharacterObject rider = CharacterObject.All.FirstOrDefault(c => !c.IsHero && c.IsMounted && c.Tier <= 3 && c.Occupation == Occupation.Soldier);
            if (soldier != null) enemy.MemberRoster.AddToCounts(soldier, 22);
            if (rider != null) enemy.MemberRoster.AddToCounts(rider, 8);
            int mine = MobileParty.MainParty.MemberRoster.TotalHealthyCount, theirs = enemy.MemberRoster.TotalHealthyCount;
            Check(mine + theirs >= 300, $"the armies: {mine} of the player's against {theirs} of {enemy.Name}");
            int renown0 = (int)Clan.PlayerClan.Renown, heroXp0 = Hero.MainHero.HeroDeveloper.TotalXp, prisoners0 = MobileParty.MainParty.PrisonRoster.TotalManCount, items0 = NonFood(), gold0 = Hero.MainHero.Gold;
            int troopXp0 = Enumerable.Range(0, MobileParty.MainParty.MemberRoster.Count).Sum(k => MobileParty.MainParty.MemberRoster.GetElementXp(k));
            long hits0 = HeroCombatXp.Given, led0 = HeroCombatXp.Counted;
            int laid0 = field?.ItemsLaid ?? 0, steps0 = LootPatches.LootSteps, engaged0 = OpenWorldBattles.KeepEngaged, stalls0 = OpenWorldBattles.KeepStallEnds;
            Agent me = _world.MainAgent;
            me.SetMortalityState(Agent.MortalityState.Immortal);   // (takes blows, never dies; an Invulnerable player is a target native AI stands off from)
            OpenWorldConversations.ForceSkipHostileMeetings = true;
            try { EncounterManager.StartPartyEncounter(PartyBase.MainParty, enemy.Party); }
            finally { OpenWorldConversations.ForceSkipHostileMeetings = false; }
            for (int i = 0; i < 40 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            Check(OpenWorldCampaignContext.InPlayerFight, $"the battle starts in place (encounter {PlayerEncounter.Current?.EncounterState.ToString() ?? "none"}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            if (!OpenWorldCampaignContext.InPlayerFight) yield break;
            DateTime began = DateTime.Now;
            // The player's order: the order bar by its key, the way a player gives one.
            foreach (float w in SiegeOrdersCheck.Run(_world, Record, Check)) yield return w;
            Team team = _world.PlayerTeam;
            var formed = team.FormationsIncludingEmpty.Where(f => f.CountOfUnits > 0).ToList();
            team.PlayerOrderController.SelectAllFormations();
            team.PlayerOrderController.SetOrder(OrderType.StandYourGround);
            yield return 3f;
            Check(formed.Count > 0 && formed.All(f => f.CountOfUnits == 0 || f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Stop),
                  $"Hold taken by {formed.Count} formations: {string.Join(", ", formed.Select(f => $"{f.FormationIndex} {f.CountOfUnits} men {f.GetReadonlyMovementOrderReference().OrderEnum}"))}");
            team.PlayerOrderController.SetOrder(OrderType.Charge);
            yield return 1f;
            Check(formed.All(f => f.CountOfUnits == 0 || f.GetReadonlyMovementOrderReference().OrderEnum == MovementOrder.MovementOrderEnum.Charge), "Charge given");
            if (_world.MainAgent != null) _world.MainAgent.Controller = AgentControllerType.AI;   // (the player fights on their own)
            int peakMine = 0, peakTheirs = 0;
            DateTime wall = DateTime.Now.AddSeconds(540);
            DateTime nextLog = DateTime.Now;
            while (OpenWorldCampaignContext.InPlayerFight && DateTime.Now < wall)
            {
                int a = _world.Agents.Count(x => x.IsActive() && x.IsHuman && x.Team == team), b = _world.Agents.Count(x => x.IsActive() && x.IsHuman && x.Team == battles.EnemyTeam);
                peakMine = Math.Max(peakMine, a);
                peakTheirs = Math.Max(peakTheirs, b);
                if (DateTime.Now >= nextLog)
                {
                    nextLog = DateTime.Now.AddSeconds(30);
                    Record($"  t={(DateTime.Now - began).TotalSeconds:F0}s {a} of the player's against {b} on the field; {string.Join(" | ", battles.Report())}");
                }
                yield return 1f;
            }
            bool ended = !OpenWorldCampaignContext.InPlayerFight;
            Check(ended, $"the battle played to its end with no cheat blow, {(DateTime.Now - began).TotalSeconds:F0} s: {battles.LastOutcome} (peak on the field {peakMine} v {peakTheirs}; brought in {OpenWorldBattles.KeepEngaged - engaged0}, stall ends {OpenWorldBattles.KeepStallEnds - stalls0})");
            if (!ended)
            {
                Record($"  still fighting after 540 s: {string.Join(" | ", battles.Report())}; the rest struck down so the aftermath is still checked");
                foreach (float w in StrikeDownEnemies(90f, 40)) yield return w;
            }
            Check(peakMine + peakTheirs >= 200, $"most of them on the field at once: {peakMine} + {peakTheirs} of {mine + theirs}");
            Check(enemy.IsActive == false || enemy.MemberRoster.TotalHealthyCount == 0, $"victory: {enemy.Name} {(enemy.IsActive ? $"{enemy.MemberRoster.TotalHealthyCount} still standing" : "destroyed")}; player's party {MobileParty.MainParty.MemberRoster.TotalHealthyCount} healthy, {MobileParty.MainParty.MemberRoster.TotalWounded} wounded");
            var seen = new List<string>();
            foreach (float w in DriveEncounterTaking(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen)) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(seen.Any(s => s.StartsWith("menu encounter")) || seen.Contains("loot screen") || seen.Contains("prisoner screen"), "the native encounter took the result");
            Check(LootPatches.LootSteps > steps0, $"the encounter reached its loot step ({LootPatches.LootSteps - steps0})");
            Check(MobileParty.MainParty.PrisonRoster.TotalManCount > prisoners0, $"prisoners taken: {prisoners0} -> {MobileParty.MainParty.PrisonRoster.TotalManCount}");
            int troopXp1 = Enumerable.Range(0, MobileParty.MainParty.MemberRoster.Count).Sum(k => MobileParty.MainParty.MemberRoster.GetElementXp(k));
            Check(Hero.MainHero.HeroDeveloper.TotalXp > heroXp0, $"hero XP: {heroXp0} -> {Hero.MainHero.HeroDeveloper.TotalXp} (hero hits {HeroCombatXp.Given - hits0}, soldiers' hits for Tactics {HeroCombatXp.Counted - led0}, dropped {HeroCombatXp.Dropped})");
            Check(troopXp1 > troopXp0, $"troop XP: {troopXp0} -> {troopXp1}");
            Check((int)Clan.PlayerClan.Renown > renown0, $"renown: {renown0} -> {(int)Clan.PlayerClan.Renown}");
            // Physical loot lies on the field until the player leaves it; the screen's goes straight to the party.
            if (field != null && field.FieldOpen)
            {
                Check(field.ItemsLaid > laid0, $"the loot laid on the field: {field.ItemsLaid - laid0} items over {field.Bodies.Count} bodies, {field.LooseHorses.Count()} loose horses");
                _world.MainAgent?.TeleportToPosition(Ground((_world.MainAgent?.Position.AsVec2 ?? Vec2.Zero) + new Vec2(LootField.LeaveMetres + 150f, 0f)));
                for (int i = 0; i < 12 && field.FieldOpen; i++) yield return 1f;
            }
            Check(NonFood() > items0 || Hero.MainHero.Gold > gold0, $"loot in the party: items {items0} -> {NonFood()}, gold {gold0} -> {Hero.MainHero.Gold}");
            Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), $"back in the world (encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
            if (_world.MainAgent != null && _world.MainAgent.IsActive())
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }
            GoHome();
        }

        // ---------------------------------------------------------------- the economy

        /// <summary>
        /// play:proofeconomy (audit's "play:economy", which didn't exist): in the nearest friendly town one buy and one sell through
        /// native's trade screen, one forge and one refine at the smithy; three waited days; gold, prices and stock must have moved, and
        /// wages, food and the heartbeat with them.
        /// </summary>
        private IEnumerable<float> ProofEconomy()
        {
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction));
            if (town == null) { Fail("no friendly town"); yield break; }
            MobileParty party = MobileParty.MainParty;
            if (party.MemberRoster.TotalHealthyCount < 30) FillParty(party, 30, 0.2f);
            if (Hero.MainHero.Gold < 30000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 30000 - Hero.MainHero.Gold);
            party.ItemRoster.AddToCounts(DefaultItems.Grain, 30);
            foreach (float w in ProofEnter(town)) yield return w;
            Check(SettlementPresence.Instance?.Inside == town, $"in {town.Name} (party in {party.CurrentSettlement?.Name?.ToString() ?? "nothing"})");
            Town t = town.Town;
            var goods = Items.All.Where(i => i.IsTradeGood && i.Value > 0).ToList();
            var prices0 = goods.ToDictionary(i => i, i => t.GetItemPrice(i, null, false));

            // One buy: the trade good the market has most of.
            ItemRosterElement most = town.ItemRoster.Where(e => e.EquipmentElement.Item != null && e.EquipmentElement.Item.IsTradeGood && e.Amount >= 5 && !e.EquipmentElement.IsQuestItem)
                .OrderByDescending(e => e.Amount).FirstOrDefault();
            Check(most.Amount >= 5, $"the market has goods: {most.EquipmentElement.Item?.Name} x{most.Amount}, {RosterCount(town.ItemRoster)} items in all");
            if (most.Amount < 5) yield break;
            ItemObject bought = most.EquipmentElement.Item;
            int gold0 = Hero.MainHero.Gold, have0 = party.ItemRoster.GetItemNumber(bought), stock0 = town.ItemRoster.GetItemNumber(bought);
            foreach (float w in ProofTrade(town, bought, 3, null, 0)) yield return w;
            Check(Hero.MainHero.Gold < gold0 && party.ItemRoster.GetItemNumber(bought) == have0 + 3 && town.ItemRoster.GetItemNumber(bought) == stock0 - 3,
                  $"bought 3 {bought.Name}: gold {gold0} -> {Hero.MainHero.Gold}, party {have0} -> {party.ItemRoster.GetItemNumber(bought)}, market {stock0} -> {town.ItemRoster.GetItemNumber(bought)}");

            // One sell: goods of another kind (given to the party; the sale is what is proven).
            ItemObject sold = goods.Where(i => i != bought && i.Value >= 20 && !i.IsFood).OrderByDescending(i => i.Value).FirstOrDefault() ?? goods.First(i => i != bought);
            party.ItemRoster.AddToCounts(sold, 5);
            int gold1 = Hero.MainHero.Gold, have1 = party.ItemRoster.GetItemNumber(sold), stock1 = town.ItemRoster.GetItemNumber(sold);
            foreach (float w in ProofTrade(town, null, 0, sold, 4)) yield return w;
            Check(Hero.MainHero.Gold > gold1 && party.ItemRoster.GetItemNumber(sold) == have1 - 4 && town.ItemRoster.GetItemNumber(sold) == stock1 + 4,
                  $"sold 4 {sold.Name}: gold {gold1} -> {Hero.MainHero.Gold}, party {have1} -> {party.ItemRoster.GetItemNumber(sold)}, market {stock1} -> {town.ItemRoster.GetItemNumber(sold)}");

            // One craft.
            foreach (float w in Guarded("the forge", 40f, ProofCraft())) yield return w;

            // Three waited days.
            int beats0 = CampaignHeartbeat.DailyBeats;
            int gold2 = Hero.MainHero.Gold, stock2 = RosterCount(town.ItemRoster);
            float food2 = t.FoodStocks, prosperity2 = t.Prosperity;
            int workshop2 = t.Workshops.Where(w => w?.Owner != null).Sum(w => w.Capital);
            var prices2 = goods.ToDictionary(i => i, i => t.GetItemPrice(i, null, false));
            double d0 = CampaignTime.Now.ToDays;
            foreach (float w in WaitDays(3.1, 300.0)) yield return w;
            Check(CampaignTime.Now.ToDays - d0 >= 3.0 && CampaignHeartbeat.DailyBeats - beats0 >= 3 && CampaignHeartbeat.Healthy,
                  $"three days waited: {CampaignTime.Now.ToDays - d0:F2} days, {CampaignHeartbeat.DailyBeats - beats0} daily ticks; {CampaignHeartbeat.Report}");
            Check(Hero.MainHero.Gold != gold2, $"gold moved over the days (wages, the clan's income): {gold2} -> {Hero.MainHero.Gold}");
            int moved = goods.Count(i => t.GetItemPrice(i, null, false) != prices2[i]);
            ItemObject sample = goods.OrderByDescending(i => Math.Abs(t.GetItemPrice(i, null, false) - prices2[i])).First();
            Check(moved > 0, $"prices moved: {moved} of {goods.Count} goods, most {sample.Name} {prices2[sample]} -> {t.GetItemPrice(sample, null, false)} (from the first look: {prices0[sample]})");
            Check(RosterCount(town.ItemRoster) != stock2, $"the market's stock moved: {stock2} -> {RosterCount(town.ItemRoster)} items");
            Record($"  over the days: food stocks {food2:F0} -> {t.FoodStocks:F0}, prosperity {prosperity2:F0} -> {t.Prosperity:F0}, workshops' capital {workshop2} -> {t.Workshops.Where(w => w?.Owner != null).Sum(w => w.Capital)}, party food {party.TotalFoodAtInventory}, morale {party.Morale:F0}");
            Check(t.FoodStocks != food2 || t.Prosperity != prosperity2, $"the town's books moved: food {food2:F1} -> {t.FoodStocks:F1}, prosperity {prosperity2:F1} -> {t.Prosperity:F1}");
            foreach (float w in ProofLeave()) yield return w;
            GoHome();
        }

        /// <summary>The smithing screen over the world: one forge (free build, with the materials its design costs) and one refine, by the
        /// crafting behaviour the screen itself calls; the item in the party, the materials spent, stamina used.</summary>
        private IEnumerable<float> ProofCraft()
        {
            var craft = Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
            GameStateManager gsm = Game.Current.GameStateManager;
            CraftingTemplate template = CraftingTemplate.All.FirstOrDefault(x => x.StringId == "OneHandedSword") ?? CraftingTemplate.All.First();
            CraftingHelper.OpenCrafting(template);
            for (int i = 0; i < 20 && !(gsm.ActiveState is CraftingState); i++) yield return 0.5f;
            CraftingState cs = gsm.ActiveState as CraftingState;
            Check(cs != null, $"the smithing screen over the world (state {gsm.ActiveState?.GetType().Name})");
            if (cs == null) yield break;
            yield return 1f;
            Hero smith = Hero.MainHero;
            craft.SetHeroCraftingStamina(smith, craft.GetMaxHeroCraftingStamina(smith));
            int stamina0 = craft.GetHeroCraftingStamina(smith);
            SmithingModel model = Campaign.Current.Models.SmithingModel;
            WeaponDesign design = cs.CraftingLogic.CurrentWeaponDesign;
            int[] costs = model.GetSmithingCostsForWeaponDesign(design);
            for (int m = 0; m < costs.Length; m++)
                if (costs[m] < 0) MobileParty.MainParty.ItemRoster.AddToCounts(model.GetCraftingMaterialItem((CraftingMaterials)m), -costs[m]);
            ItemObject forged = craft.CreateCraftedWeaponInFreeBuildMode(smith, design);
            Check(forged != null && MobileParty.MainParty.ItemRoster.GetItemNumber(forged) >= 1 && craft.GetHeroCraftingStamina(smith) < stamina0,
                  $"forged {forged?.Name}: in the party {MobileParty.MainParty.ItemRoster.GetItemNumber(forged)}, stamina {stamina0} -> {craft.GetHeroCraftingStamina(smith)}");
            Crafting.RefiningFormula formula = model.GetRefiningFormulas(smith).First();
            ItemObject input = model.GetCraftingMaterialItem(formula.Input1), output = model.GetCraftingMaterialItem(formula.Output);
            MobileParty.MainParty.ItemRoster.AddToCounts(input, formula.Input1Count);
            if (formula.Input2Count > 0) MobileParty.MainParty.ItemRoster.AddToCounts(model.GetCraftingMaterialItem(formula.Input2), formula.Input2Count);
            int in0 = MobileParty.MainParty.ItemRoster.GetItemNumber(input), out0 = MobileParty.MainParty.ItemRoster.GetItemNumber(output);
            craft.DoRefinement(smith, formula);
            Check(MobileParty.MainParty.ItemRoster.GetItemNumber(output) > out0 || MobileParty.MainParty.ItemRoster.GetItemNumber(input) < in0,
                  $"refined {input.Name} -> {output.Name}: {in0} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(input)}, {out0} -> {MobileParty.MainParty.ItemRoster.GetItemNumber(output)}");
            // As GauntletCraftingScreen.OnClose: the campaign mission's EndMission (the world must stay), then pop.
            CampaignMission.Current?.EndMission();
            gsm.PopState();
            for (int i = 0; i < 10 && !WorldRunning(); i++) yield return 0.5f;
            Check(WorldRunning(), "back in the world after the forge");
        }

        // ---------------------------------------------------------------- the realm loop

        /// <summary>
        /// play:proofrealm, forced with test hooks (time scale makes these rare in play): a mercenary offer arrives on the notice panel and is
        /// accepted on its native pop-up; vassalage; a vote the AI proposed, with the player's support counted; joining a lord's army by talk,
        /// and straying out of it (AutoTestKingdom's followarmy); a fief and its management, at the keep door with no governor: a project queued,
        /// and a waited day builds on it.
        /// </summary>
        private IEnumerable<float> ProofRealm()
        {
            SettlementPresence presence = SettlementPresence.Instance;
            if (presence == null) { Fail("no settlement presence"); yield break; }
            GoHome();
            yield return 2f;
            for (int i = 0; i < 10 && Clan.PlayerClan.Tier < 3; i++) Clan.PlayerClan.AddRenown(200f, false);
            if (Clan.PlayerClan.Kingdom != null) { NativeCalls.LeaveKingdom(Clan.PlayerClan); yield return 1f; }
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, 1000f);
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 30) FillParty(MobileParty.MainParty, 30, 0.2f);
            Settlement near = NearestSettlement(s => s.IsTown && s.MapFaction is Kingdom kk && !kk.IsEliminated);
            Kingdom k = (Kingdom)near.MapFaction;

            // 1. An offer: native's own, on the notice panel, its pop-up answered yes.
            NoticeView panel = NoticeView.Current;
            var offers = Campaign.Current.GetCampaignBehavior<VassalAndMercenaryOfferCampaignBehavior>();
            Check(panel != null && panel.FailedWhy == null && offers != null, $"notice panel up ({panel?.FailedWhy ?? "built"}), offers behaviour {(offers != null ? "there" : "MISSING")}");
            if (panel == null || offers == null) yield break;
            BattleSettings.Override("phase4_couriers", "0");   // (the messenger is play:notices'; this is the offer's answer)
            int received0 = panel.Received;
            offers.CreateMercenaryOffer(k);
            yield return 3f;
            object notice = panel.Items.LastOrDefault();
            Check(panel.Received > received0 && notice != null, $"the offer reaches the panel: {panel.Received - received0} new, \"{(notice == null ? "none" : NoticeView.Title(notice))}\"");
            if (notice != null)
            {
                PopupCloser.Suspended = true;
                panel.Execute(notice);
                for (int i = 0; i < 12 && !InformationManager.IsAnyInquiryActive(); i++) yield return 0.5f;
                var vm = PopupCloser.Active;
                Check(vm != null, $"the offer's native pop-up is up: \"{vm?.TitleText}\"");
                if (vm != null) vm.ExecuteAffirmativeAction();
                PopupCloser.Suspended = false;
                yield return 2f;
                Check(Clan.PlayerClan.Kingdom == k && Clan.PlayerClan.IsUnderMercenaryService, $"accepted: a mercenary of {k.Name} (kingdom {Clan.PlayerClan.Kingdom?.Name}, mercenary {Clan.PlayerClan.IsUnderMercenaryService})");
            }
            BattleSettings.Override("phase4_couriers", "1");
            foreach (float w in Settle()) yield return w;

            // 2. A vote: a decision another clan brings, the player's support counted, native's election decides.
            if (Clan.PlayerClan.Kingdom != k || Clan.PlayerClan.IsUnderMercenaryService) ChangeKingdomAction.ApplyByJoinToKingdom(Clan.PlayerClan, k);
            yield return 1f;
            Check(Clan.PlayerClan.Kingdom == k && !Clan.PlayerClan.IsUnderMercenaryService, $"a vassal of {k.Name}");
            Clan sponsor = k.Clans.FirstOrDefault(c => c != Clan.PlayerClan && c != k.RulingClan && !c.IsEliminated) ?? k.RulingClan;
            PolicyObject policy = PolicyObject.All.FirstOrDefault(p => !k.ActivePolicies.Contains(p));
            bool concluded = false, voted = false;
            Action<KingdomDecision, DecisionOutcome, bool> onConcluded = (d, o, player) => { concluded = true; voted = player; };
            CampaignEvents.KingdomDecisionConcluded.AddNonSerializedListener(this, onConcluded);
            KingdomDecision decision = new KingdomPolicyDecision(sponsor, policy);
            k.AddDecision(decision, true);
            Check(k.UnresolvedDecisions.Contains(decision), $"{sponsor.Name} proposes {policy.Name}: on the kingdom's table for the player's vote");
            KingdomElection election = new KingdomElection(decision);
            election.StartElection();
            GameStateManager gsm = Game.Current.GameStateManager;
            NativeCalls.OpenKingdom(decision);
            yield return 2.5f;
            Check(gsm.ActiveState is KingdomState, $"the kingdom screen over the world on the vote ({gsm.ActiveState?.GetType().Name})");
            if (gsm.ActiveState is KingdomState) gsm.PopState();
            yield return 1.5f;
            Check(election.IsPlayerSupporter && !election.IsPlayerChooser && election.PossibleOutcomes.Count > 0, $"the player is a voter: supporter {election.IsPlayerSupporter}, chooser {election.IsPlayerChooser}, {election.PossibleOutcomes.Count} outcomes");
            float influence0 = Clan.PlayerClan.Influence;
            if (election.PossibleOutcomes.Count > 0) election.OnPlayerSupport(election.PossibleOutcomes[0], Supporter.SupportWeights.FullyPush);
            election.ApplySelection();
            yield return 1.5f;
            CampaignEvents.KingdomDecisionConcluded.ClearListeners(this);
            Check(concluded && voted, $"the vote concluded with the player's vote counted (concluded {concluded}, voted {voted}; influence {influence0:F0} -> {Clan.PlayerClan.Influence:F0}; {policy.Name} active {k.ActivePolicies.Contains(policy)})");
            if (k.UnresolvedDecisions.Contains(decision)) k.RemoveDecision(decision);

            // 3. Joining an army by talk, and straying out of it.
            foreach (float w in Settle()) yield return w;
            foreach (float w in new AutoTestKingdom(_world, Check, Record).Run("followarmy")) yield return w;

            // 4. Town management, at the keep door with no governor.
            foreach (float w in Settle()) yield return w;
            Settlement fief = NearestSettlement(s => s.IsTown && s.MapFaction == k && !s.IsUnderSiege);
            if (fief == null) { Fail("no town of the kingdom in the world"); yield break; }
            if (fief.OwnerClan != Clan.PlayerClan) NativeCalls.GiveSettlement(fief, Hero.MainHero);
            yield return 1f;
            Check(fief.OwnerClan == Clan.PlayerClan, $"{fief.Name} given to the player's clan");
            foreach (float w in ProofEnter(fief)) yield return w;
            Check(presence.Inside == fief, $"in {fief.Name}");
            if (presence.Inside != fief) yield break;
            List<RealmBridges.KeepOption> options = RealmBridges.KeepOptions(fief);
            RealmBridges.KeepOption manage = options.FirstOrDefault(o => o.Id == "manage_town");
            Check(manage != null, $"the keep door offers the town's management: {string.Join(", ", options.Select(o => o.Id))}");
            if (manage != null)
            {
                int opened0 = TownManagement.Opened;
                manage.Run();
                for (int i = 0; i < 16 && TownManagement.Opened == opened0; i++) yield return 0.5f;
                Check(TownManagement.Opened > opened0, $"the native management overlay over the world ({string.Join(", ", OpenWorldMenuView.Instance?.MenuViewContext?.MenuViews.Select(v => v.GetType().Name) ?? new string[0])})");
                Building project = fief.Town.Buildings.FirstOrDefault(b => !b.BuildingType.IsDailyProject && b.CurrentLevel < 3);
                if (project != null)
                {
                    BuildingHelper.ChangeCurrentBuildingQueue(new List<Building> { project }, fief.Town);
                    Check(fief.Town.BuildingsInProgress.Peek() == project, $"a project queued: {project.Name} (level {project.CurrentLevel})");
                }
                NativeCalls.CloseTownManagement(OpenWorldMenuView.Instance?.MenuViewContext);
                yield return 2f;
                Check(!TownManagement.ShowsVisitMenu, $"the overlay closed ({TownManagement.LastClose})");
                if (project != null)
                {
                    int level0 = project.CurrentLevel;
                    float progress0 = project.BuildingProgress;
                    foreach (float w in WaitDays(1.2, 120.0)) yield return w;
                    Check(project.BuildingProgress > progress0 || project.CurrentLevel > level0, $"a waited day builds on it: progress {progress0:F0} -> {project.BuildingProgress:F0} (level {level0} -> {project.CurrentLevel})");
                }
            }
            foreach (float w in ProofLeave()) yield return w;
            GoHome();
            Check(WorldRunning(), "world running");
        }

        // ---------------------------------------------------------------- alleys and the prison break by their menus

        /// <summary>
        /// play:proofstreets (next to play:questscenes, which drives their openers directly): an alley made the player's, "Go to alley"
        /// (manage_alley) offered and shown, its native options, and abandoned; a prison break by native's own "Start" option and result
        /// menus, the prisoner free at the end.
        /// </summary>
        private IEnumerable<float> ProofStreets()
        {
            Settlement town = NearestSettlement(s => s.IsTown && !s.IsUnderSiege && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && s.Alleys != null && s.Alleys.Count > 0);
            if (town == null) { Fail("no town with alleys"); yield break; }
            if (Hero.MainHero.Gold < 30000) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 30000 - Hero.MainHero.Gold);
            for (int i = 0; i < 10 && Clan.PlayerClan.Tier < 3; i++) Clan.PlayerClan.AddRenown(200f, false);
            if (MobileParty.MainParty.MemberRoster.TotalHealthyCount < 30) FillParty(MobileParty.MainParty, 30, 0.2f);
            foreach (float w in ProofEnter(town)) yield return w;
            Check(SettlementPresence.Instance?.Inside == town, $"in {town.Name}");
            if (SettlementPresence.Instance?.Inside != town) yield break;

            // An alley of the player's: what winning the takeover and leaving men there ends in (a gang's alley; a companion, four men).
            Alley alley = town.Alleys.FirstOrDefault(x => x.Owner != null && x.Owner != Hero.MainHero);
            Hero leader = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsWanderer && h.CompanionOf == null && h.PartyBelongedTo == null && !h.IsPrisoner);
            Check(alley != null && leader != null, $"a gang's alley in {town.Name}: {alley?.Name}, a companion to hold it: {leader?.Name}");
            if (alley == null || leader == null) yield break;
            AddCompanionAction.Apply(Clan.PlayerClan, leader);
            var men = TaleWorlds.CampaignSystem.Roster.TroopRoster.CreateDummyTroopRoster();
            men.AddToCounts(Hero.MainHero.Culture.BasicTroop, 4);
            men.AddToCounts(leader.CharacterObject, 1);
            CampaignEventDispatcher.Instance.OnAlleyOccupiedByPlayer(alley, men);
            yield return 1f;
            Check(alley.Owner == Hero.MainHero, $"{alley.Name} is the player's (owner {alley.Owner?.Name})");
            bool offered = NativeMenuAction.Available("town", "manage_alley");
            Check(offered, $"\"Go to alley\" is offered at {alley.Name} (owner {alley.Owner?.Name})");
            if (offered)
            {
                bool ran = NativeMenuAction.Run("town", "manage_alley");
                yield return 1.5f;
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                Check(ran && menu?.GameMenu?.StringId == "manage_alley", $"the alley's menu: {menu?.GameMenu?.StringId ?? "none"}; options {(menu == null ? "" : string.Join(", ", Enumerable.Range(0, Campaign.Current.GameMenuManager.GetVirtualMenuOptionAmount(menu)).Select(k => Campaign.Current.GameMenuManager.GetVirtualGameMenuOption(menu, k).IdString)))}");
                if (menu?.GameMenu?.StringId == "manage_alley")
                {
                    Check(NativeMenuOption.Run(menu, "abandon_alley", out string abandonWhy), $"abandon the alley ({abandonWhy ?? "ran"})");
                    yield return 1f;
                    menu = Campaign.Current.CurrentMenuContext;
                    Check(menu?.GameMenu?.StringId == "manage_alley_abandon_are_you_sure" && NativeMenuOption.Run(menu, "abandon_alley_yes", out _), $"\"Are you sure\": {menu?.GameMenu?.StringId ?? "none"}");
                    yield return 1.5f;
                    Check(alley.Owner != Hero.MainHero, $"the alley abandoned (owner {(alley.Owner == null ? "none" : alley.Owner.Name.ToString())}, state {alley.State}); menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
                }
                if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId != "town") GameMenu.SwitchToMenu("town");
                yield return 1f;
            }

            // The prison break, by native's own menus.
            WorldPrisonBreak prison = WorldPrisonBreak.Instance;
            var behaviour = Campaign.Current.GetCampaignBehavior<SandBox.CampaignBehaviors.PrisonBreakCampaignBehavior>();
            Check(prison != null && behaviour != null, "the prison break controller and native's behaviour are there");
            if (prison == null || behaviour == null) yield break;
            Hero prisoner = town.Party.PrisonRoster.GetTroopRoster().Select(e => e.Character.HeroObject).FirstOrDefault(h => h != null)
                            ?? Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h != Hero.MainHero && h.Clan != Clan.PlayerClan && !h.IsPrisoner && h.PartyBelongedTo == null && h.Clan?.Leader != h);
            if (prisoner == null) { Fail("no lord to free"); yield break; }
            if (!prisoner.IsPrisoner) TakePrisonerAction.Apply(town.Party, prisoner);
            yield return 1f;
            SetQF(behaviour, "_prisonerHero", prisoner);
            GameMenu.SwitchToMenu("start_prison_break");
            yield return 1.5f;
            MenuContext start = Campaign.Current.CurrentMenuContext;
            int goldBefore = Hero.MainHero.Gold, breaks0 = WorldPrisonBreak.Breaks;
            Check(start?.GameMenu?.StringId == "start_prison_break" && NativeMenuOption.Run(start, "start", out _), $"native's \"Start\" for {prisoner.Name} (menu {start?.GameMenu?.StringId ?? "none"})");
            for (int i = 0; i < 90 && (!prison.Running || prison.Prisoner == null); i++) yield return 1f;
            Check(WorldPrisonBreak.Breaks > breaks0 && prison.Running && prison.Prisoner != null, $"the break is on in place: {prison.Where}, {prison.Guards.Count()} guards; gold {goldBefore} -> {Hero.MainHero.Gold}");
            if (!prison.Running) yield break;
            yield return 3f;
            Agent me = _world.MainAgent;
            if (me != null && prison.Prisoner != null) me.TeleportToPosition(prison.Prisoner.Position + new Vec3(1f, 0f, 0f));
            yield return 1f;
            foreach (Agent g in prison.Guards.ToList()) g.SetAlarmState(Agent.AIStateFlag.None);   // (the test came in by teleport)
            bool talked = Interaction.InteractionHub.Instance?.TryInteract(prison.Prisoner) == true;
            Check(talked && prison.Following, $"the prisoner follows (phase 2 {prison.InEscape}, following {prison.Following})");
            yield return 2f;
            prison.TestEscape();
            for (int i = 0; i < 20 && prison.Running; i++) yield return 0.5f;
            MenuContext result = Campaign.Current.CurrentMenuContext;
            Check(!prison.Running && result?.GameMenu?.StringId == "settlement_prison_break_success", $"out with the prisoner: {WorldPrisonBreak.LastResult}; menu {result?.GameMenu?.StringId ?? "none"}");
            if (result?.GameMenu?.StringId == "settlement_prison_break_success")
            {
                Check(NativeMenuOption.Run(result, "continue", out string contWhy), $"native's Continue ({contWhy ?? "ran"})");
                yield return 2f;
            }
            Check(!prisoner.IsPrisoner, $"{prisoner.Name} is free (prisoner {prisoner.IsPrisoner}); menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            if (Campaign.Current.ConversationManager.IsConversationInProgress) foreach (float w in DriveConversation("prison break")) yield return w;
            foreach (float w in ProofLeave()) yield return w;
            GoHome();
            Check(WorldRunning(), "world running");
        }
    }
}
