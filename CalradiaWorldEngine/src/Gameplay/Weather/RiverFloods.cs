using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using static TaleWorlds.CampaignSystem.ComponentInterfaces.MapWeatherModel;

namespace CalradiaWorldEngine.Gameplay.Weather
{
    /// <summary>
    /// River floods (WISHLIST_WORLD 3, "floods"; battle_settings floods). The world builder's river_flood_&lt;world&gt;.tsv lists, per
    /// water body, its normal level, how far a flood lifts it, the flood planes that show the lifted water (rows of
    /// river_flood_planes_&lt;world&gt;.tsv: the water plane prefab, scaled) and the fords and low road stretches the flood covers.
    /// A body floods in the spring thaw (the first <see cref="ThawDays"/> days of spring) and on a heavy-rain or storm day at it;
    /// its water rises over a game hour and falls over another after. While it rises the flood planes near the player (within
    /// <see cref="PlaneMetres"/>) stand at <c>level + rise x share</c>; the normal planes stay under them. With the water over a ford
    /// or a road stretch by <see cref="ClosedDepth"/> or more:
    /// <list type="bullet">
    /// <item>the player is held to a wade there (<see cref="Wade"/> m/s, a rider too) and told once at the bank: "the ford is in flood";</item>
    /// <item>parties on a covered road segment of the road graph are slowed 50 % on the map (<see cref="PartyPenalty"/>), whose road and ford
    /// they cannot use at speed; the campaign's own ford faces are never touched.</item>
    /// </list>
    /// A state not saved: a flood in the thaw or in the rain that is on when the player comes near is already up. Without the files the
    /// feature does nothing.
    /// </summary>
    public class RiverFloods : MissionLogic
    {
        public const int ThawDays = 14;
        public const float Every = 3f, TrackMetres = 3000f, PlaneMetres = 1500f, RemoveMargin = 300f, ClosedDepth = 0.35f, Wade = 1.2f, WarnMetres = 30f;
        public const float PartyPenalty = 0.5f;

        private sealed class Ford { public string Id; public Vec2 At; public float Half, Depth; }
        private sealed class Cover { public string Id; public Vec2 A, B; public float Length, Depth; }
        private sealed class Plane { public float X, Y, Z, SX, SY; public GameEntity Live; public float Applied = -1f; }

        private sealed class Body
        {
            public string Id;
            public bool River;
            public float Level, Rise;
            public readonly List<int> FloodRows = new List<int>();
            public readonly List<Ford> Fords = new List<Ford>();
            public readonly List<Cover> Roads = new List<Cover>();
            public Vec2 Centre = Vec2.Invalid;
            public Vec2 Lo = new Vec2(float.MaxValue, float.MaxValue), Hi = new Vec2(float.MinValue, float.MinValue);   // the extent of its planes, fords and road stretches
            public float L, Target;
            public bool Init;
            public double Seen;

            public void Reach(Vec2 p) { Lo = new Vec2(Math.Min(Lo.x, p.x), Math.Min(Lo.y, p.y)); Hi = new Vec2(Math.Max(Hi.x, p.x), Math.Max(Hi.y, p.y)); }

            /// <summary>The point of the body's extent nearest to p (p itself inside it).</summary>
            public Vec2 Nearest(Vec2 p) => new Vec2(MathF.Clamp(p.x, Lo.x, Hi.x), MathF.Clamp(p.y, Lo.y, Hi.y));
        }

        private List<Body> _bodies;
        private Plane[] _planes = new Plane[0];
        private Body[] _owner = new Body[0];   // flood plane row -> its body
        private string _file;
        private float _timer = 1f, _planeTimer = 1f;
        private HashSet<int> _wanted = new HashSet<int>();
        private double _lastHours = -1;
        private readonly Dictionary<string, float> _told = new Dictionary<string, float>();
        private float _t;
        private Agent _held;
        private bool _loadFailed;

        /// <summary>Road graph segment ids under flood water now (read by the campaign's speed model on its worker threads: replaced whole).</summary>
        private static volatile HashSet<int> _coveredRoads = new HashSet<int>();

        /// <summary>The places under flood water now (a ford with its length, a road stretch with its width): segment ends and a radius.</summary>
        private static volatile List<(Vec2 A, Vec2 B, float R)> _closed = new List<(Vec2, Vec2, float)>();

