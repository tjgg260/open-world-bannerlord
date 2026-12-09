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
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// compat_customspawns: optional compatibility with the Custom Spawns API (Nexus 411) and its content packs (Calradia at War).
    /// Nothing here runs unless the switch is on and CustomSpawns.dll is loaded. Every hook is a Harmony patch by type name: there is
    /// no reference to their DLL, and we never bundle or edit it (nor its config: the user plays it at multiplier 6).
    /// <list type="bullet">
    /// <item>The night's spawns stepped over frames. Theirs (SpawnBehaviour.RegularSpawn) rolls every entry in one hourly tick: at
    /// multiplier 6 on an empty map ~49 party creations in one frame (est. 25-100 ms). A prefix takes the call over and steps the same
    /// loop one roll (at most one party) a campaign tick, through their own private methods (chance, spawn site, AI set-up, the
    /// day's log) by reflection: their numbers and rules unchanged, only spread out.</item>
    /// <item>Near the player: their spawn sites favour the player's area 4:1 (CampaignUtils.CalculateBanditDistanceScore). While
    /// <see cref="BattleSettings.CompatCustomSpawnsNearMax"/> of their parties are within 3 km, a site within 3 km is refused (the
    /// site predicate first, so another site is chosen; a hideout site, which ignores the predicate, skips the roll).</item>
    /// <item>Their error box: MessageBoxService raises a Win32 MessageBox on an error's first showing, which blocks the main thread
    /// (in fullscreen behind the game: a hang). Here it goes to our log and a game message instead.</item>
    /// </list>
    /// Pop-in: their parties' men are PartyPresence's like any party's (the shared pop-in rule, D069 and R-129, is the wild and
    /// look-qa lanes'). Design and the offline read: shared notes CUSTOMSPAWNS_COMPAT.md.
    /// </summary>
    public static class CustomSpawnsCompat
    {
        public static int Nights, Spawned, Capped, Escorts, Errors;
        public static long WorstStepMs;

        private static bool _applied, _ok;
        private static FieldInfo _fCounts, _fSpawner, _fDao, _fDev, _fConfig, _fLogger;
        private static MethodInfo _mChance, _mSite, _mAi, _mFindAll, _mSpawnParty, _mGetDev, _mReport, _mIds, _mSubIds, _mUxShow;
        private static PropertyInfo _pConfig;

        // The night being stepped.
        private static object _behaviour;
        private static List<object> _entries;
        private static CustomSpawnsRules.Night _night;
        private static readonly Queue<(Settlement site, object dto, object along)> _escorts = new Queue<(Settlement, object, object)>();
        private static System.Random _rand;
        private static int _nightSpawned, _nightCapped;
        private static long _nightWorst;
        private static HashSet<string> _ids;
        private static readonly HashSet<string> _errorTexts = new HashSet<string>();

        /// <summary>CustomSpawns.dll is loaded (its spawn behaviour's type is known).</summary>
        public static bool Loaded => AccessTools.TypeByName("CustomSpawns.Spawn.SpawnBehaviour") != null;

        /// <summary>The patches are in and every member they call was found.</summary>
        public static bool Active => _ok;

        /// <summary>A new or loaded campaign: the last game's night is dropped (static state survives a load).</summary>
        public static void Reset()
        {
            _behaviour = null; _entries = null; _night = null; _escorts.Clear(); _ids = null;
            Nights = Spawned = Capped = Escorts = 0;
            WorstStepMs = 0;
        }

        public static void Apply(Harmony h)
        {
            if (_applied || h == null || !BattleSettings.CompatCustomSpawns) return;
            Type sb = AccessTools.TypeByName("CustomSpawns.Spawn.SpawnBehaviour");
            if (sb == null) return;   // not loaded: nothing to do
            _applied = true;
            Type spawner = AccessTools.TypeByName("CustomSpawns.Spawn.Spawner"), dao = AccessTools.TypeByName("CustomSpawns.Data.Dao.SpawnDao");
            Type dev = AccessTools.TypeByName("CustomSpawns.CampaignData.Implementations.DevestationMetricData");
            Type logger = AccessTools.TypeByName("CustomSpawns.CampaignData.Implementations.DailyLogger");
            Type loader = AccessTools.TypeByName("CustomSpawns.Config.ConfigLoader"), ux = AccessTools.TypeByName("CustomSpawns.Utils.UX");
            _fCounts = AccessTools.Field(sb, "_numberOfSpawns");
            _fSpawner = AccessTools.Field(sb, "_spawner");
            _fDao = AccessTools.Field(sb, "_spawnDao");
            _fDev = AccessTools.Field(sb, "_devestationMetricData");
            _fConfig = AccessTools.Field(sb, "_configLoader");
            _fLogger = AccessTools.Field(sb, "_dailyLogger");
            _mChance = AccessTools.Method(sb, "ComputeChanceSpawn");
            _mSite = AccessTools.Method(sb, "GetSpawnSettlement");
            _mAi = AccessTools.Method(sb, "HandleAIChecks");
            _mFindAll = dao == null ? null : AccessTools.Method(dao, "FindAll");
            _mIds = dao == null ? null : AccessTools.Method(dao, "FindAllPartyTemplateId");
            _mSubIds = dao == null ? null : AccessTools.Method(dao, "FindAllSubPartyTemplateId");
            _mSpawnParty = spawner == null ? null : AccessTools.Method(spawner, "SpawnParty");
            _mGetDev = dev == null ? null : AccessTools.Method(dev, "GetDevestation");
            _mReport = logger == null ? null : AccessTools.Method(logger, "ReportSpawn");
            _pConfig = loader == null ? null : AccessTools.Property(loader, "Config");
            _mUxShow = ux == null ? null : AccessTools.Method(ux, "ShowMessage");
            var missing = new List<string>();
            foreach (var (name, m) in new (string, MemberInfo)[] {
                         ("_numberOfSpawns", _fCounts), ("_spawner", _fSpawner), ("_spawnDao", _fDao), ("_devestationMetricData", _fDev), ("_configLoader", _fConfig),
                         ("_dailyLogger", _fLogger), ("ComputeChanceSpawn", _mChance), ("GetSpawnSettlement", _mSite), ("HandleAIChecks", _mAi), ("SpawnDao.FindAll", _mFindAll),
                         ("SpawnDao.FindAllPartyTemplateId", _mIds), ("SpawnDao.FindAllSubPartyTemplateId", _mSubIds), ("Spawner.SpawnParty", _mSpawnParty),
                         ("DevestationMetricData.GetDevestation", _mGetDev), ("DailyLogger.ReportSpawn", _mReport), ("ConfigLoader.Config", _pConfig), ("UX.ShowMessage", _mUxShow) })
                if (m == null) missing.Add(name);
            MethodInfo regular = AccessTools.Method(sb, "RegularSpawn");
            if (regular == null) missing.Add("RegularSpawn");
            if (missing.Count == 0)
            {
                h.Patch(regular, prefix: new HarmonyMethod(typeof(CustomSpawnsCompat), nameof(RegularSpawnPrefix)));
                GameplayHost.Patched.Add("customspawns: SpawnBehaviour.RegularSpawn (stepped)");
                _ok = true;
            }
            else Log.Info($"customspawns compat: their spawns left as they are (not found in this CustomSpawns.dll: {string.Join(", ", missing)})");
            Type box = AccessTools.TypeByName("CustomSpawns.Utils.MessageBoxService");
            MethodInfo show = box == null ? null : AccessTools.Method(box, "ShowMessage", new[] { typeof(string) });
            if (show != null)
            {
                h.Patch(show, prefix: new HarmonyMethod(typeof(CustomSpawnsCompat), nameof(ShowMessagePrefix)));
                GameplayHost.Patched.Add("customspawns: MessageBoxService.ShowMessage (to the log)");
            }
            Log.Info($"customspawns compat: on -- night spawns {(_ok ? "stepped one party a frame" : "NOT stepped")}, " +
                     $"at most {BattleSettings.CompatCustomSpawnsNearMax} of theirs within {CustomSpawnsRules.NearMetres:F0} m of the player, error box {(show != null ? "to the log" : "NOT patched")}");
        }

        /// <summary>Their night's spawns: taken over and queued (their own call runs if the queue cannot start).</summary>
        internal static bool RegularSpawnPrefix(object __instance)
        {
            if (!_ok || !BattleSettings.CompatCustomSpawns) return true;
            if (_night != null) { Log.Info("customspawns compat: a night's spawns asked while the last night is still stepping: skipped"); return false; }
            try
            {
                var entries = new List<object>();
                foreach (object o in (IEnumerable)_mFindAll.Invoke(_fDao.GetValue(__instance), null)) entries.Add(o);
                var rolls = new int[entries.Count];
                int total = 0;
                for (int i = 0; i < entries.Count; i++) total += rolls[i] = (int)Prop(entries[i], "RepeatSpawnRolls");
                _behaviour = __instance;
                _entries = entries;
                _escorts.Clear();
                _rand = new System.Random();
                _night = new CustomSpawnsRules.Night(rolls);
                _nightSpawned = _nightCapped = 0;
                _nightWorst = 0;
                _ids = null;
                Log.Info($"customspawns compat: night of {CampaignTime.Now}: {entries.Count} entries, {total} rolls queued (one party a frame)");
                return false;
            }
            catch (Exception e)
            {
                _night = null;
                Log.Info($"customspawns compat: the night could not be queued ({e.GetType().Name}: {e.Message}); their own spawn runs");
                return true;
            }
        }

        /// <summary>Their error text, to our log and a game message (never the Win32 box: it blocks the main thread).</summary>
        internal static bool ShowMessagePrefix(string errorMessage)
        {
            if (!BattleSettings.CompatCustomSpawns) return true;
            Errors++;
            string text = errorMessage ?? "";
            if (_errorTexts.Add(text)) Log.Info("customspawns: " + text);
            try { InformationManager.DisplayMessage(new InformationMessage("Custom Spawns: " + (text.Length > 160 ? text.Substring(0, 160) + "..." : text), Colors.Red)); }
            catch (Exception) { }
            return false;
        }

        /// <summary>One step of the night a campaign tick (CustomSpawnsCompatBehavior).</summary>
        public static void Tick()
        {
            if (_night == null) return;
            long t0 = Stopwatch.GetTimestamp();
            try { Step(); }
            catch (Exception e)
            {
                Log.Info($"customspawns compat: the night stopped ({e.GetType().Name}: {(e.InnerException ?? e).Message})");
                EndNight();
            }
            long ms = (Stopwatch.GetTimestamp() - t0) * 1000 / Stopwatch.Frequency;
            if (ms > _nightWorst) _nightWorst = ms;
            if (ms > WorstStepMs) WorstStepMs = ms;
            if (_night != null && _night.Done) EndNight();
        }

        private static void Step()
        {
            if (!_night.Next(out int entry, out _)) { EndNight(); return; }
            if (entry < 0)
            {
                if (_escorts.Count == 0) return;
                var (site, dto, al) = _escorts.Dequeue();
                MobileParty escort = SpawnParty(site, (Clan)Prop(dto, "SpawnClan"), (PartyTemplateObject)Field(al, "templateObject"), (string)Field(al, "name"));
                if (escort != null) { _mAi.Invoke(_behaviour, new object[] { escort, dto, site }); Escorts++; }
                return;
            }
            object d = _entries[entry];
            var counts = (Dictionary<string, int>)_fCounts.GetValue(_behaviour);
            var template = (PartyTemplateObject)Prop(d, "PartyTemplate");
            string id = template.StringId;
            if (!counts.TryGetValue(id, out int onMap) || CustomSpawnsRules.OverCap(onMap, (int)Prop(d, "MaximumOnMap"))) { _night.EndEntry(); return; }
            if (CustomSpawnsRules.TooEarly((int)Prop(d, "MinimumNumberOfDaysUntilSpawn"), Campaign.Current.Models.CampaignTimeModel.CampaignStartTime.ElapsedDaysUntilNow)) { _night.EndEntry(); return; }
            float chance = (float)_mChance.Invoke(_behaviour, new[] { d });
            object config = _pConfig.GetValue(_fConfig.GetValue(_behaviour));
            if (!CustomSpawnsRules.RollSpawns((bool)Prop(config, "IsAllSpawnMode"), (float)_rand.NextDouble(), chance, (float)Prop(config, "SpawnChanceFlatMultiplier"))) return;
            int max = BattleSettings.CompatCustomSpawnsNearMax;
            int near = NearCount();
            bool capped = near >= max;
            object dev = _fDev.GetValue(_behaviour);
            float minDev = (float)Prop(d, "MinimumDevestationToSpawn");
            Func<Settlement, bool> refused = s => minDev > (float)_mGetDev.Invoke(dev, new object[] { s }) || (capped && Metres(s) < CustomSpawnsRules.NearMetres);
            var chosen = (Settlement)_mSite.Invoke(_behaviour, new object[] { d, refused, _rand });
            if (chosen == null) { _night.EndEntry(); return; }   // (theirs: break)
            if (!CustomSpawnsRules.SiteAllowed(Metres(chosen), near, max)) { Capped++; _nightCapped++; return; }
            MobileParty p = SpawnParty(chosen, (Clan)Prop(d, "SpawnClan"), template, (string)Prop(d, "Name"));
            if (p == null) { EndNight(); return; }   // (theirs: return, the rest of the night with it)
            counts[id] = onMap + 1;
            _mAi.Invoke(_behaviour, new object[] { p, d, chosen });
            Spawned++; _nightSpawned++;
            int n = 0;
            if (Prop(d, "SpawnAlongWith") is IEnumerable along)
                foreach (object a in along) { _escorts.Enqueue((chosen, d, a)); n++; }
            _night.Spawned(n);
            if (Prop(d, "SpawnMessage") is InformationMessage msg) _mUxShow.Invoke(null, new object[] { msg.Information, msg.Color, chosen.Name.ToString() });
            _mReport.Invoke(_fLogger.GetValue(_behaviour), new object[] { p, chance });
        }

        private static void EndNight()
        {
            if (_night == null) return;
            Nights++;
            Log.Info($"customspawns compat: night done -- {_nightSpawned} spawned, {_nightCapped} refused near the player, {_night.Steps} steps, worst step {_nightWorst} ms; " +
                     $"{NearCount()} of theirs within {CustomSpawnsRules.NearMetres:F0} m");
            _night = null;
            _entries = null;
            _escorts.Clear();
            _behaviour = null;
        }

        private static MobileParty SpawnParty(Settlement site, Clan clan, PartyTemplateObject template, string name) =>
            (MobileParty)_mSpawnParty.Invoke(_fSpawner.GetValue(_behaviour), new object[] { site, clan, template, new TextObject(name, null) });

        /// <summary>Their parties within 3 km of the player (by their template ids: a party's StringId is the template's + "_N").</summary>
        public static int NearCount()
        {
            MobileParty me = MobileParty.MainParty;
            if (me == null) return 0;
            if (_ids == null && _behaviour != null)
            {
                object dao = _fDao.GetValue(_behaviour);
                _ids = new HashSet<string>();
                foreach (string s in (IEnumerable<string>)_mIds.Invoke(dao, null)) _ids.Add(s);
                foreach (string s in (IEnumerable<string>)_mSubIds.Invoke(dao, null)) _ids.Add(s);
            }
            if (_ids == null) return 0;
            Vec2 at = me.Position.ToVec2();
            float r = CustomSpawnsRules.NearMetres / Math.Max(1f, LivingWorld.Scale);
            int n = 0;
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == me || !p.IsActive || (p.Position.ToVec2() - at).LengthSquared > r * r) continue;
                if (IsTheirs(p)) n++;
            }
            return n;
        }

        /// <summary>A Custom Spawns party: its StringId less the "_N" suffix is one of their templates.</summary>
        public static bool IsTheirs(MobileParty p)
        {
            if (_ids == null || p?.StringId == null) return false;
            string s = p.StringId;
            int u = s.LastIndexOf('_');
            return _ids.Contains(u > 0 ? s.Substring(0, u) : s) || _ids.Contains(s);
        }

        private static float Metres(Settlement s) =>
            MobileParty.MainParty == null ? float.MaxValue : (s.GatePosition.ToVec2() - MobileParty.MainParty.Position.ToVec2()).Length * LivingWorld.Scale;

        private static object Prop(object o, string name) => o.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);
        private static object Field(object o, string name) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(o);
    }

    /// <summary>compat_customspawns: steps the queued night one party a campaign tick (CampaignEvents.TickEvent: each frame in the
    /// world, where the campaign ticks inside the mission).</summary>
    public class CustomSpawnsCompatBehavior : CampaignBehaviorBase
    {
        public override void RegisterEvents() => CampaignEvents.TickEvent.AddNonSerializedListener(this, _ => CustomSpawnsCompat.Tick());
        public override void SyncData(IDataStore dataStore) { }
    }
}
