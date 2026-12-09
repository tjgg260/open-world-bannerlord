using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Alive;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace CalradiaWorldEngine.Gameplay.Compat.FeastMod
{
    /// <summary>
    /// Compat workstream 8: FeastMod (Feast and Gatherings 2.5.0) in the world (tools/design/COMPAT_FEASTMOD.md; compat_feastmod).
    /// Nothing runs unless FeastMod is loaded. No patches: its state is read by reflection (we take no reference on its DLL) --
    /// SimpleFeastBehavior._activeFeasts (Settlement -> FeastEvent) and SocialEventManager._activeEvents (Settlement -> SocialEvent:
    /// WeddingEvent, FuneralEvent, BirthdayEvent), each with Host, StartDate, Attendees and IsActive.
    /// <list type="bullet">
    /// <item><b>F2, compat_feastmod_cries:</b> each hour a gathering begun is cried in the host realm's towns; the player's own also
    /// when it ends. The first hour after a load only takes note (no cries for gatherings already under way).</item>
    /// <item><b>F3, compat_feastmod_hall:</b> a HallGatherings provider: an active gathering fills the settlement's lord's hall
    /// (RoomLife), in its kind's tone. Its guests themselves stand in the hall natively (native's hero spawn on entering the
    /// settlement; FeastMod's own hall listener too).</item>
    /// <item><b>F4, compat_feastmod_talk:</b> its guests take a toast in talk (Alive.HallToast).</item>
    /// </list>
    /// A field not found turns the reading off with one log line; FeastMod runs as it is.
    /// </summary>
    internal static class FeastModCompat
    {
        private const string Simple = "FeastMod.SimpleFeastBehavior";
        private const string Social = "FeastMod.SocialEventManager";

        internal sealed class Gathering
        {
            public Settlement Settlement;
            public Hero Host, Honoree, Partner;
            public string Kind;
            public double StartDays;
            public bool Active;
            public List<Hero> Guests = new List<Hero>();
            public string Key;
            public HallGathering Hall;
        }

        private static Type _simple, _social;
        private static FieldInfo _feasts, _events;
        private static MethodInfo _getSimple, _getSocial;
        private static readonly Dictionary<string, PropertyInfo> Props = new Dictionary<string, PropertyInfo>();
        private static List<Gathering> _cache = new List<Gathering>();
        private static double _cacheAt = double.MinValue;
        private static bool _readable, _reported;

        public static bool Loaded => AccessTools.TypeByName(Simple) != null;
        public static int Cried { get; private set; }

        /// <summary>Finds FeastMod's types and fields once; true if at least one of its gathering lists can be read.</summary>
        public static bool Prepare()
        {
            if (_readable) return true;
            _simple = AccessTools.TypeByName(Simple);
            _social = AccessTools.TypeByName(Social);
            _feasts = _simple == null ? null : AccessTools.Field(_simple, "_activeFeasts");
            _events = _social == null ? null : AccessTools.Field(_social, "_activeEvents");
            MethodInfo get = typeof(Campaign).GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetCampaignBehavior" && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            if (get != null && _feasts != null) _getSimple = get.MakeGenericMethod(_simple);
            if (get != null && _events != null) _getSocial = get.MakeGenericMethod(_social);
            _readable = _getSimple != null || _getSocial != null;
            if (!_reported)
            {
                _reported = true;
                Log.Info($"compat feastmod: feasts {(_getSimple != null ? "read" : "not found")}, social events {(_getSocial != null ? "read" : "not found")}");
            }
            return _readable;
        }

        /// <summary>The gatherings now, read at most every quarter campaign hour (RoomLife asks every 0.7 s).</summary>
        public static List<Gathering> Gatherings(bool fresh = false)
        {
            double now = CampaignTime.Now.ToHours;
            if (!fresh && now >= _cacheAt && now - _cacheAt < 0.25) return _cache;
            _cacheAt = now;
            _cache = Read();
            return _cache;
        }

        private static List<Gathering> Read()
        {
            var list = new List<Gathering>();
            if (!Prepare() || Campaign.Current == null) return list;
            Add(list, _getSimple, _feasts, "Feast");
            Add(list, _getSocial, _events, null);
            return list;
        }

        private static void Add(List<Gathering> list, MethodInfo get, FieldInfo field, string kindName)
        {
            if (get == null || field == null) return;
            object behaviour = get.Invoke(Campaign.Current, null);
            if (behaviour == null || !(field.GetValue(behaviour) is IDictionary d)) return;
            foreach (DictionaryEntry e in d)
            {
                if (!(e.Key is Settlement s) || e.Value == null) continue;
                object v = e.Value;
                string type = kindName ?? P(v, "EventType")?.ToString();
                var g = new Gathering
                {
                    Settlement = s,
                    Host = P(v, "Host") as Hero,
                    Kind = FeastRules.HallKind(type),
                    Active = P(v, "IsActive") is bool b && b,
                };
                if (P(v, "StartDate") is CampaignTime t) g.StartDays = t.ToDays;
                if (P(v, "Attendees") is IEnumerable guests) foreach (object h in guests) if (h is Hero hero) g.Guests.Add(hero);
                switch (g.Kind)
                {
                    case HallRules.Wedding: g.Honoree = P(v, "Groom") as Hero; g.Partner = P(v, "Bride") as Hero; break;
                    case HallRules.Funeral: g.Honoree = P(v, "Deceased") as Hero; break;
                    case HallRules.Birthday: g.Honoree = P(v, "CelebrantHero") as Hero; break;
                }
                g.Key = FeastRules.Key(s.StringId, g.StartDays);
                list.Add(g);
            }
        }

        private static object P(object o, string name)
        {
            Type t = o.GetType();
            string k = t.FullName + "." + name;
            if (!Props.TryGetValue(k, out PropertyInfo p)) Props[k] = p = AccessTools.Property(t, name);
            return p?.GetValue(o);
        }

        // ---------------------------------------------------------------- F2: cries

        private static readonly Dictionary<string, Gathering> Seen = new Dictionary<string, Gathering>();
        private static bool _primed;

        internal static void Reset() { Seen.Clear(); _primed = false; _cache = new List<Gathering>(); _cacheAt = double.MinValue; }

        internal static void Hourly()
        {
            if (!BattleSettings.CompatFeastModCries) return;
            List<Gathering> now = Gatherings(true);
            var live = new HashSet<string>();
            foreach (Gathering g in now)
            {
                if (!g.Active) continue;
                live.Add(g.Key);
                if (Seen.ContainsKey(g.Key)) continue;
                Seen[g.Key] = g;
                if (_primed) Cry(g, FeastRules.Started(g.Kind, g.Host?.Name?.ToString(), g.Honoree?.Name?.ToString(), g.Partner?.Name?.ToString(), g.Settlement.Name.ToString()));
            }
            foreach (string key in Seen.Keys.Where(k => !live.Contains(k)).ToList())
            {
                Gathering g = Seen[key];
                Seen.Remove(key);
                if (_primed && FeastRules.CryEnd(g.Host == Hero.MainHero)) Cry(g, FeastRules.Ended(g.Kind, g.Settlement.Name.ToString()));
            }
            _primed = true;
        }

        private static void Cry(Gathering g, string text)
        {
            Kingdom k = g.Host?.MapFaction as Kingdom ?? g.Settlement.MapFaction as Kingdom;
            if (k == null) return;
            Cried++;
            ProclamationsBehavior.Add(k, text);
        }

        // ---------------------------------------------------------------- F3: the hall

        internal static HallGathering HallOf(Settlement s)
        {
            if (!BattleSettings.CompatFeastModHall || s == null) return null;
            List<Gathering> all = Gatherings();
            Gathering g = null;
            for (int i = 0; i < all.Count; i++) if (all[i].Active && all[i].Settlement == s) { g = all[i]; break; }
            if (g == null) return null;
            return g.Hall ?? (g.Hall = Hall(g));
        }

        /// <summary>Built once per read (every quarter campaign hour at most), not per RoomLife tick.</summary>
        private static HallGathering Hall(Gathering g)
        {
            Settlement s = g.Settlement;
            int here = 0;
            var ids = new HashSet<string>();
            foreach (Hero h in g.Guests)
            {
                if (h == null) continue;
                ids.Add(h.StringId);
                if (h.IsAlive && (h.CurrentSettlement == s || h.PartyBelongedTo?.CurrentSettlement == s)) here++;
            }
            return new HallGathering
            {
                Kind = g.Kind,
                Title = FeastRules.Title(g.Kind, g.Host?.Name?.ToString(), g.Honoree?.Name?.ToString(), g.Partner?.Name?.ToString()),
                Guests = here,
                Key = g.Key,
                IsGuest = ids.Contains,
            };
        }
    }

    /// <summary>FeastMod's hourly read and its hall and talk (compat_feastmod; only when FeastMod is loaded).</summary>
    internal sealed class FeastModCompatBehavior : CampaignBehaviorBase
    {
        public FeastModCompatBehavior() { FeastModCompat.Reset(); }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, st =>
            {
                FeastModCompat.Prepare();
                HallGatherings.Register("feastmod", FeastModCompat.HallOf);
                HallToast.AddDialogs(st);
                RegisterSteward();
                Log.Info($"compat feastmod: on (cries {BattleSettings.CompatFeastModCries}, hall {BattleSettings.CompatFeastModHall}, talk {BattleSettings.CompatFeastModTalk})");
            });
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, () =>
            {
                try { FeastModCompat.Hourly(); }
                catch (Exception ex) { Log.Info($"compat feastmod: hour failed: {ex.GetType().Name}: {ex.Message}"); }
            });
        }

        public override void SyncData(IDataStore dataStore) { }

        /// <summary>F1: the "mod_steward" speaker of ModuleData/ModMenuTalk/feastmod.tsv -- a hero of the player's clan (not the player)
        /// in a town or castle the player owns. ModMenuTalk (mod_menus_as_talk) is found by name: until it is in the build, nothing is
        /// registered and the rows are not offered.</summary>
        private static void RegisterSteward()
        {
            MethodInfo reg = AccessTools.TypeByName("CalradiaWorldEngine.Gameplay.Menus.ModMenuTalk") is Type t ? AccessTools.Method(t, "RegisterKind") : null;
            if (reg == null) { Log.Info("compat feastmod: menus as talk not in this build: hosting by talk waits for it"); return; }
            Func<Hero, CharacterObject, bool> steward = (h, c) =>
                h != null && h != Hero.MainHero && h.Clan == Clan.PlayerClan && Settlement.CurrentSettlement != null &&
                Settlement.CurrentSettlement.OwnerClan == Clan.PlayerClan && (Settlement.CurrentSettlement.IsTown || Settlement.CurrentSettlement.IsCastle);
            reg.Invoke(null, new object[] { "mod_steward", steward });
        }
    }
}
