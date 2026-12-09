using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Knowledge;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Compat.Bellum
{
    /// <summary>
    /// Compat workstream 8: Bellum Civile (1.5.5) in the world (tools/design/COMPAT_BELLUM.md; compat_bellum). Nothing runs unless
    /// Bellum is loaded. Its factions are read by reflection (no reference on its DLL): FactionManagerBehavior.Instance,
    /// GetFactionsInKingdom(Kingdom), and a FactionObject's Name, Type, Leader, Members, ParentKingdom, CreationDate, GetRebelKingdom().
    /// <list type="bullet">
    /// <item><b>B1, compat_bellum_cries:</b> a rising formed (a postfix on RegisterNewFaction), each house that joins it, its
    /// rising into war, and its end (crowned, or its realm destroyed) are cried in the realm's towns (Alive.ProclamationsBehavior)
    /// and kept as knowledge facts.</item>
    /// <item><b>B2, compat_bellum_rally:</b> in a rising's first week its member lords who lead free parties ride to the leader's
    /// town and stay up to three days: their columns on the roads, their camps under the walls, the lords in the hall. Each hold is
    /// a Couriers errand ("rally", saved; released by the shipped HoldUntil rule whatever the switches say later).</item>
    /// </list>
    /// </summary>
    internal static class BellumCompat
    {
        private const string Manager = "BellumCivile.Behaviors.FactionManagerBehavior";
        public const string RallyKind = "rally";

        private static bool _applied;
        private static PropertyInfo _instance, _name, _type, _leader, _members, _parent, _created;
        private static MethodInfo _inKingdom, _rebelKingdom;

        public static bool On { get; private set; }
        public static int Formed { get; private set; }
        public static int Declared { get; private set; }
        public static int Called { get; private set; }

        public static bool Loaded => AccessTools.TypeByName(Manager) != null;

        public static void Apply(Harmony h)
        {
            if (_applied || h == null || !BattleSettings.CompatBellum) return;
            _applied = true;
            Type mgr = AccessTools.TypeByName(Manager), fo = AccessTools.TypeByName("BellumCivile.FactionObject");
            if (mgr == null || fo == null) return;
            _instance = AccessTools.Property(mgr, "Instance");
            _inKingdom = AccessTools.Method(mgr, "GetFactionsInKingdom", new[] { typeof(Kingdom) });
            _name = AccessTools.Property(fo, "Name");
            _type = AccessTools.Property(fo, "Type");
            _leader = AccessTools.Property(fo, "Leader");
            _members = AccessTools.Property(fo, "Members");
            _parent = AccessTools.Property(fo, "ParentKingdom");
            _created = AccessTools.Property(fo, "CreationDate");
            _rebelKingdom = AccessTools.Method(fo, "GetRebelKingdom");
            var missing = new List<string>();
            if (_instance == null) missing.Add("Instance");
            if (_inKingdom == null) missing.Add("GetFactionsInKingdom");
            if (_type == null) missing.Add("Type");
            if (_leader == null) missing.Add("Leader");
            if (_members == null) missing.Add("Members");
            if (_parent == null) missing.Add("ParentKingdom");
            if (missing.Count > 0) { Log.Info($"compat bellum: off, members not found: {string.Join(", ", missing)}"); return; }
            MethodInfo register = AccessTools.Method(mgr, "RegisterNewFaction");
            if (register != null && BattleSettings.CompatBellumCries) h.Patch(register, postfix: new HarmonyMethod(typeof(BellumCompat), nameof(RegisterPostfix)));
            else if (register == null) Log.Info("compat bellum: RegisterNewFaction not found: a rising is cried when it is first seen instead");
            On = true;
            Log.Info($"compat bellum: on (cries {BattleSettings.CompatBellumCries}, rally {BattleSettings.CompatBellumRally})");
        }

        // ---------------------------------------------------------------- a rising, read

        internal sealed class Rising
        {
            public object Faction;
            public string Key, Type, Name;
            public Clan Leader;
            public List<Clan> Members = new List<Clan>();
            public Kingdom Parent, Rebel;
            public double AgeHours = -1;
        }

        private static Rising Read(object f)
        {
            if (f == null) return null;
            try
            {
                string type = _type.GetValue(f)?.ToString();
                if (!BellumRules.IsRising(type)) return null;
                var r = new Rising
                {
                    Faction = f, Type = type, Name = _name?.GetValue(f) as string, Leader = _leader.GetValue(f) as Clan, Parent = _parent.GetValue(f) as Kingdom,
                    Rebel = _rebelKingdom?.Invoke(f, null) as Kingdom,
                };
                if (r.Leader == null || r.Parent == null) return null;
                if (_members.GetValue(f) is IEnumerable members) foreach (object m in members) if (m is Clan c && c != r.Leader) r.Members.Add(c);
                if (_created?.GetValue(f) is CampaignTime t) r.AgeHours = CampaignTime.Now.ToHours - t.ToHours;
                r.Key = $"{r.Leader.StringId}:{r.Type}:{r.Parent.StringId}";
                return r;
            }
            catch (Exception ex) { Log.Info($"compat bellum: a faction could not be read: {ex.GetType().Name}: {ex.Message}"); return null; }
        }

        private static List<Rising> Risings()
        {
            var list = new List<Rising>();
            object mgr = _instance?.GetValue(null);
            if (mgr == null) return list;
            foreach (Kingdom k in Kingdom.All)
            {
                if (k.IsEliminated) continue;
                if (!(_inKingdom.Invoke(mgr, new object[] { k }) is IEnumerable fs)) continue;
                foreach (object f in fs) { Rising r = Read(f); if (r != null) list.Add(r); }
            }
            return list;
        }

        private static string Ruler(Kingdom k) => k.Leader != null ? $"{k.Leader.Name}" : $"the crown of {k.Name}";
        private static string LeaderName(Rising r) => r.Leader.Leader?.Name?.ToString() ?? r.Leader.Name.ToString();

        // ---------------------------------------------------------------- B1: the cries

        private static void RegisterPostfix(object __0)
        {
            try
            {
                if (!On || !BattleSettings.CompatBellumCries) return;
                Rising r = Read(__0);
                if (r == null) return;
                CryFormed(r);
                Seen[r.Key] = new HashSet<string>(r.Members.Select(c => c.StringId));
            }
            catch (Exception ex) { Log.Info($"compat bellum: the rising's cry failed: {ex.GetType().Name}: {ex.Message}"); }
        }

        private static void CryFormed(Rising r)
        {
            string text = BellumRules.Formed(LeaderName(r), r.Leader.Name.ToString(), r.Type, r.Parent.Name.ToString(), Ruler(r.Parent),
                                             r.Members.Select(c => c.Name.ToString()).ToList());
            Alive.ProclamationsBehavior.Add(r.Parent, text);
            Fact(r, text, FactKind.Kingdom);
            Formed++;
            Log.Info($"compat bellum: a rising formed: {r.Name} ({r.Type}) led by {r.Leader.Name} in {r.Parent.Name}, {r.Members.Count} houses with it");
        }

        private static void Fact(Rising r, string text, FactKind kind)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) return;
            Settlement home = r.Leader.HomeSettlement ?? r.Leader.Fiefs.FirstOrDefault()?.Settlement;
            Vec2 at = home?.Position.ToVec2() ?? Vec2.Invalid;
            var f = new Fact { Kind = kind, Importance = Importance.Realm, Truth = Truth.True, Text = text, Settlement = home?.StringId, Hero = r.Leader.Leader?.StringId };
            if (at.IsValid) { f.X = at.x; f.Y = at.y; }
            f.Factions.Add(r.Parent.StringId);
            k.Add(f);
        }

        /// <summary>Per rising: the member houses already cried (runtime; filled silently the first time a rising is seen after a load).</summary>
        private static readonly Dictionary<string, HashSet<string>> Seen = new Dictionary<string, HashSet<string>>();
        /// <summary>Per rising: its rebel realm once at war (runtime, as Seen).</summary>
        private static readonly Dictionary<string, Kingdom> AtWar = new Dictionary<string, Kingdom>();
        /// <summary>Rebel realm -> (the rising's leader's name, the realm it rose against), for the end's cry.</summary>
        private static readonly Dictionary<Kingdom, (string Leader, Kingdom Parent)> Rebels = new Dictionary<Kingdom, (string, Kingdom)>();

        internal static void Reset() { Seen.Clear(); AtWar.Clear(); Rebels.Clear(); }

        /// <summary>Hourly (BellumCompatBehavior): new houses cried, a rising's war cried, B2's rally.</summary>
        internal static void Hourly()
        {
            if (!On) return;
            List<Rising> risings;
            try { risings = Risings(); }
            catch (Exception ex) { Log.Info($"compat bellum: reading the risings failed: {ex.GetType().Name}: {ex.Message}"); return; }
            foreach (Rising r in risings)
            {
                bool first = !Seen.TryGetValue(r.Key, out HashSet<string> seen);
                if (first) Seen[r.Key] = seen = new HashSet<string>();
                foreach (Clan c in r.Members)
                {
                    if (!seen.Add(c.StringId) || first || !BattleSettings.CompatBellumCries || c.Leader == null) continue;
                    string text = BellumRules.Declares(c.Leader.Name.ToString(), c.Name.ToString(), LeaderName(r));
                    Alive.ProclamationsBehavior.Add(r.Parent, text);
                    Declared++;
                }
                if (r.Rebel != null && !r.Rebel.IsEliminated)
                {
                    Rebels[r.Rebel] = (LeaderName(r), r.Parent);
                    if (!AtWar.ContainsKey(r.Key))
                    {
                        AtWar[r.Key] = r.Rebel;
                        if (!first && BattleSettings.CompatBellumCries)
                        {
                            string text = BellumRules.War(LeaderName(r), r.Parent.Name.ToString());
                            Alive.ProclamationsBehavior.Add(r.Parent, text);
                            Alive.ProclamationsBehavior.Add(r.Rebel, text);
                            Fact(r, text, FactKind.War);
                        }
                    }
                }
                if (BattleSettings.CompatBellumRally) Rally(r);
            }
            ReleaseRallies(risings);
        }

        /// <summary>A realm's ruling house changed: a rising's leader crowned is cried (CampaignEvents.RulingClanChanged).</summary>
        internal static void OnRulingClanChanged(Kingdom k, Clan clan)
        {
            if (!On || !BattleSettings.CompatBellumCries || k == null || clan == null) return;
            foreach (var kv in Rebels.ToList())
            {
                if (kv.Value.Parent != k || clan.Leader == null || kv.Value.Leader != clan.Leader.Name.ToString()) continue;
                Alive.ProclamationsBehavior.Add(k, BellumRules.Crowned(kv.Value.Leader, k.Name.ToString()));
                Rebels.Remove(kv.Key);
            }
        }

        /// <summary>A rebel realm destroyed: its claim is broken (CampaignEvents.KingdomDestroyedEvent).</summary>
        internal static void OnKingdomDestroyed(Kingdom k)
        {
            if (!On || !BattleSettings.CompatBellumCries || k == null || !Rebels.TryGetValue(k, out var r)) return;
            Rebels.Remove(k);
            Alive.ProclamationsBehavior.Add(r.Parent, BellumRules.Broken(r.Leader));
        }

        // ---------------------------------------------------------------- B2: the rally

        private static Settlement RallyTown(Rising r)
        {
            Settlement best = r.Leader.Fiefs.Where(t => t.Settlement != null && t.Settlement.IsTown).OrderByDescending(t => t.Prosperity).Select(t => t.Settlement).FirstOrDefault()
                              ?? r.Leader.Fiefs.Select(t => t.Settlement).FirstOrDefault();
            if (best != null) return best;
            Vec2 at = r.Leader.Leader?.PartyBelongedTo?.Position.ToVec2() ?? Vec2.Invalid;
            if (!at.IsValid) return null;
            return Settlement.All.Where(s => s.IsTown && s.MapFaction == r.Parent).OrderBy(s => (s.Position.ToVec2() - at).LengthSquared).FirstOrDefault();
        }

        private static void Rally(Rising r)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null || r.Members.Count == 0) return;
            Settlement town = RallyTown(r);
            if (town == null) return;
            double now = CampaignTime.Now.ToHours;
            int called = 0;
            foreach (Clan c in r.Members)
            {
                Hero lord = c.Leader;
                MobileParty p = lord?.PartyBelongedTo;
                bool leads = p != null && p.LeaderHero == lord && p != MobileParty.MainParty && p.IsActive;
                string key = $"rally:{r.Key}:{lord?.StringId}";
                bool before = k.AskTimes.ContainsKey(key);
                float dist = leads ? (p.Position.ToVec2() - town.Position.ToVec2()).Length : float.MaxValue;
                if (!BellumRules.Called(r.AgeHours, r.Rebel != null, leads, p?.Army != null, p?.SiegeEvent != null || p?.BesiegedSettlement != null, p?.MapEvent != null,
                                        c == Clan.PlayerClan, before, dist)) continue;
                k.AskTimes[key] = now;
                if (k.Errands.Any(e => e.HeldParty == p.StringId)) continue;   // (held already by another errand)
                p.Ai.SetDoNotMakeNewDecisions(true);
                p.SetMoveGoToSettlement(town, MobileParty.NavigationType.Default, false);
                k.Errands.Add(new Couriers.Errand
                {
                    Id = k.Errands.Count == 0 ? 1 : k.Errands.Max(x => x.Id) + 1, Kind = RallyKind, Target = lord.StringId, Sender = r.Key, Place = town.StringId,
                    Created = now, HeldParty = p.StringId, HoldUntil = now + BellumRules.RallyHours,
                });
                called++;
                Called++;
            }
            if (called > 0)
            {
                if (BattleSettings.CompatBellumCries) Alive.ProclamationsBehavior.Add(r.Parent, BellumRules.Rally(LeaderName(r), town.Name.ToString()));
                Log.Info($"compat bellum: {called} lord(s) of {r.Name} ride to {LeaderName(r)}'s rally at {town.Name}");
            }
        }

        /// <summary>The rally in the hall (COMPAT_FEASTMOD.md F3, a HallGatherings provider): while a rising's called lords are held in
        /// this town and at least one is inside, its lord's hall is a council feast, and they take a word with the player there
        /// (Alive.HallToast).</summary>
        internal static Alive.HallGathering HallOf(Settlement s)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (!BattleSettings.CompatBellumRally || s == null || k == null) return null;
            double now = CampaignTime.Now.ToHours;
            string sender = null;
            HashSet<string> ids = null;
            int here = 0;
            foreach (Couriers.Errand e in k.Errands)
            {
                if (e.Kind != RallyKind || e.Place != s.StringId || e.HeldParty == null || e.HoldUntil <= now) continue;
                if (sender == null) sender = e.Sender;
                if (ids == null) ids = new HashSet<string>();
                ids.Add(e.Target);
                Hero h = string.IsNullOrEmpty(e.Target) ? null : Hero.Find(e.Target);
                if (h != null && (h.CurrentSettlement == s || h.PartyBelongedTo?.CurrentSettlement == s)) here++;
            }
            if (here == 0) return null;
            return new Alive.HallGathering { Kind = Alive.HallRules.Rally, Title = $"the council of a rising ({here} lords)", Guests = here, Key = "rally:" + sender, IsGuest = ids.Contains };
        }

        /// <summary>A rally's hold ends early when its rising is gone or at war (released by the courier hour's HoldUntil rule).</summary>
        private static void ReleaseRallies(List<Rising> risings)
        {
            KnowledgeBehavior k = KnowledgeBehavior.Instance;
            if (k == null) return;
            double now = CampaignTime.Now.ToHours;
            foreach (Couriers.Errand e in k.Errands.Where(x => x.Kind == RallyKind && x.HeldParty != null))
            {
                Rising r = risings.FirstOrDefault(x => x.Key == e.Sender);
                if (BellumRules.Released(now - e.Created, r == null, r?.Rebel != null)) e.HoldUntil = Math.Min(e.HoldUntil, now);
            }
        }
    }

    /// <summary>Bellum's hourly scan and its two native events (compat_bellum; only when Bellum is loaded).</summary>
    internal sealed class BellumCompatBehavior : CampaignBehaviorBase
    {
        public BellumCompatBehavior() { BellumCompat.Reset(); }

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, () =>
            {
                try { BellumCompat.Hourly(); }
                catch (Exception ex) { Log.Info($"compat bellum: hour failed: {ex.GetType().Name}: {ex.Message}"); }
            });
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, st =>
            {
                Alive.HallGatherings.Register("bellum_rally", BellumCompat.HallOf);
                Alive.HallToast.AddDialogs(st);
            });
            CampaignEvents.RulingClanChanged.AddNonSerializedListener(this, BellumCompat.OnRulingClanChanged);
            CampaignEvents.KingdomDestroyedEvent.AddNonSerializedListener(this, BellumCompat.OnKingdomDestroyed);
        }

        public override void SyncData(IDataStore dataStore) { }
    }
}
