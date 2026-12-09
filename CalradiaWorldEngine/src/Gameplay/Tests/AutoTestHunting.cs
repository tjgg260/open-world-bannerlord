using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Society;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ObjectSystem;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"play:hunting" (wildlife, wildlife_wolves and wildlife_poaching on for the run):
        /// 0. the species' items (our own or the stand-ins) and monsters load;
        /// 1. in a wild forest at dawn the cells fill with wild game: none spawned in view, none off the navmesh, at most the
        ///    cap, the frame cost under 0.5 ms;
        /// 2. a deer herd ignores a hunter standing still at 70 m, and runs from one who runs at it;
        /// 3. a boar hurt turns on the hunter (never below the player's floor); the hunter's shot kills it;
        /// 4. butchered at the body ([F]'s path): meat and hides into the goods, Scouting XP (Bow XP is play:things_hunt's,
        ///    a real arrow's kill);
        /// 5. poaching: a deer shot in a lord's forest under the gamekeeper's eyes is a crime with his realm and the keeper
        ///    comes to arrest the player; one butchered unseen is not;
        /// 6. wolves at night: a fire holds the pack off until it goes; without one it goes in and bites; two wolves dead
        ///    and it runs; a wolf skinned gives a hide;
        /// 7. switched off, everything goes.</summary>
        /// <summary>The asset lane's pictures (R-127): for deer, boar and wolf, the animal the game picks now (Artem's under
        /// wildlife_artem_animals, else our October mesh when its pack is loaded) on the left and native's stand-in
        /// (cwe_&lt;species&gt;_standin: a horse, the hog, the dog) on the right, broadside, 3.6 m apart, at noon (the forced
        /// hour, put back after), on open gentle ground in the fields outside Sargot's gate with clear lines of sight, held still (their group's
        /// thinking paused, re-placed if they move). A free camera at 1.6 m eye height 8 m and 4.5 m off; each shot only when
        /// both heads project into the middle 60 % of the frame and the sight lines are clear (up to 3 aims, each logged).
        /// PNGs into the world's screens folder (hunt_&lt;species&gt;_far / _near).</summary>
        private IEnumerable<float> HuntShots(WildlifeLogic w)
        {
            Mission mission = Mission.Current;
            Scene scene = mission.Scene;
            Camera cam = null;
            string dir = System.IO.Path.Combine(WorldData.Root, "screens");
            System.IO.Directory.CreateDirectory(dir);
            float hour0 = CampaignTicker.ForcedHour;
            CampaignTicker.ForcedHour = 12f;
            Record("  huntshots: the clock forced to 12:00");
            // The fields outside Sargot's gate, not the hunter's woods (the relay, 11-24: run 20261124_220537 found no open
            // gentle ground round the player in the forest the hunting word fills): the player is put at the gate, and a
            // field is looked for 40-200 m out on a fan round the way out of the town, then 22-38 m beyond that point.
            TaleWorlds.CampaignSystem.Settlements.Settlement town = TaleWorlds.CampaignSystem.Settlements.Settlement.Find("town_V1");
            Vec2 gate = town != null ? CalradiaWorldEngine.Gameplay.Alive.JobsBehavior.GateIn(town) : Vec2.Invalid;
            Vec2? field = null;
            Vec2 stand = Vec2.Zero;
            if (gate.IsValid && _world.MainAgent != null)
            {
                NativeSettlementLoader loader = mission.GetMissionBehavior<NativeSettlementLoader>();
                Vec2 centre = loader != null && loader.Centre("town_V1").IsValid ? loader.Centre("town_V1") : LivingWorld.MapToScene(town.Position.ToVec2());
                Vec2 outward = (gate - centre).Normalized();
                _world.MainAgent.TeleportToPosition(new Vec3(gate.x, gate.y, scene.GetTerrainHeight(gate, true) + 0.2f));
                yield return 12f;   // (the cells round the gate stream in)
                foreach (float back in new[] { 40f, 90f, 140f, 200f })
                {
                    foreach (float turnDeg in new[] { 0f, 35f, -35f, 70f, -70f })
                    {
                        Vec2 o = Rot(outward, turnDeg), p = gate + o * back;
                        Vec2? f = OpenGround(scene, p, o);
                        if (f == null) continue;
                        field = f;
                        stand = p;
                        break;
                    }
                    if (field != null) break;
                }
                Record(field != null
                    ? $"  huntshots: Sargot's gate ({gate.x:F0},{gate.y:F0}), the town's middle ({centre.x:F0},{centre.y:F0}); the field at ({field.Value.x:F0},{field.Value.y:F0}), " +
                      $"{(field.Value - gate).Length:F0} m out, seen from ({stand.x:F0},{stand.y:F0})"
                    : $"  huntshots: no open gentle field outside Sargot's gate ({gate.x:F0},{gate.y:F0}) 40-200 m out");
            }
            else Record("  huntshots: no Sargot (town_V1) gate in this world");
            if (field != null && _world.MainAgent != null)
            {
                _world.MainAgent.TeleportToPosition(new Vec3(stand.x, stand.y, scene.GetTerrainHeight(stand, true) + 0.2f));
                yield return 6f;
            }
            foreach (string species in field != null ? new[] { "deer", "boar", "wolf" } : new string[0])
            {
                Agent me = _world.MainAgent;
                if (me == null) break;
                Vec2 c = field.Value;
                Vec2 toCam = (stand - c).Normalized();
                Vec2 side = new Vec2(-toCam.y, toCam.x);
                bool oursLoaded = false;
                try { oursLoaded = MetaMesh.GetCopy("cwe_" + species, false, true) != null; } catch (Exception) { }
                ItemObject picked = AnimalAssets.ItemFor(species);
                ItemObject left = picked != null && !picked.StringId.EndsWith("_standin") ? picked
                                  : oursLoaded ? MBObjectManager.Instance.GetObject<ItemObject>("cwe_" + species) : null;
                ItemObject right = MBObjectManager.Instance.GetObject<ItemObject>("cwe_" + species + "_standin");
                Vec2 pl = c + side * 1.8f, pr = c - side * 1.8f;
                WildlifeLogic.Group gl = w.SpawnItemForTest(species, left, pl, 1);
                WildlifeLogic.Group gr = w.SpawnItemForTest(species, right, pr, 1);
                w.FlushSpawnsForTest();
                yield return 1.5f;
                Agent al = gl?.Members.FirstOrDefault(x => x.IsActive()), ar = gr?.Members.FirstOrDefault(x => x.IsActive());
                Record($"  huntshots: {species} at ({c.x:F0},{c.y:F0}): left {(left != null ? left.StringId : "nothing")} {(al != null ? "standing" : "absent")}, " +
                       $"right {right?.StringId ?? "?"} {(ar != null ? "standing" : "absent")}");
                if (al == null && ar == null) continue;
                foreach (WildlifeLogic.Group g in new[] { gl, gr }) if (g != null) { g.NextThink = 1e9f; g.NextMove = 1e9f; }
                Vec3 atL = new Vec3(pl.x, pl.y, scene.GetTerrainHeight(pl, true)), atR = new Vec3(pr.x, pr.y, scene.GetTerrainHeight(pr, true));
                for (int i = 0; i < 8; i++) { Hold(scene, al, atL, side); Hold(scene, ar, atR, side); yield return 0.25f; }
                float headUp = species == "deer" ? 1.5f : 0.75f;
                foreach (float dist in new[] { 8f, 4.5f })
                {
                    bool ok = false;
                    for (int t = 0; t < 3 && !ok; t++)
                    {
                        float turn = (t == 0 ? 0f : t == 1 ? 25f : -25f) * (float)Math.PI / 180f;
                        Vec2 dirCam = new Vec2(toCam.x * (float)Math.Cos(turn) - toCam.y * (float)Math.Sin(turn), toCam.x * (float)Math.Sin(turn) + toCam.y * (float)Math.Cos(turn));
                        Vec2 e2 = c + dirCam * dist;
                        Vec3 eye = new Vec3(e2.x, e2.y, scene.GetTerrainHeight(e2, true) + 1.6f);
                        Vec3 mid = new Vec3(c.x, c.y, scene.GetTerrainHeight(c, true) + headUp * 0.7f);
                        Vec3 d = mid - eye;
                        if (cam == null) cam = Camera.CreateCamera();
                        cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, (float)Math.Atan2(d.z, d.AsVec2.Length), -(float)Math.Atan2(d.x, d.y));
                        cam.SetFovVertical(50f * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
                        MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                               ?? mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
                        if (screen == null) { Record("  huntshots: no MissionScreen"); CampaignTicker.ForcedHour = hour0; yield break; }
                        screen.CustomCamera = cam;
                        Hold(scene, al, atL, side); Hold(scene, ar, atR, side);
                        yield return 0.5f;
                        string where = "";
                        ok = true;
                        foreach (Agent a in new[] { al, ar })
                        {
                            if (a == null || !a.IsActive()) continue;
                            Vec3 head = a.Position + new Vec3(0f, 0f, headUp) + a.LookDirection * 0.5f;
                            Vec3 v = cam.WorldPointToViewPortPoint(ref head);
                            bool inside = v.z > 0f && v.x >= 0.2f && v.x <= 0.8f && v.y >= 0.2f && v.y <= 0.8f;
                            bool clear = Clear(scene, eye, head);
                            ok &= inside && clear;
                            Vec2 look = a.LookDirection.AsVec2.Normalized();
                            float off = (float)(Math.Acos(Math.Max(-1f, Math.Min(1f, look.x * side.x + look.y * side.y))) * 180.0 / Math.PI);
                            where += $" {(a == al ? "left" : "right")} ({v.x:F2},{v.y:F2}) {off:F0} deg off broadside{(inside ? "" : " outside")}{(clear ? "" : " blocked")}";
                        }
                        Record($"  huntshots: {species} {dist:F1} m aim {t + 1}:{where} -> {(ok ? "shoot" : "re-aim")}");
                    }
                    for (int i = 0; i < 6; i++) { Hold(scene, al, atL, side); Hold(scene, ar, atR, side); yield return 0.25f; }
                    string name = $"hunt_{species}_{(dist > 6f ? "far" : "near")}";
                    Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                    yield return 1f;
                    Record($"  huntshots: {name}.png{(ok ? "" : " (framing failed after 3 aims: shot anyway)")}");
                }
                foreach (Agent a in new[] { al, ar }) if (a != null && a.IsActive()) a.FadeOut(true, true);
                yield return 1f;
            }
            AutoTestPair.ReleasePairCamera(mission, cam);
            CampaignTicker.ForcedHour = hour0;
        }

        /// <summary>The look pair's pig (R-127): the village pig (native "hog") walking and then trotting broadside past a
        /// camera 6 m off, on the open ground found, shot within 1.5 m of the middle (hog_walk_forward, hog_trot: the action
        /// and its set's clip are logged; movement clips read back only as prebaked blends).</summary>
        private IEnumerable<float> LookShots(WildlifeLogic w, string dir, Vec2? found, Vec2 stand)
        {
            Mission mission = Mission.Current;
            Scene scene = mission.Scene;
            Camera cam = null;
            Agent me = _world.MainAgent;
            if (me == null) yield break;
            string[] mods = TaleWorlds.Engine.Utilities.GetModulesNames();
            Record($"  lookshots: CalradiaWorldEngineAnimals {(Array.IndexOf(mods, "CalradiaWorldEngineAnimals") >= 0 ? "LOADED" : "not loaded")}, " +
                   $"ArtemsHunts {(Array.IndexOf(mods, "ArtemsHunts") >= 0 ? "LOADED" : "not loaded")}");

            // 1. The village hog, walking and trotting.
            ItemObject hogItem = MBObjectManager.Instance.GetObject<ItemObject>("hog");
            if (hogItem == null || found == null) Record($"  lookshots: hog: {(hogItem == null ? "no native hog item" : "no field outside Sargot")}");
            else
            {
                Vec2 c = found.Value;
                Vec2 toCam = (stand - c).Normalized(), side = new Vec2(-toCam.y, toCam.x);
                Vec2 a0 = c - side * 7f, a1 = c + side * 7f;
                WildlifeLogic.Group g = w.SpawnItemForTest("hog", hogItem, a0, 1);
                w.FlushSpawnsForTest();
                yield return 1.5f;
                Agent hog = g?.Members.FirstOrDefault(x => x.IsActive());
                if (g != null) { g.NextThink = 1e9f; g.NextMove = 1e9f; }
                if (hog == null) Record("  lookshots: hog: absent after the spawn");
                else
                {
                    Vec2 e2 = c + toCam * 6f;
                    Vec3 eye = new Vec3(e2.x, e2.y, scene.GetTerrainHeight(e2, true) + 1.6f);
                    Vec3 mid = new Vec3(c.x, c.y, scene.GetTerrainHeight(c, true) + 0.5f);
                    foreach ((float speed, string want, string wantAct, string name) in new[] { (0.9f, "hog_walk_forward", "act_horse_forward_walk", "look_hog_walk"),
                                                                                                (2.8f, "hog_trot", "act_horse_forward_trot", "look_hog_trot") })
                    {
                        Vec3 start = new Vec3(a0.x, a0.y, scene.GetTerrainHeight(a0, true));
                        hog.TeleportToPosition(start);
                        Hold(scene, hog, start, side);
                        yield return 1f;
                        cam = Aim(mission, cam, eye, mid);
                        if (cam == null) { Record("  lookshots: no MissionScreen"); yield break; }
                        hog.SetMaximumSpeedLimit(speed, false);
                        WorldPosition to = new WorldPosition(scene, new Vec3(a1.x, a1.y, scene.GetTerrainHeight(a1, true)));
                        hog.SetScriptedPosition(ref to, false);
                        var seen = new Dictionary<string, float>();
                        bool shot = false;
                        float closest = 1e9f;
                        Vec2 last = hog.Position.AsVec2;
                        for (float t = 0f; t < 14f / speed + 4f && !shot; t += 0.2f)
                        {
                            yield return 0.2f;
                            if (!hog.IsActive()) break;
                            string act = Act(hog, 0);
                            seen[act] = (seen.TryGetValue(act, out float s0) ? s0 : 0f) + 0.2f;
                            float along = Vec2.DotProduct(hog.Position.AsVec2 - c, side), v = (hog.Position.AsVec2 - last).Length / 0.2f;
                            last = hog.Position.AsVec2;
                            closest = Math.Min(closest, Math.Abs(along));
                            if (Math.Abs(along) >= 1.5f) continue;
                            cam = Aim(mission, cam, eye, mid);
                            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                            shot = true;
                            Record($"  lookshots: {name}.png: the hog {along:F1} m from the middle at {v:F1} m/s (limit {speed:F1}), action {act} " +
                                   $"(its set {hog.ActionSet.GetName()}: {wantAct} -> {SetClip(hog, wantAct)}; {want} wanted)");
                        }
                        string acts = string.Join(", ", seen.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value:F1} s"));
                        if (!shot)
                        {
                            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                            Record($"  lookshots: {name}.png: the hog never came within 1.5 m of the middle (closest {closest:F1} m): shot anyway");
                        }
                        Record($"  lookshots: the hog's actions on the {name.Substring(9)} pass: {acts}");
                        yield return 1f;
                    }
                    hog.FadeOut(true, false);
                }
            }

            AutoTestPair.ReleasePairCamera(mission, cam);
        }

        /// <summary>"lookpair" (R-127; the relay, 11-24): the look pair for the five native resources Artem's pack overrides
        /// on every load, one short load per arm: run the hunting word with "lookpair" once without the companion module and
        /// once with it (a module list is fixed at launch). No forest, no wild animals. At noon: 1. the village pig walking
        /// and trotting past a fixed camera on open ground by Sargot's nearest village (hog_walk_forward, hog_trot); 2.
        /// Sargot's square: three townsmen on the default (warrior) action set, whose unarmed idle is stand_non_combat,
        /// standing side by side at the first open spot out from the town's middle, facing an eye-height camera 6 m and then
        /// 4 m off. Every spot is found the same way in both arms, so the cameras match (the townsmen's clothes and faces are
        /// native's random picks). The game's memory is logged at the start: OFF to ON is the pack's cost. (Not shot:
        /// anim_command_bow, the same pose in both arms of 20261124_223214/223643, which crashed in native once after the
        /// test played it on an unarmed player; fur_skin, a material whose native users are not known.)</summary>
        private IEnumerable<float> LookPair(WildlifeLogic w)
        {
            Mission mission = Mission.Current;
            Scene scene = mission.Scene;
            string dir = System.IO.Path.Combine(WorldData.Root, "screens");
            System.IO.Directory.CreateDirectory(dir);
            (long Private, long Commit) mem = HuntMemory();
            Record($"  lookpair: memory at the start: private {mem.Private} MB, machine commit {mem.Commit} MB");
            float hour0 = CampaignTicker.ForcedHour;
            CampaignTicker.ForcedHour = 12f;
            TaleWorlds.CampaignSystem.Settlements.Settlement town = TaleWorlds.CampaignSystem.Settlements.Settlement.Find("town_V1");
            if (town == null || _world.MainAgent == null) { Record("  lookpair: no Sargot (town_V1) or no player"); CampaignTicker.ForcedHour = hour0; yield break; }
            NativeSettlementLoader loader = mission.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader != null && loader.Centre("town_V1").IsValid ? loader.Centre("town_V1") : LivingWorld.MapToScene(town.Position.ToVec2());

            // 1. The village pig, by Sargot's nearest village.
            TaleWorlds.CampaignSystem.Settlements.Settlement village = town.BoundVillages.Select(v => v.Settlement)
                .OrderBy(x => (LivingWorld.MapToScene(x.Position.ToVec2()) - centre).Length).FirstOrDefault();
            if (village != null)
            {
                Vec2 vg = CalradiaWorldEngine.Gameplay.Alive.JobsBehavior.GateIn(village);
                if (!vg.IsValid) vg = LivingWorld.MapToScene(village.Position.ToVec2());
                _world.MainAgent?.TeleportToPosition(new Vec3(vg.x, vg.y, scene.GetTerrainHeight(vg, true) + 0.2f));
                yield return 12f;   // (the cells round the village stream in)
                Vec2? field = OpenGround(scene, vg, new Vec2(0f, 1f));   // (22-38 m out, a fan all the way round)
                Record(field != null
                    ? $"  lookpair: {village.Name} ({village.StringId}): the pig's ground at ({field.Value.x:F0},{field.Value.y:F0}), {(field.Value - vg).Length:F0} m from its gate ({vg.x:F0},{vg.y:F0})"
                    : $"  lookpair: {village.Name} ({village.StringId}): no open gentle ground 22-38 m round its gate ({vg.x:F0},{vg.y:F0})");
                if (field != null) foreach (float s in LookShots(w, dir, field, vg)) yield return s;
            }
            else Record("  lookpair: Sargot has no bound village");

            // 2. Sargot's square.
            foreach (float s in SquareShots(dir, town, centre)) yield return s;
            CampaignTicker.ForcedHour = hour0;
            Record("  lookpair: done");
        }

        /// <summary>The look pair's square: the player put at Sargot's gate (the town streams in), the first open spot out from
        /// the town's middle found (<see cref="OpenSquare"/>), the player moved 9 m behind the camera's spot, three townsmen on
        /// the default action set spawned 1.3 m apart facing the camera and held there, then shot from 6 m and 4 m at eye
        /// height (look_square_6m / _4m), each townsman's set, its idle clip and his current action logged.</summary>
        private IEnumerable<float> SquareShots(string dir, TaleWorlds.CampaignSystem.Settlements.Settlement town, Vec2 centre)
        {
            Mission mission = Mission.Current;
            Scene scene = mission.Scene;
            Agent me = _world.MainAgent;
            if (me == null) yield break;
            Vec2 gate = CalradiaWorldEngine.Gameplay.Alive.JobsBehavior.GateIn(town);
            if (gate.IsValid)
            {
                me.TeleportToPosition(new Vec3(gate.x, gate.y, scene.GetTerrainHeight(gate, true) + 0.2f));
                yield return 12f;
            }
            Vec2? spot = OpenSquare(scene, centre, out Vec2 toCam);
            if (spot == null) { Record($"  lookpair: no open spot on the navmesh within 90 m of Sargot's middle ({centre.x:F0},{centre.y:F0})"); yield break; }
            Vec2 p = spot.Value, side = new Vec2(-toCam.y, toCam.x);
            float pz = NavZ(scene, p);
            Record($"  lookpair: Sargot's square: the spot ({p.x:F1},{p.y:F1},{pz:F1}), {(p - centre).Length:F0} m from the town's middle ({centre.x:F0},{centre.y:F0}), the camera toward ({toCam.x:F2},{toCam.y:F2})");
            me = _world.MainAgent;
            if (me == null) yield break;
            Vec2 behind = p + toCam * 9f;
            float bz = NavZ(scene, behind);
            me.TeleportToPosition(new Vec3(behind.x, behind.y, (float.IsNaN(bz) ? scene.GetTerrainHeight(behind, true) : bz) + 0.1f));
            yield return 5f;
            var people = new List<(Agent Agent, Vec3 At)>();
            foreach (float o in new[] { -1.3f, 0f, 1.3f })
            {
                Vec2 q = p + side * o;
                float qz = NavZ(scene, q);
                Vec3 at = new Vec3(q.x, q.y, float.IsNaN(qz) ? pz : qz);
                Agent a = CalradiaWorldEngine.Gameplay.Alive.AlivePeople.Spawn(mission, town, CalradiaWorldEngine.Gameplay.Alive.AlivePeople.Kind.Plain, at, toCam, true);
                if (a != null) people.Add((a, at));
            }
            Record($"  lookpair: {people.Count} of 3 townsmen spawned");
            for (int i = 0; i < 16; i++) { foreach ((Agent a, Vec3 at) in people) Hold(scene, a, at, toCam); yield return 0.25f; }
            Camera cam = null;
            foreach (float dist in new[] { 6f, 4f })
            {
                Vec2 e = p + toCam * dist;
                float ez = NavZ(scene, e);
                Vec3 eye = new Vec3(e.x, e.y, (float.IsNaN(ez) ? pz : ez) + 1.6f);
                cam = Aim(mission, cam, eye, new Vec3(p.x, p.y, pz + 1.1f));
                if (cam == null) { Record("  lookpair: no MissionScreen"); yield break; }
                for (int i = 0; i < 4; i++) { foreach ((Agent a, Vec3 at) in people) Hold(scene, a, at, toCam); yield return 0.25f; }
                string name = $"look_square_{dist:F0}m";
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name + ".png"));
                Record($"  lookpair: {name}.png: " + string.Join("; ", people.Where(x => x.Agent.IsActive()).Select(x =>
                    $"{x.Agent.Name} ({x.Agent.ActionSet.GetName()}: act_walk_idle_unarmed -> {SetClip(x.Agent, "act_walk_idle_unarmed")}), action {Act(x.Agent, 0)}, {(x.Agent.Position.AsVec2 - x.At.AsVec2).Length:F1} m off his place")));
                yield return 1f;
            }
            foreach ((Agent a, Vec3 at) in people) if (a.IsActive()) a.FadeOut(true, true);
            AutoTestPair.ReleasePairCamera(mission, cam);
        }

        /// <summary>The first open spot out from a point (rings every 6 m to 90 m, 12 bearings each): on the navmesh, three
        /// places 1.3 m apart across it within 0.6 m of its height, a camera line (4, 6 and 9 m off on one of four bearings)
        /// on the navmesh too, and clear sight lines from the 6 m eye to all three places.</summary>
        private static Vec2? OpenSquare(Scene scene, Vec2 centre, out Vec2 toCam)
        {
            toCam = Vec2.Zero;
            for (float r = 0f; r <= 90f; r += 6f)
                for (int k = 0; k < (r == 0f ? 1 : 12); k++)
                {
                    Vec2 p = centre + Rot(new Vec2(1f, 0f), k * 30f) * r;
                    float pz = NavZ(scene, p);
                    if (float.IsNaN(pz)) continue;
                    foreach (float camDeg in new[] { 0f, 90f, 180f, 270f })
                    {
                        Vec2 tc = Rot(new Vec2(0f, 1f), camDeg), side = new Vec2(-tc.y, tc.x);
                        bool ok = true;
                        foreach (float d in new[] { 4f, 6f, 9f })
                            if (float.IsNaN(NavZ(scene, p + tc * d))) { ok = false; break; }
                        if (!ok) continue;
                        Vec2 e6 = p + tc * 6f;
                        Vec3 eye = new Vec3(e6.x, e6.y, NavZ(scene, e6) + 1.6f);
                        foreach (float o in new[] { -1.3f, 0f, 1.3f })
                        {
                            Vec2 q = p + side * o;
                            float qz = NavZ(scene, q);
                            if (float.IsNaN(qz) || Math.Abs(qz - pz) > 0.6f || !Clear(scene, eye, new Vec3(q.x, q.y, qz + 1.2f))) { ok = false; break; }
                        }
                        if (!ok) continue;
                        toCam = tc;
                        return p;
                    }
                }
            return null;
        }

        /// <summary>The navmesh's height at a point: NaN where no enabled face lies under it within a few metres of the
        /// terrain (inside a house, off the streets).</summary>
        private static float NavZ(Scene scene, Vec2 p)
        {
            float t = scene.GetTerrainHeight(p, true);
            try
            {
                float z = new WorldPosition(scene, new Vec3(p.x, p.y, t + 2.5f)).GetNavMeshZ();
                if (float.IsNaN(z) || z < t - 2f || z > t + 8f) return float.NaN;
                var face = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref face, new Vec3(p.x, p.y, z + 0.3f), true);
                return face.IsValid() ? z : float.NaN;
            }
            catch (Exception) { return float.NaN; }
        }

        /// <summary>The action an agent's channel plays now. (Its clip cannot be read back for movement: the engine plays
        /// prebaked blends, named like "1002467048434979358_5", run 20261124_223214.)</summary>
        private static string Act(Agent a, int channel)
        {
            try { return a.GetCurrentAction(channel).GetName() ?? "-"; }
            catch (Exception) { return "?"; }
        }

        /// <summary>The clip an agent's action set names for an action ("-" if none).</summary>
        private static string SetClip(Agent a, string action)
        {
            try
            {
                ActionIndexCache act = ActionIndexCache.Create(action);
                return MBActionSet.GetActionAnimationName(a.ActionSet, in act) ?? "-";
            }
            catch (Exception) { return "?"; }
        }

        /// <summary>A free camera at eye, looking at target (vertical fov 50 degrees), put on the mission screen.</summary>
        private static Camera Aim(Mission mission, Camera cam, Vec3 eye, Vec3 target)
        {
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) return null;
            if (cam == null) cam = Camera.CreateCamera();
            Vec3 d = target - eye;
            cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, (float)Math.Atan2(d.z, d.AsVec2.Length), -(float)Math.Atan2(d.x, d.y));
            cam.SetFovVertical(50f * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = cam;
            return cam;
        }

        /// <summary>Gentle open ground 22-38 m from a point, on a fan round a direction: under 0.8 m of rise across 4 m, and
        /// a clear sight line at 1 m from where the pair would stand to an eye 8 m back toward the point.</summary>
        private static Vec2? OpenGround(Scene scene, Vec2 from, Vec2 look)
        {
            foreach (float r in new[] { 22f, 30f, 38f })
                for (int k = 0; k < 12; k++)
                {
                    float a = (k % 2 == 0 ? 1 : -1) * ((k + 1) / 2) * 30f * (float)Math.PI / 180f;
                    Vec2 d = new Vec2(look.x * (float)Math.Cos(a) - look.y * (float)Math.Sin(a), look.x * (float)Math.Sin(a) + look.y * (float)Math.Cos(a));
                    Vec2 c = from + d * r;
                    float h = scene.GetTerrainHeight(c, true), lo = h, hi = h;
                    foreach (Vec2 o in new[] { new Vec2(2f, 0f), new Vec2(-2f, 0f), new Vec2(0f, 2f), new Vec2(0f, -2f) })
                    {
                        float z = scene.GetTerrainHeight(c + o, true);
                        lo = Math.Min(lo, z); hi = Math.Max(hi, z);
                    }
                    if (hi - lo > 0.8f) continue;
                    Vec2 toMe = (from - c).Normalized(), side = new Vec2(-toMe.y, toMe.x);
                    Vec2 e2 = c + toMe * 8f;
                    Vec3 eye = new Vec3(e2.x, e2.y, scene.GetTerrainHeight(e2, true) + 1.6f);
                    bool clear = true;
                    foreach (float s in new[] { 1.8f, -1.8f })
                    {
                        Vec2 p = c + side * s;
                        clear &= Clear(scene, eye, new Vec3(p.x, p.y, scene.GetTerrainHeight(p, true) + 1f));
                    }
                    if (clear) return c;
                }
            return null;
        }

        private static Vec2 Rot(Vec2 v, float deg)
        {
            float r = deg * (float)Math.PI / 180f;
            return new Vec2(v.x * (float)Math.Cos(r) - v.y * (float)Math.Sin(r), v.x * (float)Math.Sin(r) + v.y * (float)Math.Cos(r));
        }

        /// <summary>No body or terrain on the sight line, nor on two lines 1.5 m to either side (a trunk near the line).</summary>
        private static bool Clear(Scene scene, Vec3 eye, Vec3 target)
        {
            Vec3 d = target - eye;
            float len = d.Length;
            if (len < 0.5f) return true;
            Vec3 side = new Vec3(-d.y, d.x, 0f);
            side = side.Length > 0.01f ? side * (1.5f / side.Length) : Vec3.Zero;
            foreach (Vec3 o in new[] { Vec3.Zero, side, -side })
                if (scene.RayCastForClosestEntityOrTerrain(eye + o, target + o, out float hit, 0.05f, BodyFlags.None) && hit < len - 1.2f) return false;
            return true;
        }

        /// <summary>Held still for the picture: back on its spot if it moved, no speed, facing along the given line.</summary>
        private static void Hold(Scene scene, Agent a, Vec3 at, Vec2 face)
        {
            if (a == null || !a.IsActive()) return;
            if ((a.Position.AsVec2 - at.AsVec2).Length > 0.6f) a.TeleportToPosition(at);
            WorldPosition wp = new WorldPosition(scene, at);
            a.SetMaximumSpeedLimit(0.01f, false);
            a.SetScriptedPositionAndDirection(ref wp, face.RotationInRadians, false);
        }

        private IEnumerable<float> HuntingTest()
        {
            string wildlifeWas = BattleSettings.Wildlife ? "1" : "0";
            Pin("wildlife", TurnOn("wildlife"));
            BattleSettings.Override("wildlife_wolves", "1");
            BattleSettings.Override("wildlife_poaching", "1");
            // (No village hunt for the word: run 20261107_153352, "hunters from Talivel" came in and drove the test's deer.)
            Pin("alive_hunters", "0");
            WildlifeLogic w = WildlifeLogic.Instance;
            if (w == null) { Fail("WildlifeLogic MISSING"); yield break; }
            float hourBefore = CampaignTicker.ForcedHour;
            float packScale = WildlifeLogic.PackTimeScale;
            foreach (float s in MountTrace.Dismount(_world.MainAgent, Record)) yield return s;

            // 0. Assets.
            var items = new[] { "deer", "boar", "wolf", "hare" }.Select(sp => (sp, item: AnimalAssets.ItemFor(sp))).ToList();
            bool monsters = new[] { "cwe_dog", "cwe_horse_wild" }.All(m => MBObjectManager.Instance.GetObject<Monster>(m) != null);
            Check(items.Take(3).All(x => x.item != null) && monsters,
                  $"species: {string.Join(", ", items.Select(x => $"{x.sp} -> {x.item?.StringId ?? "none"}"))}; our monsters {(monsters ? "loaded" : "MISSING")}; wild horse {MBObjectManager.Instance.GetObject<ItemObject>("cwe_wild_horse") != null}");

            // "lookpair" (R-127): the look pair only, a village's pig and Sargot's square; no forest (LookPair).
            if (AutoTest.Arguments.Contains("lookpair"))
            {
                foreach (float s in LookPair(w)) yield return s;
                yield break;
            }

            // 1. Streaming in a wild forest at dawn.
            Agent me = _world.MainAgent;
            Vec2 start = me.Position.AsVec2;
            Vec2? forest = FindSpot(start, 8000f, p => WildlifeLogic.TerrainAt(p) == TerrainType.Forest && Reserves.At(p) == null && FortFar(p, 900f) && VillageFar(p, 700f))
                ?? FindSpot(start, 8000f, p => WildlifeLogic.TerrainAt(p) == TerrainType.Forest && FortFar(p, 400f) && VillageFar(p, 600f));   // (a lord's forest will do)
            if (forest == null) { Fail("no forest within 8 km of the start"); yield break; }
            CampaignTicker.ForcedHour = 7f;
            (long Private, long Commit) mem0 = HuntMemory();
            Record($"  memory before the forest: private {mem0.Private} MB, machine commit {mem0.Commit} MB");
            me.TeleportToPosition(Ground(forest.Value));
            int spawned0 = w.Spawned, inView0 = w.SpawnedInView;
            w.ResetCost();
            for (int i = 0; i < 50 && w.Groups.Count(g => g.Members.Count > 0) < 4; i++) yield return 1f;
            yield return 3f;
            me = _world.MainAgent;
            int offMesh = 0;
            foreach (WildlifeLogic.Group g in w.Groups)
            {
                foreach (Agent a in g.Members.Where(a => a.IsActive()))
                {
                    var face = PathFaceRecord.NullFaceRecord;
                    _world.Scene.GetNavMeshFaceIndex(ref face, a.Position + new Vec3(0f, 0f, 0.3f), true);
                    if (face.IsValid() || a.GetCurrentNavigationFaceId() >= 0) continue;
                    offMesh++;
                    Log.Info($"hunting test: {g.Species} off the navmesh at ({a.Position.x:F1},{a.Position.y:F1},{a.Position.z:F2})");
                }
            }
            string kinds = string.Join(", ", w.Groups.Where(g => g.Members.Count > 0).GroupBy(g => g.Species).Select(x => $"{x.Sum(g => g.Members.Count)} {x.Key}"));
            bool wild = w.Groups.Any(g => g.Members.Count > 0 && (g.Species == "deer" || g.Species == "boar" || g.Species == "hare"));
            Check(wild && w.SpawnedInView == inView0 && offMesh == 0 && w.Shown <= WildlifeLogic.Cap,
                  $"a wild forest at ({forest.Value.x:F0},{forest.Value.y:F0}) at dawn: {w.Shown} animals ({kinds}), {w.Flocks} flocks; spawned {w.Spawned - spawned0}, in view {w.SpawnedInView - inView0}, spots skipped in view {w.SkippedInView}, off the navmesh {offMesh}, cap {WildlifeLogic.Cap}");
            Check(w.TickMsMean < 0.5, $"frame cost while filling: {w.TickMsMean:F3} ms mean, {w.TickMsMax:F2} ms worst over {w.CostFrames} frames ({w.Shown} animals)");
            w.ResetCost();
            yield return 10f;
            Record($"  settled: {w.TickMsMean:F3} ms mean, {w.TickMsMax:F2} ms worst over {w.CostFrames} frames with {w.Shown} animals in {w.Groups.Count()} groups; flights so far {w.Flights}");
            (long Private, long Commit) mem1 = HuntMemory();
            Record($"  memory, the forest filled ({w.Shown} animals; the teleport's cells streamed in too): private {mem0.Private} -> {mem1.Private} MB ({mem1.Private - mem0.Private:+0;-0} MB), " +
                   $"machine commit {mem0.Commit} -> {mem1.Commit} MB ({mem1.Commit - mem0.Commit:+0;-0} MB)");

            // "huntshots" (R-127, the asset lane): pictures only. A free camera at eye height beside a deer, a boar and a wolf
            // (whatever mesh the species uses today: ours or the native stand-in), two shots each, then the word ends here.
            if (AutoTest.Arguments.Contains("huntshots"))
            {
                foreach (float s in HuntShots(w)) yield return s;
                yield break;
            }

            // 2. Senses: a still hunter at 70 m goes unnoticed; one running at the herd is heard or seen and they run.
            me = _world.MainAgent;
            Vec2 fwd = me.LookDirection.AsVec2.Normalized();
            Vec2 herdAt = me.Position.AsVec2 + fwd * 70f;
            WildlifeLogic.Group deer = w.SpawnForTest("deer", herdAt, 4);
            w.FlushSpawnsForTest();
            yield return 3f;
            if (deer == null || deer.Members.Count == 0) { Fail("no test deer"); yield break; }
            int flights0 = w.Flights;
            yield return 5f;
            float still = (deer.Centre - _world.MainAgent.Position.AsVec2).Length;
            bool calm = deer.State != WildlifeLogic.State.Flee && deer.State != WildlifeLogic.State.Alert || deer.LastThreat != _world.MainAgent;
            Check(calm, $"a hunter standing still {still:F0} m from {deer.Members.Count} deer: they {deer.State} (flights {w.Flights - flights0}{(deer.LastThreat != null && deer.LastThreat != _world.MainAgent ? $", from {deer.LastThreat.Name}" : "")})");
            me = _world.MainAgent;
            me.Controller = AgentControllerType.AI;
            me.SetMaximumSpeedLimit(5f, false);
            float fledAt = -1f;
            Vec2 c0 = deer.Centre;
            // (R-125, run 20261124_163320: in the valley's dense woods the hunter came no nearer than 47 m in 10 s and the deer never heard him. How he
            // moved, and how wooded it is, so a fail says whether it was his pace (a walker is heard at half the range) or the deer.)
            Vec2 from0 = me.Position.AsVec2, last = from0;
            float moved = 0f, top = 0f, secs = 0f;
            for (int i = 0; i < 40; i++)
            {
                var wp = new WorldPosition(_world.Scene, Ground(deer.Centre));
                me.SetScriptedPosition(ref wp, false);
                yield return 0.25f;
                secs += 0.25f;
                Vec2 now = me.Position.AsVec2;
                moved += (now - last).Length;
                last = now;
                top = Math.Max(top, me.MovementVelocity.Length);
                if (fledAt < 0f && (deer.State == WildlifeLogic.State.Flee || deer.State == WildlifeLogic.State.Alert)) fledAt = (deer.Centre - me.Position.AsVec2).Length;
                if (deer.State == WildlifeLogic.State.Flee) break;
            }
            Record($"  (the approach: the hunter moved {moved:F0} m in {secs:F1} s, {(secs > 0f ? moved / secs : 0f):F1} m/s mean, {top:F1} top; " +
                   $"{(from0 - deer.Centre).Length:F0} m -> {(last - deer.Centre).Length:F0} m from the herd; woods within 100 m: the herd {ValleyWoods.Around(deer.Centre) * 100f:F0} %, " +
                   $"the hunter's start {ValleyWoods.Around(from0) * 100f:F0} %)");
            me.DisableScriptedMovement();
            me.SetMaximumSpeedLimit(-1f, false);
            Vec2 runFrom = me.Position.AsVec2;
            float before = (deer.Centre - runFrom).Length;
            float vSum = 0f, vTop = 0f, limit = 0f;
            int vN = 0;
            for (int i = 0; i < 12; i++)
            {
                yield return 0.5f;
                foreach (Agent a in deer.Members)
                {
                    if (!a.IsActive()) continue;
                    float v = a.GetCurrentVelocity().Length;
                    vSum += v; vN++;
                    vTop = Math.Max(vTop, v);
                    limit = a.GetMaximumSpeedLimit();
                }
            }
            float after = (deer.Centre - runFrom).Length;
            Record($"  the flight: {(vN > 0 ? vSum / vN : 0f):F1} m/s mean, {vTop:F1} top over 6 s (limit {limit:F1}; never slow down {(BattleSettings.WildlifeRunNeverSlow ? "on" : "off")})");
            Check(deer.State == WildlifeLogic.State.Flee && after > before + 20f, $"running at them: they {deer.How} the hunter at {fledAt:F0} m and run ({before:F0} m -> {after:F0} m, {w.Alerts} alerts)");

            // 3. A boar hurt turns on the hunter; the hunter's shot kills it.
            me = _world.MainAgent;
            me.Health = me.HealthLimit;
            WildlifeLogic.Group boars = w.SpawnForTest("boar", me.Position.AsVec2 + fwd * 14f, 2);
            w.FlushSpawnsForTest();
            yield return 2f;
            Agent boar = boars?.Members.FirstOrDefault(a => a.IsActive());
            if (boar == null) { Fail("no test boar"); yield break; }
            int charges0 = w.Charges, bites0 = w.Bites;
            Hit(boar, _world.MainAgent, 5);
            for (int i = 0; i < 24 && w.Bites == bites0; i++) yield return 0.5f;
            me = _world.MainAgent;
            Check(w.Charges > charges0 && me.Health >= WildlifeLogic.PlayerFloor, $"the boar hurt turns on the hunter: {w.Charges - charges0} charge, {w.Bites - bites0} tusk blows ({w.LastBite}); player {me.Health:F0} hp");
            int kills0 = w.Kills;
            foreach (float s in StrikeOver(boar)) yield return s;
            if (boar.IsActive()) Shoot(boar, _world.MainAgent);
            yield return 1f;
            Check(w.Kills > kills0, $"the hunter's shot kills it: {w.LastKill}");

            // 4. Butchered at the body.
            me = _world.MainAgent;
            me.Health = me.HealthLimit;
            Vec3? body = w.NearestCarcass(me.Position, 60f);
            int meat0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat), hides0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides);
            float scoutXp0 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting);
            int butchered0 = w.Butchered;
            if (body != null)
            {
                me.TeleportToPosition(body.Value + new Vec3(0.8f, 0f, 0.3f));
                yield return 1f;
                bool started = w.ButcherNearest(false);
                for (int i = 0; i < 16 && w.Butchered == butchered0; i++) yield return 0.5f;
                int meat1 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Meat), hides1 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides);
                float scoutXp1 = Hero.MainHero.HeroDeveloper.GetSkillXp(DefaultSkills.Scouting);
                bool learns = Hero.MainHero.HeroDeveloper.GetFocusFactor(DefaultSkills.Scouting) > 0f;
                Check(started && w.Butchered > butchered0 && meat1 > meat0 && hides1 > hides0 && (!learns || scoutXp1 > scoutXp0),
                      $"butchered at the body: \"{w.LastButcher}\"; meat {meat0} -> {meat1}, hides {hides0} -> {hides1}, Scouting xp {scoutXp0:F0} -> {scoutXp1:F0}");
            }
            else Fail("no carcass to butcher");

            // 5. Poaching in a lord's forest.
            Vec2? chase = FindReserve(_world.MainAgent.Position.AsVec2);
            if (chase == null) Fail("no lord's forest found");
            else
            {
                CampaignTicker.ForcedHour = 10f;
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(chase.Value));
                yield return 2f;
                me = _world.MainAgent;
                Reserves.Reserve r = Reserves.At(me.Position.AsVec2);
                IFaction realm = r?.Seat.MapFaction;
                float crime0 = realm?.MainHeroCrimeRating ?? 0f;
                fwd = me.LookDirection.AsVec2.Normalized();
                if (w.Keeper != null) w.Keeper.FadeOut(true, true);
                yield return 0.5f;
                Agent keeper = w.SpawnKeeper(r, me, me.Position.AsVec2 + fwd.LeftVec() * 10f);
                yield return 1f;
                WildlifeLogic.Group royalDeer = w.SpawnForTest("deer", _world.MainAgent.Position.AsVec2 + fwd * 8f, 2);
                w.FlushSpawnsForTest();
                yield return 0.1f;
                Agent stag = royalDeer?.Members.FirstOrDefault(a => a.IsActive());
                int seen0 = w.PoachingSeen;
                if (stag != null && keeper != null) Shoot(stag, _world.MainAgent);
                yield return 1.5f;
                LawLogic law = LawLogic.Instance;
                float crime1 = realm?.MainHeroCrimeRating ?? 0f;
                Check(r != null && keeper != null && w.PoachingSeen > seen0 && crime1 > crime0 && (law == null || law.ArrestGuard == keeper),
                      $"in {r?.Name}: the gamekeeper {(keeper != null ? keeper.Name.ToString() : "MISSING")} sees the deer shot: \"{w.LastPoaching}\"; crime {crime0:F0} -> {crime1:F0}; arrest by {law?.ArrestGuard?.Name?.ToString() ?? "nobody"}");
                // (The keeper leaves before he reaches the player: the arrest is dropped, as for a guard who goes.)
                if (keeper != null && keeper.IsActive()) keeper.FadeOut(true, true);
                yield return 2f;
                // (The stag's meat taken first: it was seen already, no second crime.)
                Vec3? stagBody = w.NearestCarcass(_world.MainAgent.Position, 40f);
                if (stagBody != null) { _world.MainAgent.TeleportToPosition(stagBody.Value + new Vec3(0.8f, 0f, 0.3f)); yield return 0.5f; w.ButcherNearest(true); }
                // Unseen: another deer a little way off, nobody about.
                me = _world.MainAgent;
                me.TeleportToPosition(Ground(me.Position.AsVec2 + fwd.RightVec() * 15f));
                yield return 0.5f;
                me = _world.MainAgent;
                WildlifeLogic.Group quiet = w.SpawnForTest("deer", me.Position.AsVec2 + fwd * 8f, 1);
                w.FlushSpawnsForTest();
                yield return 0.1f;
                Agent hind = quiet?.Members.FirstOrDefault(a => a.IsActive());
                int unseen0 = w.PoachedUnseen, seenBefore = w.PoachingSeen;
                if (hind != null) Shoot(hind, _world.MainAgent);
                yield return 1f;
                Vec3? hindBody = w.NearestCarcass(_world.MainAgent.Position, 40f);
                if (hindBody != null) { _world.MainAgent.TeleportToPosition(hindBody.Value + new Vec3(0.8f, 0f, 0.3f)); yield return 0.5f; w.ButcherNearest(true); }
                Check(w.PoachedUnseen > unseen0 && w.PoachingSeen == seenBefore, $"a deer poached with nobody about: \"{w.LastPoaching}\" (crime with {realm?.Name} still {realm?.MainHeroCrimeRating:F0})");
            }

            // 6. Wolves at night.
            CampaignTicker.ForcedHour = 23f;
            WildlifeLogic.PackTimeScale = 0.25f;
            me = _world.MainAgent;
            me.Health = me.HealthLimit;
            Vec2 camp = me.Position.AsVec2;
            w.AddFireForTest(camp);
            int held0 = w.PacksHeldOff, bitesFire = w.Bites;
            WildlifeLogic.Group pack = w.SpawnPack(me, camp, true);
            w.FlushSpawnsForTest();
            for (int i = 0; i < 120 && pack != null && pack.State != WildlifeLogic.State.Retreat; i++)
            {
                yield return 0.5f;
                // (Run 20261124_163320: this pack never came within the 85 m that starts its circling, in the valley's woods. Every 15 s: its state and
                // how far each wolf is, and how wooded it is, so a fail says whether they could not move or would not come.)
                if (i % 30 == 29 && pack != null && _world.MainAgent != null)
                {
                    Vec2 at = _world.MainAgent.Position.AsVec2;
                    Record($"  ({(i + 1) / 2} s by the fire: the pack {pack.State}, scares {pack.Scares}, its middle {(pack.Centre - at).Length:F0} m off, woods there " +
                           $"{ValleyWoods.Around(pack.Centre) * 100f:F0} %; wolves at " +
                           string.Join(", ", pack.Members.Where(a => a.IsActive()).Select(a => $"{(a.Position.AsVec2 - at).Length:F0} m ({a.MovementVelocity.Length:F1} m/s)")) + ")");
                }
            }
            Check(pack != null && w.PacksHeldOff > held0 && w.Bites == bitesFire && w.ClosestToFire > 30f,
                  $"a pack of {pack?.Size} by a fire: \"{w.LastPack}\"; bites {w.Bites - bitesFire}, closest to the fire {w.ClosestToFire:F0} m");
            if (pack != null) foreach (Agent a in pack.Members.Where(a => a.IsActive()).ToList()) a.FadeOut(true, true);
            yield return 1f;
            w.ClearFiresForTest();
            me = _world.MainAgent;
            me.Health = me.HealthLimit;
            int attacks0 = w.PackAttacks, bites1 = w.Bites, unreached0 = w.PackSpotsUnreached;
            pack = w.SpawnPack(me, me.Position.AsVec2, true);
            w.FlushSpawnsForTest();
            for (int i = 0; i < 180 && w.Bites == bites1; i++)
            {
                yield return 0.5f;
                // (Run 20261108_140846: no bite in 60 s and nothing said why. Where the pack stands, every 15 s while it has not bitten.)
                if (i % 30 == 29 && pack != null && _world.MainAgent != null)
                {
                    Vec2 at = _world.MainAgent.Position.AsVec2;
                    Record($"  ({(i + 1) / 2} s: the pack {pack.State}, scares {pack.Scares}, its middle {(pack.Centre - at).Length:F0} m off; wolves at " +
                           string.Join(", ", pack.Members.Where(a => a.IsActive()).Select(a => $"{(a.Position.AsVec2 - at).Length:F0}")) + " m)");
                }
            }
            Record($"  (spawn spots with no walk to the player refused: {w.PackSpotsUnreached - unreached0}; wolves that stood still 10 s: {w.WolvesStill}; orders off the navmesh: {w.ScriptOffMesh}; wildlife_packs_come {(BattleSettings.WildlifePacksCome ? 1 : 0)})");
            me = _world.MainAgent;
            Check(w.PackAttacks > attacks0 && w.Bites > bites1 && me.Health >= WildlifeLogic.PlayerFloor, $"no fire: the wolves go in: {w.Bites - bites1} bites ({w.LastBite}); player {me.Health:F0} hp");
            List<Agent> wolves = pack?.Members.Where(a => a.IsActive()).Take(2).ToList() ?? new List<Agent>();
            foreach (Agent wolf in wolves)
            {
                foreach (float s in StrikeOver(wolf)) yield return s;
                if (wolf.IsActive()) Shoot(wolf, _world.MainAgent);
            }
            yield return 2f;
            Check(pack != null && pack.State == WildlifeLogic.State.Retreat, $"two wolves shot: the pack {pack?.State} ({pack?.Members.Count} left)");
            int hidesW0 = MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides);
            Vec3? pelt = w.NearestCarcass(_world.MainAgent.Position, 80f);
            if (pelt != null) { _world.MainAgent.TeleportToPosition(pelt.Value + new Vec3(0.8f, 0f, 0.3f)); yield return 0.5f; w.ButcherNearest(true); }
            Check(MobileParty.MainParty.ItemRoster.GetItemNumber(DefaultItems.Hides) > hidesW0, $"a wolf skinned: \"{w.LastButcher}\"");
            _world.MainAgent.Health = _world.MainAgent.HealthLimit;

            // 7. Off.
            WildlifeLogic.PackTimeScale = packScale;
            CampaignTicker.ForcedHour = hourBefore;
            BattleSettings.Override("wildlife", "0");
            yield return 2f;
            Check(w.Shown == 0 && w.Keeper == null && WorldRunning(), $"switched off: {w.Shown} animals left; world running");
            (long Private, long Commit) mem2 = HuntMemory();
            Record($"  memory at the end of the word, wildlife off: private {mem2.Private} MB ({mem2.Private - mem0.Private:+0;-0} MB on the start), machine commit {mem2.Commit} MB ({mem2.Commit - mem0.Commit:+0;-0} MB)");
            BattleSettings.Override("wildlife", wildlifeWas);   // back as it was
            GoHome();
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct HuntPerfInfo
        {
            public uint cb;
            public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
            public uint HandleCount, ProcessCount, ThreadCount;
        }

        [System.Runtime.InteropServices.DllImport("psapi.dll", EntryPoint = "GetPerformanceInfo")]
        private static extern bool HuntGetPerformanceInfo(ref HuntPerfInfo info, uint cb);

        /// <summary>The game's private bytes (its own commit) and the machine's commit total, MB (-1 if unread): the hunting
        /// word's memory lines (a test word, read three times; never on a play path).</summary>
        private static (long Private, long Commit) HuntMemory()
        {
            long priv;
            using (var p = System.Diagnostics.Process.GetCurrentProcess()) priv = p.PrivateMemorySize64 >> 20;
            long commit = -1;
            try
            {
                var info = new HuntPerfInfo { cb = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(HuntPerfInfo)) };
                if (HuntGetPerformanceInfo(ref info, info.cb)) commit = (long)((ulong)info.CommitTotal * (ulong)info.PageSize >> 20);
            }
            catch (Exception) { }
            return (priv, commit);
        }

        private static bool FortFar(Vec2 p, float d)
        {
            Reserves.Nearest(Reserves.Forts, p, out float dist);
            return dist > d;
        }

        private static bool VillageFar(Vec2 p, float d)
        {
            Reserves.Nearest(Reserves.Villages, p, out float dist);
            return dist > d;
        }

        /// <summary>The nearest point (on a 150 m spiral grid, on the navmesh) that passes a test.</summary>
        private Vec2? FindSpot(Vec2 from, float radius, Func<Vec2, bool> ok)
        {
            for (float r = 0f; r <= radius; r += 150f)
            {
                int n = r == 0f ? 1 : (int)(2 * Math.PI * r / 150f);
                for (int k = 0; k < n; k++)
                {
                    float a = k * 2f * (float)Math.PI / n;
                    Vec2 p = from + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    if (!ok(p)) continue;
                    var face = PathFaceRecord.NullFaceRecord;
                    _world.Scene.GetNavMeshFaceIndex(ref face, new Vec3(p.x, p.y, _world.Scene.GetTerrainHeight(p, true) + 0.3f), true);
                    if (face.IsValid()) return p;
                }
            }
            return null;
        }

        /// <summary>A spot in a lord's forest (or the king's), nearest the start's seats first.</summary>
        private Vec2? FindReserve(Vec2 from)
        {
            foreach (Reserves.Place seat in Reserves.Forts.OrderBy(f => (f.At - from).LengthSquared).Take(12))
            {
                Vec2? p = FindSpot(seat.At, Reserves.ChaseRadius - 50f, q => (q - seat.At).Length > 500f && Reserves.At(q) != null);
                if (p != null) return p;
            }
            return null;
        }

        /// <summary>A light blow from the hunter (a hurt, not a kill).</summary>
        private static void Hit(Agent victim, Agent from, int damage)
        {
            var blow = new Blow(from.Index);
            blow.DamageType = DamageTypes.Cut;
            blow.BoneIndex = victim.Monster.HeadLookDirectionBoneIndex;
            blow.VictimBodyPart = BoneBodyPartType.Chest;
            blow.BaseMagnitude = damage;
            blow.GlobalPosition = victim.Position + new Vec3(0f, 0f, 0.5f);
            blow.DamagedPercentage = 1f;
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            Vec3 dir = (victim.Position - from.Position).NormalizedCopy();
            blow.SwingDirection = dir;
            blow.Direction = dir;
            blow.InflictedDamage = damage;
            blow.DamageCalculated = true;
            AttackCollisionData col = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(false, false, false, true, false, false, false, false, false, false, false, false,
                CombatCollisionResult.StrikeAgent, -1, 0, 1, blow.BoneIndex, BoneBodyPartType.Chest, from.Monster.MainHandItemBoneIndex, Agent.UsageDirection.AttackLeft, -1,   // (an animal has no hand bone: the striker's)
                CombatHitResultFlags.NormalHit, 0.5f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, Vec3.Up, blow.Direction, blow.GlobalPosition, Vec3.Zero, Vec3.Zero, victim.Velocity, Vec3.Up);
            victim.RegisterBlow(blow, in col);
        }

        /// <summary>Waits out a beast's strike (WildlifeLogic.Bite plays act_horse_strike_front, native's horse kick) before the
        /// test kills it, so the kill is not a mid-strike one (play:strikekill has those).</summary>
        private static IEnumerable<float> StrikeOver(Agent beast)
        {
            for (int i = 0; i < 30 && beast != null && beast.IsActive() && Striking(beast); i++) yield return 0.1f;
        }

        private static bool Striking(Agent a)
        {
            try { return StrikeDeathGuard.Striking(a, out _, out _); }
            catch (Exception) { return false; }
        }

        /// <summary>The hunter's killing shot, made as Hunters.Shot makes the village hunters' (a pierce blow worth the beast's
        /// health, a melee weapon record: Agent.Die). Never a missile blow without a missile: runs 20261107_153352 and
        /// 20261107_171202 crashed in native's blow handler (Native+0x5EEBDC) the moment the old Shoot killed a boar with an
        /// arrow's missile blow naming missile index -1 (no missile flew), which native looks up in the missile pool.</summary>
        private static void Shoot(Agent victim, Agent from)
        {
            var blow = new Blow(from.Index);
            blow.DamageType = DamageTypes.Pierce;
            blow.BoneIndex = victim.Monster.HeadLookDirectionBoneIndex;
            blow.VictimBodyPart = BoneBodyPartType.Chest;
            blow.BaseMagnitude = 500f;
            blow.GlobalPosition = victim.Position + new Vec3(0f, 0f, 0.6f);
            Vec3 dir = (victim.Position - from.Position).NormalizedCopy();
            blow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
            blow.SwingDirection = dir;
            blow.Direction = dir;
            blow.InflictedDamage = 500;
            blow.DamageCalculated = true;
            victim.Die(blow);
        }
    }
}
