using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:ridephotos (R-119 week 5, the relay's 11-22 order: photos of field workers and a flock from the road, with the castle shots' rules; needs field_work=1 and pasture_flocks=1 from set: words, and
        /// workseason:autumn,5 in the mode so the busiest days of the year are met): a furlong near home that has path points 25-60 m from its middle is chosen (native_worksites, native_land_paths, scene metres); the player stands on
        /// the nearest of those path points until its workers are out (three within 40 m of the middle); then the free camera (the same CustomCamera the pair harness uses) is put on the path point from which the most workers are
        /// inside the frame and not behind anything (a ray); fewer than two: REFUSED, no picture. The flock: the player goes to the furlong's village, waits for its flock to graze, and the camera is put on the path point with the most
        /// sheep in frame (three or more). The hour is forced (9 h); the HUD's clock is the campaign time and is not the picture's hour: each .txt says both.
        /// </summary>
        private IEnumerable<float> RidePhotosTest()
        {
            WorkLife wl = WorkLife.Instance;
            Check(wl != null && BattleSettings.FieldWork && BattleSettings.PastureFlocks, $"work life in the world with field_work={(BattleSettings.FieldWork ? 1 : 0)}, pasture_flocks={(BattleSettings.PastureFlocks ? 1 : 0)} (both needed)");
            if (wl == null || !BattleSettings.FieldWork || !BattleSettings.PastureFlocks) yield break;
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            var table = AliveSpots.Table(_world);
            if (table == null) { Fail("no spot table"); yield break; }
            CampaignTicker.ForcedHour = 9f;
            WorkCalendar.TestHour = 9f;
            GoHome();
            yield return 2f;
            Vec2 home = _world.MainAgent.Position.AsVec2;
            List<Vec2> path = ReadPathPoints();
            var furlongs = new List<WorkSiteRow>();
            string sitePath = System.IO.Path.Combine(WorldData.Root, $"native_worksites_{_world.SceneName}.tsv");
            if (File.Exists(sitePath))
                foreach (string line in File.ReadLines(sitePath))
                    if (WorkSiteRows.TryParse(line, out WorkSiteRow r) && r.Kind == "field" && (new Vec2(r.X, r.Y) - home).Length < 2500f) furlongs.Add(r);
            Record($"  {furlongs.Count} furlongs within 2.5 km of home, {path.Count} path points");
            WorkSiteRow target = default;
            int targetRing = 0;
            float bestD = float.MaxValue;
            foreach (WorkSiteRow r in furlongs)
            {
                Vec2 c = new Vec2(r.X, r.Y);
                int ring = path.Count(p => { float d = (p - c).Length; return d >= 25f && d <= 60f; });
                float dh = (c - home).Length;
                if (ring >= 6 && dh < bestD) { bestD = dh; target = r; targetRing = ring; }
            }
            if (target.Kind == null) { Fail("REFUSED: no furlong near home has path points 25-60 m from its middle"); yield break; }
            Vec2 centre = new Vec2(target.X, target.Y);
            Vec2 stand = path.Where(p => { float d = (p - centre).Length; return d >= 30f && d <= 50f; }).OrderBy(p => (p - home).LengthSquared).First();
            Record($"  furlong of {target.Village} ({target.Crop}) at ({target.X:F0},{target.Y:F0}), {targetRing} path points 25-60 m from it; the player waits at ({stand.x:F0},{stand.y:F0}), {(stand - centre).Length:F0} m from its middle");
            _world.MainAgent.TeleportToPosition(Ground(stand));
            _world.MainAgent.LookDirection = new Vec3((centre - stand).x, (centre - stand).y, -0.05f).NormalizedCopy();
            Camera cam = null;
            // ---- the workers
            var workers = new List<(Agent Agent, string Name)>();
            for (int i = 0; i < 150; i++)
            {
                yield return 1f;
                workers = FieldWorkersNear(wl, centre, 40f);
                if (workers.Count >= 3) break;
            }
            Record($"  workers within 40 m of the furlong's middle after the wait: {workers.Count}; furlongs with people {wl.FieldsNow}, furlong workers {wl.FieldWorkers}");
            bool shotWorkers = false;
            if (workers.Count >= 2)
            {
                yield return 4f;
                workers = FieldWorkersNear(wl, centre, 40f);
                Vec2 mid = new Vec2(workers.Average(w => w.Agent.Position.x), workers.Average(w => w.Agent.Position.y));
                if (BestPathView(path, mid, workers, 50f, out Vec3 eye, out float yaw, out float pitch, out List<string> seen))
                {
                    cam = PlacePhotoCamera(cam, eye, yaw, pitch, 50f);
                    yield return 5f;
                    cam = PlacePhotoCamera(cam, eye, yaw, pitch, 50f);
                    yield return 1f;
                    shotWorkers = TakePhoto("people_field_workers", $"the furlong of {target.Village}, {target.Crop} (autumn day 5, forced hour 9.0)", eye, yaw, pitch, seen);
                }
            }
            Check(shotWorkers, $"field workers: a picture with two or more in frame ({(shotWorkers ? "taken" : "REFUSED: fewer than two workers can be framed from a path point 25-60 m out")})");
            // ---- the flock
            string vid = target.Village;
            if (string.IsNullOrEmpty(vid) || !table.ContainsKey(vid)) vid = table.Keys.Where(k => Settlement.Find(k)?.IsVillage == true).OrderBy(k => (AliveSpots.Of(k, table[k]).Centre - centre).LengthSquared).FirstOrDefault();
            bool shotFlock = false;
            if (vid != null)
            {
                Vec2 vc = AliveSpots.Of(vid, table[vid]).Centre;
                _world.MainAgent.TeleportToPosition(Ground(vc + new Vec2(25f, 0f)));
                WorkLife.Herd herd = null;
                for (int i = 0; i < 120; i++)
                {
                    yield return 1f;
                    herd = wl.Places.Where(p => p.Herd != null && p.Herd.Phase == "graze" && p.Herd.Shepherd != null && p.Herd.Shepherd.IsActive() && p.Herd.Flock.Count(a => a.IsActive()) >= 3).Select(p => p.Herd).FirstOrDefault();
                    if (herd != null) break;
                }
                Record($"  flocks out now {wl.FlocksNow}; the village's flock grazing: {(herd != null ? herd.Flock.Count(a => a.IsActive()) + " sheep" : "none")}");
                if (herd != null)
                {
                    Vec2 fc = new Vec2(herd.Flock.Where(a => a.IsActive()).Average(a => a.Position.x), herd.Flock.Where(a => a.IsActive()).Average(a => a.Position.y));
                    Vec2 near = path.Where(p => (p - fc).Length >= 30f && (p - fc).Length <= 60f).OrderBy(p => (p - fc).LengthSquared).FirstOrDefault();
                    if (near.x != 0f || near.y != 0f) { _world.MainAgent.TeleportToPosition(Ground(near)); yield return 8f; }
                    var sheep = herd.Flock.Where(a => a.IsActive()).Select(a => (a, "sheep")).ToList();
                    sheep.Add((herd.Shepherd, "shepherd"));
                    fc = new Vec2(sheep.Average(s => s.Item1.Position.x), sheep.Average(s => s.Item1.Position.y));
                    if (BestPathView(path, fc, sheep, 50f, out Vec3 eye, out float yaw, out float pitch, out List<string> seen) && seen.Count(s => s.StartsWith("sheep", StringComparison.Ordinal)) >= 3)
                    {
                        cam = PlacePhotoCamera(cam, eye, yaw, pitch, 50f);
                        yield return 5f;
                        cam = PlacePhotoCamera(cam, eye, yaw, pitch, 50f);
                        yield return 1f;
                        shotFlock = TakePhoto("people_flock", $"{Settlement.Find(vid)?.Name}'s flock at pasture (autumn day 5, forced hour 9.0)", eye, yaw, pitch, seen);
                    }
                }
            }
            Check(shotFlock, $"flock: a picture with three sheep or more in frame ({(shotFlock ? "taken" : "REFUSED: no flock out, or fewer than three sheep can be framed from a path point 30-60 m out")})");
            AutoTestPair.ReleasePairCamera(_world, cam);
            CampaignTicker.ForcedHour = -1f;
            WorkCalendar.TestHour = null;
            Check(WorldRunning(), "world running");
        }

        private List<Vec2> ReadPathPoints()
        {
            var pts = new List<Vec2>();
            string file = System.IO.Path.Combine(WorldData.Root, $"native_land_paths_{_world.SceneName}.tsv");
            if (!File.Exists(file)) return pts;
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in File.ReadLines(file))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length < 5) continue;
                foreach (string xy in f[4].Split(' '))
                {
                    int c = xy.IndexOf(',');
                    if (c > 0 && float.TryParse(xy.Substring(0, c), NumberStyles.Float, inv, out float x) && float.TryParse(xy.Substring(c + 1), NumberStyles.Float, inv, out float y)) pts.Add(new Vec2(x, y));
                }
            }
            return pts;
        }

        private static List<(Agent Agent, string Name)> FieldWorkersNear(WorkLife wl, Vec2 centre, float metres)
        {
            var list = new List<(Agent, string)>();
            foreach (WorkLife.Place p in wl.Places)
            {
                if (p.Site == null || p.Site.Kind != "field") continue;
                foreach (WorkLife.Worker w in p.Workers)
                    if (!w.Leaving && w.Agent != null && w.Agent.IsActive() && (w.Agent.Position.AsVec2 - centre).Length <= metres) list.Add((w.Agent, "worker"));
            }
            return list;
        }

        /// <summary>The path point 25-60 m from the subjects' middle from which the most of them are in frame and not behind anything (the castle shots' check); false when fewer than two.</summary>
        private bool BestPathView(List<Vec2> path, Vec2 mid, List<(Agent Agent, string Name)> subjects, float fov, out Vec3 eye, out float yaw, out float pitch, out List<string> seen)
        {
            eye = default; yaw = pitch = 0f; seen = new List<string>();
            float bestScore = -1f;
            float mz = subjects.Average(s => s.Agent.Position.z) + 1.0f;
            foreach (Vec2 p in path)
            {
                float d = (p - mid).Length;
                if (d < 25f || d > 60f) continue;
                if (subjects.Any(s => (s.Agent.Position.AsVec2 - p).Length < 12f)) continue;
                float g = _world.Scene.GetTerrainHeight(p, true);
                Vec3 e = new Vec3(p.x, p.y, g + 1.7f);
                float y = (float)(Math.Atan2(mid.x - p.x, mid.y - p.y) * 180.0 / Math.PI);
                if (y < 0f) y += 360f;
                float pt = (float)(Math.Atan2(mz - e.z, d) * 180.0 / Math.PI);
                List<string> s2 = FramedAgents(subjects, e, y, pt, fov);
                float score = s2.Count * 100f - Math.Abs(d - 40f);
                if (s2.Count >= 2 && score > bestScore) { bestScore = score; eye = e; yaw = y; pitch = pt; seen = s2; }
            }
            return bestScore >= 0f;
        }

        private List<string> FramedAgents(List<(Agent Agent, string Name)> subjects, Vec3 eye, float yawDeg, float pitchDeg, float fovDeg)
        {
            var seen = new List<string>();
            MatrixFrame f = Camera.ConstructCameraFromPositionElevationBearing(eye, pitchDeg * (float)Math.PI / 180f, -yawDeg * (float)Math.PI / 180f);
            float tanV = (float)Math.Tan(fovDeg * Math.PI / 360.0), tanH = tanV * Screen.AspectRatio;
            foreach (var s in subjects)
            {
                if (s.Agent == null || !s.Agent.IsActive()) continue;
                Vec3 chest = s.Agent.Position + new Vec3(0f, 0f, 0.9f);
                Vec3 v = chest - eye;
                float z = Vec3.DotProduct(v, f.rotation.f);
                if (z < 1f) continue;
                if (Math.Abs(Vec3.DotProduct(v, f.rotation.s) / z) > tanH * 0.94f || Math.Abs(Vec3.DotProduct(v, f.rotation.u) / z) > tanV * 0.94f) continue;
                float len = v.Length;
                if (_world.Scene.RayCastForClosestEntityOrTerrain(eye, chest, out float hit, 0.01f, BodyFlags.None) && hit < len - 1.5f) continue;
                seen.Add($"{s.Name} {len:F0} m");
            }
            return seen;
        }

        /// <summary>The photo camera as AutoTestPair.PlacePairCamera makes it (a free CustomCamera, the player put on the ground under it), for an eye computed at run time.</summary>
        private Camera PlacePhotoCamera(Camera cam, Vec3 eye, float yawDeg, float pitchDeg, float fov)
        {
            Agent me = _world.MainAgent;
            if (me != null && me.IsActive())
            {
                float ground = _world.Scene.GetTerrainHeight(eye.AsVec2, true);
                Vec3 at = new Vec3(eye.x, eye.y, ground + 0.2f);
                if ((me.Position - at).Length > 0.5f) me.TeleportToPosition(at);
                float yr = yawDeg * (float)Math.PI / 180f;
                me.LookDirection = new Vec3((float)Math.Sin(yr), (float)Math.Cos(yr), 0f);
            }
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? _world.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) { Record("  no MissionScreen: no photo"); return cam; }
            if (cam == null) cam = Camera.CreateCamera();
            cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, pitchDeg * (float)Math.PI / 180f, -yawDeg * (float)Math.PI / 180f);
            cam.SetFovVertical(fov * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = cam;
            return cam;
        }

        private bool TakePhoto(string name, string what, Vec3 eye, float yaw, float pitch, List<string> seen)
        {
            try
            {
                string dir = System.IO.Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                File.WriteAllText(System.IO.Path.Combine(dir, name + ".txt"),
                    $"{name}: {what}; camera at ({eye.x:F1},{eye.y:F1},{eye.z:F1}) yaw {yaw:F0} pitch {pitch:F0} on a path point; FORCED hour 9.0 (the sun and the work calendar); the HUD clock shows the campaign time {CampaignTime.Now.CurrentHourInDay:F1} h and is NOT this picture's hour; " +
                    $"{seen.Count} in frame: {string.Join(", ", seen.Take(12))}\n");
                Record($"  shot {name}.png: {what}; {seen.Count} in frame; campaign clock {CampaignTime.Now.CurrentHourInDay:F1} h (the HUD shows that one)");
                return true;
            }
            catch (Exception e) { Record($"  shot {name} failed: {e.GetType().Name}: {e.Message}"); return false; }
        }
    }
}
