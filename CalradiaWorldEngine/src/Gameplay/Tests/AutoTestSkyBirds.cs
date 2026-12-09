using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Weather;
using CalradiaWorldEngine.Gameplay.Wildlife;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    public partial class AutoTestPlay
    {
        /// <summary>"skybirds" (R-127, tools/design/VALLEY_BIRDS.md): the birds in the valley sky, in pictures and a cost.
        /// sky_birds on for the word, the world clock at noon (CampaignTicker.ForcedHour 12: the sky and Darkness follow
        /// it; the HUD shows the campaign's own calendar time). The player is put on open plain in the fields outside
        /// Sargot's gate, looking out. A rook flock is placed 90 m ahead and the buzzard's circle 110 m ahead; SkyBirds.Hold
        /// keeps them while the shots are taken. Shots (as the pair shots): a free camera at the eye, the player put on the
        /// ground 6 m behind it facing the same way, the camera set again just before each picture. sky_rooks (aimed),
        /// sky_rooks_wide, sky_buzzard (zoomed, twice 3 s apart: glide and flap), sky_buzzard_wide. Each shot's step FAILS
        /// unless its bird is inside the view and no ray from the eye to it hits terrain or an entity; the wide buzzard shot
        /// also FAILS when the bird spans under <see cref="BuzzardMinDeg"/> from the eye (vc7's 100 m buzzard was a few
        /// pixels). Then the tick's cost over 30 s with the birds managed again (the check: under 0.2 ms mean), all cleared
        /// and the settings put back. (Swallows: cut 11-25, VALLEY_BIRDS.md.)</summary>
        private IEnumerable<float> SkyBirdsTest()
        {
            Mission mission = Mission.Current;
            Scene scene = mission.Scene;
            SkyBirds sky = SkyBirds.Instance;
            if (sky == null) { Fail("SkyBirds MISSING"); yield break; }
            string was = BattleSettings.SkyBirds ? "1" : "0";
            BattleSettings.Override("sky_birds", "1");
            float hour0 = CampaignTicker.ForcedHour;
            CampaignTicker.ForcedHour = 12f;
            string dir = System.IO.Path.Combine(WorldData.Root, "screens");
            System.IO.Directory.CreateDirectory(dir);

            // The native parts.
            foreach (string clip in new[] { "anim_bird_cycle", "anim_bird_crowded_flying", "anim_bird_crowded_flying_reversed", "anim_bird_flying", "anim_bird_idle" })
                Record($"  skybirds: clip {clip}: index {MBAnimation.GetAnimationIndexWithName(clip)}, {MBAnimation.GetAnimationDuration(clip):F2} s");
            foreach (string mesh in new[] { "crow_mesh", "hawk_mesh", "seagull" })
                Record($"  skybirds: mesh {mesh}: {(MetaMesh.GetCopy(mesh, false, true) != null ? "found" : "MISSING")}");

            // The fields outside Sargot's gate.
            Settlement town = Settlement.Find("town_V1");
            Vec2 gate = town != null ? Alive.JobsBehavior.GateIn(town) : Vec2.Invalid;
            Agent me = _world.MainAgent;
            if (!gate.IsValid || me == null) { Fail("no Sargot gate or no player"); yield break; }
            NativeSettlementLoader loader = mission.GetMissionBehavior<NativeSettlementLoader>();
            Vec2 centre = loader != null && loader.Centre("town_V1").IsValid ? loader.Centre("town_V1") : LivingWorld.MapToScene(town.Position.ToVec2());
            Vec2 outward = (gate - centre).Normalized();
            me.TeleportToPosition(new Vec3(gate.x, gate.y, scene.GetTerrainHeight(gate, true) + 0.2f));
            yield return 10f;
            Vec2 stand = Vec2.Invalid, look = outward;
            foreach (float back in new[] { 80f, 120f, 170f, 230f })
            {
                foreach (float deg in new[] { 0f, 35f, -35f, 70f, -70f })
                {
                    float r = deg * (float)Math.PI / 180f;
                    Vec2 o = new Vec2(outward.x * (float)Math.Cos(r) - outward.y * (float)Math.Sin(r), outward.x * (float)Math.Sin(r) + outward.y * (float)Math.Cos(r));
                    Vec2 p = gate + o * back;
                    if (WildlifeLogic.TerrainAt(p) != TerrainType.Plain || Naval.WorldWater.DepthAt(scene, p) > 0f) continue;
                    stand = p; look = o;
                    break;
                }
                if (stand.IsValid) break;
            }
            if (!stand.IsValid) { stand = gate + outward * 120f; Record("  skybirds: no plain 80-230 m out of Sargot's gate; standing 120 m out anyway"); }
            me = _world.MainAgent;
            me.TeleportToPosition(new Vec3(stand.x, stand.y, scene.GetTerrainHeight(stand, true) + 0.2f));
            me.LookDirection = new Vec3(look.x, look.y, 0f);
            Record($"  skybirds: standing at ({stand.x:F0},{stand.y:F0}), {(stand - gate).Length:F0} m out of Sargot's gate, looking ({look.x:F2},{look.y:F2})");
            yield return 8f;

            // The birds in front of the camera, held: Manage places and drops nothing while the shots are taken (run
            // 20261125_021713: birds placed for the shots were dropped by Manage 2 s later, so the tick counted 0).
            sky.Hold = true;
            sky.ClearAll();
            Vec2 rooksAt = stand + look * 90f, buzzAt = stand + look * 110f;
            sky.PlaceFlock(scene, rooksAt);
            sky.PlaceBuzzard(scene, buzzAt);
            Record($"  skybirds: placed {sky.Rooks} rooks at ({rooksAt.x:F0},{rooksAt.y:F0}), the buzzard {(sky.HasBuzzard ? "up" : "MISSING")} over ({buzzAt.x:F0},{buzzAt.y:F0}); " +
                   $"hour {CampaignTicker.Hour:F1}, dark {Darkness.IsDark}");
            sky.ResetCost();
            yield return 3f;

            float ground = scene.GetTerrainHeight(stand, true);
            Vec3 eye = new Vec3(stand.x, stand.y, ground + 1.8f);
            IReadOnlyList<GameEntity> rooks = sky.FlockBirds(0);
            Camera cam = null;

            Vec3 rookAim = new Vec3(rooksAt.x, rooksAt.y, scene.GetTerrainHeight(rooksAt, true) + 22f);
            cam = BirdCamera(mission, cam, eye, rookAim, 50f);
            if (cam == null) { Fail("no MissionScreen"); yield break; }
            yield return 1.5f;
            cam = BirdCamera(mission, cam, eye, rookAim, 50f);
            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, "sky_rooks.png"));
            int seen = Seen(scene, eye, rookAim, 50f, rooks);
            Check(seen >= 3, $"sky_rooks.png: {seen} of {rooks.Count} rooks in view and unblocked from eye ({eye.x:F0},{eye.y:F0},{eye.z:F0}), " +
                             $"player 6 m behind; hour {CampaignTicker.Hour:F1}, dark {Darkness.IsDark}");
            yield return 1f;

            Vec3 wideAim = new Vec3(stand.x + look.x * 200f, stand.y + look.y * 200f, ground + 25f);
            cam = BirdCamera(mission, cam, eye, wideAim, 70f);
            yield return 1.5f;
            cam = BirdCamera(mission, cam, eye, wideAim, 70f);
            Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, "sky_rooks_wide.png"));
            seen = Seen(scene, eye, wideAim, 70f, rooks);
            Check(seen >= 3, $"sky_rooks_wide.png: {seen} of {rooks.Count} rooks in view and unblocked");
            yield return 1f;

            for (int i = 0; i < 2; i++)
            {
                GameEntity bz = sky.BuzzardEntity;
                if (bz == null) { Check(false, "sky_buzzard: no buzzard to shoot"); break; }
                cam = BirdCamera(mission, cam, eye, bz.GetGlobalFrame().origin, 12f);
                yield return 0.3f;
                Vec3 b = bz.GetGlobalFrame().origin;   // it circles: aimed again where it is now, just before the picture
                cam = BirdCamera(mission, cam, eye, b, 12f);
                string name = $"sky_buzzard{(i == 0 ? "" : "_2")}.png";
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, name));
                Check(Seen(scene, eye, b, 12f, new[] { bz }) == 1,
                      $"{name}: the buzzard at ({b.x:F0},{b.y:F0},{b.z:F0}), {(b - eye).Length:F0} m off, {b.z - ground:F0} m up, in view and unblocked");
                yield return 3f;
            }
            if (sky.BuzzardEntity != null)
            {
                GameEntity bz = sky.BuzzardEntity;
                // The wide shot on the near half of its circle (a ~45 s turn: up to 25 s's wait), where a player under it
                // sees it; the far half is the same bird farther off.
                float waited = 0f;
                while (waited < 25f && (bz.GetGlobalFrame().origin.AsVec2 - eye.AsVec2).Length > (buzzAt - eye.AsVec2).Length)
                {
                    yield return 0.5f;
                    waited += 0.5f;
                }
                Vec3 b = bz.GetGlobalFrame().origin;
                Vec3 below = new Vec3(b.x, b.y, b.z - 25f);
                cam = BirdCamera(mission, cam, eye, below, 60f);
                yield return 1f;
                b = bz.GetGlobalFrame().origin;
                below = new Vec3(b.x, b.y, b.z - 25f);
                cam = BirdCamera(mission, cam, eye, below, 60f);
                Utilities.TakeScreenshotAsPng(System.IO.Path.Combine(dir, "sky_buzzard_wide.png"));
                Check(Seen(scene, eye, below, 60f, new[] { bz }) == 1, "sky_buzzard_wide.png: the buzzard in view and unblocked");
                // Does it read from the ground: its wingspan's angle from the eye (hawk_mesh spans ~1.1 m: vc7's close
                // shot, 166 m off).
                float dist = (b - eye).Length;
                float deg = (float)(2.0 * Math.Atan(BuzzardSpan * 0.5 / Math.Max(dist, 1f)) * 180.0 / Math.PI);
                Check(deg >= BuzzardMinDeg, $"sky_buzzard_wide.png: the buzzard spans {deg:F2} deg from the eye ({dist:F0} m off, " +
                                            $"{b.z - ground:F0} m up, after {waited:F1} s for the near half; at least {BuzzardMinDeg:F2} deg reads as a bird)");
                yield return 1f;
            }

            // The cost with all of them flying and managed again (Hold off).
            sky.Hold = false;
            sky.ResetCost();
            yield return 30f;
            Check(sky.TickMsMean < 0.2, $"sky birds' tick with {sky.Rooks} rooks, {(sky.HasBuzzard ? 1 : 0)} buzzard: " +
                                        $"{sky.TickMsMean:F3} ms mean, {sky.TickMsMax:F2} ms worst over {sky.CostFrames} frames");

            sky.ClearAll();
            AutoTestPair.ReleasePairCamera(mission, cam);
            CampaignTicker.ForcedHour = hour0;
            BattleSettings.Override("sky_birds", was);
        }

        /// <summary>hawk_mesh's wingspan, measured in vc7's sky_buzzard.png (about 50 px at 12 deg vertical fov, 166 m off).</summary>
        private const float BuzzardSpan = 1.1f;
        /// <summary>The least angle a buzzard's span may take from the eye in the wide shot: 0.4 deg, ~11 px of 1600 at
        /// 60 deg (a real buzzard 150 m off spans ~0.46 deg; vc7's rooks, specks that read, ~0.57). vc7's buzzard, 166 m
        /// off and 101 m up, spanned ~0.38 deg.</summary>
        private const float BuzzardMinDeg = 0.4f;

        /// <summary>A free camera at eye, looking at target with a vertical fov (degrees), put on the mission screen, and
        /// the player on the ground 6 m behind the eye facing the same way (as AutoTestPair: under the eye the camera sits
        /// inside the player; run 20261125_021713 filmed the cloak). Call it again just before each picture: a state change
        /// may put the screen's own camera back.</summary>
        private static Camera BirdCamera(Mission mission, Camera cam, Vec3 eye, Vec3 target, float fovDeg)
        {
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen;
            if (screen == null) foreach (MissionBehavior b in mission.MissionBehaviors)
                    if (b is TaleWorlds.MountAndBlade.View.MissionViews.MissionView v && v.MissionScreen != null) { screen = v.MissionScreen; break; }
            if (screen == null) return null;
            Vec3 d = target - eye;
            Vec2 fwd = d.AsVec2.Length > 0.01f ? d.AsVec2.Normalized() : new Vec2(0f, 1f);
            Agent me = mission.MainAgent;
            if (me != null && me.IsActive())
            {
                Vec2 at = eye.AsVec2 - fwd * 6f;
                Vec3 to = new Vec3(at.x, at.y, mission.Scene.GetTerrainHeight(at, true) + 0.2f);
                if ((me.Position - to).Length > 0.5f) me.TeleportToPosition(to);
                me.LookDirection = new Vec3(fwd.x, fwd.y, 0f);
            }
            if (cam == null) cam = Camera.CreateCamera();
            cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(eye, (float)Math.Atan2(d.z, d.AsVec2.Length), -(float)Math.Atan2(d.x, d.y));
            cam.SetFovVertical(fovDeg * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = cam;
            return cam;
        }

        /// <summary>How many of the birds are in the picture: inside 0.9 of the vertical half-fov round the aim (the frame's
        /// narrow side), and no ray from the eye to the bird hits terrain or an entity first (the birds have no bodies).</summary>
        private static int Seen(Scene scene, Vec3 eye, Vec3 aim, float fovDeg, IEnumerable<GameEntity> birds)
        {
            Vec3 fwd = (aim - eye).NormalizedCopy();
            float cosHalf = (float)Math.Cos(0.9f * 0.5f * fovDeg * Math.PI / 180f);
            int n = 0;
            foreach (GameEntity bird in birds)
            {
                if (bird == null) continue;
                Vec3 p = bird.GetGlobalFrame().origin;
                Vec3 v = p - eye;
                float len = v.Length;
                if (len < 0.5f || Vec3.DotProduct(v * (1f / len), fwd) < cosHalf) continue;
                bool hit = scene.RayCastForClosestEntityOrTerrain(eye, p, out float dist, 0.01f, BodyFlags.None);
                if (hit && dist < len - 1.5f) continue;
                n++;
            }
            return n;
        }
    }
}