        /// <summary>Whether a point lies in water too deep to work or walk in (the local walkers' spots keep off it).</summary>
        public static bool Blocks(Vec2 p)
        {
            List<(Vec2 A, Vec2 B, float R)> list = _closed;
            for (int i = 0; i < list.Count; i++) if (DistanceToSegment(p, list[i].A, list[i].B) < list[i].R) return true;
            return false;
        }

        public static RiverFloods Instance => Mission.Current?.GetMissionBehavior<RiverFloods>();
        public int Bodies => _bodies?.Count ?? 0;
        public int Flooding => _bodies?.Count(b => b.L > 0.02f) ?? 0;
        public int PlanesLive => _planes.Count(p => p.Live != null);
        public int ClosedNow { get; private set; }
        public string LastTold { get; private set; } = "";
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        // ---------------------------------------------------------------- the campaign side

        /// <summary>The speed share a party loses on a road segment under flood water (0 elsewhere). Read only, safe on the campaign's worker threads.</summary>
        public static float PartyLoss(Roads.RoadNetwork.Segment seg) => seg != null && _coveredRoads.Contains(seg.Index) ? PartyPenalty : 0f;

        /// <summary>The loss at a map position: on a covered road segment.</summary>
        public static float PartyLoss(Vec2 mapPos)
        {
            if (!BattleSettings.Floods || _coveredRoads.Count == 0) return 0f;
            Roads.RoadNetwork net = Roads.RoadNetwork.Published;   // (never loads: this runs on the campaign's worker threads; RoadRouting.MainTick loads)
            if (net == null) return 0f;
            return net.NearestRoad(LivingWorld.MapToScene(mapPos), 25f, out Roads.RoadNetwork.Segment seg, out _, out _) ? PartyLoss(seg) : 0f;
        }

        // ---------------------------------------------------------------- loading

        public override void AfterStart()
        {
            _coveredRoads = new HashSet<int>();
            _closed = new List<(Vec2, Vec2, float)>();
            _bodies = null;
            _planes = new Plane[0];
            _owner = new Body[0];
            _file = null;
            _loadFailed = false;
            _lastHours = -1;
            _told.Clear();
        }

        protected override void OnEndMission()
        {
            Clear();
            _coveredRoads = new HashSet<int>();
            _closed = new List<(Vec2, Vec2, float)>();
            if (_held != null) { MountLimit.Clear(_held, "flood"); _held = null; }
        }

        private void Load()
        {
            string scene = Mission.SceneName;
            string table = System.IO.Path.Combine(WorldData.Root, $"river_flood_{scene}.tsv"), planes = System.IO.Path.Combine(WorldData.Root, $"river_flood_planes_{scene}.tsv");
            _bodies = new List<Body>();
            if (!File.Exists(table)) { Log.Info($"floods: {System.IO.Path.GetFileName(table)} not in the world data; no floods"); return; }
            var inv = CultureInfo.InvariantCulture;
            if (File.Exists(planes))
            {
                var rows = new List<Plane>();
                foreach (string line in File.ReadAllLines(planes))
                {
                    string[] t = line.Split('\t');
                    if (line.StartsWith("#")) continue;   // (a header is no row)
                    if (t.Length < 5 || !float.TryParse(t[0], NumberStyles.Float, inv, out float cx)) { rows.Add(null); continue; }   // (a bad line keeps the row numbers true)
                    rows.Add(new Plane { X = cx, Y = F(t[1]), Z = F(t[2]), SX = F(t[3]), SY = F(t[4]) });
                }
                _planes = rows.ToArray();
                _owner = new Body[_planes.Length];
            }
            foreach (string line in File.ReadAllLines(table))
            {
                string[] t = line.Split('\t');
                if (t.Length < 9 || !float.TryParse(t[2], NumberStyles.Float, inv, out float level)) continue;   // (header)
                var b = new Body { Id = t[0], River = t[1] == "river", Level = level, Rise = F(t[3]) };
                foreach (string s in t[6].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) if (int.TryParse(s, out int i) && i >= 0 && i < _planes.Length && _planes[i] != null) b.FloodRows.Add(i);
                foreach (string s in t[7].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    // id@x,y,half_m,depth_m
                    int at = s.IndexOf('@');
                    string[] v = at > 0 ? s.Substring(at + 1).Split(',') : null;
                    if (v == null || v.Length < 4) continue;
                    b.Fords.Add(new Ford { Id = s.Substring(0, at), At = new Vec2(F(v[0]), F(v[1])), Half = F(v[2]), Depth = F(v[3]) });
                }
                foreach (string s in t[8].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    // id@x0,y0>x1,y1,length_m,depth_m
                    int at = s.IndexOf('@'), gt = s.IndexOf('>');
                    if (at <= 0 || gt < at) continue;
                    string[] a = s.Substring(at + 1, gt - at - 1).Split(','), z = s.Substring(gt + 1).Split(',');
                    if (a.Length < 2 || z.Length < 4) continue;
                    b.Roads.Add(new Cover { Id = s.Substring(0, at), A = new Vec2(F(a[0]), F(a[1])), B = new Vec2(F(z[0]), F(z[1])), Length = F(z[2]), Depth = F(z[3]) });
                }
                foreach (int i in b.FloodRows) { _owner[i] = b; b.Reach(new Vec2(_planes[i].X, _planes[i].Y)); }
                foreach (Ford f in b.Fords) b.Reach(f.At);
                foreach (Cover c in b.Roads) { b.Reach(c.A); b.Reach(c.B); }
                if (b.Lo.x <= b.Hi.x) { b.Centre = (b.Lo + b.Hi) * 0.5f; _bodies.Add(b); }
            }
            Log.Info($"floods: {_bodies.Count} water bodies ({_bodies.Count(b => b.River)} rivers), {_planes.Count(p => p != null)} flood planes, {_bodies.Sum(b => b.Fords.Count)} fords and {_bodies.Sum(b => b.Roads.Count)} road stretches under flood water");
        }

