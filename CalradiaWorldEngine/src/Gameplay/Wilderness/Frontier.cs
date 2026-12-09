using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// The frontier (WILDERNESS_DESIGN.md 5.5, phase D, the gameplay side): the wilderness forts held by real parties, a
    /// patrol walking out from each, and AI caravans paying toll at the tolls and road forts.
    /// <list type="bullet">
    /// <item><b>Held forts</b> (battle_settings frontier_forts): each fort site of the world (tools/world/wilderness.py:
    /// 22 on the frontiers, passes and roads) gets a garrison party of <see cref="FortMen"/> drawn from its owner castle's
    /// or town's garrison (a CustomPartyComponent party, home the owner, the owner's clan, held in place with no decisions
    /// of its own): it is on the campaign map, so it fights as any party in an in-place battle (PartyPresence shows its
    /// men), and is saved natively. Topped up from the owner's garrison each week. When the owner changes hands the party
    /// goes back to its old home and the new owner garrisons the fort. Beaten, the fort stands burnt and empty for
    /// <see cref="BurntDays"/> days.</item>
    /// <item><b>Patrols</b> (frontier_patrols): a second party of <see cref="PatrolMen"/> patrolling round the fort
    /// (native's patrol move), so riders meet men of the march on the road.</item>
    /// <item><b>Caravan tolls</b> (caravan_tolls): an AI caravan within <see cref="TollRadius"/> m of a toll point or a
    /// road fort pays <see cref="TollShare"/> of its trade gold (between <see cref="TollMin"/> and <see cref="TollMax"/>
    /// denars) once per passage (a day): to the owner town's tariff (native's TradeTaxAccumulated, paid out daily), or the
    /// owner castle's lord. Its own clan's caravans and the owner's enemies' (who keep away) pass free.</item>
    /// </list>
    /// Save data: the fort -> party ids, the burnt-until times and the caravans' passages of the last day, as JSON in
    /// 8,000-character chunks "cwe_frontier_v2_*" (0.1 wrote one string, "cwe_frontier", still read from an old save; no new
    /// saveable types). The toll table's rules: <see cref="TollLedger"/>.
    /// </summary>
    public class FrontierBehavior : CampaignBehaviorBase
    {
        public static int FortMen = 12, PatrolMen = 5, BurntDays = 7;
        public static float TollRadius = 160f, TollShare = 0.03f;
        public static int TollMin = 5, TollMax = 80;

        private sealed class Data
        {
            public Dictionary<string, string> Forts = new Dictionary<string, string>();      // site -> garrison party id
            public Dictionary<string, string> Patrols = new Dictionary<string, string>();    // site -> patrol party id
            public Dictionary<string, double> Burnt = new Dictionary<string, double>();      // site -> burnt until (hours)
            public Dictionary<string, double> Tolled = new Dictionary<string, double>();     // caravan|site -> last paid (hours)
            public int TollsPaid, TollGold;
        }

        private Data D = new Data();
        public static FrontierBehavior Instance { get; private set; }

        public FrontierBehavior() { Instance = this; }

        public int TollsPaid => D.TollsPaid;
        public int TollGold => D.TollGold;
        public bool IsBurnt(string site) => D.Burnt.TryGetValue(site, out double t) && CampaignTime.Now.ToHours < t;
        public MobileParty GarrisonOf(string site) => Find(D.Forts, site);
        public MobileParty PatrolOf(string site) => Find(D.Patrols, site);
        public string LastReport { get; private set; } = "";

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly);
        }

        private static string Scene => Context.OpenWorldCampaignContext.Current?.Mission?.SceneName;

        private static MobileParty Find(Dictionary<string, string> map, string site)
        {
            if (!map.TryGetValue(site, out string id) || string.IsNullOrEmpty(id)) return null;
            MobileParty p = MobileParty.All.FirstOrDefault(x => x.StringId == id);
            return p != null && p.IsActive ? p : null;
        }

        // ---------------------------------------------------------------- forts and patrols

        private void Daily()
        {
            if (!BattleSettings.Wilderness || !BattleSettings.FrontierForts) return;
            string scene = Scene;
            if (scene == null) return;
            try
            {
                bool week = ((int)CampaignTime.Now.ToDays) % 7 == 0;
                foreach (WildSite s in WildSites.All(scene))
                    if (s.Kind == "fort") Keep(s, week);
            }
            catch (Exception e) { Log.Info($"frontier: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>Tests and the first day: every fort garrisoned now.</summary>
        public int GarrisonAll()
        {
            string scene = Scene;
            if (scene == null) return 0;
            int n = 0;
            foreach (WildSite s in WildSites.All(scene))
                if (s.Kind == "fort") { Keep(s, true); if (GarrisonOf(s.Id) != null) n++; }
            return n;
        }

        private void Keep(WildSite s, bool topUp)
        {
            Settlement owner = s.Owner;
            if (owner == null || owner.IsVillage || owner.OwnerClan == null) return;
            MobileParty g = GarrisonOf(s.Id);
            // Beaten since the last look: the fort burns (the party was ours and is gone).
            if (g == null && D.Forts.ContainsKey(s.Id))
            {
                D.Forts.Remove(s.Id);
                D.Burnt[s.Id] = CampaignTime.Now.ToHours + BurntDays * 24;
                LastReport = $"{s.Name}: the garrison is gone, the fort burnt for {BurntDays} days";
                Log.Info("frontier: " + LastReport);
                Disband(PatrolOf(s.Id), owner);
                D.Patrols.Remove(s.Id);
            }
            if (IsBurnt(s.Id)) return;
            // The castle changed hands: the old garrison goes home, the new owner's comes.
            if (g != null && g.ActualClan != owner.OwnerClan)
            {
                Disband(g, g.HomeSettlement);
                Disband(PatrolOf(s.Id), g.HomeSettlement);
                D.Forts.Remove(s.Id);
                D.Patrols.Remove(s.Id);
                g = null;
            }
            if (g == null)
            {
                g = Create(s, owner, FortMen, "{=cwe_fort_garrison}Garrison of {FORT}", patrol: false);
                if (g != null) D.Forts[s.Id] = g.StringId;
            }
            else if (topUp) TopUp(g, owner, FortMen);
            if (BattleSettings.FrontierPatrols && g != null)
            {
                MobileParty p = PatrolOf(s.Id);
                if (p == null)
                {
                    p = Create(s, owner, PatrolMen, "{=cwe_fort_patrol}Patrol of {FORT}", patrol: true);
                    if (p != null) D.Patrols[s.Id] = p.StringId;
                }
                else if (topUp) TopUp(p, owner, PatrolMen);
            }
        }

        private MobileParty Create(WildSite s, Settlement owner, int men, string name, bool patrol)
        {
            TroopRoster roster = Draw(owner, men);
            if (roster == null || roster.TotalManCount < Math.Max(2, men / 3)) return null;
            var at = new CampaignVec2(LivingWorld.SceneToMap(s.At), true);
            var text = new TextObject(name);
            text.SetTextVariable("FORT", s.Name);
            MobileParty p = CustomPartyComponent.CreateCustomPartyWithTroopRoster(at, patrol ? 0.5f : 0f, owner, text, owner.OwnerClan, roster,
                TroopRoster.CreateDummyTroopRoster(), owner.Owner, "", "", 0f, false);
            if (p == null) return null;
            p.Ai.SetDoNotMakeNewDecisions(true);
            if (patrol) p.SetMovePatrolAroundPoint(at, MobileParty.NavigationType.Default);
            else p.SetMoveModeHold();
            LastReport = $"{text}: {roster.TotalManCount} men";
            Log.Info("frontier: " + LastReport);
            return p;
        }

        /// <summary>Up to n men taken from the owner's garrison (the fort's are its men, not new ones), the strongest kinds
        /// first spread over the roster's troop types.</summary>
        private static TroopRoster Draw(Settlement owner, int n)
        {
            TroopRoster from = owner.Town?.GarrisonParty?.MemberRoster;
            if (from == null) return null;
            var roster = TroopRoster.CreateDummyTroopRoster();
            var kinds = from.GetTroopRoster().Where(e => !e.Character.IsHero && e.Number - e.WoundedNumber > 0).ToList();
            if (kinds.Count == 0) return roster;
            // keep at least a third of the garrison at home
            int spare = Math.Max(0, from.TotalHealthyCount - from.TotalManCount / 3);
            int want = Math.Min(n, spare);
            for (int i = 0; want > 0 && kinds.Count > 0; i++)
            {
                TroopRosterElement e = kinds[i % kinds.Count];
                int left = from.GetTroopRoster().FirstOrDefault(x => x.Character == e.Character).Number;
                if (left <= 1) { kinds.Remove(e); continue; }
                from.AddToCounts(e.Character, -1);
                roster.AddToCounts(e.Character, 1);
                want--;
            }
            return roster;
        }

        private static void TopUp(MobileParty p, Settlement owner, int men)
        {
            int need = men - p.MemberRoster.TotalManCount;
            if (need <= 0) return;
            TroopRoster more = Draw(owner, need);
            if (more == null) return;
            foreach (TroopRosterElement e in more.GetTroopRoster()) p.MemberRoster.AddToCounts(e.Character, e.Number);
        }

        private static void Disband(MobileParty p, Settlement home)
        {
            if (p == null || !p.IsActive) return;
            try
            {
                // The men go back into their castle's garrison if it is still theirs, else they go home on the road.
                TroopRoster back = home?.Town?.GarrisonParty?.MemberRoster;
                if (back != null && home.OwnerClan == p.ActualClan)
                    foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster()) if (!e.Character.IsHero) back.AddToCounts(e.Character, e.Number);
                DestroyPartyAction.ApplyForDisbanding(p, home);
            }
            catch (Exception e) { Log.Info($"frontier: disbanding {p.Name}: {e.Message}"); }
        }

        // ---------------------------------------------------------------- caravan tolls

        private bool _started;

        /// <summary>The first hour's garrisoning (Hourly's start block), run now: frontier_forts_at_load calls it at mission start, under the
        /// loading screen. With no mission scene yet it does nothing and the first hourly tick does it as before.</summary>
        internal void GarrisonAtStart()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool ran = StartForts(Scene);
            Log.Info(ran ? $"frontier: forts garrisoned at mission start in {sw.Elapsed.TotalMilliseconds:F1} ms ({D.Forts.Count} garrisons)"
                         : "frontier: forts at load -- " + (_started ? "already done" : Scene == null ? "no mission scene yet, left to the first hour" : "forts off"));
        }

        private bool StartForts(string scene)
        {
            if (_started || scene == null || !BattleSettings.Wilderness || !BattleSettings.FrontierForts) return false;
            _started = true;   // the first hour in the world: the forts garrisoned now, not after a day
            try { foreach (WildSite s in WildSites.All(scene)) if (s.Kind == "fort") Keep(s, false); }
            catch (Exception e) { Log.Info($"frontier: {e.GetType().Name}: {e.Message}"); }
            return true;
        }

        private void Hourly()
        {
            string scene = Scene;
            if (scene == null) return;
            StartForts(scene);
            if (!BattleSettings.Wilderness || !BattleSettings.CaravanTolls) return;
            try
            {
                var gates = WildSites.All(scene).Where(s => s.Kind == "toll" || (s.Kind == "fort" && s.Flags.Contains("road"))).ToList();
                if (gates.Count == 0) return;
                double now = CampaignTime.Now.ToHours;
                float r2 = TollRadius * TollRadius;
                foreach (MobileParty c in MobileParty.AllCaravanParties)
                {
                    if (!c.IsActive || c.CurrentSettlement != null || c.IsCurrentlyAtSea || c.PartyTradeGold <= 0) continue;
                    Vec2 at = LivingWorld.MapToScene(c.Position.ToVec2());
                    foreach (WildSite s in gates)
                    {
                        if ((s.At - at).LengthSquared > r2) continue;
                        if (s.Kind == "fort" && IsBurnt(s.Id)) continue;
                        Settlement owner = s.Owner;
                        if (owner == null || c.ActualClan == owner.OwnerClan) continue;
                        if (c.MapFaction != null && owner.MapFaction != null && c.MapFaction.IsAtWarWith(owner.MapFaction)) continue;
                        string key = c.StringId + "|" + s.Id;
                        if (TollLedger.PaidWithin(D.Tolled, key, now)) continue;
                        int toll = TollLedger.CaravanToll(c.PartyTradeGold, TollShare, TollMin, TollMax);
                        if (toll <= 0) continue;
                        c.PartyTradeGold -= toll;
                        Settlement town = owner.IsTown ? owner : (owner.IsVillage ? owner.Village?.Bound : null);
                        if (town?.Town != null && town.IsTown) town.Town.TradeTaxAccumulated += toll;
                        else if (owner.Owner != null) GiveGoldAction.ApplyBetweenCharacters(null, owner.Owner, toll, true);
                        D.Tolled[key] = now;
                        D.TollsPaid++;
                        D.TollGold += toll;
                        LastReport = $"{c.Name} paid {toll} denars at the {s.Kind} near {owner.Name}";
                    }
                }
                TollLedger.Prune(D.Tolled, now);
            }
            catch (Exception e) { Log.Info($"frontier tolls: {e.GetType().Name}: {e.Message}"); }
        }

        public override void SyncData(IDataStore dataStore)
        {
            // The table in chunks (TollLedger.SaveStrings): one string over 32,767 bytes saves but cannot be loaded.
            string json = null;
            List<string> parts = null;
            int chunks = 0;
            if (dataStore.IsSaving)
            {
                TollLedger.BeforeSave(D.Tolled, CampaignTime.Now.ToHours);
                json = JsonConvert.SerializeObject(D);
                parts = TollLedger.SaveStrings(json);
                chunks = parts.Count;
            }
            dataStore.SyncData("cwe_frontier_v2_chunks", ref chunks);
            if (chunks > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < chunks; i++)
                {
                    string part = dataStore.IsSaving ? parts[i] : null;
                    dataStore.SyncData("cwe_frontier_v2_" + i, ref part);
                    if (dataStore.IsLoading) sb.Append(part);
                }
                if (dataStore.IsLoading) json = sb.ToString();
            }
            else if (dataStore.IsLoading)
            {
                dataStore.SyncData("cwe_frontier", ref json);   // a 0.1 save (one string: it loaded, so it was under the limit)
            }
            if (dataStore.IsLoading)
            {
                Instance = this;
                try { D = string.IsNullOrEmpty(json) ? new Data() : JsonConvert.DeserializeObject<Data>(json) ?? new Data(); }
                catch (Exception) { D = new Data(); }
                TollLedger.AfterLoad(D.Tolled);   // a 0.1 save's table, cut to the last day of passages it holds
            }
        }
    }
}
