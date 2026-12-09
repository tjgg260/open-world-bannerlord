using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_sas_world: reads Serve as Soldier through its own public API (<c>ServeAsSoldier.Compat.SaSPublicApi</c>, ApiVersion 1), by type name
    /// and reflection, nothing referenced. The few internal members a wage hold needs (<c>EnlistmentBehavior.WageRaise</c> and <c>LordCanPay</c>,
    /// <c>EnlistmentState.DailyWage</c>) are read the same way; if any is missing the pay part alone stays off. We never load or edit its files.
    /// </summary>
    internal static class SaSBridge
    {
        public const string HarmonyId = "ServeAsSoldier.Harmony";

        private static PropertyInfo _isEnlisted;
        private static MethodInfo _getSnapshot, _wageRaise, _lordCanPay;
        private static FieldInfo _dailyWage;
        private static FieldInfo _fRank, _fOfficer, _fRankName, _fXp, _fXpNext, _fWage, _fDuty, _fTermLeft, _fSince, _fHost, _fLord;

        /// <summary>The public API was found at version 1.</summary>
        public static bool Ready { get; private set; }
        /// <summary>The members a wage hold needs were found too.</summary>
        public static bool WageReady { get; private set; }

        public struct Snap
        {
            public bool Ok, Officer;
            public string RankName, DutyId;
            public int Rank, Xp, XpForNext, DailyWage, TermDaysLeft, DaysServed;
            public MobileParty Host;
            public Hero Lord;
        }

        public static void Detect()
        {
            Ready = WageReady = false;
            lock (_events) _events.Clear();
            if (!ServeAsSoldierCompat.StandsDown) return;
            try
            {
                Type api = AccessTools.TypeByName("ServeAsSoldier.Compat.SaSPublicApi");
                Type snap = AccessTools.TypeByName("ServeAsSoldier.Compat.SaSServiceSnapshot");
                if (api == null || snap == null) { Log.Info("compat: Serve as Soldier has no public API here: its world part stays off (compat_sas_world)"); return; }
                FieldInfo ver = AccessTools.Field(api, "ApiVersion");
                int version = ver != null ? Convert.ToInt32(ver.GetRawConstantValue() ?? ver.GetValue(null)) : -1;
                if (version != 1) { Log.Info($"compat: Serve as Soldier's API is version {version}, not 1: its world part stays off (compat_sas_world)"); return; }
                _isEnlisted = AccessTools.Property(api, "IsPlayerEnlisted");
                _getSnapshot = AccessTools.Method(api, "GetSnapshot");
                _fRank = AccessTools.Field(snap, "Rank"); _fOfficer = AccessTools.Field(snap, "IsOfficer"); _fRankName = AccessTools.Field(snap, "RankName");
                _fXp = AccessTools.Field(snap, "Xp"); _fXpNext = AccessTools.Field(snap, "XpForNextRank"); _fWage = AccessTools.Field(snap, "DailyWage");
                _fDuty = AccessTools.Field(snap, "DutyId"); _fTermLeft = AccessTools.Field(snap, "TermDaysLeft"); _fSince = AccessTools.Field(snap, "EnlistedSince");
                _fHost = AccessTools.Field(snap, "HostParty"); _fLord = AccessTools.Field(snap, "Lord");
                if (_isEnlisted == null || _getSnapshot == null || _fRank == null || _fOfficer == null || _fRankName == null || _fXp == null || _fXpNext == null ||
                    _fWage == null || _fDuty == null || _fTermLeft == null || _fSince == null || _fHost == null || _fLord == null)
                { Log.Info("compat: Serve as Soldier's API is not as expected: its world part stays off (compat_sas_world)"); return; }
                Ready = true;
                Type eb = AccessTools.TypeByName("ServeAsSoldier.Core.EnlistmentBehavior"), st = AccessTools.TypeByName("ServeAsSoldier.Core.EnlistmentState");
                _wageRaise = eb != null ? AccessTools.Method(eb, "WageRaise", Type.EmptyTypes) : null;
                _lordCanPay = eb != null ? AccessTools.Method(eb, "LordCanPay") : null;
                _dailyWage = st != null ? AccessTools.Field(st, "DailyWage") : null;
                WageReady = _wageRaise != null && _lordCanPay != null && _dailyWage != null;
                _conversation = st != null ? AccessTools.Field(st, "Conversation") : null;
                if (!_subscribed)
                {
                    EventInfo ev = api.GetEvent("ServiceEvent", BindingFlags.Public | BindingFlags.Static);
                    MethodInfo on = typeof(SaSBridge).GetMethod(nameof(OnServiceEvent), BindingFlags.Static | BindingFlags.NonPublic);
                    if (ev != null && on != null)
                    {
                        try { ev.AddEventHandler(null, Delegate.CreateDelegate(ev.EventHandlerType, on)); _subscribed = true; }
                        catch (Exception e) { Log.Info($"compat: Serve as Soldier's ServiceEvent could not be heard: {e.GetType().Name}: {e.Message}"); }
                    }
                }
                Log.Info($"compat: Serve as Soldier's world part is on (API v1; wage hold {(WageReady ? "possible" : "NOT possible: its pay stays daily")}) (compat_sas_world)");
            }
            catch (Exception e)
            {
                Ready = WageReady = false;
                Log.Info($"compat: reading Serve as Soldier's API failed, its world part stays off: {e.GetType().Name}: {e.Message}");
            }
        }

        private static FieldInfo _conversation;
        private static bool _subscribed;
        private static readonly Queue<(string Id, string Outcome, string Sergeant)> _events = new Queue<(string, string, string)>();

        /// <summary>SaS's ServiceEvent (promoted, service_ended, ...), heard once per process. The sergeant's name is taken now, while the host party still stands.</summary>
        private static void OnServiceEvent(string eventId, string outcomeId, string summary, IReadOnlyList<Hero> heroes)
        {
            try
            {
                if (eventId != "promoted" && eventId != "service_ended") return;
                string sgt = SaSPeople.SergeantName();
                lock (_events) { if (_events.Count < 16) _events.Enqueue((eventId, outcomeId ?? "", sgt)); }
            }
            catch (Exception) { }
        }

        /// <summary>The oldest event waiting (promoted / service_ended with its outcome), or false.</summary>
        public static bool TryTakeEvent(out string id, out string outcome, out string sergeant)
        {
            lock (_events)
            {
                if (_events.Count > 0) { (id, outcome, sergeant) = _events.Dequeue(); return true; }
            }
            id = outcome = sergeant = "";
            return false;
        }

        /// <summary>Sets SaS's conversation state (its weaponsmith talk starts when it says "weaponsmith"); false when the field is missing.</summary>
        public static bool SetConversation(string value)
        {
            if (_conversation == null) return false;
            try { _conversation.SetValue(null, value); return true; }
            catch (Exception) { return false; }
        }

        /// <summary>Clears the state again, but only if it is still the one we set (SaS's own talks clear theirs).</summary>
        public static void ClearConversationIf(string value)
        {
            try { if (_conversation != null && (_conversation.GetValue(null) as string) == value) _conversation.SetValue(null, ""); }
            catch (Exception) { }
        }

        /// <summary>The player is enlisted with SaS now.</summary>
        public static bool IsEnlisted
        {
            get
            {
                if (!Ready) return false;
                try { return (bool)_isEnlisted.GetValue(null); }
                catch (Exception) { return false; }
            }
        }

        /// <summary>SaS's own account of the service (null fields when it is not enlisted).</summary>
        public static Snap Snapshot()
        {
            var s = new Snap();
            if (!Ready) return s;
            try
            {
                object o = _getSnapshot.Invoke(null, null);
                if (o == null) return s;
                s.Ok = true;
                s.Rank = (int)_fRank.GetValue(o);
                s.Officer = (bool)_fOfficer.GetValue(o);
                s.RankName = (_fRankName.GetValue(o) as TextObject)?.ToString() ?? "";
                s.Xp = (int)_fXp.GetValue(o);
                s.XpForNext = (int)_fXpNext.GetValue(o);
                s.DailyWage = (int)_fWage.GetValue(o);
                s.DutyId = _fDuty.GetValue(o) as string ?? "";
                s.TermDaysLeft = (int)_fTermLeft.GetValue(o);
                var since = (CampaignTime)_fSince.GetValue(o);
                s.DaysServed = Math.Max(0, (int)(CampaignTime.Now.ToDays - since.ToDays));
                s.Host = _fHost.GetValue(o) as MobileParty;
                s.Lord = _fLord.GetValue(o) as Hero;
            }
            catch (Exception) { s = new Snap(); }
            return s;
        }

        /// <summary>What SaS adds to the clan's income for the wage today (its three lines are the stored daily wage and the raise), and
        /// whether the lord can pay it: exactly the amount to hold back, or 0.</summary>
        public static int WageNow()
        {
            if (!WageReady) return 0;
            try
            {
                if (!(bool)_lordCanPay.Invoke(null, null)) return 0;
                return Math.Max(0, (int)_dailyWage.GetValue(null) + (int)_wageRaise.Invoke(null, null));
            }
            catch (Exception) { return 0; }
        }
    }
}
