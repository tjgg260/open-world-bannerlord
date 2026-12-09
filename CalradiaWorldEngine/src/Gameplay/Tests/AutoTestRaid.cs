using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Interaction;
using CalradiaWorldEngine.Gameplay.Menus;
using CalradiaWorldEngine.Gameplay.Raids;
using CalradiaWorldEngine.Gameplay.Settlements;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:raid (VC2; start at or near a village, e.g. "livingnew town_EN1 1 play:raid"): vc2_raids on for the run.
        /// <list type="number">
        /// <item>raid: the nearest neutral village, walked into; a villager threatened with a weapon drawn (the native
        /// hostile-action menu over the world); "Raid the village" and its Continue; the militia fought in place (no
        /// second mission); the looting walked (its wait menu unseen, the hit points falling, houses burning, the
        /// player's men at the houses, the villagers gone); the wait key's skip to the end; the native outcome (village
        /// looted, loot and gold, relations, war) and back in the world;</item>
        /// <item>defend: bandits raiding another village near the player (its militia gone, the raid MapEvent made
        /// directly); their looters shown; "Defend the village" on one -- the native join menu over the world, "Help
        /// the defenders", the fight in place, the village saved;</item>
        /// <item>forage: "force supplies" at a third neutral village (the same menu), the goods taken, its people indoors;
        /// then unarmed, "Buy products" from a villager at a friendly village (the market screen).</item>
        /// </list>
        /// Every menu id and option seen is recorded, so one run maps the native flow on v1.5.5 + War Sails.
        /// </summary>
        private IEnumerable<float> Raid()
        {
            BattleSettings.Override("vc2_raids", "1");
            RaidPresence raids = RaidPresence.Instance;
            SettlementPresence presence = SettlementPresence.Instance;
            InteractionHub hub = InteractionHub.Instance;
            Townsfolk folk = _world.GetMissionBehavior<Townsfolk>();
            Check(raids != null && presence != null && hub != null, $"raid presence in the world ({raids != null}), settlement presence ({presence != null}), interaction hub ({hub != null})");
            Check(GameplayHost.Patched.Any(p => p.Contains("StartVillageBattleMission")) && GameplayHost.Patched.Any(p => p.Contains("OpenBattleMission")),
                  $"the land-raid opener patched ({string.Join(", ", GameplayHost.Patched.Where(p => p.Contains("Village") || p.Contains("OpenBattleMission")))})");
            Check(InteractionHub.Registered.Any(h => h.Id == "village") && InteractionHub.Registered.Any(h => h.Id == "defend"),
                  $"village and defend prompts registered ({string.Join(", ", InteractionHub.Registered.Select(h => h.Id))})");
            if (raids == null || presence == null || hub == null) yield break;
            GoHome();
            yield return 2f;

            // ------------------------------------------------------------ 1. raid
            Settlement village = NearestVillage(s => !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && s.MapFaction != Hero.MainHero.MapFaction, presence);
            Check(village != null, $"a neutral village to raid: {village?.Name} ({village?.MapFaction?.Name}, hearth {village?.Village?.Hearth:F0}, militia {village?.Militia:F0})");
            if (village == null) yield break;
            int healthy = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            if (healthy < 80) MobileParty.MainParty.MemberRoster.AddToCounts(Hero.MainHero.Culture.BasicTroop, 80 - healthy);
            if (village.MapFaction.NotAttackableByPlayerUntilTime.IsFuture)
            {
                Record($"  {village.MapFaction.Name} was not attackable until {village.MapFaction.NotAttackableByPlayerUntilTime} (a new game's grace): cleared for the test");
                village.MapFaction.NotAttackableByPlayerUntilTime = CampaignTime.Zero;
            }
            foreach (float w in WalkInto(village, presence)) yield return w;
            Check(presence.Inside == village && Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "village",
                  $"in {village.Name} on foot (inside {presence.Inside?.Name}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, unseen {SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)})");
            if (presence.Inside != village) yield break;
            Agent villager = null;
            for (int i = 0; i < 60 && villager == null; i++)
            {
                villager = Villagers(village, folk).OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
                if (villager == null) yield return 0.5f;
            }
            // (By night its people keep indoors -- routines: the menu is then reached directly, below.)
            if (villager == null && CampaignTime.Now.IsNightTime) Record($"  (night: no villager out to threaten; cast {People.SettlementPeople.Instance?.People.Count() ?? 0})");
            else Check(villager != null, $"a villager to threaten ({villager?.Name}; passers-by {folk?.Count(village.StringId) ?? 0}, cast {People.SettlementPeople.Instance?.People.Count() ?? 0})");
            int gold0 = Hero.MainHero.Gold, items0 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
            var notables = village.Notables.ToList();
            float relation0 = notables.Count == 0 ? 0f : (float)notables.Average(n => Hero.MainHero.GetRelation(n));
            float hearth0 = village.Village.Hearth;
            Agent me = _world.MainAgent;
            me.WieldInitialWeapons();
            yield return 1f;
            Record($"  weapon drawn: {me.GetPrimaryWieldedItemIndex()}");
            bool threatened = false;
            if (villager != null)
            {
                me.TeleportToPosition(villager.Position + (me.Position - villager.Position).NormalizedCopy() * 1.6f);
                yield return 0.5f;
                string prompt = hub.Prompt(villager);
                Check(prompt != null && prompt.Contains("Threaten"), $"the prompt on {villager.Name} with a weapon drawn: \"{prompt}\"");
                threatened = hub.TryInteract(villager);
            }
            if (!threatened)
            {
                Record($"  (threatened through the menu option directly: {NativeMenuOption.Run(Campaign.Current.CurrentMenuContext, "hostile_action", out string why)} {why})");
            }
            yield return 1f;
            MenuContext menu = Campaign.Current.CurrentMenuContext;
            Check(menu?.GameMenu?.StringId == "village_hostile_action" && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null,
                  $"the hostile-action menu over the world (menu {menu?.GameMenu?.StringId ?? "none"}, view {(Menus.OpenWorldMenuView.Instance?.MenuViewContext != null ? "up" : "NONE")})");
            RecordOptions(menu);
            Check(NativeMenuOption.Run(menu, "raid_village", out string raidWhy), $"\"Raid the village\" ({raidWhy ?? "ran"})");
            yield return 1f;
            menu = Campaign.Current.CurrentMenuContext;
            RecordOptions(menu);
            string cont = menu?.GameMenu?.StringId == "raid_village_resist" ? "raid_village_resist_continue" : "raid_village_no_resist_continue";
            int keptOff0 = RaidPatches.KeptOff;
            Check(NativeMenuOption.Run(menu, cont, out string contWhy), $"{menu?.GameMenu?.StringId}: Continue ({contWhy ?? "ran"}) -- the raid starts");
            Record($"  after Continue: menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, MapEvent {MobileParty.MainParty.MapEvent?.EventType.ToString() ?? "none"}, " +
                   $"defenders {MobileParty.MainParty.MapEvent?.DefenderSide.TroopCount ?? 0}, at war {village.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)}");
            // The militia fight, in place.
            me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;
            me.SetMortalityState(Agent.MortalityState.Immortal);   // (takes blows, never dies: an Invulnerable player is a target native AI stands off from -- the raid fights stalled with every defender on agent 0)
            for (int i = 0; i < 12 && !OpenWorldCampaignContext.InPlayerFight && !raids.PlayerRaiding; i++) yield return 0.5f;
            bool fought = OpenWorldCampaignContext.InPlayerFight;
            Record($"  militia fight in place: {fought} (defenders {MobileParty.MainParty.MapEvent?.DefenderSide.TroopCount ?? 0})");
            for (int i = 0; i < 720 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
            if (fought) Record($"  fight over: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome}");
            // (Native's aftermath -- its prisoner or loot screen -- may be over the world at once: no second mission is what counts.)
            Check(Mission.Current == _world && !_world.MissionEnded && !Game.Current.GameStateManager.GameStates.OfType<MissionState>().Any(m => m.CurrentMission != _world), $"no second mission: still the world (land-raid opener calls kept off {RaidPatches.KeptOff - keptOff0})");
            // The encounter menu's own way on to the looting.
            var seen = new List<string>();
            foreach (float w in DriveRaidMenus(() => raids.PlayerRaiding, seen, "raid", "continue")) yield return w;
            foreach (string s in seen) Record("  " + s);
            Check(raids.PlayerRaiding, $"the looting is walked (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}, MapEvent {MobileParty.MainParty.MapEvent?.EventType.ToString() ?? "none"})");
            if (_world.MainAgent != null)
            {
                _world.MainAgent.Controller = AgentControllerType.Player;
                _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
            }
            if (raids.PlayerRaiding)
            {
                menu = Campaign.Current.CurrentMenuContext;
                Check(menu?.GameMenu?.StringId == RaidPresence.RaidMenu && SettlementPresence.IsHiddenVisitMenu(menu) && Menus.OpenWorldMenuView.Instance?.MenuViewContext == null,
                      $"\"{menu?.GameMenu?.StringId}\" unseen, nothing over the world");
                float hp0 = village.SettlementHitPoints;
                int fled0 = folk?.Fled ?? 0;
                CampaignTime t0 = CampaignTime.Now;
                yield return 45f;
                Check(CampaignTime.Now > t0 && village.SettlementHitPoints < hp0,
                      $"time runs while walking the raid: {t0} -> {CampaignTime.Now}, hit points {hp0:F2} -> {village.SettlementHitPoints:F2} (progress {raids.Progress:P0})");
                Check(raids.LootersSent > 0 && raids.PlayerLooters > 0, $"the player's men loot the houses ({raids.PlayerLooters} at it, {raids.LootersSent} sent)");
                Check(raids.Progress < 0.05f || raids.Burning(village) > 0, $"houses burn with the hit points: {raids.Burning(village)} fires at {raids.Progress:P0} ({raids.FiresLit} lit)");
                Check((folk?.Count(village.StringId) ?? 0) == 0 || (folk?.Fled ?? 0) > fled0, $"the villagers run ({(folk?.Fled ?? 0) - fled0} fled, {folk?.Count(village.StringId) ?? 0} left)");
                // The wait key: the native wait shown, time skips to the end.
                raids.ShowWait(true);
                yield return 2f;
                menu = Campaign.Current.CurrentMenuContext;
                Check(menu?.GameMenu?.StringId == RaidPresence.RaidMenu && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null,
                      $"the wait key shows the native raid wait over the world (menu {menu?.GameMenu?.StringId ?? "none"}, wait active {menu?.GameMenu?.IsWaitActive})");
                for (int i = 0; i < 240 && raids.PlayerRaiding; i++) yield return 1f;
                Record($"  after the wait: village {village.Village.VillageState}, hit points {village.SettlementHitPoints:F2}, fires {raids.Burning(village)} (lit {raids.FiresLit}), menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"}");
            }
            seen.Clear();
            foreach (float w in DriveRaidMenus(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen, "continue", "leave")) yield return w;
            foreach (string s in seen) Record("  " + s);
            float relation1 = notables.Count == 0 ? 0f : (float)notables.Average(n => Hero.MainHero.GetRelation(n));
            int items1 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
            Check(village.Village.VillageState == Village.VillageStates.Looted, $"{village.Name} looted (state {village.Village.VillageState}, hearth {hearth0:F0} -> {village.Village.Hearth:F0})");
            Check(items1 > items0 || Hero.MainHero.Gold > gold0, $"plunder: items {items0} -> {items1}, gold {gold0} -> {Hero.MainHero.Gold}");
            Check(notables.Count == 0 || relation1 < relation0, $"relation with {village.Name}'s notables {relation0:F1} -> {relation1:F1}; at war with {village.MapFaction.Name}: {village.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction)}");
            Check(seen.Any(s => s.Contains("village_player_raid_ended") || s.Contains("village_looted")) || Campaign.Current.CurrentMenuContext == null, "the native outcome shown, then back to the world");
            Check(PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && WorldRunning(), $"back in the world (encounter {(PlayerEncounter.Current != null ? "OPEN" : "closed")}, menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");

            // ------------------------------------------------------------ 2. defend
            foreach (float w in Settle()) yield return w;
            // (No party staying in it: one there defends it, and the raid is a battle with no looters to show -- integration run
            // 2026-10-18, 29 defenders at Seordas.)
            Settlement village2 = NearestVillage(s => s != village && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && s.Parties.All(p => p.IsMilitia), presence);
            MobileParty bandits = BringBandits(20);
            Check(village2 != null && bandits != null, $"a village to defend: {village2?.Name}; raiders {bandits?.Name} ({bandits?.MemberRoster.TotalHealthyCount})");
            if (village2 != null && bandits != null)
            {
                village2.Militia = 0f;
                bandits.Position = new CampaignVec2(village2.Position.ToVec2(), true);
                MapEvent raid = null;
                try { raid = RaidEventComponent.CreateRaidEvent(bandits.Party, village2.Party).MapEvent; }
                catch (Exception e) { Fail($"  the bandits' raid not made: {e.GetType().Name}: {e.Message}"); }
                Record($"  {bandits.Name} raid {village2.Name}: MapEvent {raid?.EventType.ToString() ?? "none"}, defenders {raid?.DefenderSide.TroopCount ?? -1}, village {village2.Village.VillageState}");
                presence.GateOf(village2, out Vec2 c2, out Vec2 g2);
                Vec2 outside = c2 + (g2 - c2).Normalized() * 60f;
                _world.MainAgent.TeleportToPosition(Ground(outside));
                for (int i = 0; i < 30 && raids.AiLooters == 0; i++) yield return 1f;
                Check(raids.AiLooters > 0, $"the raiders' looters shown at {village2.Name} ({raids.AiLooters}; AI raids shown {raids.AiRaidsShown})");
                Agent looter = raids.AiLooterAgents.OrderBy(a => (a.Position - _world.MainAgent.Position).LengthSquared).FirstOrDefault();
                if (looter != null)
                {
                    _world.MainAgent.TeleportToPosition(looter.Position + (_world.MainAgent.Position - looter.Position).NormalizedCopy() * 1.8f);
                    yield return 0.5f;
                    string prompt = hub.Prompt(looter);
                    Check(prompt != null && prompt.Contains("Defend"), $"the prompt on a looter: \"{prompt}\" (can defend: {raids.CanDefend(looter, out string dwhy)} {dwhy})");
                    bool joined = hub.TryInteract(looter) || raids.Defend(looter, out _);
                    yield return 1f;
                    menu = Campaign.Current.CurrentMenuContext;
                    Check(joined && menu?.GameMenu?.StringId == "join_encounter" && Menus.OpenWorldMenuView.Instance?.MenuViewContext != null,
                          $"the native join menu over the world ({raids.LastDefend})");
                    RecordOptions(menu);
                    if (menu?.GameMenu?.StringId == "join_encounter")
                    {
                        Check(NativeMenuOption.Run(menu, "join_encounter_help_defenders", out string hwhy), $"\"Help the defenders\" ({hwhy ?? "ran"})");
                        me = _world.MainAgent;
                        me.Controller = AgentControllerType.AI;
                        me.SetMortalityState(Agent.MortalityState.Immortal);   // (takes blows, never dies: an Invulnerable player is a target native AI stands off from -- the raid fights stalled with every defender on agent 0)
                        for (int i = 0; i < 20 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
                        Check(OpenWorldCampaignContext.InPlayerFight, $"the defence fought in place (looters left outside the fight {raids.AiLooters})");
                        // (Up to 5 minutes: Seordas' defence of 59 against 22 took nearly 4, and the 3-minute wait read the fight
                        // before's outcome -- combined run 2026-10-20.)
                        for (int i = 0; i < 600 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
                        Record($"  fight over: {_world.GetMissionBehavior<OpenWorldBattles>()?.LastOutcome}{(OpenWorldCampaignContext.InPlayerFight ? " (STILL ON after 5 min)" : "")}");
                        seen.Clear();
                        foreach (float w in DriveRaidMenus(() => PlayerEncounter.Current == null && Campaign.Current.CurrentMenuContext == null && Game.Current.GameStateManager.ActiveState is MissionState, seen, "continue", "capture", "leave")) yield return w;
                        foreach (string s in seen) Record("  " + s);
                        Check(!bandits.IsActive || bandits.MapEvent == null, $"{village2.Name} saved: raiders {(bandits.IsActive ? $"{bandits.MemberRoster.TotalHealthyCount} standing" : "destroyed")}, village {village2.Village.VillageState}");
                        if (_world.MainAgent != null)
                        {
                            _world.MainAgent.Controller = AgentControllerType.Player;
                            _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
                        }
                    }
                }
            }

            // ------------------------------------------------------------ 3. forage
            foreach (float w in Settle()) yield return w;
            Settlement village3 = NearestVillage(s => s != village && s != village2 && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction) && s.MapFaction != Hero.MainHero.MapFaction, presence);
            Check(village3 != null, $"a village to force supplies from: {village3?.Name} ({village3?.MapFaction?.Name})");
            if (village3 != null)
            {
                if (village3.MapFaction.NotAttackableByPlayerUntilTime.IsFuture) village3.MapFaction.NotAttackableByPlayerUntilTime = CampaignTime.Zero;
                // (A fight the player's side wins: 58 militia beat a column worn by the steps before -- integration run 2026-10-18.)
                if (village3.Militia > 10f) { Record($"  (militia {village3.Militia:F0} -> 10 for the step)"); village3.Militia = 10f; }
                foreach (float w in WalkInto(village3, presence)) yield return w;
                int items2 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
                menu = Campaign.Current.CurrentMenuContext;
                string fwhy = "not in the village";
                bool threatened3 = presence.Inside == village3 && NativeMenuOption.Run(menu, "hostile_action", out fwhy);
                Check(threatened3, $"in {village3.Name}, the hostile-action menu ({fwhy ?? "ran"})");
                yield return 1f;
                menu = Campaign.Current.CurrentMenuContext;
                Check(NativeMenuOption.Run(menu, "force_peasants_to_give_supplies", out string swhy), $"\"Force peasants to give you goods\" ({swhy ?? "ran"})");
                yield return 1f;
                Check(RaidPresence.Emptied(village3.StringId), $"{village3.Name}'s people keep indoors (alarmed)");
                menu = Campaign.Current.CurrentMenuContext;
                RecordOptions(menu);
                string fcont = menu?.GameMenu?.StringId == "force_supplies_resist" ? "force_supplies_resist_continue" : "force_supplies_no_resist_continue";
                NativeMenuOption.Run(menu, fcont, out _);
                yield return 1f;
                // The people resisted (a village not worn down by the steps before): native's encounter menu -- the player
                // attacks, as one would (combined run 2026-10-20: "Leave" was taken and nothing was forced, 73 -> 70).
                menu = Campaign.Current.CurrentMenuContext;
                if (menu?.GameMenu?.StringId == "encounter" && NativeMenuOption.Run(menu, "attack", out string awhy)) Record("  the villagers resist: Attack!");
                me = _world.MainAgent;
                me.Controller = AgentControllerType.AI;
                me.SetMortalityState(Agent.MortalityState.Immortal);   // (takes blows, never dies: an Invulnerable player is a target native AI stands off from -- the raid fights stalled with every defender on agent 0)
                for (int i = 0; i < 8 && !OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
                for (int i = 0; i < 720 && OpenWorldCampaignContext.InPlayerFight; i++) yield return 0.5f;
                if (_world.MainAgent != null)
                {
                    _world.MainAgent.Controller = AgentControllerType.Player;
                    _world.MainAgent.SetMortalityState(Agent.MortalityState.Mortal);
                }
                seen.Clear();
                foreach (float w in DriveRaidMenus(() => Game.Current.GameStateManager.ActiveState is MissionState &&
                                                         (Campaign.Current.CurrentMenuContext == null || SettlementPresence.IsHiddenVisitMenu(Campaign.Current.CurrentMenuContext)), seen, "supplies", "continue", "leave"))
                    yield return w;
                foreach (string s in seen) Record("  " + s);
                int items3 = MobileParty.MainParty.ItemRoster.Sum(e => e.Amount);
                Check(items3 > items2, $"goods taken: items {items2} -> {items3}; village {village3.Village.VillageState}, hit points {village3.SettlementHitPoints:F2}");
                Check(WorldRunning(), $"back in the world (menu {Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none"})");
                foreach (float w in Settle()) yield return w;
            }
            // Buying at a friendly village, unarmed.
            Settlement market = village2 != null && village2.Village.VillageState == Village.VillageStates.Normal ? village2 :
                NearestVillage(s => s != village && s != village3 && !s.MapFaction.IsAtWarWith(MobileParty.MainParty.MapFaction), presence);
            if (market != null)
            {
                foreach (float w in WalkInto(market, presence)) yield return w;
                me = _world.MainAgent;
                me.TryToSheathWeaponInHand(Agent.HandIndex.MainHand, Agent.WeaponWieldActionType.Instant);
                me.TryToSheathWeaponInHand(Agent.HandIndex.OffHand, Agent.WeaponWieldActionType.Instant);
                yield return 1f;
                Agent seller = null;
                for (int i = 0; i < 40 && seller == null; i++)
                {
                    seller = folk?.People(market.StringId).Where(a => a.IsActive()).OrderBy(a => (a.Position - me.Position).LengthSquared).FirstOrDefault();
                    if (seller == null) yield return 0.5f;
                }
                if (seller != null)
                {
                    me.TeleportToPosition(seller.Position + (me.Position - seller.Position).NormalizedCopy() * 1.6f);
                    yield return 0.5f;
                    string prompt = hub.Prompt(seller);
                    bool bought = hub.TryInteract(seller);
                    yield return 2f;
                    bool screen = Game.Current.GameStateManager.ActiveState is InventoryState;
                    Check(bought && screen, $"unarmed at {market.Name}: \"{prompt}\" opens the village market ({Game.Current.GameStateManager.ActiveState?.GetType().Name})");
                    if (screen) InventoryScreenHelper.CloseScreen(false);
                    yield return 2f;
                }
                else Record($"  no passer-by at {market.Name} to buy from");
                foreach (float w in Settle()) yield return w;
            }
            Record($"  raids: {raids.Raids} walked, fires lit {raids.FiresLit} / out {raids.FiresOut}, looters {raids.LootersSent}, AI looters {raids.AiLootersSpawned}, defends {raids.Defends}, " +
                   $"called off {raids.CalledOff}, wait toggles {raids.WaitToggles}, land-raid missions kept off {RaidPatches.KeptOff}");
            GoHome();
        }

        /// <summary>The nearest village of ours (a centre in the world) in its normal state that fits.</summary>
        private static Settlement NearestVillage(Func<Settlement, bool> fits, SettlementPresence presence)
        {
            Vec2 here = MobileParty.MainParty.Position.ToVec2();
            return Settlement.All.Where(s => s.IsVillage && s.Village.VillageState == Village.VillageStates.Normal && s.MapFaction != null && s.Party.MapEvent == null &&
                                             presence.GateOf(s, out _, out _) && fits(s))
                .OrderBy(s => (s.Position.ToVec2() - here).LengthSquared).FirstOrDefault();
        }

        private IEnumerable<float> WalkInto(Settlement s, SettlementPresence presence)
        {
            presence.GateOf(s, out Vec2 centre, out _);
            foreach (float w in MountTrace.Dismount(_world.MainAgent, Record)) yield return w;   // (the real dismount: never a faded horse)
            _world.MainAgent.TeleportToPosition(Ground(centre));
            yield return 2f;   // (the column re-shown at the player first, if it was out of range: then nothing to bring)
            BringColumn();
            for (int i = 0; i < 40 && presence.Inside != s; i++) yield return 0.5f;
            yield return 3f;   // its people stream in
        }

        private static IEnumerable<Agent> Villagers(Settlement s, Townsfolk folk)
        {
            IEnumerable<Agent> passers = folk?.People(s.StringId) ?? Enumerable.Empty<Agent>();
            IEnumerable<Agent> cast = People.SettlementPeople.Instance?.People.Select(p => p.Agent) ?? Enumerable.Empty<Agent>();
            return passers.Concat(cast).Where(a => a != null && a.IsActive() && !(a.Character is CharacterObject c && c.IsHero));
        }

        private void RecordOptions(MenuContext menu)
        {
            if (menu?.GameMenu == null) { Record("  (no menu)"); return; }
            GameMenuManager gm = Campaign.Current.GameMenuManager;
            int n = gm.GetVirtualMenuOptionAmount(menu);
            Record($"  menu {menu.GameMenu.StringId}: " + string.Join(" | ", Enumerable.Range(0, n).Select(k =>
                $"{gm.GetVirtualGameMenuOption(menu, k).IdString}{(gm.GetMenuOptionConditionsHold(menu, k) ? "" : " (off)")}")));
        }

        /// <summary>Plays menus and screens through, preferring options whose id contains the given words in order,
        /// until <paramref name="until"/> holds (every menu and choice recorded).</summary>
        private IEnumerable<float> DriveRaidMenus(Func<bool> until, List<string> seen, params string[] prefer)
        {
            for (int i = 0; i < 24; i++)
            {
                if (until()) yield break;
                // (A fight still on: no menu choice under it -- a "Leave" there ends the battle unfought; integration run
                // 2026-10-18, the forced-supplies fight outlasted its wait.)
                if (OpenWorldCampaignContext.InPlayerFight) { yield return 1f; continue; }
                GameState top = Game.Current.GameStateManager.ActiveState;
                if (top is InventoryState inv)
                {
                    // As a player would: everything offered taken, then Done (forced supplies come as this screen; closed
                    // empty, nothing was taken -- integration run 2026-10-19).
                    int took = 0;
                    var logic = inv.InventoryLogic;
                    if (logic != null)
                    {
                        foreach (ItemRosterElement e in logic.GetElementsInRoster(InventoryLogic.InventorySide.OtherInventory).ToList())
                        {
                            if (e.Amount <= 0) continue;
                            logic.AddTransferCommand(TransferCommand.Transfer(e.Amount, InventoryLogic.InventorySide.OtherInventory, InventoryLogic.InventorySide.PlayerInventory,
                                                                              e, EquipmentIndex.None, EquipmentIndex.None, CharacterObject.PlayerCharacter));
                            took += e.Amount;
                        }
                    }
                    seen.Add($"loot screen (took {took})");
                    InventoryScreenHelper.CloseScreen(false);
                    yield return 2f;
                    continue;
                }
                if (top is PartyState) { seen.Add("party screen"); PartyScreenHelper.CloseScreen(false, false); yield return 2f; continue; }
                if (Campaign.Current.ConversationManager.IsConversationInProgress) { seen.Add("conversation"); foreach (float w in DriveConversation("raid")) yield return w; continue; }
                MenuContext menu = Campaign.Current.CurrentMenuContext;
                if (menu == null || SettlementPresence.IsHiddenVisitMenu(menu)) { yield return 1f; continue; }
                GameMenuManager gm = Campaign.Current.GameMenuManager;
                int n = gm.GetVirtualMenuOptionAmount(menu);
                var ok = Enumerable.Range(0, n).Where(k => gm.GetMenuOptionConditionsHold(menu, k) && gm.GetVirtualGameMenuOption(menu, k).IsEnabled).ToList();
                int Rank(int k)
                {
                    string id = gm.GetVirtualGameMenuOption(menu, k).IdString;
                    int r = Array.FindIndex(prefer, p => id.Contains(p));
                    return r < 0 ? prefer.Length : r;
                }
                int pick = ok.OrderBy(Rank).DefaultIfEmpty(-1).First();
                if (pick < 0) { seen.Add($"menu {menu.GameMenu.StringId}: no option"); yield return 1f; continue; }
                seen.Add($"menu {menu.GameMenu.StringId}: {gm.GetVirtualGameMenuOption(menu, pick).IdString} \"{gm.GetVirtualMenuOptionText(menu, pick)}\"");
                menu.InvokeConsequence(pick);
                yield return 2f;
            }
        }
    }
}
