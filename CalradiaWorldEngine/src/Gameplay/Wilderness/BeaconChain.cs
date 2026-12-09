using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using CalradiaWorldEngine.Gameplay.Sieges;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Wilderness
{
    /// <summary>
    /// The beacon chain (WILDERNESS_DESIGN.md 5.6; battle_settings beacon_chain): the signal stations of the wilderness --
    /// beacons, watchtowers and forts -- pass a warning from the frontier to their castle, fire by fire.
    /// <list type="bullet">
    /// <item><b>The chain</b>, worked out once from the sites: each station's next hop is the nearest station of the same
    /// owner, within <see cref="Hop"/> m, that stands nearer the owner castle; the last hop is the castle itself.</item>
    /// <item><b>Lighting</b>: a station lights when an army of a kingdom at war with its owner's comes within
    /// <see cref="Threat"/> m; each next station lights <see cref="HopDelayMin"/>-<see cref="HopDelayMax"/> real seconds
    /// after the one before (visible from the next hill), until the castle has the warning. The player hears of it when in
    /// the owner's realm, and when the fire reaches the castle.</item>
    /// <item><b>Fires</b> burn while the threat stays, and go out a campaign day after it leaves. A lit station within
    /// <see cref="FireView"/> m of the player shows its fire (a big fire and smoke), so a chain lighting is seen.</item>
    /// </list>
    /// Derived from campaign state each scan: nothing saved. WildernessLife's single beacons step aside while this is on.
    /// </summary>
    public class BeaconChain : MissionLogic
    {
        public static float Hop = 3500f, Threat = 2500f, FireView = 5000f, HopDelayMin = 30f, HopDelayMax = 60f;
        public static float OutAfterHours = 24f;

        private sealed class Station
        {
            public WildSite Site;
            public Station Next;          // null: the castle is next
            public Vec2 Castle;
            public float LitAt = -1f;     // mission seconds; -1 dark
            public double Fresh;          // campaign hours when the threat was last confirmed along this station's chain
            public bool Origin;           // lit by a threat of its own
            public GameEntity Fire, Smoke;
            public bool Told;
            public bool Blind;            // beacon_chain_sight: lights, but nothing it sees carries the warning on
            public MobileParty Host;      // the host whose coming lit the chain (for SiegeNews)
            public Vec2 SeenAt;
        }

        private List<Station> _stations;
        private string _scene;
        private float _t, _next, _nextScan;

        public static BeaconChain Instance => Mission.Current?.GetMissionBehavior<BeaconChain>();
        public int Stations => _stations?.Count ?? 0;
        public int LitNow => _stations?.Count(s => s.LitAt >= 0f) ?? 0;
        public int Reached { get; private set; }

        /// <summary>Tests: where a station's warning goes ("owner", the next station's id, "blind"; null: no such station).</summary>
        public string LinkOf(string siteId)
        {
            if (_stations == null && Mission.Current != null) Build();
            Station st = _stations?.FirstOrDefault(s => s.Site.Id == siteId);
            return st == null ? null : st.Blind ? "blind" : st.Next != null ? st.Next.Site.Id : "owner";
        }

        /// <summary>Tests: work the chain out again (after a switch changed), every fire out.</summary>
        public void Rebuild()
        {
            if (_stations != null) foreach (Station s in _stations) Douse(s);
            _stations = null;
            if (Mission.Current != null) Build();
        }

        /// <summary>Tests: whether a station's fire is burning.</summary>
        public bool IsLit(string siteId) => _stations?.FirstOrDefault(s => s.Site.Id == siteId)?.LitAt >= 0f;
        public string LastReport { get; private set; } = "";

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (_t < _next) return;
            _next = _t + 1f;
            if (!BattleSettings.Wilderness || !BattleSettings.BeaconChain || Campaign.Current == null)
            {
                if (_stations != null) foreach (Station s in _stations) Douse(s);
                return;
            }
            try { Step(); }
            catch (Exception e) { Log.Info($"beacon chain: {e.GetType().Name}: {e.Message}"); _next = _t + 10f; }
        }

        private void Build()
        {
            _scene = Mission.SceneName;
            var sites = WildSites.All(_scene).Where(s => s.Kind == "beacon" || s.Kind == "tower" || s.Kind == "fort").ToList();
            _stations = sites.Select(s => new Station { Site = s }).ToList();
            foreach (Station st in _stations)
            {
                Settlement owner = st.Site.Owner;
                st.Castle = owner != null ? LivingWorld.MapToScene(owner.GatePosition.ToVec2()) : st.Site.At;
            }
            foreach (Station st in _stations)
            {
                float mine = (st.Site.At - st.Castle).Length;
                Station best = null;
                float bd = float.MaxValue;
                foreach (Station o in _stations)
                {
                    if (o == st || o.Site.OwnerId != st.Site.OwnerId) continue;
                    float d = (o.Site.At - st.Site.At).Length;
                    if (d > Hop || (o.Site.At - o.Castle).Length > mine - 200f) continue;
                    if (d < bd) { bd = d; best = o; }
                }
                st.Next = best;
            }
            // R-156 4c (beacon_chain_sight): the builder's lines of sight override the nearest-station rule where they name
            // the station (watch_chain_<scene>.tsv); a blind station lights but passes nothing on
            int seen = 0, blind = 0;
            if (BattleSettings.BeaconChainSight)
            {
                Dictionary<string, string> table = WatchChainRules.Parse(ReadChain(_scene));
                var byId = _stations.ToDictionary(s => s.Site.Id, StringComparer.Ordinal);
                foreach (Station st in _stations)
                {
                    WatchChainRules.Hop hop = WatchChainRules.Resolve(st.Site.Id, table, byId.ContainsKey, out string nextId);
                    if (hop == WatchChainRules.Hop.Fallback) continue;
                    seen++;
                    st.Blind = hop == WatchChainRules.Hop.Blind;
                    st.Next = hop == WatchChainRules.Hop.Station ? byId[nextId] : null;
                    if (st.Blind) blind++;
                }
            }
            Log.Info($"beacon chain: {_stations.Count} stations, {_stations.Count(s => s.Next != null)} with a next hop, " +
                     $"{_stations.Count(s => s.Next == null && !s.Blind)} handing to their castle" +
                     (BattleSettings.BeaconChainSight ? $"; by sight: {seen} from the table, {blind} blind" : ""));
        }

        private static IEnumerable<string> ReadChain(string scene)
        {
            string path = System.IO.Path.Combine(ModulePaths.Data, $"watch_chain_{scene}.tsv");
            try { return System.IO.File.Exists(path) ? System.IO.File.ReadAllLines(path) : Array.Empty<string>(); }
            catch (Exception e) { Log.Info($"beacon chain: {path} unread ({e.GetType().Name})"); return Array.Empty<string>(); }
        }

        private void Step()
        {
            if (_stations == null || _scene != Mission.SceneName) Build();
            double now = CampaignTime.Now.ToHours;
            // 1. threats, every 10 s
            if (_t >= _nextScan)
            {
                _nextScan = _t + 10f;
                var armies = new List<(MobileParty Party, Vec2 At)>();
                foreach (Kingdom k in Kingdom.All)
                    foreach (Army a in k.Armies)
                        if (a.LeaderParty != null && !a.LeaderParty.IsCurrentlyAtSea) armies.Add((a.LeaderParty, LivingWorld.MapToScene(a.LeaderParty.Position.ToVec2())));
                foreach (Station st in _stations)
                {
                    IFaction owner = st.Site.Owner?.MapFaction;
                    if (owner == null) continue;
                    foreach ((MobileParty p, Vec2 at) in armies)
                    {
                        if (p.MapFaction == null || !p.MapFaction.IsAtWarWith(owner)) continue;
                        if ((at - st.Site.At).LengthSquared > Threat * Threat) continue;
                        st.Fresh = now;
                        st.Host = p;
                        st.SeenAt = at;
                        if (st.LitAt < 0f)
                        {
                            Light(st, origin: true);
                            if (Hero.MainHero?.MapFaction == owner)
                                Say($"A fire is lit at the {st.Site.Kind} near {st.Site.Owner.Name}: {p.Army?.Name ?? p.Name} is close.");
                        }
                        break;
                    }
                }
            }
            // 2. the warning passes on, hop by hop; freshness follows it
            foreach (Station st in _stations)
            {
                if (st.LitAt < 0f) continue;
                float delay = HopDelayMin + (HopDelayMax - HopDelayMin) * ((Math.Abs(st.Site.Id.GetHashCode()) % 100) / 100f);
                if (_t - st.LitAt < delay) continue;
                if (st.Next != null)
                {
                    if (st.Next.Fresh < st.Fresh) st.Next.Fresh = st.Fresh;
                    if (st.Host != null && (st.Next.Host == null || st.Next.Fresh <= st.Fresh)) { st.Next.Host = st.Host; st.Next.SeenAt = st.SeenAt; }
                    if (st.Next.LitAt < 0f) Light(st.Next, origin: false);
                }
                else if (!st.Told && !st.Blind)
                {
                    st.Told = true;
                    Reached++;
                    LastReport = $"the warning reached {st.Site.Owner?.Name}";
                    Log.Info("beacon chain: " + LastReport);
                    if (Hero.MainHero?.MapFaction == st.Site.Owner?.MapFaction)
                        Say($"The beacons have carried the warning to {st.Site.Owner?.Name}.");
                    // R-146 hand-off (siege-works, d9c941c1): the fire's arrival is word to the owner; SiegeNews.Hear does
                    // nothing with siege_alarm_news off or for a village owner
                    if (BattleSettings.BeaconChainSight && WatchChainRules.TellsOwner(WatchChainRules.Hop.Owner, st.Site.Owner != null, st.Host != null))
                        SiegeNews.Hear(st.Site.Owner, st.Host, st.SeenAt, CampaignTime.Now.ToHours, SiegeNewsRules.Bearer.Beacon,
                                       WatchChainRules.Source(st.Site.Kind, st.Site.Owner.Name?.ToString()));
                }
                else if (!st.Told && st.Blind)
                {
                    st.Told = true;
                    LastReport = $"the {st.Site.Kind} near {st.Site.Owner?.Name} is lit, but no station sees it";
                    Log.Info("beacon chain: " + LastReport);
                }
            }
            // 3. fires out a day after the threat; shown near the player
            Vec2 me = Mission.MainAgent?.Position.AsVec2 ?? Vec2.Invalid;
            foreach (Station st in _stations)
            {
                if (st.LitAt >= 0f && now - st.Fresh > OutAfterHours) { st.LitAt = -1f; st.Origin = false; st.Told = false; st.Host = null; }
                bool show = st.LitAt >= 0f && me.IsValid && (st.Site.At - me).Length < FireView;
                if (show && st.Fire == null) Kindle(st);
                else if (!show && st.Fire != null) Douse(st);
            }
        }

        private void Light(Station st, bool origin)
        {
            st.LitAt = _t;
            st.Origin = origin;
            if (st.Fresh <= 0) st.Fresh = CampaignTime.Now.ToHours;
            LastReport = $"{st.Site.Kind} near {st.Site.Owner?.Name} lit{(origin ? " (the threat)" : "")}";
            // R-156 4c (beacon_chain_horn): the keeper sounds his horn as he lights the fire, heard near the station
            if (BattleSettings.BeaconChainHorn && Mission.Current != null)
            {
                Vec2 me = Mission.MainAgent?.Position.AsVec2 ?? Vec2.Invalid;
                if (me.IsValid && WatchChainRules.HornHeard((st.Site.At - me).Length))
                {
                    Vec3 at = new Vec3(st.Site.At.x, st.Site.At.y, Mission.Scene.GetTerrainHeight(st.Site.At, true) + (st.Site.Kind == "tower" ? 11f : 2f));
                    Mission.MakeSound(SoundEvent.GetEventIdFromString(HornEvent), at, false, true, -1, -1);
                    Horns++;
                }
            }
        }

        /// <summary>The native war horn (Native's alerts) sounded from a lighting station.</summary>
        public const string HornEvent = "event:/alerts/horns/attack";
        /// <summary>Tests: horns sounded near the player since the mission began.</summary>
        public int Horns { get; private set; }

        private void Kindle(Station st)
        {
            Scene scene = Mission.Scene;
            Vec2 p = st.Site.At;
            var f = MatrixFrame.Identity;
            // a tower's fire burns on its top (wild_build: towers 10-15 m), a beacon's and a fort's on the ground
            float lift = st.Site.Kind == "tower" ? 11f : 0f;
            f.origin = new Vec3(p.x, p.y, scene.GetTerrainHeight(p, true) + lift);
            st.Fire = Make(scene, "burning_campfire_big", f);
            f.origin.z += 2f;
            st.Smoke = Make(scene, "battleground_fire_smoke_vertical", f);
        }

        private static GameEntity Make(Scene scene, string prefab, MatrixFrame f)
        {
            try
            {
                GameEntity e = GameEntity.Instantiate(scene, prefab, true);
                if (e != null) e.SetGlobalFrame(in f);
                return e;
            }
            catch (Exception) { return null; }
        }

        private static void Douse(Station st)
        {
            st.Fire?.Remove(0);
            st.Smoke?.Remove(0);
            st.Fire = st.Smoke = null;
        }

        /// <summary>Tests: light a station now as if a threat were there (by site id), the chain then runs on its own.</summary>
        public bool LightNow(string siteId, MobileParty host = null)
        {
            if (_stations == null) Build();
            Station st = _stations.FirstOrDefault(s => s.Site.Id == siteId);
            if (st == null) return false;
            st.Fresh = CampaignTime.Now.ToHours;
            if (host != null) { st.Host = host; st.SeenAt = LivingWorld.MapToScene(host.Position.ToVec2()); }
            Light(st, origin: true);
            return true;
        }

        protected override void OnEndMission()
        {
            if (_stations != null) foreach (Station s in _stations) Douse(s);
            _stations = null;
        }

        private static void Say(string text) => InformationManager.DisplayMessage(new InformationMessage(text, Colors.Yellow));
    }
}