        private static float F(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;

        // ---------------------------------------------------------------- the tick

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!BattleSettings.Floods || _loadFailed) { if (_bodies != null && _bodies.Count > 0) { Clear(); _coveredRoads = new HashSet<int>(); } return; }
            _timer -= dt;
            bool plane = (_planeTimer -= dt) <= 0f;
            if (plane) _planeTimer = 0.5f;
            if (!plane && _timer > 0f) return;
            try
            {
                if (_bodies == null) Load();
                if (_bodies.Count == 0) return;
                if (_timer <= 0f) { _timer = Every; Update(); }
                if (plane && Mission.MainAgent != null && Mission.MainAgent.IsActive()) Planes(Mission.MainAgent.Position.AsVec2, _wanted);
            }
            catch (Exception e)
            {
                Log.Info($"floods: {e.GetType().Name}: {e.Message}");
                _loadFailed = _bodies == null;
                _timer = 30f;
            }
        }

        private bool Wet(Body b, Vec2 at)
        {
            CampaignTime now = CampaignTime.Now;
            if (now.GetSeasonOfYear == CampaignTime.Seasons.Spring && now.GetDayOfSeason < ThawDays) return true;   // the thaw
            WeatherEvent e = WeatherEffects.EventAt(LivingWorld.SceneToMap(at));   // (the weather where the player is near the river)
            return e == WeatherEvent.HeavyRain || e == WeatherEvent.Storm;
        }

        private void Update()
        {
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            Vec2 here = me.Position.AsVec2;
            double hours = CampaignTime.Now.ToHours;
            float dh = _lastHours < 0 ? 0f : (float)Math.Min(2.0, Math.Max(0.0, hours - _lastHours));   // a game hour to rise, another to fall
            _lastHours = hours;
            var covered = new HashSet<int>();
            var closed = new List<(Vec2, Vec2, float)>();
            var wanted = new HashSet<int>();   // flood planes that should stand
            float depthHere = 0f;
            string closedBy = null;
            Vec2 closedAt = Vec2.Invalid;
            foreach (Body b in _bodies)
            {
                Vec2 q = b.Nearest(here);
                float dist = (q - here).Length;
                bool tracked = dist < TrackMetres || b.L > 0.001f;
                if (!tracked) continue;
                b.Target = Wet(b, q) ? 1f : 0f;
                if (!b.Init || hours - b.Seen > 6.0) { b.L = b.Target; b.Init = true; }
                else if (b.L < b.Target) b.L = Math.Min(b.Target, b.L + dh);
                else if (b.L > b.Target) b.L = Math.Max(b.Target, b.L - dh);
                b.Seen = hours;
                if (b.L <= 0.02f) continue;
                if (b.River && b.Rise > 0f) foreach (int i in b.FloodRows) wanted.Add(i);
                // The water over a ford or a road stretch now: its full depth less what has not yet risen.
                float low = b.Rise * (1f - b.L);
                foreach (Ford f in b.Fords)
                {
                    float depth = f.Depth - low;
                    if (depth < ClosedDepth) continue;
                    closed.Add((f.At, f.At, f.Half + 4f));
                    float d = (f.At - here).Length;
                    if (d < f.Half + 6f && depth > depthHere) { depthHere = depth; closedBy = f.Id; closedAt = f.At; }
                    else if (d < f.Half + WarnMetres) Warn("ford:" + f.Id, f.At, "The ford is in flood: the water is too deep to cross at speed.");
                }
                foreach (Cover c in b.Roads)
                {
                    float depth = c.Depth - low;
                    if (depth < ClosedDepth) continue;
                    if (int.TryParse(c.Id, out int seg)) covered.Add(seg);
                    closed.Add((c.A, c.B, 5f));
                    float d = DistanceToSegment(here, c.A, c.B);
                    if (d < 5f && depth > depthHere) { depthHere = depth; closedBy = c.Id; closedAt = (c.A + c.B) * 0.5f; }
                    else if (d < WarnMetres) Warn("road:" + c.Id, (c.A + c.B) * 0.5f, "The road ahead is under flood water.");
                }
            }
            _coveredRoads = covered;
            _closed = closed;
            _wanted = wanted;
            Hold(me, depthHere > 0f, closedBy, closedAt);
            ClosedNow = covered.Count;
        }

