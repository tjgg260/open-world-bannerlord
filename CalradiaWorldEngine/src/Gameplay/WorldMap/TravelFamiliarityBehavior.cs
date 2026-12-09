using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.WorldMap
{
    /// <summary>
    /// What the player (and each companion) knows of the land (MAP_UI_DESIGN.md 9.5), saved with the campaign as one
    /// JSON string (strings always save, as OpenWorldSaveBehavior's do):
    /// - per settlement: visits, first and last visit day, hours spent in its region (its Voronoi cell among our placed
    ///   centres), for the player and for every hero while they ride in the party;
    /// - fixes (a settlement entered, an interior, later signposts and milestones: the position is known exactly) and the
    ///   road / off-road km since the last one, which feed "where are we" (f_fix);
    /// - the pencilled route: breadcrumbs since the last fix become a leg at the next fix (never up to the live position);
    /// - companions' circles (the last three), the player's pins, and the precise style's fog of war (512 x 512 bits).
    /// Sampled by WorldMapView every 0.5 s from the player agent (the settlement, never the pocket's sky position, when
    /// inside an interior).
    /// </summary>
    public sealed class TravelFamiliarityBehavior : CampaignBehaviorBase
    {
        public static TravelFamiliarityBehavior Instance { get; private set; }

        public const int FogN = 512;
        public const float SightMetres = 1500f;   // decision 3.3: the native spotting range scaled; a fixed sight for now

        public sealed class SettlementFam
        {
            public int Visits;
            public float FirstDay = -1f, LastDay = -1f;
        }

        public sealed class Leg
        {
            public List<float[]> P = new List<float[]>();
            public bool Road;
            public float Day;
        }

        public sealed class Circle
        {
            public float X, Y, R;
            public string Who;
            public float Hour;
        }

        public sealed class Pin
        {
            public float X, Y;
            public bool Waypoint;
        }

        public sealed class Data
        {
            public Dictionary<string, SettlementFam> Settlements = new Dictionary<string, SettlementFam>();
            /// <summary>hero id ("main" = the player) -> settlement id (its region) -> hours.</summary>
            public Dictionary<string, Dictionary<string, float>> Hours = new Dictionary<string, Dictionary<string, float>>();
            public float FixX, FixY, FixHour = -1f;
            public string FixKind, FixSettlement;
            public float RoadKm, OffKm;
            public List<float[]> Crumbs = new List<float[]>();
            public List<Leg> Legs = new List<Leg>();
            public List<Circle> Circles = new List<Circle>();
            public List<Pin> Pins = new List<Pin>();
            public string Fog;
        }

        public Data D = new Data();
        private byte[] _fog = new byte[FogN * FogN / 8];
        private string _inSettlement;
        private Vec2 _lastSample = Vec2.Invalid;
        public int FogVersion { get; private set; }
        public int MarksVersion { get; private set; }

        public TravelFamiliarityBehavior()
        {
            Instance = this;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, WhereAreWe.AddDialogs);   // "Where do you reckon we are?"
        }

        public override void SyncData(IDataStore dataStore)
        {
            // In chunks: a save archive stores each entry's length in 16 bits (ArchiveDeserializer.LoadFrom reads a short),
            // so one string over 32,767 bytes -- the fog alone is ~44 KB of Base64 -- left the whole save unloadable
            // ("Array dimensions exceeded"). 8,000 characters a chunk stay under it even as 3-byte UTF-8.
            const int Chunk = 8000;
            string json = null;
            int chunks = 0;
            if (dataStore.IsSaving)
            {
                D.Fog = Convert.ToBase64String(_fog);
                json = JsonConvert.SerializeObject(D);
                chunks = (json.Length + Chunk - 1) / Chunk;
            }
            dataStore.SyncData("cwe_travel_v2_chunks", ref chunks);
            if (chunks > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < chunks; i++)
                {
                    string part = dataStore.IsSaving ? json.Substring(i * Chunk, Math.Min(Chunk, json.Length - i * Chunk)) : null;
                    dataStore.SyncData("cwe_travel_v2_" + i, ref part);
                    if (dataStore.IsLoading) sb.Append(part);
                }
                if (dataStore.IsLoading) json = sb.ToString();
            }
            else if (dataStore.IsLoading)
            {
                dataStore.SyncData("cwe_travel_v1", ref json);   // a save from before the chunks (small enough to have loaded)
            }
            if (dataStore.IsLoading)
            {
                Instance = this;
                try
                {
                    D = string.IsNullOrEmpty(json) ? new Data() : JsonConvert.DeserializeObject<Data>(json) ?? new Data();
                    byte[] f = string.IsNullOrEmpty(D.Fog) ? null : Convert.FromBase64String(D.Fog);
                    _fog = f != null && f.Length == FogN * FogN / 8 ? f : new byte[FogN * FogN / 8];
                }
                catch (Exception e)
                {
                    Log.Info($"world map: travel familiarity unreadable ({e.Message}); starting afresh");
                    D = new Data();
                    _fog = new byte[FogN * FogN / 8];
                }
                FogVersion++;
                MarksVersion++;
            }
        }

        private static float Day => (float)CampaignTime.Now.ToDays;
        private static float Hour => (float)CampaignTime.Now.ToHours;

        // ---- sampling (WorldMapView, every 0.5 s) ----

        /// <summary>The player is at a world point; settlementId when they are in a settlement or one of its interiors
        /// (then the position is the settlement's, a fix).</summary>
        public void Sample(Vec2 pos, string settlementId)
        {
            if (settlementId != null)
            {
                if (_inSettlement != settlementId) EnterSettlement(settlementId, pos);
                _lastSample = pos;
                return;
            }
            _inSettlement = null;
            if (_lastSample.IsValid)
            {
                float d = (pos - _lastSample).Length;
                if (d > 2000f) d = 0f;   // a teleport (load, test): no distance
                if (WorldPlaces.OnRoad(pos)) D.RoadKm += d / 1000f;
                else D.OffKm += d / 1000f;
                float[] last = D.Crumbs.Count > 0 ? D.Crumbs[D.Crumbs.Count - 1] : null;
                if (last == null || new Vec2(last[0] - pos.x, last[1] - pos.y).Length > 150f)
                {
                    D.Crumbs.Add(new[] { pos.x, pos.y, WorldPlaces.OnRoad(pos) ? 1f : 0f });
                    if (D.Crumbs.Count > 2000) D.Crumbs.RemoveAt(0);
                }
            }
            _lastSample = pos;
            Explore(pos, SightMetres);
        }

        private void EnterSettlement(string id, Vec2 pos)
        {
            _inSettlement = id;
            if (!D.Settlements.TryGetValue(id, out SettlementFam f)) D.Settlements[id] = f = new SettlementFam();
            if (f.LastDay < 0f || Day - f.LastDay > 0.25f || D.FixSettlement != id) f.Visits++;
            if (f.FirstDay < 0f) f.FirstDay = Day;
            f.LastDay = Day;
            Place p = WorldPlaces.ById.TryGetValue(id, out Place pl) ? pl : null;
            Fix(p?.Centre ?? pos, "settlement", id);
            Explore(p?.Centre ?? pos, SightMetres);
        }

        /// <summary>The position is known exactly here (a settlement, an interior, a signpost, a milestone): the
        /// breadcrumbs since the last fix become a pencilled leg, and dead reckoning starts again.</summary>
        public void Fix(Vec2 pos, string kind, string settlementId)
        {
            if (D.FixHour >= 0f && D.Crumbs.Count > 0)
            {
                var leg = new Leg { Day = Day, Road = D.Crumbs.Count(c => c[2] > 0.5f) * 2 >= D.Crumbs.Count };
                leg.P.Add(new[] { D.FixX, D.FixY });
                foreach (float[] c in D.Crumbs) leg.P.Add(new[] { c[0], c[1] });
                leg.P.Add(new[] { pos.x, pos.y });
                if (leg.P.Count >= 2) D.Legs.Add(leg);
                if (D.Legs.Count > 60) D.Legs.RemoveAt(0);
            }
            D.Crumbs.Clear();
            D.FixX = pos.x;
            D.FixY = pos.y;
            D.FixHour = Hour;
            D.FixKind = kind;
            D.FixSettlement = settlementId;
            D.RoadKm = D.OffKm = 0f;
            MarksVersion++;
        }

        // ---- hours in regions ----

        private void OnHourlyTick()
        {
            if (OpenWorldCampaignContextRunning() == false || !_lastSample.IsValid) return;
            Place region = _inSettlement != null && WorldPlaces.ById.TryGetValue(_inSettlement, out Place p) ? p : WorldPlaces.RegionOf(_lastSample);
            if (region == null) return;
            AddHours("main", region.Id, 1f);
            MobileParty mp = MobileParty.MainParty;
            if (mp?.MemberRoster == null) return;
            foreach (TroopRosterElement e in mp.MemberRoster.GetTroopRoster())
            {
                if (e.Character?.HeroObject != null && e.Character.HeroObject != Hero.MainHero) AddHours(e.Character.HeroObject.StringId, region.Id, 1f);
            }
        }

        private static bool OpenWorldCampaignContextRunning() => Context.OpenWorldCampaignContext.Current != null;

        private void AddHours(string who, string region, float h)
        {
            if (!D.Hours.TryGetValue(who, out var m)) D.Hours[who] = m = new Dictionary<string, float>();
            m.TryGetValue(region, out float v);
            m[region] = v + h;
        }

        /// <summary>A view from a high place: hours added to the region under it (the player knows the land better for it).</summary>
        public void Familiarize(Vec2 at, float hours)
        {
            Place region = WorldPlaces.RegionOf(at);
            if (region != null) AddHours("main", region.Id, hours);
        }

        /// <summary>Hours a hero ("main" = the player) has spent in a settlement's region.</summary>
        public float RegionHours(string who, string region) =>
            region != null && D.Hours.TryGetValue(who, out var m) && m.TryGetValue(region, out float v) ? v : 0f;

        public int Visits(string settlementId) => D.Settlements.TryGetValue(settlementId, out SettlementFam f) ? f.Visits : 0;

        /// <summary>Km since the last fix (road, off road) and the hours since it; (0, 0, -1) with no fix yet.</summary>
        public (float Road, float Off, float HoursSince) SinceFix => (D.RoadKm, D.OffKm, D.FixHour < 0f ? -1f : Hour - D.FixHour);

        // ---- circles and pins ----

        public void AddCircle(Vec2 centre, float radius, string who)
        {
            D.Circles.Add(new Circle { X = centre.x, Y = centre.y, R = radius, Who = who, Hour = Hour });
            while (D.Circles.Count > 3) D.Circles.RemoveAt(0);
            MarksVersion++;
        }

        public void AddPin(Vec2 at)
        {
            D.Pins.Add(new Pin { X = at.x, Y = at.y });
            MarksVersion++;
        }

        /// <summary>The pins on the player's map as points (rumour_pins_once, D088: what has been told is read from the map).</summary>
        public List<(float X, float Y)> PinPoints()
        {
            var list = new List<(float X, float Y)>(D.Pins.Count);
            foreach (Pin p in D.Pins) list.Add((p.X, p.Y));
            return list;
        }

        /// <summary>Removes the pin nearest a point within radius metres; true if one went.</summary>
        public bool RemovePinNear(Vec2 at, float radius)
        {
            Pin best = D.Pins.OrderBy(p => (new Vec2(p.X, p.Y) - at).Length).FirstOrDefault();
            if (best == null || (new Vec2(best.X, best.Y) - at).Length > radius) return false;
            D.Pins.Remove(best);
            MarksVersion++;
            return true;
        }

        public void SetWaypoint(Pin p)
        {
            foreach (Pin q in D.Pins) q.Waypoint = q == p;
            MarksVersion++;
        }

        // ---- fog of war (precise style) ----

        public float WorldSize = 52096f;

        private void Explore(Vec2 pos, float radius)
        {
            float cell = WorldSize / FogN;
            int ci = (int)(pos.x / cell), cj = (int)((WorldSize - pos.y) / cell);   // row 0 = north, as the sheet
            int r = (int)Math.Ceiling(radius / cell);
            bool changed = false;
            for (int j = Math.Max(0, cj - r); j <= Math.Min(FogN - 1, cj + r); j++)
                for (int i = Math.Max(0, ci - r); i <= Math.Min(FogN - 1, ci + r); i++)
                {
                    if ((i - ci) * (i - ci) + (j - cj) * (j - cj) > r * r) continue;
                    int k = j * FogN + i;
                    if ((_fog[k >> 3] & (1 << (k & 7))) != 0) continue;
                    _fog[k >> 3] |= (byte)(1 << (k & 7));
                    changed = true;
                }
            if (changed) FogVersion++;
        }

        /// <summary>A fog cell (row 0 = north) explored.</summary>
        public bool Explored(int i, int j)
        {
            int k = j * FogN + i;
            return (_fog[k >> 3] & (1 << (k & 7))) != 0;
        }

        public int ExploredCount()
        {
            int n = 0;
            foreach (byte b in _fog) for (int k = 0; k < 8; k++) n += (b >> k) & 1;
            return n;
        }
    }
}
