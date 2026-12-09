using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_living_economy (tools/design/COMPAT_LIVING_ECONOMY.md, workstream 8): reads Bannerlord Living Economy's numbers (ISKL,
    /// Nexus 10796, module BetterEconomy, 1.5.0) so the world can show them. Only when its DLL is loaded. We never reference, edit or
    /// ship it: every type and member is found by name once (<see cref="TryStart"/>); if one is missing the bridge stays off and the
    /// log names it. It only reads (no Harmony patch), so it cannot change what the mod does.
    /// <list type="bullet">
    /// <item>what a town is short of (TownEconomyCampaignBehavior.GetTopDeficits: item, stock, target, severity = deficit / target);</item>
    /// <item>what a caravan carries (CaravanCampaignBehavior.TryGetData: its specialty);</item>
    /// <item>how many people a settlement has (EconomySaveBehavior.TryGetPopulation) and its active events (EconomicEventCampaignBehavior).</item>
    /// </list>
    /// Reads are cached for two seconds per visited town and for the campaign day for the population median, so nothing is called per
    /// frame; the reflection is cached MethodInfo / FieldInfo calls, a few a visit.
    /// </summary>
    public static class LivingEconomyBridge
    {
        private const double CacheSeconds = 2.0;

        private static bool _probed, _loaded, _ok;
        private static string _why = "not started";
        private static PropertyInfo _townInst, _caravanInst, _eventInst, _saveInst, _eventsProp, _popTotal;
        private static MethodInfo _getTop, _tryCaravan, _tryPop;
        private static FieldInfo _dItem, _dActual, _dTarget, _dSeverity, _cSpec, _eType, _eTarget;

        /// <summary>Tests: how many reads of the mod's numbers the bridge made, and its last error.</summary>
        public static int Reads { get; private set; }
        public static string LastError { get; private set; } = "";

        /// <summary>BetterEconomy.dll is loaded (its town behaviour's type is known; looked up once).</summary>
        public static bool Loaded
        {
            get
            {
                if (!_probed) { _loaded = AccessTools.TypeByName("BetterEconomy.Behaviors.TownEconomyCampaignBehavior") != null; _probed = true; }
                return _loaded;
            }
        }

        /// <summary>The bridge is on and every member it reads was found.</summary>
        public static bool Active => _ok && BattleSettings.CompatLivingEconomy;

        public static string Why => _why;

        /// <summary>A new or loaded campaign: the last game's caches are dropped (static state survives a load).</summary>
        public static void Reset()
        {
            _snap = null; _crowdTown = null; _median = 0f; _medianDay = -1;
            Reads = 0; LastError = "";
        }

        /// <summary>Finds the mod's members. Called once a campaign start (GameplayHost, under SystemGuard).</summary>
        public static void TryStart()
        {
            _ok = false;
            if (!BattleSettings.CompatLivingEconomy) { _why = "compat_living_economy is 0"; return; }
            if (!Loaded) { _why = "Living Economy is not loaded"; Log.Info("living economy: Living Economy is not loaded; the bridge stays off"); return; }
            try
            {
                Type town = Need("BetterEconomy.Behaviors.TownEconomyCampaignBehavior"), caravan = Need("BetterEconomy.Behaviors.CaravanCampaignBehavior"),
                     events = Need("BetterEconomy.Behaviors.EconomicEventCampaignBehavior"), save = Need("BetterEconomy.Behaviors.EconomySaveBehavior"),
                     deficit = Need("BetterEconomy.Core.TownItemDeficit"), cdata = Need("BetterEconomy.Core.CaravanData"),
                     erec = Need("BetterEconomy.Core.EconomicEventRecord"), pop = Need("BetterEconomy.Core.SettlementPopulation");
                _townInst = Prop(town, "Instance"); _caravanInst = Prop(caravan, "Instance"); _eventInst = Prop(events, "Instance"); _saveInst = Prop(save, "Instance");
                _getTop = Method(town, "GetTopDeficits", typeof(Settlement));
                _tryCaravan = Method(caravan, "TryGetData", typeof(MobileParty));
                _tryPop = save.GetMethod("TryGetPopulation", new[] { typeof(Settlement), pop.MakeByRefType() }) ?? throw new MissingMemberException("EconomySaveBehavior.TryGetPopulation(Settlement, out SettlementPopulation)");
                _eventsProp = Prop(events, "ActiveEvents");
                _popTotal = Prop(pop, "Total");
                _dItem = Field(deficit, "ItemId"); _dActual = Field(deficit, "ActualStock"); _dTarget = Field(deficit, "TargetStock"); _dSeverity = Field(deficit, "Severity");
                _cSpec = Field(cdata, "Specialty");
                _eType = Field(erec, "TypeValue"); _eTarget = Field(erec, "TargetSettlementId");
                _ok = true;
                _why = "on";
                Log.Info("living economy: the bridge is on (Living Economy's deficits, caravans, population and events found)");
            }
            catch (Exception e)
            {
                _ok = false;
                _why = $"{e.GetType().Name}: {e.Message}";
                Log.Info($"living economy: the bridge stays off -- {_why}");
            }
        }

        private static Type Need(string name) => AccessTools.TypeByName(name) ?? throw new MissingMemberException("type " + name);
        private static PropertyInfo Prop(Type t, string n) => t.GetProperty(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance) ?? throw new MissingMemberException($"{t.Name}.{n}");
        private static FieldInfo Field(Type t, string n) => t.GetField(n, BindingFlags.Public | BindingFlags.Instance) ?? throw new MissingMemberException($"{t.Name}.{n}");
        private static MethodInfo Method(Type t, string n, Type arg) => t.GetMethod(n, new[] { arg }) ?? throw new MissingMemberException($"{t.Name}.{n}({arg.Name})");

        private static void Fail(Exception e)
        {
            LastError = $"{e.GetType().Name}: {e.Message}";
            Log.Info($"living economy: a read failed -- {LastError}");
        }

        private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        // ---------------------------------------------------------------- what a town is short of

        private sealed class Snap
        {
            public string Town;
            public double At;
            public readonly Dictionary<ItemCategory, float> Ratio = new Dictionary<ItemCategory, float>();
            public float FoodSeverity;
            public int Event;
        }

        private static Snap _snap;

        private static Snap SnapOf(Settlement town)
        {
            if (!Active || town == null || !town.IsTown) return null;
            double now = Now();
            if (_snap != null && _snap.Town == town.StringId && now - _snap.At < CacheSeconds) return _snap;
            Snap s = _snap != null && _snap.Town == town.StringId ? _snap : new Snap { Town = town.StringId };
            s.Ratio.Clear();
            s.FoodSeverity = 0f;
            s.Event = LivingEconomyRules.EvNone;
            try
            {
                object beh = _townInst.GetValue(null, null);
                if (beh != null && _getTop.Invoke(beh, new object[] { town }) is IEnumerable list)
                {
                    foreach (object d in list)
                    {
                        string id = (string)_dItem.GetValue(d);
                        ItemObject item = string.IsNullOrEmpty(id) ? null : MBObjectManager.Instance.GetObject<ItemObject>(id);
                        ItemCategory cat = item?.ItemCategory;
                        if (cat == null) continue;
                        float sev = (float)_dSeverity.GetValue(d);
                        float ratio = LivingEconomyRules.RatioFromSeverity(sev);
                        if (!s.Ratio.TryGetValue(cat, out float seen) || ratio < seen) s.Ratio[cat] = ratio;
                        if (item.IsFood && sev > s.FoodSeverity) s.FoodSeverity = sev;
                    }
                }
                s.Event = EventAtRead(town);
                Reads++;
            }
            catch (Exception e) { Fail(e); }
            s.At = now;
            _snap = s;
            return s;
        }

        /// <summary>Living Economy's stock over target for a category in a town, when it has the category among the goods the town is short of
        /// (otherwise false, and the caller keeps native's supply over demand).</summary>
        public static bool TryRatio(Settlement town, ItemCategory category, out float ratio)
        {
            ratio = 1f;
            Snap s = SnapOf(town);
            return s != null && category != null && s.Ratio.TryGetValue(category, out ratio);
        }

        /// <summary>The worst severity (0..1) of any food the town is short of; false when the bridge is off.</summary>
        public static bool TryFoodSeverity(Settlement town, out float severity)
        {
            Snap s = SnapOf(town);
            severity = s?.FoodSeverity ?? 0f;
            return s != null;
        }

        // ---------------------------------------------------------------- caravans

        /// <summary>A caravan's specialty (LivingEconomyRules.General..RawMaterials), or -1 when the mod does not know the party.</summary>
        public static int SpecialtyOf(MobileParty party)
        {
            if (!Active || party == null) return -1;
            try
            {
                object beh = _caravanInst.GetValue(null, null);
                object data = beh == null ? null : _tryCaravan.Invoke(beh, new object[] { party });
                Reads++;
                return data == null ? -1 : Convert.ToInt32(_cSpec.GetValue(data));
            }
            catch (Exception e) { Fail(e); return -1; }
        }

        // ---------------------------------------------------------------- people and events

        private static float _median;
        private static int _medianDay = -1;
        private static string _crowdTown;
        private static float _crowd = 1f;
        private static double _crowdAt;

        private static float PeopleOf(Settlement s)
        {
            object beh = _saveInst.GetValue(null, null);
            if (beh == null) return 0f;
            object[] args = { s, null };
            if (!(bool)_tryPop.Invoke(beh, args) || args[1] == null) return 0f;
            return (float)_popTotal.GetValue(args[1], null);
        }

        private static int EventAtRead(Settlement town)
        {
            object beh = _eventInst.GetValue(null, null);
            if (beh == null || !(_eventsProp.GetValue(beh, null) is IEnumerable list)) return LivingEconomyRules.EvNone;
            int best = LivingEconomyRules.EvNone;
            foreach (object e in list)
            {
                if ((string)_eTarget.GetValue(e) != town.StringId) continue;
                int t = (int)_eType.GetValue(e);
                if (LivingEconomyRules.EventCrowd(t) > LivingEconomyRules.EventCrowd(best) || best == LivingEconomyRules.EvNone) best = t;
            }
            return best;
        }

        /// <summary>How crowded a town's square is against the middle town's (1.0 when the bridge is off or the town is not known):
        /// LivingEconomyRules.Crowd of its people and its active event. Read at most every two seconds.</summary>
        public static float CrowdOf(Settlement town)
        {
            if (!Active || town == null || !town.IsTown) return 1f;
            double now = Now();
            if (_crowdTown == town.StringId && now - _crowdAt < CacheSeconds) return _crowd;
            try
            {
                int day = (int)CampaignTime.Now.ToDays;
                if (_medianDay != day)
                {
                    var all = new List<float>();
                    foreach (Settlement s in Settlement.All) if (s.IsTown) { float p = PeopleOf(s); if (p > 0f) all.Add(p); }
                    all.Sort();
                    _median = all.Count == 0 ? 0f : all[all.Count / 2];
                    _medianDay = day;
                }
                Snap sn = SnapOf(town);
                _crowd = LivingEconomyRules.Crowd(PeopleOf(town), _median, sn?.Event ?? LivingEconomyRules.EvNone);
                Reads++;
            }
            catch (Exception e) { Fail(e); _crowd = 1f; }
            _crowdTown = town.StringId;
            _crowdAt = now;
            return _crowd;
        }
    }
}
