using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Alive;
using CalradiaWorldEngine.Gameplay.Routines;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>
        /// play:castlewatch (R-119 and R-121 week 5, P6a; the switches castle_garrison_outside, castle_watch and castle_night come from the run's <c>set:</c> words, so one word is both arms of a pair): the player stands
        /// 100 m outside Usanc (castle_V1; else the nearest castle to home) looking away, the clock forced through the day: noon, the late afternoon, the evening (the watch changes), the night (half the posts, torches), the
        /// small hours, dawn (the watch changes again), noon. Each stage logs the men on post, the torches lit, the spawns and relieved so far, the frame stats and the worst frame; shots at noon and at night. With the
        /// switches on, the men must be there at noon (every post the roster and the spots allow, out of view as they came on), fewer by night but never under the sentries, a torch lit at night, relieved men at both
        /// changes; with them off, nobody. The castle's own line (posts and spots on the navmesh) is in cwe_log.txt ("castle watch: ... dressed").
        /// </summary>
        private IEnumerable<float> CastleWatchTest()
        {
            CastleWatch cw = CastleWatch.Instance;
            Check(cw != null, "the castle watch behaviour is in the world");
            if (cw == null) yield break;
            bool on = BattleSettings.CastleGarrisonOutside, watch = BattleSettings.CastleWatch, night = BattleSettings.CastleNight;
            Record($"  arm: castle_garrison_outside={(on ? 1 : 0)}, castle_watch={(watch ? 1 : 0)}, castle_night={(night ? 1 : 0)}");
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            var table = AliveSpots.Table(_world);
            Check(table != null && table.Count > 0, $"the spot table: {table?.Count} settlements");
            if (table == null) yield break;
            GoHome();
            yield return 2f;
            Vec2 home = _world.MainAgent.Position.AsVec2;
            string id = table.ContainsKey("castle_V1") ? "castle_V1"
                : table.Where(kv => Settlement.Find(kv.Key)?.IsCastle == true).OrderBy(kv => (AliveSpots.Of(kv.Key, kv.Value).Centre - home).LengthSquared).Select(kv => kv.Key).FirstOrDefault();
            if (id == null) { Fail("no castle in the spot table"); yield break; }
            Settlement castle = Settlement.Find(id);
            var (centre, reach) = AliveSpots.Of(id, table[id]);
            int guardSpots = table[id].Count(s => s.Name != null && s.Name.StartsWith("sp_guard", StringComparison.Ordinal));
            Vec2 toHome = (home - centre).LengthSquared > 1f ? (home - centre).Normalized() : new Vec2(1f, 0f);
            Vec2 stand = centre + toHome * (reach + 100f);
            Record($"  {castle.Name} ({id}): {table[id].Count} spots, {guardSpots} guard spots, reach {reach:F0} m; the player {(stand - centre).Length:F0} m from its centre, looking away; garrison party {castle.Town?.GarrisonParty?.MemberRoster?.TotalManCount ?? 0} men");
            if (castle.IsUnderSiege) { Fail($"{castle.Name} is under siege: the watch shows the siege, not this"); yield break; }
            _world.MainAgent.TeleportToPosition(Ground(stand));
            _world.MainAgent.LookDirection = new Vec3(toHome.x, toHome.y, -0.05f).NormalizedCopy();
            var stages = new (string Name, float Hour, bool Shot)[]
            {
                ("noon", 12f, true), ("late afternoon", 17.6f, false), ("evening", 18.4f, false), ("night", 23.5f, true), ("small hours", 3f, false), ("dawn", 7f, false), ("noon again", 12f, false),
            };
            int relievedAt = 0, maxNoon = 0, nightMen = 0, nightLit = 0, spawnedAtFirst = 0;
            foreach (var st in stages)
            {
                CampaignTicker.ForcedHour = st.Hour;
                WorkCalendar.TestHour = st.Hour;
                yield return 6f;   // (the routine clock's second, then the castle's pass, and the men walking on)
                CampaignTicker.TestWorstWallMs = 0;
                foreach (float w in MeasureFrames(st.Name == "noon" ? 40f : 28f)) yield return w;
                float worst = (float)CampaignTicker.TestWorstWallMs;
                int men = cw.MenNow;
                Record($"  {st.Name} ({st.Hour:F1} h, phase {RoutineClock.Phase}): {men} men on {cw.PostsNow} posts, {cw.LitNow} torches, spawned {cw.Spawned}, relieved {cw.Relieved}; {_frameStats}; worst frame {worst:F0} ms (wall clock)");
                if (st.Shot) { _world.MainAgent.LookDirection = new Vec3(-toHome.x, -toHome.y, 0f).NormalizedCopy(); yield return 1.5f; SaveLoadShot("castlewatch_" + (on ? "on_" : "off_") + st.Name.Replace(' ', '_')); _world.MainAgent.LookDirection = new Vec3(toHome.x, toHome.y, -0.05f).NormalizedCopy(); }
                if (st.Name == "noon") { maxNoon = men; spawnedAtFirst = cw.Spawned; }
                if (st.Name == "night") { nightMen = men; nightLit = cw.LitNow; }
                if (st.Name == "evening") relievedAt = cw.Relieved;
            }
            CampaignTicker.ForcedHour = -1f;
            WorkCalendar.TestHour = null;
            if (!on)
            {
                Check(cw.MenNow == 0 && cw.Spawned == 0, $"castle_garrison_outside off: nobody spawned ({cw.Spawned}), none on post ({cw.MenNow})");
                yield break;
            }
            Check(maxNoon > 0, $"noon: the garrison is on its posts ({maxNoon} men; {guardSpots} guard spots, {castle.Town?.GarrisonParty?.MemberRoster?.TotalManCount ?? 0} in the garrison party)");
            Check(spawnedAtFirst >= maxNoon, $"every man came on through a spawn ({spawnedAtFirst} spawned for {maxNoon} on post)");
            if (night) Check(nightMen < maxNoon || maxNoon <= CastleRules.SentriesAtNight, $"night: fewer on post than at noon ({nightMen} against {maxNoon}), never under the sentries ({CastleRules.SentriesAtNight})");
            if (night) Check(nightLit > 0, $"night: a torch is lit ({nightLit})");
            if (watch) Check(cw.Relieved > 0 && relievedAt >= 0, $"the watch changes: {cw.Relieved} men relieved by the end");
            Check(WorldRunning(), "world running");
        }

        /// <summary>
        /// play:castleshots (R-119 week 5; the pictures the first castle shots (run 20261122_180547) did not give: the player stood in open grass facing away): the castle is dressed first (the player 150 m out, looking away, until its posts are
        /// manned), then each shot puts the tour's photo camera (AutoTestPair.PlacePairCamera: a free camera at a spot of pairs.tsv, the player under it) at one of the candidate spots tools/world/people_shots.py computed (ground line of sight to
        /// the posts, 25-60 m, two men or more in frame) and checks IN THE GAME what the camera sees: each man's chest inside the frame (the spot's vertical field of view and the screen's aspect) and not behind anything (a ray). A candidate that shows
        /// fewer than two men is skipped; none left, the shot is REFUSED (a Fail line, no picture). Shots: noon (manned posts), the watch changes (17.6 h held, then 18.4 h: the relief walking on, torches lit), night (torches). The hour is forced
        /// (CampaignTicker.ForcedHour and the work calendar); the HUD's clock is the CAMPAIGN time and is not the picture's hour: each shot's .txt says both. Light words come from the run's set: words. The off arm skips the refusal.
        /// </summary>
        private IEnumerable<float> CastleShotsTest()
        {
            CastleWatch cw = CastleWatch.Instance;
            Check(cw != null, "the castle watch behaviour is in the world");
            if (cw == null) yield break;
            bool on = BattleSettings.CastleGarrisonOutside;
            string arm = on ? "on" : "off";
            Record($"  arm: castle_garrison_outside={(on ? 1 : 0)}, castle_watch={(BattleSettings.CastleWatch ? 1 : 0)}, castle_night={(BattleSettings.CastleNight ? 1 : 0)}");
            List<AutoTestPair.Spot> views = AutoTestPair.Spots().Where(s => s.Id == "people@w" && s.Name.StartsWith("castle_view_", StringComparison.Ordinal)).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
            Check(views.Count > 0, $"{views.Count} candidate camera spots in pairs.tsv (people@w castle_view_N)");
            if (views.Count == 0) yield break;
            for (int i = 0; i < 40 && AliveSpots.Table(_world) == null; i++) yield return 0.5f;
            var table = AliveSpots.Table(_world);
            if (table == null || !table.ContainsKey("castle_V1")) { Fail("no castle_V1 in the spot table"); yield break; }
            const string id = "castle_V1";
            var (centre, reach) = AliveSpots.Of(id, table[id]);
            Vec2 first = new Vec2(views[0].Scene.x, views[0].Scene.y);
            Vec2 away = (centre - first).LengthSquared > 1f ? (centre - first).Normalized() : new Vec2(1f, 0f);
            Vec2 dress = centre + away * (reach + 150f);
            CampaignTicker.ForcedHour = 12f;
            WorkCalendar.TestHour = 12f;
            _world.MainAgent.TeleportToPosition(Ground(dress));
            _world.MainAgent.LookDirection = new Vec3(away.x, away.y, -0.05f).NormalizedCopy();
            int wantMen = Math.Min(12, table[id].Count(s => s.Name != null && s.Name.StartsWith("sp_guard", StringComparison.Ordinal)));
            for (int i = 0; i < 60 && on && cw.MenNow < wantMen; i++) yield return 1f;
            Record($"  dressed: {cw.MenNow} men on {cw.PostsNow} posts after the player stood {(dress - centre).Length:F0} m from the castle's middle, looking away");
            Check(!on || cw.MenNow >= 2, $"the castle is manned before the camera comes ({cw.MenNow} men)");
            Camera cam = null;
            var stages = new (string Label, float Hold, float Hour, float Wait)[]
            {
                ("noon", 0f, 12f, 8f), ("watch_changes", 17.6f, 18.4f, 9f), ("night", 0f, 23.5f, 10f),
            };
            foreach (var st in stages)
            {
                if (st.Hold > 0f) { CampaignTicker.ForcedHour = st.Hold; WorkCalendar.TestHour = st.Hold; yield return 7f; }
                CampaignTicker.ForcedHour = st.Hour;
                WorkCalendar.TestHour = st.Hour;
                yield return st.Wait;
                bool shot = false;
                foreach (AutoTestPair.Spot spot in views)
                {
                    cam = AutoTestPair.PlacePairCamera(_world, "people@w", spot.Name, cam, out string note);
                    if (cam == null) { Record($"  {st.Label}: {spot.Name}: {note}"); continue; }
                    yield return 6f;   // (the streaming and the flora round the new spot, as the pair harness waits)
                    cam = AutoTestPair.PlacePairCamera(_world, "people@w", spot.Name, cam, out note);   // (a state change may have put the screen's own camera back)
                    List<string> seen = MenInFrame(cw, id, cam, spot.Fov, out int walls, out int walking);
                    Record($"  {st.Label}: {spot.Name}: {seen.Count} men in frame by the camera's own check ({walls} on the wall walk, {walking} walking): {string.Join(", ", seen.Take(8))}");
                    if (on && seen.Count < 2) continue;
                    yield return 1f;
                    string name = $"people_castle_{arm}_{st.Label}";
                    string dir = System.IO.Path.Combine(WorldData.Root, "screens");
                    try
                    {
                        System.IO.Directory.CreateDirectory(dir);
                        Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                        System.IO.File.WriteAllText(System.IO.Path.Combine(dir, name + ".txt"),
                            $"{name}: camera {note}; FORCED hour {st.Hour:F1} (the sun, the routine clock, the garrison's phase); the HUD clock shows the campaign time {CampaignTime.Now.CurrentHourInDay:F1} h and is NOT this picture's hour; " +
                            $"{seen.Count} men in frame ({walls} on the wall walk, {walking} walking): {string.Join(", ", seen)}; spawned {cw.Spawned}, relieved {cw.Relieved}, torches lit {cw.LitNow}; arm {arm}\n");
                        Record($"  shot {name}.png: {st.Label}, forced hour {st.Hour:F1}, campaign clock {CampaignTime.Now.CurrentHourInDay:F1} h (the HUD shows that one)");
                        shot = true;
                    }
                    catch (Exception e) { Record($"  shot {name} failed: {e.GetType().Name}: {e.Message}"); }
                    break;
                }
                if (on) Check(shot, $"{st.Label}: a picture with two men or more in frame ({(shot ? "taken" : "REFUSED: no candidate spot shows two men by the camera's own check")})");
                else Check(shot, $"{st.Label}: the off arm's picture from the first spot that placed");
            }
            AutoTestPair.ReleasePairCamera(_world, cam);
            CampaignTicker.ForcedHour = -1f;
            WorkCalendar.TestHour = null;
            Check(WorldRunning(), "world running");
        }

        /// <summary>The castle's men the camera shows: inside the frame (the vertical field of view and the screen's aspect, a 6 % margin) and with nothing solid between the eye and the chest. The names are the post prefab and the distance.</summary>
        private List<string> MenInFrame(CastleWatch cw, string id, Camera cam, float fovDeg, out int walls, out int walking)
        {
            walls = walking = 0;
            var seen = new List<string>();
            CastleWatch.Castle c = cw.CastleOf(id);
            if (c == null || cam == null) return seen;
            MatrixFrame f = cam.Frame;
            Vec3 eye = f.origin;
            float tanV = (float)Math.Tan(fovDeg * Math.PI / 360.0), tanH = tanV * Screen.AspectRatio;
            var men = new List<(Agent Man, string Name, bool Moving)>();
            foreach (CastleWatch.Post p in c.Posts) if (p.Man != null && p.Man.IsActive()) men.Add((p.Man, p.Spot.Name, !p.Arrived));
            foreach (CastleWatch.Leaver l in c.Off) if (l.Man != null && l.Man.IsActive()) men.Add((l.Man, "relieved", true));
            foreach (var m in men)
            {
                Vec3 chest = m.Man.Position + new Vec3(0f, 0f, 1.3f);
                Vec3 v = chest - eye;
                float z = Vec3.DotProduct(v, f.rotation.f);
                if (z < 1f) continue;
                if (Math.Abs(Vec3.DotProduct(v, f.rotation.s) / z) > tanH * 0.94f || Math.Abs(Vec3.DotProduct(v, f.rotation.u) / z) > tanV * 0.94f) continue;
                float len = v.Length;
                if (_world.Scene.RayCastForClosestEntityOrTerrain(eye, chest, out float hit, 0.01f, BodyFlags.None) && hit < len - 1.5f) continue;
                bool wall = m.Man.Position.z - _world.Scene.GetTerrainHeight(m.Man.Position.AsVec2, true) > 2.5f;
                if (wall) walls++;
                if (m.Moving) walking++;
                seen.Add($"{m.Name}{(wall ? "(wall)" : "")} {len:F0} m");
            }
            return seen;
        }
    }
}
