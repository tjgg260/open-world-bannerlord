using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// R-146, no battle summary (switch battle_summary_in_world, 0; the user 12-02: "I don't want the battle menu summary";
    /// design: tools/design/LIVING_SIEGES.md, "No battle summary"). Native applies a fight's outcomes in PlayerEncounter's
    /// stages, run from the "encounter" menu's init; a stage that opens a screen waits for the menu to come back. With the
    /// switch on:
    /// - no end panel (OpenWorldBattles.HoldForEndPanel);
    /// - the "encounter" menu unseen from the result until the encounter is finished (SettlementPresence.IsHiddenVisitMenu);
    /// - the prisoner and freed-men screen and the item screen answered as native's "take all" (the rest go free, as when
    ///   the screen is closed), so the stages run on without a screen; the native talks with lords stay (already in the world);
    /// - a stalled encounter (a stage waiting for a menu that is not shown) stepped by PlayerEncounter.Update;
    /// - after a win, the captain walks up and reports, and the player chains or frees this fight's prisoners by word.
    /// Cut list (native kept): the ship loot screen, the "send troops" scoreboard, the defeat and captivity menus.
    /// </summary>
    public class BattleSummary : MissionLogic
    {
        public static BattleSummary Instance => Mission.Current?.GetMissionBehavior<BattleSummary>();
        public static bool On => BattleSettings.BattleSummaryInWorld;

        private const float StallSeconds = 3f, WalkUpSeconds = 25f, TalkMetres = 3.5f, ReportAfter = 2.5f;
        private const int MaxNudges = 10;

        // The fight being summed up (static: the encounter's stages run outside the mission's tick).
        private static bool _pending, _won;
        private static int _dead, _wounded, _freed, _goods, _nudges;
        private static readonly List<(CharacterObject Troop, int Count)> _taken = new List<(CharacterObject, int)>();
        private static PlayerEncounterState _lastState;
        private static float _stateSince;

        private float _t;
        private Agent _captain;
        private float _reportAt = -1f, _walkSince, _talkAt = -100f;
        private bool _talking;

        /// <summary>Counters (tests, logs).</summary>
        public static int Begun { get; private set; }
        public static int Finished { get; private set; }
        public static int Answered { get; private set; }
        /// <summary>loot_screens_take_all without the summary: the loot screens answered in the world (tests, logs).</summary>
        public static int TakenAlone { get; private set; }

        private static void Tell(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            try { InformationManager.DisplayMessage(new InformationMessage(line)); } catch (Exception) { }
        }
        public static int Nudged { get; private set; }
        public static int Reports { get; private set; }
        public static int Released { get; private set; }
        public static string LastReport { get; private set; } = "";
        public static int Prisoners { get; private set; }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>The fight's result is about to be applied (OpenWorldBattles.ApplyResult, SiegeAftermath, NavalFight): from
        /// here until the encounter is finished, its menu is unseen and its screens answered.</summary>
        public static void Begin(string from)
        {
            if (!On || OpenWorldCampaignContext.Current == null || PlayerEncounter.Current == null) return;
            _pending = true;
            _won = false;
            _dead = _wounded = _freed = _goods = _nudges = 0;
            Prisoners = 0;
            _taken.Clear();
            _lastState = PlayerEncounter.Current.EncounterState;
            _stateSince = Instance?._t ?? 0f;
            Begun++;
            Log.Info($"battle summary: {from}: the result applied unseen (encounter {_lastState})");
        }

        /// <summary>The win and our losses, read at native's loot stage: only a won fight reaches it, and the MapEvent holds
        /// its results there. (At Begin the encounter has not prepared them, and once it has finished the event is gone:
        /// run 20261202_202214 read "not won" after a victory, and the captain never came.)</summary>
        private static void ReadResult()
        {
            _won = true;
            MapEvent ev = PlayerEncounter.Battle ?? MapEvent.PlayerMapEvent;
            if (ev == null) return;
            foreach (MapEventParty p in ev.GetMapEventSide(ev.PlayerSide).Parties)
            {
                if (p.Party != PartyBase.MainParty) continue;
                _dead = p.DiedInBattle.TotalManCount;
                _wounded = p.WoundedInBattle.TotalManCount;
            }
        }

        /// <summary>SettlementPresence.IsHiddenVisitMenu: the encounter's menu while its result is applied.</summary>
        public static bool HidesMenu(MenuContext menu) => On && _pending && menu?.GameMenu?.StringId == "encounter";

        // ---- the encounter's screens, answered

        /// <summary>GameplayHost.ApplyPatches. Always in (a test word pins the switch after the load); off, the prefixes return
        /// at once (nothing pending: Begin needs the switch).</summary>
        public static void Apply(Harmony h)
        {
            if (h == null) return;
            h.Patch(AccessTools.Method(typeof(PlayerEncounter), "DoLootMembersAndPrisonersOfParty"),
                    prefix: new HarmonyMethod(typeof(BattleSummary), nameof(LootPartyPrefix)));
            // (After LootField's prefix, which lays the items on the field and empties the roster when it can.)
            h.Patch(AccessTools.Method(typeof(PlayerEncounter), "DoLootInventory"),
                    prefix: new HarmonyMethod(typeof(BattleSummary), nameof(LootInventoryPrefix)) { priority = Priority.Low });
        }

        /// <summary>Native's party screen on the freed men and the prisoners: "take all" that fits; the rest go free (native
        /// clears both rosters when its screen closes). Heroes are left to native (its own talks took them out already).</summary>
        private static void LootPartyPrefix(PlayerEncounter __instance)
        {
            if (Compat.ServeAsSoldierCompat.Serving) return;   // compat_serveassoldier: SaS skips the enlisted player's loot of men and prisoners itself
            bool alone = !_pending;   // loot_screens_take_all without the summary: no captain's report, so the player is told here
            if (!BattleReportRules.TakeAll(_pending, BattleSettings.LootScreensTakeAll, OpenWorldCampaignContext.Current != null)) return;
            try
            {
                if (!alone) ReadResult();
                PartyBase main = PartyBase.MainParty;
                int freed = Move(__instance.RosterToReceiveLootMembers, main.MemberRoster, BattleReportRules.Room(main.PartySizeLimit, main.NumberOfAllMembers), null);
                int took = Move(__instance.RosterToReceiveLootPrisoners, main.PrisonRoster, BattleReportRules.Room(main.PrisonerSizeLimit, main.NumberOfPrisoners), alone ? null : _taken);
                if (alone)
                {
                    // (12-05, the relay: a freeze after the biggest wins is worse than a skipped choice) the heroes too, so no
                    // screen opens at all: lords taken prisoner (native's TakePrisonerAction, as the screen's "take"), the
                    // player's own clan freed back into the party, any other freed hero let go after the battle.
                    var lords = new List<string>();
                    var back = new List<string>();
                    TakeHeroes(__instance, lords, back);
                    TakenAlone++;
                    Tell(BattleReportRules.TakenLine(took, freed, 0));
                    if (lords.Count > 0) Tell(BattleReportRules.LordsLine(lords));
                    if (back.Count > 0) Tell(BattleReportRules.FreedHeroesLine(back));
                    int left = __instance.RosterToReceiveLootMembers.Count + __instance.RosterToReceiveLootPrisoners.Count;
                    Log.Info($"battle summary: loot_screens_take_all: the party screen answered in the world -- {took} prisoners, {freed} freed men join; " +
                             $"lords taken {lords.Count} ({string.Join(", ", lords)}), heroes back {back.Count}{(left > 0 ? $"; {left} roster entries left to native's screen" : "")}");
                    return;
                }
                _freed += freed;
                Prisoners = took;
                Answered++;
                Log.Info($"battle summary: prisoners and freed men taken as native's take-all: {took} prisoners, {freed} freed men join" +
                         $"{(__instance.RosterToReceiveLootMembers.Count + __instance.RosterToReceiveLootPrisoners.Count > 0 ? " (heroes left to native's screen)" : "")}");
            }
            catch (Exception e) { Log.Info($"battle summary: the party loot step failed, native's screen instead: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>loot_screens_take_all: the hero entries of native's loot rosters, answered as the party screen's "take all"
        /// would: prisoners by TakePrisonerAction (its own state change, prison roster and OnHeroPrisonerTaken), the player's
        /// clan back into the main party (out of captivity first), any other freed hero released after the battle. Each hero
        /// on its own try: one that fails stays in the roster for native's screen.</summary>
        private static void TakeHeroes(PlayerEncounter pe, List<string> lords, List<string> back)
        {
            TroopRoster pris = pe.RosterToReceiveLootPrisoners;
            for (int i = pris.Count - 1; i >= 0; i--)
            {
                TroopRosterElement e = pris.GetElementCopyAtIndex(i);
                Hero h = e.Character?.HeroObject;
                if (h == null || h == Hero.MainHero) continue;
                try
                {
                    TakePrisonerAction.Apply(PartyBase.MainParty, h);
                    pris.AddToCounts(e.Character, -1);
                    lords.Add(h.Name?.ToString() ?? "?");
                }
                catch (Exception ex) { Log.Info($"battle summary: taking {h.Name} prisoner failed, native's screen: {ex.GetType().Name}: {ex.Message}"); }
            }
            TroopRoster mem = pe.RosterToReceiveLootMembers;
            for (int i = mem.Count - 1; i >= 0; i--)
            {
                TroopRosterElement e = mem.GetElementCopyAtIndex(i);
                Hero h = e.Character?.HeroObject;
                if (h == null || h == Hero.MainHero) continue;
                try
                {
                    if (h.IsPrisoner) EndCaptivityAction.ApplyByReleasedAfterBattle(h);
                    if (h.Clan == Clan.PlayerClan && h.IsAlive)
                    {
                        if (h.PartyBelongedTo != MobileParty.MainParty) AddHeroToPartyAction.Apply(h, MobileParty.MainParty);
                        back.Add(h.Name?.ToString() ?? "?");
                    }
                    mem.AddToCounts(e.Character, -1);
                }
                catch (Exception ex) { Log.Info($"battle summary: freeing {h.Name} failed, native's screen: {ex.GetType().Name}: {ex.Message}"); }
            }
        }

        /// <summary>Moves what fits of the non-hero troops of <paramref name="from"/> into <paramref name="to"/>, and lets the
        /// rest go (removed). Returns how many moved.</summary>
        private static int Move(TroopRoster from, TroopRoster to, int room, List<(CharacterObject, int)> record)
        {
            int moved = 0;
            for (int i = from.Count - 1; i >= 0; i--)
            {
                TroopRosterElement e = from.GetElementCopyAtIndex(i);
                if (e.Character == null || e.Character.IsHero) continue;
                int n = BattleReportRules.Fits(room - moved, e.Number);
                if (n > 0)
                {
                    to.AddToCounts(e.Character, n, false, Math.Min(e.WoundedNumber, n));
                    record?.Add((e.Character, n));
                    moved += n;
                }
                from.AddToCounts(e.Character, -e.Number, false, -e.WoundedNumber);
            }
            from.RemoveZeroCounts();
            return moved;
        }

        /// <summary>Native's item screen where LootField could not lay the loot out: "take all" into the party's packs.</summary>
        private static void LootInventoryPrefix(PlayerEncounter __instance)
        {
            bool alone = !_pending;
            if (!BattleReportRules.TakeAll(_pending, BattleSettings.LootScreensTakeAll, OpenWorldCampaignContext.Current != null)) return;
            try
            {
                ItemRoster loot = __instance.RosterToReceiveLootItems;
                if (loot == null || loot.Count == 0) return;
                int pieces = 0;
                ItemRoster packs = PartyBase.MainParty.ItemRoster;
                for (int i = 0; i < loot.Count; i++)
                {
                    ItemRosterElement e = loot.GetElementCopyAtIndex(i);
                    if (e.EquipmentElement.Item == null || e.Amount <= 0) continue;
                    packs.AddToCounts(e.EquipmentElement, e.Amount);
                    pieces += e.Amount;
                }
                loot.Clear();
                if (alone)
                {
                    TakenAlone++;
                    Tell(BattleReportRules.TakenLine(0, 0, pieces));
                    Log.Info($"battle summary: loot_screens_take_all: the item screen answered in the world -- {pieces} pieces into the packs");
                    return;
                }
                _goods += pieces;
                Answered++;
                Log.Info($"battle summary: {pieces} pieces of loot into the packs (native's take-all)");
            }
            catch (Exception e) { Log.Info($"battle summary: the item loot step failed, native's screen instead: {e.GetType().Name}: {e.Message}"); }
        }

        // ---- the encounter to its end, then the captain

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!On || Campaign.Current == null) return;
            try
            {
                if (_pending) Watch();
                if (_reportAt >= 0f && _t >= _reportAt) Report();
                // (The flag the opening line asks for: dropped once the talk is over, or if it never opened.)
                if (_talking && !Campaign.Current.ConversationManager.IsConversationInProgress && _t - _talkAt > 6f) _talking = false;
            }
            catch (Exception e)
            {
                Log.Info($"battle summary: tick failed: {e.GetType().Name}: {e.Message}");
                _pending = false;
                _reportAt = -1f;
            }
        }

        private void Watch()
        {
            PlayerEncounter pe = PlayerEncounter.Current;
            if (pe == null)
            {
                _pending = false;
                Finished++;
                Log.Info($"battle summary: the encounter finished ({(_won ? "won" : "not won")}; {_dead} of ours dead, {_wounded} wounded; {Prisoners} prisoners, {_freed} freed, {_goods} pieces); {Nudged} steps by hand");
                if (_won) _reportAt = _t + ReportAfter;
                return;
            }
            if (pe.EncounterState != _lastState) { _lastState = pe.EncounterState; _stateSince = _t; return; }
            if (Campaign.Current.ConversationManager.IsConversationInProgress || !(Game.Current.GameStateManager.ActiveState is MapState)) { _stateSince = _t; return; }
            if (_t - _stateSince < StallSeconds) return;
            if (_nudges >= MaxNudges)
            {
                _pending = false;
                Log.Info($"battle summary: the encounter stalled at {pe.EncounterState} after {MaxNudges} steps: its menu shown (fallback)");
                return;
            }
            _nudges++;
            Nudged++;
            _stateSince = _t;
            Log.Info($"battle summary: the encounter waits at {pe.EncounterState} with its menu unseen: stepped (PlayerEncounter.Update)");
            PlayerEncounter.Update();
        }

        private void Report()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) { _reportAt = -1f; return; }
            if (_captain == null)
            {
                _captain = CaptainNow(me);
                if (_captain == null) { _reportAt = -1f; Log.Info("battle summary: no captain to report"); return; }
                _walkSince = _t;
                Log.Info($"battle summary: {_captain.Name} comes to report");
            }
            if (!_captain.IsActive()) { _captain = null; _reportAt = -1f; return; }
            if (Campaign.Current.ConversationManager.IsConversationInProgress) { _walkSince = _t; return; }
            float d = (_captain.Position - me.Position).Length;
            if (d <= TalkMetres || _t - _walkSince > WalkUpSeconds)
            {
                _captain.DisableScriptedMovement();
                LastReport = BattleReportRules.Report(_dead, _wounded, Prisoners, _freed, _goods);
                MBTextManager.SetTextVariable("CWE_BS_REPORT", LastReport);
                _talking = true;
                _talkAt = _t;
                bool started = Conversation.OpenWorldConversations.Instance?.StartTalk(_captain) == true;
                if (started) Reports++;
                Log.Info($"battle summary: the captain reports{(started ? "" : " (the talk did not open)")}: {LastReport}");
                _captain = null;
                _reportAt = -1f;
                if (!started) _talking = false;
                return;
            }
            Vec3 to = me.Position + (_captain.Position - me.Position).NormalizedCopy() * 2.5f;
            var wp = new TaleWorlds.Engine.WorldPosition(Mission.Scene, to);
            _captain.SetScriptedPosition(ref wp, false);
        }

        /// <summary>The first companion walking with the player's host, else the first of its men (as SiegeByWord's captain).</summary>
        private static Agent CaptainNow(Agent me)
        {
            Party.PartyPresence pp = Party.PartyPresence.Instance;
            if (pp == null) return null;
            Agent first = null;
            foreach (Agent a in pp.PlayerMen)
            {
                if (a == null || !a.IsActive() || a == me) continue;
                if ((a.Character as CharacterObject)?.IsHero == true) return a;
                if (first == null) first = a;
            }
            return first;
        }

        // ---- the talk

        internal bool Talking => _talking;
        internal static bool HasPrisoners => BattleReportRules.AsksAboutPrisoners(Prisoners);

        internal void EndTalk() => _talking = false;

        /// <summary>"Let the common men go": this fight's non-hero prisoners leave the prison roster.</summary>
        internal void ReleaseTaken()
        {
            TroopRoster prison = PartyBase.MainParty.PrisonRoster;
            int n = 0;
            foreach ((CharacterObject troop, int count) in _taken)
            {
                int i = prison.FindIndexOfTroop(troop);
                if (i < 0) continue;
                int have = prison.GetElementNumber(i);
                int go = Math.Min(have, count);
                if (go <= 0) continue;
                prison.AddToCounts(troop, -go, false, -Math.Min(go, prison.GetElementWoundedNumber(i)));
                n += go;
            }
            prison.RemoveZeroCounts();
            _taken.Clear();
            Prisoners = 0;
            Released += n;
            _talking = false;
            Log.Info($"battle summary: {n} prisoners let go");
        }

        protected override void OnEndMission()
        {
            _pending = false;
            _taken.Clear();
            base.OnEndMission();
        }
    }

    /// <summary>The captain's report lines (battle_summary_in_world).</summary>
    public class BattleSummaryDialogs : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
        public override void SyncData(IDataStore dataStore) { }

        private static void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine("cwe_bs_open", "start", "cwe_bs_r", "{=!}{CWE_BS_REPORT}", () => BattleSummary.Instance?.Talking == true, null, 310);
            starter.AddPlayerLine("cwe_bs_chain", "cwe_bs_r", "cwe_bs_chain_r", "{=!}Chain them, they walk with the wagons.",
                () => BattleSummary.HasPrisoners, () => BattleSummary.Instance?.EndTalk(), 100);
            starter.AddDialogLine("cwe_bs_chain_r", "cwe_bs_chain_r", "close_window", "{=!}Aye. They'll walk.", null, null);
            starter.AddPlayerLine("cwe_bs_free", "cwe_bs_r", "cwe_bs_free_r", "{=!}Let the common men go.",
                () => BattleSummary.HasPrisoners, () => BattleSummary.Instance?.ReleaseTaken(), 90);
            starter.AddDialogLine("cwe_bs_free_r", "cwe_bs_free_r", "close_window", "{=!}Off with them, then. They won't thank us for it.", null, null);
            starter.AddPlayerLine("cwe_bs_wounded", "cwe_bs_r", "cwe_bs_wounded_r", "{=!}Good. See to the wounded.",
                null, () => BattleSummary.Instance?.EndTalk(), 80);
            starter.AddDialogLine("cwe_bs_wounded_r", "cwe_bs_wounded_r", "close_window", "{=!}At once, my lord.", null, null);
        }
    }
}
