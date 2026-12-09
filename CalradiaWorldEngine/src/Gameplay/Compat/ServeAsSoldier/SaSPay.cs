using System;
using CalradiaWorldEngine.Gameplay.Audio;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_sas_world, <c>sas_paymaster</c>: SaS adds the soldier's wage to the player clan's daily income (three lines on
    /// <c>DefaultClanFinanceModel.CalculateClanIncomeInternal</c>). Here that wage is held back (one line takes the same amount off again, after SaS's
    /// postfix) and kept in a ledger (<see cref="SaSPayLedger"/>); the paymaster pays it out weekly into the player's hand. A pay day the player
    /// is away from is entered after two days (the sergeant says so), a discharge pays all that is owed: no coin is ever lost. The hold is only
    /// made when SaS's own postfix is on that method and its internals were found; otherwise SaS's daily wage stands and the ledger stays empty.
    /// </summary>
    internal sealed class SaSPayBehavior : CampaignBehaviorBase
    {
        public static SaSPayBehavior Instance { get; private set; }
        public SaSPayLedger Ledger = new SaSPayLedger();
        private static bool _held;
        private static int _heldHour = -1000;
        public static int Counted, Entered, Discharged;

        public SaSPayBehavior() { Instance = this; }

        /// <summary>The wage is being held back (SaS's postfix is there and ours ran after it this day).</summary>
        public static bool Holding => _held;

        /// <summary>Once per session (campaign start): patches the clan income after SaS's own postfix. Not made when SaS has none there.</summary>
        public static void Apply(Harmony h)
        {
            _held = false;
            if (h == null || !SaSBridge.WageReady || !BattleSettings.SasPaymaster) return;
            try
            {
                var income = AccessTools.Method(typeof(DefaultClanFinanceModel), "CalculateClanIncomeInternal");
                if (income == null) { Log.Info("compat: the clan income method was not found: SaS's wage stays daily (sas_paymaster)"); return; }
                var info = Harmony.GetPatchInfo(income);
                bool sasThere = false;
                if (info != null) foreach (var p in info.Postfixes) if (p.owner == SaSBridge.HarmonyId) sasThere = true;
                if (!sasThere) { Log.Info("compat: Serve as Soldier has no postfix on the clan income: its wage stays as it is (sas_paymaster)"); return; }
                if (!Patched)
                {
                    h.Patch(income, postfix: new HarmonyMethod(typeof(SaSPayBehavior), nameof(HoldWage)) { priority = Priority.Last, after = new[] { SaSBridge.HarmonyId } });
                    Patched = true;
                }
                _held = true;
                Log.Info("compat: SaS's daily wage is held for the paymaster (sas_paymaster)");
            }
            catch (Exception e)
            {
                _held = false;
                Log.Info($"compat: holding SaS's wage failed, its wage stays daily: {e.GetType().Name}: {e.Message}");
            }
        }

        private static bool Patched;

        /// <summary>After SaS's own lines: the same amount off again, so the wage does not arrive daily; the ledger earns it instead.</summary>
        private static void HoldWage(Clan clan, ref ExplainedNumber goldChange)
        {
            try
            {
                if (!_held || clan == null || clan != Clan.PlayerClan || !BattleSettings.SasPaymaster || !SaSBridge.IsEnlisted) return;
                int w = SaSBridge.WageNow();
                if (w <= 0) return;
                goldChange.Add(-w, new TextObject("{=!}Pay held for the paymaster"), null);
                _heldHour = (int)CampaignTime.Now.ToHours;
            }
            catch (Exception) { }
        }

        /// <summary>The hold was in force in the last 30 hours (the income is read every day and by the screens): the ledger may earn the wage.</summary>
        private static bool HeldRecently => _held && (int)CampaignTime.Now.ToHours - _heldHour <= 30;

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDaily);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourly);
        }

        public override void SyncData(IDataStore dataStore)
        {
            string s = Ledger.Serialize();
            dataStore.SyncData("cwe_sas_pay", ref s);
            if (dataStore.IsLoading) Ledger = SaSPayLedger.Parse(s);
        }

        public static int Today => (int)CampaignTime.Now.ToDays;

        private void OnDaily()
        {
            try
            {
                if (!SaSBridge.Ready) return;
                if (SaSBridge.IsEnlisted)
                {
                    Ledger.Begin(Today);
                    if (HeldRecently) Ledger.Accrue(SaSBridge.WageNow());
                    if (Ledger.Decide(Today, false) == SaSPayLedger.Action.CreditEntered)
                    {
                        int n = Ledger.Take(Today, true);
                        Credit(n);
                        Entered++;
                        Say(SaSPeople.SergeantName() + ": \"" + SaSWorldText.EnteredPay(n) + "\"");
                        Log.Info($"sas pay: a pay day missed, {n} denars entered (sas_paymaster)");
                    }
                }
            }
            catch (Exception e) { Log.Info($"sas pay: the daily tick failed: {e.GetType().Name}: {e.Message}"); }
        }

        private void OnHourly()
        {
            try
            {
                if (!SaSBridge.Ready || SaSBridge.IsEnlisted || Ledger.Owed <= 0) return;
                int n = Ledger.Discharge(Today);
                Credit(n);
                Discharged++;
                Say(SaSWorldText.LastPay(n));
                Log.Info($"sas pay: service over, {n} denars paid out (sas_paymaster)");
            }
            catch (Exception e) { Log.Info($"sas pay: the discharge payout failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>The player takes his pay from the paymaster's table.</summary>
        public int CollectAtTable()
        {
            int n = Ledger.Take(Today, false);
            Credit(n);
            Counted++;
            return n;
        }

        private static void Credit(int amount)
        {
            if (amount > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, amount, true);
        }

        internal static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text));
    }
}
