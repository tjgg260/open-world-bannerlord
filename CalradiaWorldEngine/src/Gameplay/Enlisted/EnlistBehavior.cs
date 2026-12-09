using System;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using CalradiaWorldEngine.Gameplay.Context;
using CalradiaWorldEngine.Gameplay.Conversation;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Enlisted
{
    /// <summary>
    /// R-112 (tools/design/ENLISTED.md), slice A: serving as a soldier in a lord's army. Behind <c>enlist</c> (and <c>enlist_discharge</c> for
    /// leaving). The rules are in <see cref="ServiceRules"/> (game-free, xUnit); this is the game side:
    /// <list type="bullet">
    /// <item><b>Enlisting</b> by talk: "I want to serve in your army" to a lord who leads one. The player's party is then attached to his army
    /// (<c>MobileParty.Army</c> + <c>Army.AddPartyToMergedParties</c>, which is what native's own "join army" line does -- native's line is only offered
    /// inside one's own kingdom, so a free man is attached directly). ArmyMembership then holds the party: the campaign moves it, the world does not
    /// write the player's position into it.</item>
    /// <item><b>The record</b> (<see cref="ServiceRecord"/>) is saved as one JSON chunk; a day served is counted daily.</item>
    /// <item><b>Leaving</b>: a discharge asked of the lord (<see cref="ServiceRules.Decide"/>: honourable after the term, a release before it in a
    /// town, refused in the field); the army ending (told by native's ArmyDispersed); and leaving it any other way (the leash, the hidden "Leave Army")
    /// is desertion: crime rating with his kingdom (OutlawPatrols then ride), relation with the lord down, nothing owed.</item>
    /// </list>
    /// Slice A does no pay days, kit or ranks (slices B and C): the day's pay accrues in the record and is settled when he leaves.
    /// </summary>
    internal sealed class EnlistBehavior : CampaignBehaviorBase
    {
        public static EnlistBehavior Instance { get; private set; }

        /// <summary>The record while serving; null otherwise.</summary>
        public ServiceRecord Record;

        private bool _leaving;          // our own leaving is running: the army events it causes are not a second event
        private bool _leash;            // ArmyMembership is taking the player out of the army for straying

        /// <summary>The switch is on and the player is serving.</summary>
        public static bool Serving => BattleSettings.Enlist && Instance?.Record != null;

        public static int Today => (int)CampaignTime.Now.ToDays;

        public EnlistBehavior() { Instance = this; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDaily);
            CampaignEvents.ArmyDispersed.AddNonSerializedListener(this, OnArmyDispersed);
            CampaignEvents.OnPartyLeftArmyEvent.AddNonSerializedListener(this, OnPartyLeftArmy);
            CampaignEvents.TickEvent.AddNonSerializedListener(this, OnTick);
        }

        public override void SyncData(IDataStore dataStore)
        {
            // (nothing is written while not serving: a save made with the switch off, or by someone who never enlisted, carries no key)
            string json = dataStore.IsSaving && Record != null ? JsonConvert.SerializeObject(Record) : null;
            if (!dataStore.IsSaving || json != null) dataStore.SyncData("cwe_enlisted", ref json);
            if (dataStore.IsLoading)
            {
                Instance = this;
                try { Record = string.IsNullOrEmpty(json) ? null : JsonConvert.DeserializeObject<ServiceRecord>(json); }
                catch (Exception) { Record = null; }
            }
        }

        // ---------------------------------------------------------------- who may enlist

        internal static EnlistContext ContextFor(Hero lord)
        {
            MobileParty lp = lord?.PartyBelongedTo;
            Army army = lp?.Army;
            Kingdom k = lord?.MapFaction as Kingdom;
            Clan pc = Clan.PlayerClan;
            MobileParty mp = MobileParty.MainParty;
            return new EnlistContext
            {
                AlreadyServing = Instance?.Record != null,
                PlayerIsPrisoner = Hero.MainHero.IsPrisoner,
                LordHasArmy = army != null,
                LordIsArmyLeader = army != null && army.LeaderParty == lp,
                PlayerKingdomId = pc.Kingdom?.StringId,
                LordKingdomId = k?.StringId,
                AtWarWithLordKingdom = k != null && k.IsAtWarWith(pc.MapFaction),
                CrimeRating = k != null ? (int)k.MainHeroCrimeRating : 0,
                ArmyParties = army?.Parties.Count ?? 0,
                ArmyPartyCap = 0,                         // native sets no cap on the parties of an army
                MenUnderPlayer = mp == null ? 0 : mp.MemberRoster.TotalRegulars,
            };
        }

        /// <summary>Why this lord would not take the player (None = he would).</summary>
        public static Refusal Peek(Hero lord) => ServiceRules.Refuse(ContextFor(lord));

        /// <summary>Enlists the player with the lord (a talk's consequence, and what a test calls after the talk has said yes).
        /// Returns the refusal, None when it is done.</summary>
        public Refusal TryEnlist(Hero lord)
        {
            Refusal r = Peek(lord);
            if (r != Refusal.None) return r;
            MobileParty mp = MobileParty.MainParty;
            Army army = lord.PartyBelongedTo.Army;
            Record = new ServiceRecord
            {
                LordStringId = lord.StringId,
                ArmyKey = army.Name?.ToString() ?? "",
                KingdomStringId = (lord.MapFaction as Kingdom)?.StringId ?? "",
                DayEnlisted = Today,
            };
            mp.Army = army;
            army.AddPartyToMergedParties(mp);
            Log.Info($"enlist: the player enlisted with {lord.Name} ({Record.KingdomStringId}), army of {army.Parties.Count} parties, day {Record.DayEnlisted}; attached to {mp.AttachedTo?.Name}");
            InformationManager.DisplayMessage(new InformationMessage($"You have taken the oath to {lord.Name}. Fall in with the column."));
            return Refusal.None;
        }

        // ---------------------------------------------------------------- leaving

        /// <summary>Settles the end of service by <paramref name="cause"/>: pay, relation, crime, the record cleared, the party taken out of the army.
        /// <see cref="Leaving.Refused"/> changes nothing (a discharge asked for in the field).</summary>
        public Leaving Leave(LeaveCause cause, bool armyInSettlement, bool detach = true)
        {
            ServiceRecord rec = Record;
            if (rec == null) return Leaving.Refused;
            int today = Today;
            Leaving how = ServiceRules.Decide(cause, rec, today, armyInSettlement);
            if (how == Leaving.Refused) return how;
            _leaving = true;
            try
            {
                Hero lord = MBObjectManager.Instance.GetObject<Hero>(rec.LordStringId) ?? Hero.FindFirst(h => h.StringId == rec.LordStringId);
                // (MBObjectManager.GetObject<Hero> found nobody in run 20261116_182403 -- the discharge paid 0 -- and the kingdom's crime rating did not
                // move in 20261116_185325: both by the lists the game itself keeps, as the dialogue's own context reads them.)
                Kingdom k = string.IsNullOrEmpty(rec.KingdomStringId) ? null : Kingdom.All.FirstOrDefault(x => x.StringId == rec.KingdomStringId) ?? lord?.MapFaction as Kingdom;
                int pay = ServiceRules.PayAtLeaving(how, rec);
                int paid = 0;
                if (pay > 0 && lord != null && lord.IsAlive)
                {
                    paid = Math.Max(0, Math.Min(pay, lord.Gold));
                    if (paid > 0) GiveGoldAction.ApplyBetweenCharacters(lord, Hero.MainHero, paid, true);
                }
                if (how == Leaving.Desertion)
                {
                    if (k != null) ChangeCrimeRatingAction.Apply(k, ServiceRules.DesertionCrimeRating(rec.Rank), false);
                    if (lord != null) ChangeRelationAction.ApplyPlayerRelation(lord, ServiceRules.DesertionRelation(rec.Rank), true, false);
                }
                Log.Info($"enlist: left by {cause} -> {how}; {rec.DaysServed} days, rank {rec.Rank}, owed {rec.PayOwed}, paid {paid} of {pay} (lord {(lord != null ? lord.Name + (lord.IsAlive ? ", has " + lord.Gold : ", dead") : "NOT FOUND as " + rec.LordStringId)})" +
                         (how == Leaving.Desertion ? $", crime +{ServiceRules.DesertionCrimeRating(rec.Rank)}" : ""));
                InformationManager.DisplayMessage(new InformationMessage(Say(how, paid)));
                Record = null;
                MobileParty mp = MobileParty.MainParty;
                if (detach && mp?.Army != null) { ExitArmyMenu(); mp.Army = null; }
            }
            finally { _leaving = false; _leash = false; }
            return how;
        }

        private static string Say(Leaving how, int paid)
        {
            switch (how)
            {
                case Leaving.Honourable: return $"You are discharged with honour{(paid > 0 ? $", with {paid} denars" : "")}.";
                case Leaving.Released: return $"You are released from service{(paid > 0 ? $", with {paid} denars of your pay" : "")}.";
                case Leaving.Dismissal: return "You are dismissed from the army.";
                default: return "You are a deserter.";
            }
        }

        /// <summary>ArmyMembership, just before it takes the player out of the army for straying past the leash.</summary>
        public static void OnLeash()
        {
            ExitArmyMenu();
            if (Instance != null && Instance.Record != null) Instance._leash = true;
        }

        /// <summary>Takes the player out of native's "army_wait" menu before his party leaves the army. The menu's tick (PlayerArmyWaitBehavior.
        /// ArmyWaitMenuTick) switches or exits when the generic state menu is no longer army_wait, and then reads MainParty.Army.LeaderParty: with the
        /// army already null that is a NullReferenceException (run 20261117_045859: once per leaving, caught by the world's tick guard). Native's own
        /// "Leave Army" ends the menu first; code that sets Army = null has to as well.</summary>
        internal static void ExitArmyMenu()
        {
            try
            {
                MenuContext ctx = Campaign.Current?.CurrentMenuContext;
                if (ctx?.GameMenu?.StringId != "army_wait") return;
                ctx.GameMenu.EndWait();
                GameMenu.ExitToLast();
            }
            catch (Exception e) { Log.Info($"enlist: leaving the army_wait menu failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void OnArmyDispersed(Army army, Army.ArmyDispersionReason reason, bool isPlayersArmy)
        {
            if (Record == null || _leaving || !BattleSettings.Enlist) return;
            if (!isPlayersArmy && army != MobileParty.MainParty?.Army) return;
            // (native tells this before the parties leave: the record is settled here, the Army = null that follows is then no event)
            bool lordFell = reason == Army.ArmyDispersionReason.ArmyLeaderIsDead || reason == Army.ArmyDispersionReason.LeaderPartyRemoved;
            Leave(lordFell ? LeaveCause.LordFell : LeaveCause.ArmyEnded, false, detach: false);   // (native takes the party out itself next)
        }

        private void OnPartyLeftArmy(MobileParty party, Army army)
        {
            if (Record == null || _leaving || party != MobileParty.MainParty || !BattleSettings.Enlist) return;
            // Out of the army by any road but ours or its end: the leash, or native's own "Leave Army": desertion.
            Leave(LeaveCause.LeftWithoutLeave, false);
        }

        // ---------------------------------------------------------------- the days

        // ---------------------------------------------------------------- the army's fights

        private int _fightCheckAt;   // (Environment.TickCount: the tick's own dt is the campaign's and can be tiny under real pacing -- run 20261117_033310 never reached its check)
        private MapEvent _askedFor;
        private int _asks;
        private bool _wasFighting, _tickSeen;
        private int _diagAt;

        /// <summary>The fight count of the record, and the encounters this adapter started (the test words read them).</summary>
        public static int FightsJoined { get; private set; }

        /// <summary>Native puts an attached member in the army's MapEvent but starts no encounter for him (that is the map screen's own part,
        /// and there is none here): the lord's fight would stay open round the player's party with nobody to fight it. Run 20261116_182403:
        /// the band attacked the lord, MapEvent FieldBattle with 3 parties, the player's party in it, InPlayerFight false for 60 s. The player's
        /// own encounter is started with the foe's leader, as native's RestartPlayerEncounter does, and OpenWorldBattles takes it from there;
        /// a fought fight is counted in the record.</summary>
        private void OnTick(float dt)
        {
            if (Record == null || !BattleSettings.Enlist) { FightTick(false); return; }   // (not serving: the early return only)
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            FightTick(false);
            long d = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            CampaignCostTicks += d;
            CampaignCostCalls++;
            if (d > CampaignCostWorst) CampaignCostWorst = d;
        }

        /// <summary>The main-thread cost of the campaign-tick listener while serving, in Stopwatch ticks (the test word reports it).</summary>
        public static long CampaignCostTicks, CampaignCostWorst;
        public static int CampaignCostCalls;

        public static string CampaignCost(out double meanMs)
        {
            double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            meanMs = CampaignCostCalls == 0 ? 0.0 : CampaignCostTicks * f / CampaignCostCalls;
            return $"{CampaignCostCalls} calls, mean {meanMs:F4} ms, worst {CampaignCostWorst * f:F3} ms";
        }

        private int _campaignCalls, _missionCalls, _aliveAt;

        /// <summary>The adapter's work: from the campaign tick and, as the one that is surely called in the world, from the mission tick
        /// (EnlistInLine.Holds, via PartyOrders). Run 20261117_035944 saw the campaign tick's handler run once and never again.</summary>
        internal void FightTick(bool fromMission)
        {
            if (!Compat.ServeAsSoldierRules.FightAdapterRuns(Record != null && BattleSettings.Enlist, Compat.ServeAsSoldierCompat.StandsDown)) { _wasFighting = false; return; }
            if (fromMission) _missionCalls++; else _campaignCalls++;
            if (!_tickSeen) { _tickSeen = true; Log.Info("enlist: the fight adapter is ticking"); }
            if (Environment.TickCount - _aliveAt >= 0)
            {
                _aliveAt = Environment.TickCount + 15000;
                MapEvent me0 = MobileParty.MainParty?.MapEvent;
                Log.Info($"enlist: adapter alive ({_campaignCalls} campaign ticks, {_missionCalls} mission ticks); MapEvent {(me0 != null ? me0.EventType.ToString() : "none")}, in player fight {OpenWorldCampaignContext.InPlayerFight}");
            }
            bool now = OpenWorldCampaignContext.InPlayerFight;
            if (_wasFighting && !now)
            {
                if (Record != null) Record.Fights++;
                Log.Info($"enlist: a fight fought in the army ({(Record != null ? Record.Fights.ToString() : "SaS serves him")} in all)");
            }
            _wasFighting = now;
            if (Environment.TickCount - _fightCheckAt < 0) return;
            _fightCheckAt = Environment.TickCount + 500;
            MobileParty mp = MobileParty.MainParty;
            MapEvent ev = mp?.MapEvent;
            if (ev != null && Environment.TickCount - _diagAt >= 0)
            {
                _diagAt = Environment.TickCount + 10000;   // (what stands round the player's party while it is in a MapEvent: why the adapter does or does not act)
                Log.Info($"enlist: the player's party is in a MapEvent ({ev.EventType}, {ev.InvolvedParties.Count()} parties, finalized {ev.IsFinalized}); attached {mp.AttachedTo != null}; " +
                         $"encounter {(PlayerEncounter.Current != null ? "OPEN (" + (PlayerEncounter.EncounteredParty?.Name.ToString() ?? "none") + ", menu " + (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "none") + ")" : "none")}; in player fight {now}");
            }
            if (ev == null || mp.AttachedTo == null || PlayerEncounter.Current != null || now || ev.IsFinalized) { if (ev == null) { _askedFor = null; _asks = 0; _diagAt = Environment.TickCount; } return; }
            if (ev.EventType != MapEvent.BattleTypes.FieldBattle) return;
            if (_askedFor != ev) { _askedFor = ev; _asks = 0; }
            if (_asks >= 3) return;
            _asks++;
            BattleSideEnum other = ev.PlayerSide == BattleSideEnum.Attacker ? BattleSideEnum.Defender : BattleSideEnum.Attacker;
            PartyBase foe = ev.GetLeaderParty(other);
            if (foe == null) return;
            Log.Info($"enlist: the army's fight ({ev.EventType}, {ev.InvolvedParties.Count()} parties) has the player's party in it and no encounter: starting his against {foe.Name} (try {_asks})");
            // Native's own call for a main party that is already in a MapEvent (the encounter menu's on_init makes it): PlayerEncounter.Init() starts
            // the encounter if there is none and takes its fields from the MapEvent's two leaders. (EncounterManager.StartPartyEncounter(MainParty,
            // foe) threw a NullReferenceException in run 20261117_043811 -- the encounter half made, the fight taken over by OpenWorldBattles, and its
            // result then failed in PlayerEncounter.SetPlayerVictoriousInternal.) OpenWorldBattles.StartBattles takes the fight in place from there.
            try { PlayerEncounter.Init(); FightsJoined++; }
            catch (Exception e) { Log.Info($"enlist: the player's encounter for the army's fight failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void OnDaily()
        {
            if (Record == null || !BattleSettings.Enlist) return;
            if (MobileParty.MainParty?.AttachedTo == null)
            {
                // Out of the army without an event reaching us (a save made in an older state, an army dispersed with the switch off).
                Leave(LeaveCause.ArmyEnded, false);
                return;
            }
            ServiceRules.EarnDay(Record);
        }

        // ---------------------------------------------------------------- the talk

        private static Hero Lord => Hero.OneToOneConversationHero;

        private static bool LordLeadsArmy()
        {
            Hero h = Lord;
            return h != null && h.Clan != Clan.PlayerClan && h.PartyBelongedTo?.Army != null && h.PartyBelongedTo.Army.LeaderParty == h.PartyBelongedTo;
        }

        private static bool Own() => Instance?.Record != null && Lord != null && Lord.StringId == Instance.Record.LordStringId;

        private static string Refused(Refusal r)
        {
            switch (r)
            {
                case Refusal.AtWar:
                case Refusal.OtherKingdom:
                    return "You? Your people are no friends of ours, or you serve another crown. Be on your way.";
                case Refusal.Wanted:
                    return "There is a price on your head in my realm. I will not feed you in my army.";
                case Refusal.LeadsMen:
                    return "You have men of your own. Hand them over to someone you trust, or leave them in a garrison, and come to me then. I take single soldiers.";
                case Refusal.ArmyFull:
                    return "The army is full. Try me another time.";
                default:
                    return "Not now.";
            }
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // Enlisting.
            starter.AddPlayerLine("cwe_enlist_ask", "hero_main_options", "cwe_enlist_reply",
                "{=!}I want to serve in your army, as a common soldier.",
                () => BattleSettings.Enlist && Instance?.Record == null && LordLeadsArmy(), null);
            starter.AddDialogLine("cwe_enlist_yes", "cwe_enlist_reply", "lord_pretalk",
                "{=!}Another pair of hands. Fall in with the column and do as the sergeant says. Keep up, or you will be counted a deserter.",
                () => Peek(Lord) == Refusal.None, () => TryEnlist(Lord));
            starter.AddDialogLine("cwe_enlist_no", "cwe_enlist_reply", "lord_pretalk",
                "{=!}{ENLIST_REFUSAL}",
                () =>
                {
                    Refusal r = Peek(Lord);
                    if (r == Refusal.None) return false;
                    MBTextManager.SetTextVariable("ENLIST_REFUSAL", Refused(r));
                    return true;
                }, null);
            // Asking for a discharge.
            starter.AddPlayerLine("cwe_discharge_ask", "hero_main_options", "cwe_discharge_reply",
                "{=!}I would like my discharge.",
                () => BattleSettings.Enlist && BattleSettings.EnlistDischarge && Own(), null);
            starter.AddDialogLine("cwe_discharge_refused", "cwe_discharge_reply", "lord_pretalk",
                "{=!}Not while the army is in the field. Ask me again when we are in a town, or when your term is served.",
                () => Decide() == Leaving.Refused, null);
            starter.AddDialogLine("cwe_discharge_given", "cwe_discharge_reply", "lord_pretalk",
                "{=!}{DISCHARGE_WORDS}",
                () =>
                {
                    Leaving how = Decide();
                    if (how == Leaving.Refused) return false;
                    MBTextManager.SetTextVariable("DISCHARGE_WORDS", how == Leaving.Honourable
                        ? "You have served well. Take your pay and go with my thanks."
                        : how == Leaving.Dismissal ? "Your record is bad. You are dismissed." : "Your term is not served, but I will let you go. Take what is owed you.");
                    return true;
                },
                () => Instance?.Leave(LeaveCause.AskedDischarge, InTown()));
        }

        private static bool InTown() => Lord?.PartyBelongedTo?.CurrentSettlement != null;

        private static Leaving Decide() => Instance?.Record == null ? Leaving.Refused : ServiceRules.Decide(LeaveCause.AskedDischarge, Instance.Record, Today, InTown());
    }
}
