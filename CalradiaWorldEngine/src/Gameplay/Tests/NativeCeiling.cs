using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Buildings;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// Native's own frame times in a town ("livingnew &lt;town&gt; 1 &lt;hour&gt; nativetown"; VISION.md: native's fps in
    /// the same town at the same preset is the honest ceiling for "60 fps"). No open world: the settlement is entered as
    /// native's menu does and its town centre mission opened with its townsfolk (<see cref="EnterTownCentre"/>). In the
    /// mission: two spots -- where native puts the player (by the gate) and the market (the sp_merchant spot, 2 m in front
    /// of it) -- each looked at along four headings (north, east, south, west), 8 s measured per heading after 2 s to
    /// settle; wall-clock frame times (mean, p50, p90, p99, worst). One screenshot per spot, outside the measured windows.
    /// Our module stays loaded (its engine patches are global, its world systems are not in this mission).
    /// </summary>
    public class NativeCeiling : MissionBehavior
    {
        private const float Settle = 20f, TurnSettle = 2f, Measure = 8f;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly List<float> _dt = new List<float>();
        private readonly List<float> _spotAll = new List<float>();
        private readonly List<(string Name, Vec3 At)> _spots = new List<(string, Vec3)>();
        private float _t, _at, _inAt, _stallMs;
        private int _stalls;
        /// <summary>"worldtown": the same measurement in the open world (our Epicrotea at the same spots), for the pair.</summary>
        private bool InWorld => Gameplay.GameplayHost.IsOpenWorld(Mission);
        private static string Town => AutoTest.Arguments.Length > 0 ? AutoTest.Arguments[0] : "town_EN1";
        private int _spot = -1, _heading;
        private bool _done, _next;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>From the campaign map: the settlement's encounter, entered, and its town centre opened (native's "Take a
        /// walk around the town center").</summary>
        public static void EnterTownCentre(string id)
        {
            try
            {
                Settlement s = Settlement.Find(id);
                if (s == null) throw new InvalidOperationException($"no settlement {id}");
                SetWallLevel(s);
                if (PlayerEncounter.Current == null) EncounterManager.StartSettlementEncounter(MobileParty.MainParty, s);
                if (PlayerEncounter.LocationEncounter == null) PlayerEncounter.EnterSettlement();
                PlayerEncounter.LocationEncounter.IsInsideOfASettlement = true;
                // A castle's menu is "castle": "town" threw a NullReferenceException in its init for castle_V7 (11-10).
                GameMenu.SwitchToMenu(s.IsCastle ? "castle" : "town");
                PlayerEncounter.LocationEncounter.CreateAndOpenMissionController(LocationComplex.Current.GetLocationWithId("center"));
                Log.Info($"native ceiling: {s.Name} entered natively, its town centre opening");
            }
            catch (Exception e)
            {
                Log.Info($"native ceiling: entering {id} failed: {e}");
                File.WriteAllText(Path.Combine(ModulePaths.Own, "autotest_result.txt"), $"FAIL: native town centre not opened: {e.Message}\nAUTOTEST DONE\n");
                Utilities.QuitGame();
            }
        }

        /// <summary>The pair harness's town half shoots the scene at the level our world builds (tools/world/settlements.py
        /// VARIANT = level_3): the town's fortifications building set to "pairwall:N" (3 by default; "pairwall:-" leaves the
        /// campaign's own level) before the town centre opens, since the mission takes its scene level from the wall level.
        /// The first Sargot run shot native at level 1 against our level 3 (2026-10-26).</summary>
        private static void SetWallLevel(Settlement s)
        {
            if (!AutoTestPair.IsTownHalf || s.Town == null) return;
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("pairwall:", StringComparison.Ordinal));
            string v = arg?.Substring("pairwall:".Length) ?? "3";
            if (v == "-" || !int.TryParse(v, out int want)) { Log.Info($"native ceiling: {s.Name} at the campaign's wall level {s.Town.GetWallLevel()}"); return; }
            Building f = s.Town.Buildings.FirstOrDefault(b => b.BuildingType == DefaultBuildingTypes.SettlementFortifications);
            if (f == null) { Log.Info($"native ceiling: {s.Name} has no fortifications building; wall level {s.Town.GetWallLevel()}"); return; }
            int was = f.CurrentLevel;
            f.CurrentLevel = Math.Max(1, Math.Min(3, want));
            Log.Info($"native ceiling: {s.Name} fortifications level {was} -> {f.CurrentLevel} (wall level now {s.Town.GetWallLevel()}), the builder's level_3");
        }

        public override void OnMissionTick(float dt)
        {
            float wall = (float)_clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (_done) return;
            _t += wall / 1000f;
            try { Step(wall); }
            catch (Exception e)
            {
                Record($"FAIL: {e.GetType().Name}: {e.Message}");
                Finish();
            }
        }

        private void Step(float wallMs)
        {
            Agent me = Mission.MainAgent;
            if (_spot < 0)
            {
                // In the open world ("worldtown"): once the first settlement is in (the one at whose gate the test starts).
                if (me == null || _t < Settle) return;
                if (InWorld)
                {
                    // Once the test's own town is completely in, and 20 s more for its people, grass and interiors.
                    bool complete = NativeSettlementLoader.State(Town)?.Complete == true;
                    if (complete && _inAt == 0f) _inAt = _t;
                    if (!complete || _t < _inAt + Settle) return;
                }
                Start(me);
                return;
            }
            if (_next)
            {
                // The screenshot of the spot just measured was taken last frame: on to the next spot.
                _next = false;
                if (++_spot >= _spots.Count) { Finish(); return; }
                Go(me, _spots[_spot].At);
                return;
            }
            // A frame over a second is a stall (a lost window focus stops the mission's ticks, a capture, a scan): counted
            // and reported apart, and the window waits it out -- it neither ends the window nor enters the stats.
            if (wallMs > 1000f)
            {
                if (_at >= TurnSettle) { _stalls++; _stallMs += wallMs; }
                return;
            }
            _at += wallMs / 1000f;
            if (_at < TurnSettle) return;
            if (_at < TurnSettle + Measure)
            {
                _dt.Add(wallMs);
                return;
            }
            Record($"  {_spots[_spot].Name} heading {_heading * 90,3}: {Stats(_dt)}{(_stalls > 0 ? $"; {_stalls} stalls over 1 s left out ({_stallMs / 1000f:F1} s)" : "")}");
            _stalls = 0;
            _stallMs = 0f;
            _spotAll.AddRange(_dt);
            _dt.Clear();
            if (++_heading < 4)
            {
                Look(me, _heading * 90f);
                _at = 0f;
                return;
            }
            // The spot's sum, then its screenshot (heading north again; not measured).
            Record($"{_spots[_spot].Name}: {Stats(_spotAll)}; {Mission.Agents.Count(a => a.IsHuman)} people in the mission");
            _spotAll.Clear();
            Look(me, 0f);
            Shot($"ceiling_{Mission.SceneName}_{_spots[_spot].Name}");
            _next = true;
        }

        private void Start(Agent me)
        {
            Record($"{(InWorld ? "open world" : "native ceiling")}: scene {Mission.SceneName}, {CampaignTime.Now} (hour {CampaignTime.Now.CurrentHourInDay:F1}), {Mission.Agents.Count(a => a.IsHuman)} people");
            Record("  graphics: " + GraphicsLine());
            _spots.Add(("gate", me.Position));
            // The market spot nearest the town's centre (in the open world: within 600 m of it -- every loaded town has one).
            Vec3 here = me.Position;
            if (InWorld && NativeSettlementLoader.State(Town) is (Vec2 c, bool _)) here = new Vec3(c.x, c.y, here.z);
            GameEntity merchant = Mission.Scene.FindEntitiesWithTag("sp_merchant").OrderBy(e => (e.GlobalPosition - here).LengthSquared).FirstOrDefault()
                                  ?? Mission.Scene.FindEntitiesWithTag("sp_armorer").OrderBy(e => (e.GlobalPosition - here).LengthSquared).FirstOrDefault();
            if (merchant != null && InWorld && (merchant.GlobalPosition.AsVec2 - here.AsVec2).Length > 600f) merchant = null;
            if (merchant != null)
            {
                MatrixFrame f = merchant.GetGlobalFrame();
                Vec3 front = f.rotation.f;
                front.z = 0f;
                _spots.Add(("market", f.origin + (front.Length > 0.1f ? front.NormalizedCopy() : Vec3.Zero) * 2f));
            }
            else Record("  no sp_merchant / sp_armorer spot: the market is not measured");
            Record("  spots: " + string.Join(", ", _spots.Select(x => $"{x.Name} ({x.At.x:F0},{x.At.y:F0},{x.At.z:F1})")));
            _spot = 0;
            Go(me, _spots[0].At);
        }

        private void Go(Agent me, Vec3 at)
        {
            me.TeleportToPosition(at);
            Look(me, 0f);
            _heading = 0;
            _at = 0f;
            _dt.Clear();
        }

        private static void Look(Agent me, float degrees)
        {
            double h = degrees * Math.PI / 180.0;
            me.LookDirection = new Vec3((float)Math.Sin(h), (float)Math.Cos(h), -0.1f).NormalizedCopy();
        }

        private static string Stats(List<float> ms)
        {
            if (ms.Count == 0) return "no frames";
            var s = ms.OrderBy(x => x).ToList();
            float P(float q) => s[Math.Min(s.Count - 1, (int)(q * s.Count))];
            float mean = s.Average();
            return $"{s.Count} frames, mean {mean:F1} ms ({1000f / mean:F0} fps), p50 {P(0.5f):F1}, p90 {P(0.9f):F1}, p99 {P(0.99f):F1}, worst {s[s.Count - 1]:F1} ms";
        }

        /// <summary>The quality options as engine_config.txt has them (the preset the numbers belong to).</summary>
        private static string GraphicsLine()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Mount and Blade II Bannerlord", "Configs", "engine_config.txt");
                var keys = new[] { "display_width", "display_height", "resolution_scale", "texture_quality", "shader_quality", "lighting_quality", "terrain_quality",
                                   "water_quality", "foliage_quality", "decal_quality", "environment_detail", "character_detail", "particle_quality",
                                   "shadowmap_type", "shadowmap_resolution", "antialiasing_technique", "dlss_technique", "occlusion_technique",
                                   "enable_dynamic_resolution_scale", "force_vsync", "max_framerate" };
                var v = new Dictionary<string, string>();
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) v[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                return string.Join(", ", keys.Where(v.ContainsKey).Select(k => $"{k} {v[k]}"));
            }
            catch (Exception e) { return "engine_config.txt not read: " + e.Message; }
        }

        private void Shot(string name)
        {
            try
            {
                string dir = Path.Combine(ModulePaths.Own, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, name + ".png"));
            }
            catch (Exception e) { Record("screenshot failed: " + e.Message); }
        }

        /// <summary>True while the open-world pair is measuring (the living test waits for it before it ends the run).</summary>
        public static bool Running { get; private set; }
        /// <summary>(Set here: OnBehaviorInitialize is not called for a behaviour added at mission set-up.)</summary>
        public NativeCeiling()
        {
            Running = true;
            TestResults.Lines.Clear();
        }

        private void Finish()
        {
            if (_done) return;
            _done = true;
            Running = false;
            // The run goes on when the pair shots follow (AutoTestPair ends it) or the living test owns it (open world).
            if (InWorld || AutoTestPair.Running) return;
            Record("AUTOTEST DONE");
            Utilities.QuitGame();
        }

        private static void Record(string line) => TestResults.Add(line);
    }
}
