using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The living world: the campaign keeps running underneath the open-world mission. scene = map * <see cref="Scale"/>
    /// - origin, from the world's native_scene_map_&lt;scene&gt;.txt (build_native_scene.py writes it: scale, cx0, cy0).
    /// </summary>
    public static class LivingWorld
    {
        /// <summary>With War Sails loaded, the whole War Sails map (cwe_naval_full, else cwe_naval_world: the DLC's campaign
        /// map, every settlement, built at the DLC's own positions); otherwise the base-map world (cwe_world), else the older one.</summary>
        /// Resolved once: the module list is a native query that allocates on every call, and the party mirror maps
        /// every campaign party every frame (thousands of calls a frame took the open world from 18 to 60-100 ms).
        public static string Scene => _scene ?? (_scene = ResolveScene());

        private static string _scene;

        private static string ResolveScene()
        {
            string obj = System.IO.Path.Combine(WorldData.Root, "SceneObj");
            // world_scene.txt (module folder): another built world for this run, e.g. an A/B of two ground builds
            // (run_autotest.ps1 -RunFiles "world_scene.txt=cwe_naval_ground"); ignored unless that scene exists.
            // (A module copy's own world_scene.txt first: a test copy reads its world from the live module, whose folder
            // a run must not write.)
            foreach (string dir in new[] { ModulePaths.Own, WorldData.Root })
            {
                string over = System.IO.Path.Combine(dir, "world_scene.txt");
                if (!System.IO.File.Exists(over)) continue;
                string name = System.IO.File.ReadAllText(over).Trim();
                if (name.Length > 0 && System.IO.Directory.Exists(System.IO.Path.Combine(obj, name))) return name;
            }
            // The whole War Sails map with native ground (cwe_naval_full: native-density grass and trees streamed around
            // the player, FloraStream). No fallback to an older build (cwe_naval_world: its pieces are gone, 2026-10-20):
            // a missing world fails loudly instead of loading a broken old one.
            if (TerrainExporter.NavalLoaded)
            {
                if (!System.IO.Directory.Exists(System.IO.Path.Combine(obj, "cwe_naval_full")))
                    Log.Info("living world: ERROR -- SceneObj/cwe_naval_full is missing (no world built or deployed); opening it anyway");
                return "cwe_naval_full";
            }
            return System.IO.Directory.Exists(System.IO.Path.Combine(obj, "cwe_world")) ? "cwe_world" : "cwe_native_17km";
        }

        private static string _mapScene;
        private static float _scale = 20f, _originX = 12f, _originY = 12f;   // the base-map worlds before the map file

        /// <summary>Metres of open world per campaign map unit.</summary>
        public static float Scale { get { LoadMap(); return _scale; } }

        /// <summary>The scene's corner in map metres (cx0, cy0 of its map file; a full map's is 0, 0).</summary>
        public static Vec2 Origin { get { LoadMap(); return new Vec2(_originX, _originY); } }

        private static void LoadMap()
        {
            if (_mapScene != null) return;
            string scene = Scene;
            _mapScene = scene;
            string f = System.IO.Path.Combine(WorldData.Root, $"native_scene_map_{scene}.txt");
            if (!System.IO.File.Exists(f)) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in System.IO.File.ReadAllLines(f))
            {
                string[] kv = line.Split('=');
                if (kv.Length != 2) continue;
                float v = float.Parse(kv[1], inv);
                if (kv[0] == "scale") _scale = v;
                else if (kv[0] == "cx0") _originX = v;
                else if (kv[0] == "cy0") _originY = v;
            }
            Log.Info($"living world: {scene}, scene = map * {_scale} - ({_originX}, {_originY})");
        }

        /// <summary>Test only (alloc_trace.txt): drains PhysxChurn's ring while the world loads.</summary>
        internal static System.Threading.Timer LoadChurnDrain;
        public static bool Active { get; private set; }

        public static Vec2 MapToScene(Vec2 map) { LoadMap(); return new Vec2(map.x * _scale - _originX, map.y * _scale - _originY); }
        public static Vec2 SceneToMap(Vec2 scene) { LoadMap(); return new Vec2((scene.x + _originX) / _scale, (scene.y + _originY) / _scale); }

        /// <summary>Opens the open world as a campaign mission (the campaign stays loaded under it). The mission name
        /// "SimpleMountedPlayer" has no views of its own: Gameplay adds the campaign mission views (HUD, conversation,
        /// menus, screens) and the campaign mission behaviours.</summary>
        public static void OpenWorldMission()
        {
            // The WorldReady gate: a load-bearing engine patch or reflection target missing refuses, on screen.
            if (Gameplay.World.WorldReady.Refuse("open world")) return;
            // window_guard: a party beyond the land a window world holds is moved into it first (a load, Ctrl+O, a new game's start).
            if (!Gameplay.Start.WindowStart.BeforeOpen()) return;
            Active = true;
            var record = new MissionInitializerRecord(Scene)
            {
                PlayingInCampaignMode = Campaign.Current.GameMode == CampaignGameMode.Campaign,
                // The campaign's atmosphere where the party stands (time of day, season, weather) -- what the game's own
                // campaign missions use. An invalid one left the scene on its raw default atmosphere: the open world
                // rendered at 80-100 ms a frame where a custom battle (named atmosphere) took 18-20 ms in the same town.
                AtmosphereOnCampaign = Campaign.Current.Models.MapWeatherModel.GetAtmosphereModel(MobileParty.MainParty.Position),
                DecalAtlasGroup = 2,   // as battles (custom battle: 2)
                SceneLevels = "",
            };
            // Test word "loadseason:N" (the campaign's numbering, spring 0): this season from the load on, with no switch.
            string loadSeason = AutoTest.Arguments?.FirstOrDefault(x => x.StartsWith("loadseason:", StringComparison.Ordinal));
            if (loadSeason != null && int.TryParse(loadSeason.Substring(11), out int testSeason))
            {
                AtmosphereInfo atmosphere = record.AtmosphereOnCampaign;
                TimeInformation time = atmosphere.TimeInfo;
                time.Season = testSeason;
                atmosphere.TimeInfo = time;
                record.AtmosphereOnCampaign = atmosphere;
                Log.Info($"living world: loaded in season {testSeason} for a test");
            }
            TerrainShaderCache.DropIfStale(Scene);   // a module copy's terrain shaders from an older build drew red ground
            FloraStream.PrepareFor(Scene);   // a grass-streaming world keeps its layer weight images through this load
            Gameplay.Naval.NavalWorld.PrepareRecord(ref record);   // War Sails water and wind (opt-in, see NavalWorld)
            WorldStatics.WorldOpening();
            FarTreeGate.Arm(Scene);        // far_tree_bodies_near: this load makes no body for the map-wide trees
            // (world_statics_clear: whatever the per-world statics still hold is the last world's)
            // Test only (alloc_trace.txt): who adds PhysX actors while the world loads (the load gate reports them when the screen lifts).
            if (AllocTrace.Installed)
            {
                Log.Info("living world: " + Gameplay.Battle.PhysxChurn.Install());
                // (no mission ticks while the scene reads: a timer drains the ring, one callback at a time, until the load gate stops it)
                object one = new object();
                // ... and an all-thread snapshot a second (HangSampler's watcher): the workers' stacks name who asks for the bodies.
                HangSampler.Arm();
                int ticks = 0;
                LoadChurnDrain = new System.Threading.Timer(_ =>
                {
                    if (System.Threading.Interlocked.Increment(ref ticks) % 50 == 0) HangSampler.RequestSnapshot("world load " + ticks / 50);
                    if (!System.Threading.Monitor.TryEnter(one)) return;
                    try { Gameplay.Battle.PhysxChurn.Drain(null); } catch (Exception) { } finally { System.Threading.Monitor.Exit(one); }
                }, null, 20, 20);
            }
            MissionState.OpenNew("SimpleMountedPlayer", record, mission => new List<MissionBehavior>
            {
                new TaleWorlds.MountAndBlade.Source.Missions.MissionOptionsComponent(),
                new OpenWorldBattles(),
                new ArmyPreload(),
                new OpenWorldPlayer(),
                new CampaignTicker(),
                new PartyMirror(),
                new CampaignSiegeSync(),
            }.Concat(Gameplay.GameplayHost.CampaignWorldBehaviors().Where(b => b != null)).ToArray());   // campaign mission context, conversations, interaction
            Log.Info($"living world: opened {Scene} from the campaign at map {MobileParty.MainParty.Position.ToVec2()}");
        }
    }

    /// <summary>Spawns the main hero where the main party stands on the campaign map, and keeps the main party's map
    /// position following the player (so campaign AI and visibility react to where the player really is).</summary>
    public class OpenWorldPlayer : MissionLogic
    {
        private bool _spawned;

        private Vec2 _last;

        public override void AfterStart()
        {
            // A save made in the world puts the player back where they stood (Gameplay/Save).
            Vec2? saved = Gameplay.Save.OpenWorldSaveBehavior.TakeSpawn(out Vec2 facing);
            SpawnAt(saved ?? LivingWorld.MapToScene(MobileParty.MainParty.Position.ToVec2()), saved != null ? facing : new Vec2(0f, 1f));
        }

        /// <summary>The player back on their feet where they fell (after being struck down in a battle).</summary>
        public void Respawn()
        {
            if (Mission.MainAgent == null || !Mission.MainAgent.IsActive())
            {
                SpawnAt(_last);
            }
        }

        /// <summary>Whether a spawn now is a spawn at sea, which waits for a deck (Gameplay/Naval/NavalAtSea): off the navmesh on
        /// the sea floor an agent means a whole-world nearest-face search (~26 s, 2026-10-13) and a drowning hero.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool QueueSeaSpawn(Vec2 at, Vec2 facing) => Gameplay.Naval.NavalAtSea.QueueHero(at, facing);

        private float _seaSpawnUntil;

        /// <summary>Gameplay/Naval/NavalAtSea: the player on the ground here, for good (no ship to spawn on; the raft state's landing).</summary>
        public void SpawnOnGround(Vec2 at, Vec2 facing)
        {
            _seaSpawnUntil = 0f;
            if (Mission.MainAgent != null && Mission.MainAgent.IsActive()) return;
            SpawnPlain(at, facing);
        }

        private void SpawnAt(Vec2 at, Vec2? facing = null)
        {
            // window_guard: a spawn point beyond the land (a captive's, an army's, a ship's beyond the window) is the start's gate, on foot.
            Vec2 face = facing ?? new Vec2(0f, 1f);
            if (Gameplay.Start.WindowStart.KeepSpawn(ref at, ref face, "the spawn point"))
            {
                SpawnPlain(at, face);
                return;
            }
            if (Gameplay.Naval.NavalWorld.Enabled && MobileParty.MainParty.IsCurrentlyAtSea && !MobileParty.MainParty.IsInFerryState && QueueSeaSpawn(at, facing ?? new Vec2(0f, 1f)))
            {
                _spawned = true;
                _last = at;
                _seaSpawnUntil = Mission.CurrentTime + 20f;   // (the naval system stopped by the guard: the old way, rather than no player)
                Log.Info($"living world: {Hero.MainHero.Name} at sea -- to spawn on a ship's deck at scene ({at.x:F0},{at.y:F0}) (Gameplay/Naval/NavalAtSea)");
                return;
            }
            SpawnPlain(at, facing);
        }

        private void SpawnPlain(Vec2 at, Vec2? facing = null)
        {
            Vec2 dir = facing ?? new Vec2(0f, 1f);
            Gameplay.Start.WindowStart.KeepSpawn(ref at, ref dir, "the hero's spot");   // (window_guard: a landing or a sea-floor spawn beyond the land)
            Vec3 pos = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.5f);
            CharacterObject hero = Hero.MainHero.CharacterObject;
            var data = new AgentBuildData(hero).Team(Mission.PlayerTeam).TroopOrigin(new SimpleAgentOrigin(hero, -1, null, default))
                .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.Player);
            global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, PartyBase.MainParty);   // troop_livery (R-102): the player's banner on his shield, his clan's colours
            Agent a = Mission.SpawnAgent(data);
            a.WieldInitialWeapons();
            _spawned = true;
            _last = at;
            Log.Info($"living world: {hero.Name} spawned at scene ({at.x:F0},{at.y:F0})");
        }

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private bool _heirAgentDue;
        private Vec2 _heirFacing;
        private float _heirWaited;

        private void MissionTickBody(float dt)
        {
            Gameplay.Start.WindowStart.Tick();   // (window_guard: its one line, once the loading screen is down; a null check otherwise)
            if (_heirAgentDue)
            {
                // The dead hero's agent has gone: the heir's stands in his place (Gameplay/KingdomClan/FamilyPopups). Not for ever:
                // an agent that will not go is left as the player's.
                if (Mission.MainAgent != null && Mission.MainAgent.IsActive() && (_heirWaited += dt) < 3f) return;
                _heirAgentDue = false;
                if (Mission.MainAgent != null && Mission.MainAgent.IsActive())
                {
                    Log.Info("living world: the dead hero's agent would not go; the player keeps it");
                    return;
                }
                Log.Info($"living world: {Hero.MainHero.Name} takes the dead hero's place at {_last}");
                SpawnAt(_last, _heirFacing);
                return;
            }
            Agent me = Mission.MainAgent;
            if (me == null && _seaSpawnUntil > 0f && Mission.CurrentTime > _seaSpawnUntil)
            {
                _seaSpawnUntil = 0f;
                Log.Info("living world: no ship's deck came for the player at sea in 20 s -- spawned on the sea floor");
                SpawnPlain(_last);
                return;
            }
            if (!_spawned || me == null)
            {
                // (No agent at the hand-over, struck down or between respawns: the heir stands where the last one stood.)
                if (_spawned && BattleSettings.DeathFixes && Gameplay.KingdomClan.FamilyPopups.TakeHeroSwitch())
                {
                    Log.Info($"living world: {Hero.MainHero.Name} takes the dead hero's place at {_last} (no agent to replace)");
                    SpawnAt(_last, _heirFacing.LengthSquared > 0.01f ? _heirFacing : new Vec2(0f, 1f));
                }
                return;
            }
            _seaSpawnUntil = 0f;
            _last = me.Position.AsVec2;
            if (Gameplay.KingdomClan.FamilyPopups.TakeHeroSwitch())
            {
                // Out of an interior first: the heir spawns on the terrain under the spot, and an interior left "inside" keeps its lighting and its door over them.
                if (BattleSettings.DeathFixes && Gameplay.Interiors.Interiors.IsInside)
                {
                    try { Gameplay.Interiors.Interiors.Exit(); }
                    catch (Exception e) { Log.Info($"living world: leaving the interior for the heir failed: {e.GetType().Name}: {e.Message}"); }
                    _last = me.Position.AsVec2;
                }
                _heirFacing = me.LookDirection.AsVec2.Normalized();
                me.FadeOut(true, BattleSettings.DeathFixes);   // (with the horse: the heir comes with their own)
                _heirAgentDue = true;
                _heirWaited = 0f;
                return;
            }
            // In someone's army the campaign moves the party (Phase 4) -- checked first: an army resting in a town has the
            // party in the settlement too, and the leash must still count while the player walks off.
            if (MobileParty.MainParty.AttachedTo != null && Gameplay.KingdomClan.ArmyMembership.FollowsArmy(me, dt)) return;
            // In a settlement (Gameplay/Settlements: a native visit) the party stands in it, as on the map.
            if (MobileParty.MainParty.CurrentSettlement != null) return;
            if (PlayerCaptivity.IsCaptive) return;   // a prisoner goes where the captor goes (Gameplay/Captivity)
            if (MobileParty.MainParty.IsInFerryState) return;   // the ferry carries the party (Gameplay/Naval/Ferry)
            if (Gameplay.Naval.NavalFlags.Crossing) return;   // a road ferry is crossing (Gameplay/Naval/RoadFerry)
            if (Gameplay.Naval.NavalFlags.Adrift) return;     // the last ship lost: the party drifts ashore (Gameplay/Naval/NavalAtSea)
            if (Gameplay.KingdomClan.ArmyMembership.FollowsArmy(me, dt)) return;   // (resets its leash when not in an army)
            Vec2 map = LivingWorld.SceneToMap(me.Position.AsVec2);
            MobileParty.MainParty.Position = new CampaignVec2(map, !MobileParty.MainParty.IsCurrentlyAtSea);   // a sea position at sea, else the campaign snaps the party ashore
            Gameplay.KingdomClan.ArmyMembership.Moved();
        }
    }

    /// <summary>Runs the campaign every frame while the open world is up: what MapState.OnMapModeTick does when the map
    /// is the active state (RealTick: time, movement, sieges; Tick: events, battles, hourly AI; LateAITick: party
    /// decisions -- normally an async task started by the map screen). Time is kept running (menus/popups stop it).</summary>
    public class CampaignTicker : MissionLogic
    {
        /// <summary>Real seconds to campaign real-tick seconds; 1 = the campaign map's play speed.</summary>
        public static float TimeScale = 1f;

        /// <summary>Tests: a fixed hour for the scene instead of the campaign's (-1 = follow the campaign).</summary>
        public static float ForcedHour = -1f;
        /// <summary>Tests ("hourflow"): <see cref="ForcedHour"/> advances with the campaign clock instead of holding.</summary>
        public static bool ForcedHourFlows;
        private static double _flowLast = -1;
        /// <summary>Tests: the worst wall-clock frame since they last set it to 0 (application dt is clamped at 67 ms), by the
        /// application tick (GameplayHost): every frame counts, with or without the world ticking.</summary>
        public static double TestWorstWallMs;

        /// <summary>The hour the open world shows: the campaign's hour of day (or <see cref="ForcedHour"/>).</summary>
        public static float Hour => ForcedHour >= 0f ? ForcedHour
            : (float)((BattleSettings.SunSmoothHour ? SmoothHours() : CampaignTime.Now.ToHours) % 24.0);

        // sun_smooth_hour: the campaign clock moves only on campaign ticks (campaign_tick_every, ~12 Hz in play at ~32x real
        // time), so a sky set from it every frame moved the sun -- and the cloud shadows cast along it -- in steps. Between
        // ticks the hour is carried on at the rate the last ticks ran at, for at most one tick interval (so a paused or slow
        // campaign holds rather than runs ahead), never backwards (a tick that lands behind the carried hour is waited for),
        // and equal to the clock at a tick otherwise. A jump (a load, a wait, a forced hour) is taken as it is.
        private static readonly System.Diagnostics.Stopwatch _hourClock = System.Diagnostics.Stopwatch.StartNew();
        private static double _tickHours = double.NaN, _tickWall, _hoursPerSecond, _tickInterval = 0.1, _shownHours = double.NaN;

        /// <summary>The campaign's absolute hours, carried on smoothly between its ticks (see sun_smooth_hour).</summary>
        public static double SmoothHours()
        {
            double h = CampaignTime.Now.ToHours, wall = _hourClock.Elapsed.TotalSeconds;
            if (double.IsNaN(_tickHours) || h < _tickHours - 1e-9 || h - _tickHours > 0.5)
            {
                _tickHours = h; _tickWall = wall; _hoursPerSecond = 0; _shownHours = h;   // first read or a jump
                return h;
            }
            if (h > _tickHours)
            {
                double gap = wall - _tickWall;
                if (gap > 0 && gap < 1.0)
                {
                    double rate = (h - _tickHours) / gap;
                    _hoursPerSecond = _hoursPerSecond > 0 ? _hoursPerSecond + 0.25 * (rate - _hoursPerSecond) : rate;
                    _tickInterval += 0.25 * (gap - _tickInterval);
                }
                else _hoursPerSecond = 0;   // after a long hold: no rate until two ticks close together
                _tickHours = h; _tickWall = wall;
            }
            double carried = _tickHours + _hoursPerSecond * System.Math.Min(wall - _tickWall, _tickInterval);
            if (double.IsNaN(_shownHours) || carried > _shownHours || _shownHours - carried > 0.05) _shownHours = carried;
            return _shownHours;
        }

        private float _clockTimer, _shownHour = -1f;
        private long _lastFrameAppTicks;
        private bool _curvesLoaded, _dayNightFailed;
        private const float DayNightEyeHeight = 30f;   // the curves' fog/scatter term takes a camera elevation (map-tuned)
        private int _sunSets;

        private static readonly MethodInfo RealTick = typeof(Campaign).GetMethod("RealTick", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo Tick = typeof(Campaign).GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
        private static readonly MethodInfo LateAITick = typeof(Campaign).GetMethod("LateAITick", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>The reflection targets the campaign tick needs that were not found (WorldReady): empty when all are.</summary>
        public static string MissingReflection => string.Join(", ", new[] { (RealTick, "Campaign.RealTick"), (Tick, "Campaign.Tick"), (LateAITick, "Campaign.LateAITick") }.Where(t => t.Item1 == null).Select(t => t.Item2));

        private int _errors;
        private float _errorScore, _sweepTimer;
        private double _backOffUntil;
        private readonly Dictionary<string, int> _errorCounts = new Dictionary<string, int>();

        /// <summary>A campaign tick step threw: logged (the first 5 of each kind, then every 100th), counted, and a burst
        /// (a score over 20, decaying 0.5 a second) backs the tick off for 5 s.</summary>
        private bool _restDue;
        /// <summary>campaign_tick_split: this ticker has run Campaign.RealTick and owes the campaign its Tick on the next
        /// frame. Code that steps the campaign itself (the soak tests) must not step in between: CampaignTickCacheDataStore
        /// resets its list of parties leaving a settlement in RealTick only, so a Tick that follows another Tick replays
        /// the parties that already left, and native's LeaveSettlementAction.ApplyForParty throws on them (tracker row 43,
        /// run 20261115_163047).</summary>
        internal bool RestDue => _restDue;

        /// <summary>The campaign's Tick and LateAITick (each on its own: one that throws must not take the other down).</summary>
        private void TickRest(Campaign c)
        {
            long t1 = _clock.ElapsedTicks, p1 = Perf.Start();
            try { Tick.Invoke(c, null); }
            catch (Exception ex) { TickFailed("campaign tick", ex); }
            Perf.Add("campaign.Tick", p1);
            long t2 = _clock.ElapsedTicks, p2 = Perf.Start();
            try { LateAITick?.Invoke(null, null); }
            catch (Exception ex) { TickFailed("campaign late AI tick", ex); }
            Perf.Add("campaign.LateAITick", p2);
            long t3 = _clock.ElapsedTicks;
            _tickMs += (t2 - t1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _aiMs += (t3 - t2) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        private void TickFailed(string step, Exception ex)
        {
            _errors++;
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            string key = $"{step}: {inner.GetType().Name}: {inner.Message}";
            _errorCounts.TryGetValue(key, out int n);
            _errorCounts[key] = ++n;
            if (n <= 5 || n % 100 == 0)
            {
                // (The whole stack the first three times: its top frame alone did not say who called -- 2026-10-18.)
                string stack = n <= 3 ? inner.StackTrace : inner.StackTrace?.Split('\n').FirstOrDefault();
                Log.Info($"{step} failed (x{n}, {_errors} in all): {inner.GetType().Name}: {inner.Message}\n{stack}");
            }
            if ((_errorScore += 1f) > 20f)
            {
                _errorScore = 10f;
                _backOffUntil = _clock.Elapsed.TotalSeconds + 5.0;
                Log.Info($"campaign tick: {_errors} errors -- backing off for 5 s, then trying again");
            }
        }
        private float _logTimer;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private double _realMs, _tickMs, _aiMs, _lastLogWall;
        private int _frames, _renderLogs;
        private bool? _off;
        private bool _waterSet;
        private double _lastFrameWall, _worst;
        private int _gc0, _gc1, _gc2, _slowRun;
        private long _rebuilds;
        private int _over50, _over100;   // tests: disable_behaviors.txt "campaigntick" leaves the campaign paused
        public int Ticks { get; private set; }
        /// <summary>Tests (frameab): the campaign ticks every Nth frame regardless of battle_settings (0 = the setting).</summary>
        public static int TickEvery;
        private int _tickFrame;
        private float _tickDt;

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void MissionTickBody(float dt)
        {
            // Tests ("hourflow"): the forced hour runs on at the campaign's own rate, so a run can start the sky at a chosen
            // hour and still see it move as in play (the presets' hour-to-hour blends, the sun).
            if (ForcedHourFlows && ForcedHour >= 0f)
            {
                double fh = BattleSettings.SunSmoothHour ? SmoothHours() : CampaignTime.Now.ToHours;
                if (_flowLast >= 0 && fh > _flowLast && fh - _flowLast < 0.5) ForcedHour = (float)((ForcedHour + (fh - _flowLast)) % 24.0);
                _flowLast = fh;
            }
            Campaign c = Campaign.Current;
            if (_off == null) _off = System.IO.File.Exists(System.IO.Path.Combine(ModulePaths.Own, "disable_behaviors.txt")) && System.IO.File.ReadAllText(System.IO.Path.Combine(ModulePaths.Own, "disable_behaviors.txt")).Contains("campaigntick");
            if (c == null)
            {
                return;
            }
            if (!_waterSet)
            {
                _waterSet = true;
                string off = System.IO.Path.Combine(ModulePaths.Own, "disable_behaviors.txt");
                if (System.IO.File.Exists(off) && System.IO.File.ReadAllText(off).Contains("advwater"))
                {
                    Mission.Scene.SetUseAdvancedWaterRendering(false);   // test: frame cost of the DLC's ocean
                    Log.Info("living world: advanced water rendering off (test)");
                }
            }
            // MapState.OnTick's work around the tick (Gameplay/Context): saving, menus, time held while one is open.
            // Each step fails on its own (a menu that throws every frame must not stop campaign time for good): errors
            // decay (one every 2 s is tolerated), a burst backs the campaign tick off for 5 s, then it tries again.
            _errorScore = Math.Max(0f, _errorScore - dt * 0.5f);
            if (_off != true && _clock.Elapsed.TotalSeconds >= _backOffUntil)
            {
                bool skip = false;
                try
                {
                    skip = Gameplay.Context.OpenWorldCampaignContext.BeforeCampaignTick(c, dt);
                }
                catch (Exception ex)
                {
                    TickFailed("before the campaign tick", ex);
                }
                if (!skip)
                {
                    // (Each of the three on its own: one that throws every frame -- a bad party in the AI step -- must not take
                    // the other two down with it; integration run 2026-10-18, 800 failures.)
                    // (The workers of the parallel party tick only look things up; what they ask for is built here, on the main thread, between ticks.)
                    try { Gameplay.Roads.RoadRouting.MainTick(); }
                    catch (Exception ex) { TickFailed("road routing", ex); }
                    try { Gameplay.Party.MarchCampaign.MainTick(); }   // R-89: what the speed postfixes may read (march_going, march_day, ...; all off: one test)
                    catch (Exception ex) { TickFailed("march campaign", ex); }
                    if ((_sweepTimer -= dt) <= 0f)
                    {
                        _sweepTimer = 2f;
                        try { Gameplay.Patches.PartyAiGuard.Sweep(); }
                        catch (Exception ex) { TickFailed("party ai sweep", ex); }
                    }
                    // campaign_tick_every N: the three campaign ticks run every Nth frame with the frames' summed time
                    // (campaign time unchanged; the native map itself ticks at whatever rate it renders).
                    _tickDt += dt;
                    int every = TickEvery > 0 ? TickEvery : BattleSettings.CampaignTickEvery;
                    // campaign_tick_split (with every >= 2): RealTick on one frame, Tick and LateAITick on the next -- in
                    // their order, a frame apart (the 2026-10-24 budget run: ~2.9 ms on every other frame, a spike; split,
                    // ~1.1 and ~1.8 ms on alternate frames, the campaign's rate unchanged).
                    if (_restDue)
                    {
                        _restDue = false;
                        ++_tickFrame;   // (the split's second frame counts towards the next RealTick)
                        TickRest(c);
                        goto ticked;
                    }
                    if (++_tickFrame < every) goto ticked;
                    _tickFrame = 0;
                    float tickDt = _tickDt;
                    _tickDt = 0f;
                    long t0 = _clock.ElapsedTicks, p0 = Perf.Start();
                    try { RealTick.Invoke(c, new object[] { tickDt * TimeScale }); }
                    catch (Exception ex) { TickFailed("campaign real tick", ex); }
                    Perf.Add("campaign.RealTick", p0);
                    _realMs += (_clock.ElapsedTicks - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    Ticks++;
                    if (every >= 2 && BattleSettings.CampaignTickSplit) { _restDue = true; goto ticked; }
                    TickRest(c);
                    ticked:
                    try
                    {
                        Gameplay.Context.OpenWorldCampaignContext.AfterCampaignTick(c, dt);
                    }
                    catch (Exception ex)
                    {
                        TickFailed("after the campaign tick", ex);
                    }
                }
            }
            // Day and night follow the campaign clock, every frame, the way the campaign map animates its own: the map's
            // keyframed time-of-day curves are loaded into our scene once (MBMapScene.LoadAtmosphereData) and evaluated
            // into the live atmosphere each frame (SetFrameForAtmosphere) -- sky, sun, fog and colours are copied to the
            // renderer every frame anyway. Each set bumps the scene's atmosphere version (scene+0x3740), which makes the
            // next render re-render the environment cubemaps from the whole open world (the ~270 ms hitch), so the
            // version is put back after each call. (tools/re/battle_deadlock_notes.md, "Day/night".)
            // Inside an interior pocket the scene wears the interior's own atmosphere (InteriorLighting) until exit.
            bool indoors = Gameplay.Interiors.InteriorLighting.Active;
            // With the AtmosphereDirector (Gameplay/World, atmo_director=1) the sky is its job.
            if (Gameplay.World.WorldAtmosphere.DirectorOwnsSky) { }
            else if (BattleSettings.DayNight && Mission.Scene != null && !_dayNightFailed && !indoors)
            {
                try
                {
                    IntPtr version = new IntPtr((long)Mission.Scene.Pointer.ToUInt64() + 0x3740);
                    int v = System.Runtime.InteropServices.Marshal.ReadInt32(version);
                    if (!_curvesLoaded)
                    {
                        MBMapScene.LoadAtmosphereData(Mission.Scene);
                        _curvesLoaded = true;
                        Log.Info($"day/night: campaign time-of-day curves loaded into the open world (hour {Hour:F1})");
                    }
                    MBMapScene.SetFrameForAtmosphere(Mission.Scene, Hour * 10f, DayNightEyeHeight, false);
                    System.Runtime.InteropServices.Marshal.WriteInt32(version, v);
                    // The render copy runs only when the version changes (0x1B9E60, DAYNIGHT_SEASONS correction 1): with it
                    // put back, force the copy (+0x3AA0 = -1) and keep the skybox and weather bits set (atmo_forced_copy).
                    if (BattleSettings.AtmosphereForcedCopy) Gameplay.World.AtmosphereBlock.ForceCopy(Mission.Scene, BattleSettings.AtmosphereKeepBits);
                    _shownHour = Hour;
                }
                catch (Exception ex)
                {
                    _dayNightFailed = true;
                    Log.Info($"day/night failed: {ex.GetType().Name}: {ex.Message}; the sun stays where it is");
                }
            }
            else if (!indoors && (_clockTimer -= dt) <= 0f)
            {
                _clockTimer = 2f;
                // Once, on entry: every set re-uploads the scene's atmosphere, two ~270 ms frames each time (a set every
                // 2 s was a hitch about once a second; every quarter hour, one every 10 s). A moving sun needs a cheaper
                // engine path first.
                float h = Hour;
                if (_shownHour < 0f)
                {
                    Mission.Scene.TimeOfDay = h;
                    _shownHour = h;
                    _sunSets++;
                }
            }
            double wall = _clock.Elapsed.TotalSeconds;
            if (_lastFrameWall > 0)
            {
                double f = (wall - _lastFrameWall) * 1000;
                // This tick to this tick is one frame only if the world ticked in every frame between. The Esc menu pauses the
                // mission and a screen pushed over it stops it, so a gap here is how long those were up, not a frame
                // (run 20261101_104309's "11878 ms frame": the Esc menu up for 11.9 s, 501 application ticks in its 10 s).
                long appTicks = Gameplay.GameplayHost.Ticks;
                double worstApp = Gameplay.GameplayHost.TakeWorstAppFrameMs();
                if (appTicks - _lastFrameAppTicks > 1 && _lastFrameAppTicks > 0)
                {
                    if (f > 300) Log.Info($"world idle {f:F0} ms over {appTicks - _lastFrameAppTicks} application frames (a screen or the Esc menu over it); worst of those frames {worstApp:F0} ms");
                    f = worstApp;
                }
                _lastFrameAppTicks = appTicks;
                _worst = System.Math.Max(_worst, f);
                if (f > 50) _over50++;
                if (f > 100) _over100++;
                _slowRun = f > SamplingProfiler.SlowThresholdMs ? _slowRun + 1 : 0;
                if (_slowRun >= 15) SamplingProfiler.OnSlowFrames($"15 frames over {SamplingProfiler.SlowThresholdMs} ms in a row, last {f:F0} ms");
                bool endLine = Gameplay.Battle.EndFrameParts.TakeWorldLine();   // (battle_open_parts: the fight's end's frames, whatever their length)
                if (f > BattleSettings.LongFrameMs || endLine)
                {
                    // Long frames: whether a garbage collection ran in it (gen 2 = full), and the managed heap size.
                    int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                    if (Gameplay.Compat.AiiFacts.ProbeOn) Log.Info(Gameplay.Compat.AiiFacts.ProbeLine(f, Perf.FrameTotalMs()));   // R-158 freeze probe
                    Log.Info($"{(f > BattleSettings.LongFrameMs ? "long frame" : "frame by the fight's end")} {f:F0} ms: GCs in it gen0 {g0 - _gc0}, gen1 {g1 - _gc1}, gen2 {g2 - _gc2}; managed heap {GC.GetTotalMemory(false) >> 20} MB; " +
                             $"world systems in it: {Perf.FrameReport()}");
                }
                else Perf.ClearFrame();
                if (Gameplay.Compat.AiiFacts.ProbeOn) Gameplay.Compat.AiiFacts.ProbeFrameEnd();
            }
            _gc0 = GC.CollectionCount(0); _gc1 = GC.CollectionCount(1); _gc2 = GC.CollectionCount(2);
            _lastFrameWall = wall;
            _frames++;
            if ((_logTimer -= dt) <= 0f)
            {
                _logTimer = 10f;
                Gameplay.Pacing.CampaignHeartbeat.Check();   // (here, not per frame: its whole cost on this path)
                int n = Math.Max(1, _frames);
                Log.Info($"campaign: {CampaignTime.Now}, {Ticks} ticks, {MobileParty.All.Count(p => p.IsActive)} active parties; " +
                         $"frame {(wall - _lastLogWall) * 1000 / n:F1} ms (wall clock), campaign real tick {_realMs / n:F1} + tick {_tickMs / n:F1} + AI {_aiMs / n:F1} ms per frame; " +
                         $"sun set {_sunSets}x; worst frame {_worst:F0} ms, {_over50} over 50 ms, {_over100} over 100 ms; gen2 GCs so far {GC.CollectionCount(2)}, managed heap {GC.GetTotalMemory(false) / 1048576} MB ({System.Runtime.GCSettings.LatencyMode}); occluder rebuilds {OcclusionLeakPatch.Rebuilds - _rebuilds}; world systems (ms per frame): {Perf.Report(n)}; streaming {Gameplay.World.FrameGovernor.Interval()}");
                _worst = 0; _over50 = _over100 = 0;
                _rebuilds = OcclusionLeakPatch.Rebuilds;
                _frames = 0;
                _realMs = _tickMs = _aiMs = 0;
                if (_renderLogs++ < 3)
                {
                    Log.Info(RenderReport.Describe(Mission));
                    // Diagnostics: the scene tick steps physics a second time (blocking, 0x1A2D2D) when these are all
                    // set; the mission already steps it alongside the agent tick (tools/re/battle_deadlock_notes.md).
                    long sp = (long)Mission.Scene.Pointer.ToUInt64();
                    Log.Info($"scene physics flags: +0xCA {System.Runtime.InteropServices.Marshal.ReadByte(new IntPtr(sp + 0xCA))}, " +
                             $"+0xCB {System.Runtime.InteropServices.Marshal.ReadByte(new IntPtr(sp + 0xCB))}, +0x2D9A {System.Runtime.InteropServices.Marshal.ReadByte(new IntPtr(sp + 0x2D9A))}");
                }
                _lastLogWall = wall;
            }
        }
    }

    /// <summary>Campaign parties near the player, as people: each party within <see cref="ShowRadius"/> m gets its
    /// leader and a few of its troops spawned at its real position, walking to where the campaign moves it; they go
    /// when it moves beyond <see cref="HideRadius"/> m (or enters a settlement).</summary>
    public class PartyMirror : MissionLogic
    {
        private const float ShowRadius = 500f;
        private const float HideRadius = 700f;
        private const int MaxAgentsPerParty = 6;
        private const float CatchUpDistance = 60f;
        private const float UnseenDistance = 120f;

        public int CatchUps { get; private set; }

        private sealed class Shown
        {
            public MobileParty Party;
            public List<Agent> Agents = new List<Agent>();
            public Vec2 LastWorld;
            public float Speed;
        }

        private readonly Dictionary<MobileParty, Shown> _shown = new Dictionary<MobileParty, Shown>();
        private float _timer;

        public int ShownParties => _shown.Count;
        public IEnumerable<string> Report() => _shown.Values.Select(s =>
            $"{s.Party.Name} ({(s.Party.IsLordParty ? "lord" : s.Party.IsCaravan ? "caravan" : s.Party.IsVillager ? "villagers" : s.Party.IsBandit ? "bandits" : "party")}, " +
            $"{s.Party.MemberRoster.TotalManCount} men) at ({s.LastWorld.x:F0},{s.LastWorld.y:F0}) with {s.Agents.Count(a => a.IsActive())} agents, " +
            $"trailing it by {(s.Agents.Any(a => a.IsActive()) ? s.Agents.Where(a => a.IsActive()).Average(a => (a.Position.AsVec2 - s.LastWorld).Length) : 0f):F0} m, " +
            $"party speed {s.Speed:F1} m/s");

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void MissionTickBody(float dt)
        {
            if (Gameplay.Party.PartyPresence.Enabled) return;   // parties at their real size instead (battle_settings party_presence)
            // One queued person a frame: a party's people spawned together (each loading its equipment, horse and face)
            // made a single frame of up to 1.2 s.
            while (_spawnQueue.Count > 0)
            {
                var (qs, qc, qi) = _spawnQueue.Dequeue();
                if (!_shown.TryGetValue(qs.Party, out Shown cur) || cur != qs) continue;   // the party went meanwhile
                SpawnOne(qs, qc, qi);
                break;
            }
            if ((_timer -= dt) > 0f || Mission.MainAgent == null || Campaign.Current == null)
            {
                return;
            }
            _timer = 1f;
            Vec2 me = Mission.MainAgent.Position.AsVec2;
            OpenWorldBattles battles = Mission.GetMissionBehavior<OpenWorldBattles>();
            foreach (MobileParty p in MobileParty.All)
            {
                if (p == MobileParty.MainParty)
                {
                    continue;
                }
                // (At sea a party is on its ships: not shown as people walking on the sea floor, and its position has
                // no navmesh to path to.)
                bool visible = p.IsActive && p.CurrentSettlement == null && p.MapEvent == null && p.MemberRoster.TotalManCount > 0 && !p.IsCurrentlyAtSea;
                Vec2 world = LivingWorld.MapToScene(p.Position.ToVec2());
                float d = (world - me).Length;
                _shown.TryGetValue(p, out Shown s);
                if (s == null && visible && d < ShowRadius)
                {
                    _shown[p] = s = Show(p, world);
                }
                else if (s != null && (!visible || d > HideRadius))
                {
                    // A party gone into battle: its people join the fight if the battle is shown here.
                    bool adopted = p.MapEvent != null && d < HideRadius && battles != null && battles.Adopt(p, s.Agents);
                    foreach (Agent a in s.Agents)
                    {
                        if (!adopted && a.IsActive()) a.FadeOut(true, true);
                        _lastTarget.Remove(a);
                    }
                    _shown.Remove(p);
                    continue;
                }
                if (s != null)
                {
                    // Follow the campaign: everyone heads for the party's current position, in a loose column.
                    ReachabilityGuard guard = Mission.GetMissionBehavior<ReachabilityGuard>();
                    Vec2 heading = (world - s.LastWorld).LengthSquared > 0.01f ? (world - s.LastWorld).Normalized() : new Vec2(0f, 1f);
                    for (int i = 0; i < s.Agents.Count; i++)
                    {
                        Agent a = s.Agents[i];
                        if (!a.IsActive()) continue;
                        Vec2 slot = world - heading * (2.5f * i);
                        Vec3 target = new Vec3(slot.x, slot.y, Mission.Scene.GetTerrainHeight(slot, true) + 0.3f);
                        // The campaign moves parties over ground the 3D world may not let them walk (steep slopes,
                        // water): a straggler left behind catches up while the player can't see it happen.
                        if ((a.Position.AsVec2 - slot).Length > CatchUpDistance && (a.Position.AsVec2 - me).Length > UnseenDistance
                            && (slot - me).Length > UnseenDistance && OnNavmesh(slot, out Vec3 there))
                        {
                            a.TeleportToPosition(there);
                            CatchUps++;
                        }
                        // A new target means a new path search: only when the slot has moved on 15 m from the last one
                        // given, or the agent is nearly there (re-targeting everyone every second kept the engine
                        // path-searching the dense town navmesh: frames of 100+ ms while lords' parties were near).
                        if (_lastTarget.TryGetValue(a, out Vec2 last) && (last - slot).Length < 15f && (a.Position.AsVec2 - last).Length > 5f)
                        {
                            continue;
                        }
                        _lastTarget[a] = slot;
                        if (guard != null) guard.MoveTo(a, target);
                        else
                        {
                            WorldPosition wp = new WorldPosition(Mission.Scene, target);
                            a.SetScriptedPosition(ref wp, false);
                        }
                    }
                    s.Speed = (world - s.LastWorld).Length;   // per 1 s update
                    s.LastWorld = world;
                }
            }
        }

        private Shown Show(MobileParty p, Vec2 world)
        {
            var s = new Shown { Party = p, LastWorld = world };
            var people = new List<CharacterObject>();
            if (p.LeaderHero != null) people.Add(p.LeaderHero.CharacterObject);
            foreach (TroopRosterElement e in p.MemberRoster.GetTroopRoster())
            {
                for (int k = 0; k < e.Number && people.Count < MaxAgentsPerParty; k++)
                {
                    if (e.Character.IsHero) break;
                    people.Add(e.Character);
                }
                if (people.Count >= MaxAgentsPerParty) break;
            }
            for (int i = 0; i < people.Count; i++) _spawnQueue.Enqueue((s, people[i], i));
            Log.Info($"party mirror: {p.Name} ({p.MemberRoster.TotalManCount} men) shown with {people.Count} agents at ({world.x:F0},{world.y:F0})");
            return s;
        }

        /// <summary>A point on the navmesh at or near p (rings of 5-40 m), at ground level. An agent put where there is
        /// no navmesh sends the engine on a whole-world nearest-face search ("adding faces to this coordinates might
        /// be necessary"): frames of 100+ ms until it moves off, 26 s once at a spawn in the sea.</summary>
        private static bool OnNavmesh(Vec2 p, out Vec3 pos)
        {
            foreach (float r in new[] { 0f, 5f, 10f, 20f, 40f })
            {
                for (int k = 0; k < (r == 0f ? 1 : 8); k++)
                {
                    float ang = k * (float)Math.PI / 4f;
                    Vec2 q = p + new Vec2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 g = new Vec3(q.x, q.y, Mission.Current.Scene.GetTerrainHeight(q, true) + 0.3f);
                    Mission.Current.Scene.GetNavMeshFaceIndex(ref face, g, true);
                    if (face.IsValid())
                    {
                        pos = g;
                        return true;
                    }
                }
            }
            pos = Vec3.Zero;
            return false;
        }

        private readonly Dictionary<Agent, Vec2> _lastTarget = new Dictionary<Agent, Vec2>();
        private readonly Queue<(Shown, CharacterObject, int)> _spawnQueue = new Queue<(Shown, CharacterObject, int)>();

        private void SpawnOne(Shown s, CharacterObject c, int i)
        {
            try
            {
                Vec2 at = s.LastWorld + new Vec2((i % 3) * 2f - 2f, -(i / 3) * 2.5f);
                if (!OnNavmesh(at, out Vec3 pos))
                {
                    _spawnQueue.Enqueue((s, c, i));   // nowhere walkable near the party yet: try again later
                    return;
                }
                Vec2 dir = new Vec2(0f, 1f);
                var data = new AgentBuildData(c).TroopOrigin(new SimpleAgentOrigin(c, -1, s.Party.Party.Banner, default))
                    .InitialPosition(in pos).InitialDirection(in dir).Controller(AgentControllerType.AI);
                global::CalradiaWorldEngine.Gameplay.Party.Livery.Dress(data, s.Party.Party);   // troop_livery (R-102)
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Agent a = Mission.SpawnAgent(data);
                long ms = sw.ElapsedMilliseconds;
                if (ms > 30) Log.Info($"party mirror: spawning {c.StringId} ({(c.IsHero ? "hero" : "troop")}, {c.Culture?.StringId}) for {s.Party.Name} took {ms} ms");
                a.SetMaximumSpeedLimit(-1f, false);
                s.Agents.Add(a);
            }
            catch (Exception ex)
            {
                Log.Info($"party mirror: spawn for {s.Party.Name} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}

namespace CalradiaWorldEngine
{
    /// <summary>Campaign sieges in the open world: a streamed-in settlement the campaign has under siege goes through
    /// the siege transition (alarm, guards shut the gates, townsfolk run indoors, siege props); when the campaign
    /// lifts the siege, the gates open again. Our settlement ids are the campaign's (settlements.xml).</summary>
    public class CampaignSiegeSync : MissionLogic
    {
        private readonly HashSet<string> _besieged = new HashSet<string>();
        private float _timer;

        public IEnumerable<string> Besieged => _besieged;

        public override void OnMissionTick(float dt)
        {
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void MissionTickBody(float dt)
        {
            if ((_timer -= dt) > 0f || Campaign.Current == null)
            {
                return;
            }
            _timer = 0.5f;
            NativeSettlementLoader loader = Mission.GetMissionBehavior<NativeSettlementLoader>();
            SiegeTransition siege = Mission.GetMissionBehavior<SiegeTransition>();
            if (loader == null || siege == null)
            {
                return;
            }
            foreach (var live in loader.LiveSettlements.ToList())
            {
                Settlement s = Settlement.Find(live.Id);
                bool under = s != null && s.IsUnderSiege;
                if (under && !_besieged.Contains(live.Id) && live.Assembled)
                {
                    _besieged.Add(live.Id);
                    Log.Info($"campaign siege: {s.Name} is besieged by {s.SiegeEvent?.BesiegerCamp?.LeaderParty?.Name} -- siege transition");
                    siege.Declare(live.Id);
                }
                else if (!under && _besieged.Remove(live.Id))
                {
                    Log.Info($"campaign siege: {live.Id} siege over -- gates open");
                    // Gates open and siege props go: without an island scope each gate face switch re-floods the whole map's
                    // islands on this thread (7.1 s at town_EN1's capture) while the async agent AI reads them on workers --
                    // the game went down at Native+0x54362A in DoesPathExistBetweenFaces (run 20261021_111713). Faces
                    // switched ON only join islands: the quiet scope floods them with the world island at once.
                    using (NavIslandPatch.QuietScope("siege lifted"))
                        siege.Lift(live.Id);
                }
            }
        }
    }
}
