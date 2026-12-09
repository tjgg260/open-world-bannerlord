using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CalradiaWorldEngine.Gameplay.Ambush;
using CalradiaWorldEngine.Gameplay.Party;
using CalradiaWorldEngine.Gameplay.Weather;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sight
{
    /// <summary>
    /// Realistic line of sight (R-92, tools/design/LINE_OF_SIGHT.md), the player's side (battle_settings line_of_sight):
    /// what the player and the player's scouts can really see or hear, over the builder's sight map
    /// (<see cref="SightRaster"/>, loaded off the main thread at mission start). Every 0.5 s the parties within reach are
    /// checked, at most <see cref="PerFrame"/> a frame, each from its two best watchers (the nearest and the highest) with
    /// hysteresis; near the player (the full tier) one scene ray a check confirms what the map can't see (houses, hedges),
    /// at most 4 a second. Seen parties go in the last-known <see cref="Book"/> (the world map's marks), heard ones as a
    /// vague place; a party first seen beyond the drawn tier gets one quiet line. The map's warnings, the scouts, lookouts,
    /// witnesses and hideout spotting ask this class. Also keeps the light and weather for <see cref="SightAi"/> (line_of_sight_ai)
    /// and resets its ray budget each frame. Native's own "visible" flag is untouched (decision D1 a).
    /// </summary>
    public sealed class SightLogic : MissionLogic
    {
        public const int PerFrame = 16;
        public const float RoundSeconds = 0.5f, SceneRaysPerSecond = 4f, MaxReach = 6000f, FarLineEvery = 60f;

        public static SightLogic Instance { get; private set; }
        public static bool Enabled => BattleSettings.LineOfSight;

        // ------------------------------------------------------------------ the sight map

        private static volatile SightRaster _map;
        private static string _mapScene;
        private static Task _loading;
        private bool _loadLogged;
        public static SightRaster Map => _map;
        public static bool Ready => _map != null;
        public static string MapFile { get; private set; }
        public static string MapFailure { get; private set; }

        // ------------------------------------------------------------------ conditions (main thread; the AI reads them)

        public static float LightNow = 1f, WeatherNow = 1f, Scale = 50f;
        public static bool DayNow = true, DryNow = true;
        private float _conditionsIn;
        private static readonly HashSet<string> Camps = new HashSet<string>();
        private float _campsIn;

        // ------------------------------------------------------------------ the player's watch

        private sealed class Watch
        {
            public SightRules.Contact Contact;
            public bool Heard;
            public float LineAt = -9999f;
        }

        private struct Eye
        {
            public float X, Y, Above, Z;
            public bool Player;
        }

        private readonly Dictionary<MobileParty, Watch> _watch = new Dictionary<MobileParty, Watch>();
        private readonly List<MobileParty> _queue = new List<MobileParty>();
        private readonly HashSet<MobileParty> _queued = new HashSet<MobileParty>();
        private readonly List<MobileParty> _drop = new List<MobileParty>();
        private readonly List<Agent> _riders = new List<Agent>();
        private readonly Eye[] _eyes = new Eye[12];
        private int _eyeCount, _next;
        private float _round, _now, _sceneBudget = SceneRaysPerSecond, _lastFarLine = -9999f, _dayRange;
        private Agent _me;

        /// <summary>The player's last-known book (LINE_OF_SIGHT.md 3.4): one record a party, a day long.</summary>
        public readonly LastKnownBook<MobileParty> Book = new LastKnownBook<MobileParty>(400, 24.0);

        public int Checks { get; private set; }
        public int Rays { get; private set; }
        public int SceneRays { get; private set; }
        public int Gains { get; private set; }
        public int Losses { get; private set; }
        public int FarLines { get; private set; }
        /// <summary>Sightings made first by a scout, not the player's own eye.</summary>
        public int ScoutGains { get; private set; }
        /// <summary>Frames ticked with a switch on (the per-frame cost's divisor).</summary>
        public int Frames { get; private set; }
        /// <summary>Main-thread milliseconds a frame, on average, with line_of_sight on.</summary>
        public double MsPerFrame => Frames == 0 ? 0.0 : Ticks * 1000.0 / Stopwatch.Frequency / Frames;
        public long Ticks { get; private set; }
        public int Rounds { get; private set; }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            Instance = this;
            if (!BattleSettings.LineOfSight && !BattleSettings.LineOfSightAi) return;
            EnsureLoad();
        }

        private void EnsureLoad()
        {
            Scale = LivingWorld.Scale;
            StartLoad(Mission.SceneName);
            _loadAsked = true;
        }

        private bool _loadAsked;

        public override void OnRemoveBehavior()
        {
            base.OnRemoveBehavior();
            if (Instance == this) Instance = null;
            _watch.Clear();
            _queue.Clear();
            _queued.Clear();
        }

        /// <summary>Reads sight_&lt;scene&gt;.bin from the running module, else the world data folder, on a worker (no file
        /// calls on the main thread). The map stays loaded for the next mission of the same scene.</summary>
        private static void StartLoad(string scene)
        {
            if (string.IsNullOrEmpty(scene) || _mapScene == scene && (_map != null || _loading != null && !_loading.IsCompleted)) return;
            _mapScene = scene;
            _map = null;
            MapFile = null;
            MapFailure = null;
            string name = $"sight_{scene}.bin";
            string own = ModulePaths.Own, data = ModulePaths.Data;
            _loading = Task.Run(() =>
            {
                try
                {
                    foreach (string dir in new[] { own, data })
                    {
                        string f = Path.Combine(dir, name);
                        if (!File.Exists(f)) continue;
                        SightRaster m = SightRaster.Read(File.ReadAllBytes(f));
                        MapFile = f;
                        _map = m;
                        return;
                    }
                    MapFailure = $"no {name} in {own} or {data}";
                }
                catch (Exception e)
                {
                    MapFailure = $"{name}: {e.GetType().Name}: {e.Message}";
                }
            });
        }

        private void LogLoad()
        {
            if (_loadLogged || _loading == null || !_loading.IsCompleted) return;
            _loadLogged = true;
            SightRaster m = _map;
            if (m != null)
                Log.Info($"sight: map {MapFile}: {m.Width} x {m.Height} cells of {m.Cell:F0} m from ({m.OriginX:F0}, {m.OriginY:F0}), " +
                         $"{(m.Width * (long)m.Height * 3) / (1024 * 1024)} MB; line_of_sight {(Enabled ? 1 : 0)}, line_of_sight_ai {(BattleSettings.LineOfSightAi ? 1 : 0)}, " +
                         $"line_of_sight_crest {(BattleSettings.LineOfSightCrest ? 1 : 0)}, AI patch {(SightAi.Patched ? $"in ({SightAi.Replaced} calls)" : "off")}");
            else Log.Info($"sight: no sight map ({MapFailure}); line of sight answers as without the mode");
        }

        public override void OnMissionTick(float dt)
        {
            Interlocked.Exchange(ref SightAi.FrameRays, 0);
            SightAi.On = BattleSettings.LineOfSightAi;   // (read when used: a test's set: turns it on or off at run time)
            if (!BattleSettings.LineOfSight && !SightAi.On) return;
            if (!_loadAsked) EnsureLoad();   // (a switch turned on after the mission started)
            Frames++;
            LogLoad();
            if ((_conditionsIn -= dt) <= 0f)
            {
                _conditionsIn = 1f;
                RefreshConditions();
            }
            if ((_campsIn -= dt) <= 0f)
            {
                _campsIn = 5f;
                RefreshCamps();
            }
            if (!Enabled || _map == null || Campaign.Current == null || MobileParty.MainParty == null) return;
            long t0 = Stopwatch.GetTimestamp();
            _now += dt;
            _sceneBudget = Math.Min(SceneRaysPerSecond, _sceneBudget + dt * SceneRaysPerSecond);
            if ((_round -= dt) <= 0f)
            {
                _round = RoundSeconds;
                Gather();
            }
            int n = 0;
            while (_next < _queue.Count && n < PerFrame)
            {
                Check(_queue[_next++]);
                n++;
            }
            Ticks += Stopwatch.GetTimestamp() - t0;
        }

        private static void RefreshConditions()
        {
            try
            {
                WorldClock.Sky s = Darkness.Sky;   // (Gameplay/Weather/WeatherEffects.cs: the director's sky, else the clock's)
                float moon = BattleSettings.Moon ? s.MoonIllumination * MathF.Clamp(s.MoonElevation / 30f, 0f, 1f) : 0f;
                LightNow = SightRules.Light(s.Darkness, moon);
                DayNow = !s.Dark;
            }
            catch (Exception)
            {
                bool night = Campaign.Current != null && Campaign.Current.IsNight;
                LightNow = night ? SightRules.Light(1f, 0.5f) : 1f;
                DayNow = !night;
            }
            WorldWeather.Kind k = WorldWeather.Current;
            float density = WorldWeather.Density;
            WeatherNow = k == WorldWeather.Kind.Rain ? SightRules.Weather(density, 0f) : k == WorldWeather.Kind.Snow ? SightRules.Weather(0f, density) : 1f;
            DryNow = k == WorldWeather.Kind.Clear;
        }

        private static void RefreshCamps()
        {
            Camps.Clear();
            try
            {
                foreach (string id in Camp.AiCampsBehavior.HeldIds) Camps.Add(id);
            }
            catch (Exception)
            {
                // (no camps behaviour: no camps)
            }
        }

        // ------------------------------------------------------------------ ranges and targets (shared with the AI)

        /// <summary>The observer's sight in the open by day, in metres: native's spotting range (fog, torches, skills and perks
        /// kept) taken back to its day base, so our own light can ramp it (LINE_OF_SIGHT.md 3.2).</summary>
        public static float DayRangeMetres(MobileParty observer)
        {
            try
            {
                float r = observer.SeeingRange;
                float b = Campaign.Current.Models.MapVisibilityModel.GetPartySeeingRangeBase(observer);
                if (b > 0.01f && b < 12f) r *= 12f / b;
                return r * Scale;
            }
            catch (Exception)
            {
                return 12f * Scale;
            }
        }

        /// <summary>What there is to see of a party (counts its army when it leads one).</summary>
        public static SightRules.Target TargetOf(MobileParty p)
        {
            int own = p.MemberRoster.TotalManCount;
            int men = p.Army != null && p.Army.LeaderParty == p ? p.Army.TotalManCount : own;
            int riders = p.Party.NumberOfMenWithHorse;
            if (men > own && own > 0) riders = (int)((long)riders * men / own);
            return new SightRules.Target
            {
                Men = men,
                Riders = riders,
                Banner = p.LeaderHero != null,
                Moving = p.IsMoving,
                Camp = Camps.Count > 0 && Camps.Contains(p.StringId),
                Ship = p.IsCurrentlyAtSea,
                Fighting = p.MapEvent != null,
            };
        }

        /// <summary>Can an eye at (ex, ey), eyeAbove over the ground, with this day range, see the party now?</summary>
        public static bool SeesParty(float ex, float ey, float eyeAbove, float dayRange, MobileParty p, bool wasSeen = false)
        {
            SightRaster map = _map;
            if (map == null || p == null) return false;
            Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
            SightRules.Target t = TargetOf(p);
            bool inForest = SightRules.InForest(map, at.x, at.y);
            float top = SightRules.TargetTop(t, DayNow, DryNow, inForest);
            float range = SightRules.Range(dayRange, LightNow, WeatherNow, SightRules.Vantage(map.HeightAt(ex, ey) + eyeAbove, map.HeightAt(at.x, at.y)), t.Men, inForest, t.Camp && !DayNow);
            return SightRules.Sees(map, ex, ey, eyeAbove, at.x, at.y, top, range, wasSeen, out _, out _);
        }

        /// <summary>Can an eye see a point's top (an event's dust or smoke, a camp)? men: the size rule's count.</summary>
        public static bool SeesPoint(float ex, float ey, float eyeAbove, float dayRange, float tx, float ty, float top, int men, bool lit)
        {
            SightRaster map = _map;
            if (map == null) return false;
            bool inForest = SightRules.InForest(map, tx, ty);
            float range = SightRules.Range(dayRange, LightNow, WeatherNow, SightRules.Vantage(map.HeightAt(ex, ey) + eyeAbove, map.HeightAt(tx, ty)), men, inForest, lit);
            return SightRules.Sees(map, ex, ey, eyeAbove, tx, ty, top, range, false, out _, out _);
        }

        /// <summary>A party sees an event at a map point (its dust or smoke rises 15 m): KnowledgeBehavior's witnesses.</summary>
        public static bool WitnessSees(MobileParty p, Vec2 mapAt)
        {
            if (_map == null || p == null) return true;   // (no map: as without the mode)
            Vec2 e = LivingWorld.MapToScene(p.Position.ToVec2()), t = LivingWorld.MapToScene(mapAt);
            float eye = p.Party.NumberOfMenWithHorse > 0 ? SightRules.EyeMounted : SightRules.EyeFoot;
            return SeesPoint(e.x, e.y, eye, DayRangeMetres(p), t.x, t.y, SightRules.TopDust, 500, false);
        }

        /// <summary>A settlement's watch (walls, a keep, a village's roofs) sees an event at a map point.</summary>
        public static bool SettlementSees(Settlement s, Vec2 mapAt)
        {
            if (_map == null || s == null) return true;
            Vec2 e = LivingWorld.MapToScene(s.Position.ToVec2()), t = LivingWorld.MapToScene(mapAt);
            float eye = s.IsCastle ? SightRules.EyeCastleKeep : s.IsTown ? SightRules.EyeTownWall : SightRules.EyeFoot + 4f;
            return SeesPoint(e.x, e.y, eye, 12f * Scale, t.x, t.y, SightRules.TopDust, 500, false);
        }

        // ------------------------------------------------------------------ the player's round

        private void Gather()
        {
            Rounds++;
            _queue.Clear();
            _queued.Clear();
            _next = 0;
            MobileParty main = MobileParty.MainParty;
            _dayRange = DayRangeMetres(main);
            BuildEyes(main);
            float reach = Math.Min(MaxReach, _dayRange * (1f + SightRules.VantageMax)) + 700f;   // (+ the scouts out ahead)
            var data = MobileParty.StartFindingLocatablesAroundPosition(main.Position.ToVec2(), reach / Scale);
            for (MobileParty p = MobileParty.FindNextLocatable(ref data); p != null; p = MobileParty.FindNextLocatable(ref data))
            {
                if (Eligible(p) && _queued.Add(p)) _queue.Add(p);
            }
            _drop.Clear();
            foreach (KeyValuePair<MobileParty, Watch> kv in _watch)
            {
                if (!kv.Key.IsActive) { _drop.Add(kv.Key); continue; }
                if ((kv.Value.Contact.Seen || kv.Value.Heard) && _queued.Add(kv.Key)) _queue.Add(kv.Key);   // (to notice it go)
            }
            foreach (MobileParty p in _drop) _watch.Remove(p);
            if (Rounds % 120 == 0) Book.Trim(CampaignTime.Now.ToHours);
        }

        private static bool Eligible(MobileParty p) =>
            p != MobileParty.MainParty && p.IsActive && p.CurrentSettlement == null && p.AttachedTo == null && p.MemberRoster.TotalManCount > 0;

        private void BuildEyes(MobileParty main)
        {
            SightRaster map = _map;
            _eyeCount = 0;
            _me = Agent.Main;
            if (_me != null && _me.IsActive())
            {
                Vec3 p = _me.Position;
                AddEye(map, p.x, p.y, _me.HasMount ? SightRules.EyeMounted : SightRules.EyeFoot, true);
            }
            else
            {
                Vec2 p = LivingWorld.MapToScene(main.Position.ToVec2());
                AddEye(map, p.x, p.y, SightRules.EyeMounted, true);
            }
            Scouts scouts = Scouts.Instance;
            if (scouts == null) return;
            scouts.CopyRiders(_riders);
            foreach (Agent a in _riders)
            {
                if (_eyeCount >= _eyes.Length) break;
                Vec3 p = a.Position;
                AddEye(map, p.x, p.y, SightRules.EyeMounted, false);
            }
        }

        private void AddEye(SightRaster map, float x, float y, float above, bool player)
        {
            _eyes[_eyeCount++] = new Eye { X = x, Y = y, Above = above, Z = map.HeightAt(x, y) + above, Player = player };
        }

        private void Check(MobileParty p)
        {
            SightRaster map = _map;
            if (map == null || _eyeCount == 0) return;
            if (!p.IsActive) return;
            Checks++;
            if (!_watch.TryGetValue(p, out Watch w)) _watch[p] = w = new Watch();
            Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
            SightRules.Target t = TargetOf(p);
            bool inForest = SightRules.InForest(map, at.x, at.y);
            float top = SightRules.TargetTop(t, DayNow, DryNow, inForest);
            float ground = map.HeightAt(at.x, at.y);
            bool lit = t.Camp && !DayNow;
            // The two best watchers: the nearest and the highest.
            int nearest = 0, highest = 0;
            float nd = float.MaxValue, hz = float.MinValue, playerD = float.MaxValue, hearD = float.MaxValue;
            for (int k = 0; k < _eyeCount; k++)
            {
                float dx = _eyes[k].X - at.x, dy = _eyes[k].Y - at.y;
                float d = (float)Math.Sqrt(dx * dx + dy * dy);
                if (d < nd) { nd = d; nearest = k; }
                if (_eyes[k].Z > hz) { hz = _eyes[k].Z; highest = k; }
                if (_eyes[k].Player) playerD = d;
                if (d < hearD) hearD = d;
            }
            int by = -1;
            if (Look(map, nearest, at, top, ground, t, inForest, lit, w.Contact.Seen)) by = nearest;
            else if (highest != nearest && Look(map, highest, at, top, ground, t, inForest, lit, w.Contact.Seen)) by = highest;
            bool ok = by >= 0;
            bool was = w.Contact.Seen;
            bool now = SightRules.Update(ref w.Contact, ok, ok ? SightRules.Gain : 0f);
            w.Heard = !now && hearD <= SightRules.HearMetres(t.Men, t.Riders, t.Fighting);
            double hours = CampaignTime.Now.ToHours;
            if (now)
            {
                Book.Note(p, new LastKnown { X = at.x, Y = at.y, HeadingX = p.Bearing.x, HeadingY = p.Bearing.y, Men = t.Men, Hours = hours });
                if (!was)
                {
                    Gains++;
                    bool scoutFirst = by >= 0 && !_eyes[by].Player;
                    if (scoutFirst) ScoutGains++;
                    if (Gains <= 300) Log.Info($"sight: {p.Name} seen at {playerD:F0} m from you ({nd:F0} m from the nearest watcher{(scoutFirst ? ", first by a scout" : "")}), {t.Men} men, top {top:F1} m{(inForest ? ", in forest" : "")}");
                    FarLine(p, at, playerD, t, w);
                }
            }
            else
            {
                if (was)
                {
                    Losses++;
                    if (Losses <= 300) Log.Info($"sight: {p.Name} out of sight at {playerD:F0} m");
                }
                if (w.Heard)
                {
                    float gx = (float)Math.Round(at.x / 100f) * 100f, gy = (float)Math.Round(at.y / 100f) * 100f;
                    Book.Note(p, new LastKnown { X = gx, Y = gy, Men = 0, Hours = hours, Heard = true });
                }
            }
        }

        private bool Look(SightRaster map, int k, Vec2 at, float top, float ground, SightRules.Target t, bool inForest, bool lit, bool wasSeen)
        {
            Eye e = _eyes[k];
            float dx = at.x - e.X, dy = at.y - e.Y;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            float range = SightRules.Range(_dayRange, LightNow, WeatherNow, SightRules.Vantage(e.Z, ground), t.Men, inForest, lit);
            float need = wasSeen ? SightRules.Keep : SightRules.Gain;
            if (d * need > range) return false;
            if (e.Player && d <= PartyPresence.FullRadius && _sceneBudget >= 1f && _me != null && _me.IsActive() && Mission.Scene != null)
            {
                // Near the player the scene decides the line (houses, walls, real trees); the map still thins it through wood.
                _sceneBudget -= 1f;
                SceneRays++;
                Vec3 eye = _me.Position + new Vec3(0f, 0f, e.Above);
                Vec3 there = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + top);
                bool clear = Detection.LineOfSight(Mission.Scene, eye, there);
                SightRules.Ray(map, e.X, e.Y, e.Above, at.x, at.y, top, 0f, out float thin, out _);
                Rays++;
                return clear && SightRules.Score(range, thin, d) >= need;
            }
            Rays++;
            return SightRules.Sees(map, e.X, e.Y, e.Above, at.x, at.y, top, range, wasSeen, out _, out _);
        }

        /// <summary>One quiet line when a party first comes into sight beyond the drawn tier (at most one a minute, each party
        /// once in ten minutes).</summary>
        private void FarLine(MobileParty p, Vec2 at, float d, SightRules.Target t, Watch w)
        {
            if (d <= PartyPresence.ThinRadius || _now - _lastFarLine < FarLineEvery || _now - w.LineAt < 600f) return;
            _lastFarLine = _now;
            w.LineAt = _now;
            FarLines++;
            Agent me = _me;
            Vec2 from = me != null && me.IsActive() ? me.Position.AsVec2 : LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2());
            Vec2 off = at - from;
            Hero scout = MobileParty.MainParty.EffectiveScout ?? Hero.MainHero;
            float skill = scout != null ? scout.GetSkillValue(DefaultSkills.Scouting) / 300f : 0f;
            string what = t.Ship ? "Sails" : t.Camp ? "Smoke from a camp" : t.Riders * 2 > t.Men ? "Riders" : "A column";
            if (t.Banner && !t.Ship && !t.Camp) what += " with banners";
            string line = $"{what}, about {d / 1000f:F1} km to the {SightRules.Compass(off.x, off.y)}: {SightRules.RoughCount(t.Men, skill)}.";
            InformationManager.DisplayMessage(new InformationMessage(line, new Color(0.8f, 0.78f, 0.65f)));
            Log.Info($"sight: far line: {line} ({p.Name})");
        }

        // ------------------------------------------------------------------ what other systems ask

        public bool PlayerSees(MobileParty p) => p != null && _watch.TryGetValue(p, out Watch w) && w.Contact.Seen;

        /// <summary>What the sight rules say about a party from the player's own eye now (tests and logs): its distance, the range
        /// at which the player would see it in the open (light, weather, vantage, size, forest), and whether the sight map's line
        /// is clear to its top. False before the map is read or the first round.</summary>
        public bool Probe(MobileParty p, out float distance, out float range, out bool mapClear)
        {
            distance = range = 0f;
            mapClear = false;
            SightRaster map = _map;
            if (map == null || _eyeCount == 0 || p == null || !_eyes[0].Player) return false;
            Vec2 at = LivingWorld.MapToScene(p.Position.ToVec2());
            SightRules.Target t = TargetOf(p);
            bool inForest = SightRules.InForest(map, at.x, at.y);
            float top = SightRules.TargetTop(t, DayNow, DryNow, inForest);
            Eye e = _eyes[0];
            float dx = at.x - e.X, dy = at.y - e.Y;
            distance = (float)Math.Sqrt(dx * dx + dy * dy);
            range = SightRules.Range(_dayRange, LightNow, WeatherNow, SightRules.Vantage(e.Z, map.HeightAt(at.x, at.y)), t.Men, inForest, t.Camp && !DayNow);
            mapClear = SightRules.Ray(map, e.X, e.Y, e.Above, at.x, at.y, top, 0f, out _, out _);
            return true;
        }

        /// <summary>The player's own day range in metres (native's spotting range at its day base times the map's scale), for logs.</summary>
        public float PlayerDayRange => _dayRange;

        public int EyesNow => _eyeCount;

        public bool PlayerHears(MobileParty p) => p != null && _watch.TryGetValue(p, out Watch w) && !w.Contact.Seen && w.Heard;

        public bool PlayerKnows(MobileParty p, out LastKnown k) => Book.TryGet(p, out k);

        /// <summary>The parties seen now and those only heard (the world map's marks).</summary>
        public void CopyContacts(List<MobileParty> seen, List<MobileParty> heard)
        {
            seen.Clear();
            heard.Clear();
            foreach (KeyValuePair<MobileParty, Watch> kv in _watch)
            {
                if (!kv.Key.IsActive) continue;
                if (kv.Value.Contact.Seen) seen.Add(kv.Key);
                else if (kv.Value.Heard) heard.Add(kv.Key);
            }
        }

        /// <summary>The player or a scout sees a hideout's camp: its smoke by day, its fires by night.</summary>
        public bool HideoutInSight(Settlement s, Vec2 sceneAt)
        {
            if (_map == null || _eyeCount == 0) return false;
            int men = 0;
            foreach (MobileParty p in s.Parties) men += p.MemberRoster.TotalManCount;
            float top = DayNow ? SightRules.TopSmoke : SightRules.TopFoot;
            for (int k = 0; k < _eyeCount; k++)
            {
                if (SeesPoint(_eyes[k].X, _eyes[k].Y, _eyes[k].Above, _dayRange, sceneAt.x, sceneAt.y, top, Math.Max(10, men), true)) return true;
            }
            return false;
        }

        public string Report() =>
            $"sight: rounds {Rounds}, checks {Checks}, rays {Rays}, scene rays {SceneRays}, gains {Gains}, losses {Losses}, far lines {FarLines}, " +
            $"watched {_watch.Count}, book {Book.Count}, main-thread {Ticks * 1000.0 / Stopwatch.Frequency:F1} ms in all; " +
            $"light {LightNow:F2}, weather {WeatherNow:F2}, {(DayNow ? "day" : "night")}, {(DryNow ? "dry" : "wet")}; {SightAi.Report()}";
    }
}