        internal static float DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            Vec2 ab = b - a;
            float len2 = ab.LengthSquared;
            float t = len2 < 0.0001f ? 0f : MathF.Clamp(Vec2.DotProduct(p - a, ab) / len2, 0f, 1f);
            return (p - (a + ab * t)).Length;
        }

        /// <summary>The player in a flooded ford or on a flooded stretch: a wade, a rider's too.</summary>
        private void Hold(Agent me, bool inWater, string by, Vec2 at)
        {
            Agent target = me.MountAgent != null && me.MountAgent.IsActive() ? me.MountAgent : me;
            if (_held != null && (_held != target || !inWater)) { MountLimit.Clear(_held, "flood"); _held = null; }
            if (!inWater) return;
            if (_held != target) { MountLimit.Set(target, "flood", Wade, false); _held = target; }
            Warn("in:" + by, at, "The water is up over the way: you wade.");
        }

        private void Warn(string key, Vec2 at, string text)
        {
            if (_told.TryGetValue(key, out float when) && _t - when < 90f) return;
            _told[key] = _t;
            LastTold = text;
            InformationManager.DisplayMessage(new InformationMessage(text));
            Log.Info($"floods: {text} ({key} at {at.x:F0},{at.y:F0})");
        }

        // ---------------------------------------------------------------- the water

        private void Planes(Vec2 here, HashSet<int> wanted)
        {
            int made = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < _planes.Length; i++)
            {
                Plane p = _planes[i];
                if (p == null) continue;
                bool want = wanted.Contains(i);
                float d = (new Vec2(p.X, p.Y) - here).Length - 0.5f * MathF.Sqrt(p.SX * p.SX + p.SY * p.SY);
                if (p.Live != null && (!want || d > PlaneMetres + RemoveMargin))
                {
                    try { p.Live.Remove(0); } catch (Exception) { }
                    p.Live = null;
                    p.Applied = -1f;
                    continue;
                }
                if (!want) continue;
                Body b = _owner[i];
                if (b == null) continue;
                if (p.Live == null)
                {
                    if (d > PlaneMetres || made >= 60 || clock.Elapsed.TotalMilliseconds > 1.5) continue;   // (a few each half second: no long frame)
                    MatrixFrame f = MatrixFrame.Identity;
                    f.origin = new Vec3(p.X, p.Y, b.Level + (p.Z - b.Level) * b.L);
                    f.rotation.s *= p.SX;   // the prefab's mesh is 1 m square: scale = size
                    f.rotation.f *= p.SY;
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, "cwe_water_plane", f);
                    if (e == null) { Log.Info("floods: prefab cwe_water_plane not found; no flood water"); _loadFailed = true; return; }
                    p.Live = e;
                    p.Applied = b.L;
                    made++;
                }
                else if (Math.Abs(b.L - p.Applied) > 0.02f)
                {
                    MatrixFrame f = p.Live.GetGlobalFrame();
                    f.origin.z = b.Level + (p.Z - b.Level) * b.L;
                    p.Live.SetGlobalFrame(f);
                    p.Applied = b.L;
                }
            }
        }

        private void Clear()
        {
            foreach (Plane p in _planes)
            {
                if (p?.Live == null) continue;
                try { p.Live.Remove(0); } catch (Exception) { }
                p.Live = null;
            }
            if (_held != null) { MountLimit.Clear(_held, "flood"); _held = null; }
        }
    }
}
