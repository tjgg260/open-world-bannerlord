using System;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.World;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// "marginlook:&lt;settlement id&gt;" (the living test, with stream_margin_standin_m set; light-4, R-121, 2026-11-24): does the
    /// margin swap pop? A free camera (as ApproachShots and the pairs) stands on the ground 2 m up, facing the settlement from
    /// StreamMarginRules.Eye's distance on the highest of 24 bearings (the clearest view over woods), and photographs the same
    /// view before and after the swap; the player stands 3 m behind the camera (out of the frame). Run with realpace (the hour holds):
    /// <list type="number">
    /// <item>the player stands 2,400 m out on that bearing (inside the load radius) until the settlement is whole, +10 s;</item>
    /// <item>the player moves to the eye, inside the margin (pieces stay): after 10 s, marginlook_&lt;id&gt;_a_pieces and
    /// _a_pieces_zoom (fov 60 and 12 degrees);</item>
    /// <item>the camera (the streaming anchor) and the player step 40 m further out, past the margin, still facing it: no
    /// swap for 8 s (never in view; logged PASS / FAIL);</item>
    /// <item>the camera looks away: the swap (the loader's own rule, not forced), logged PASS within 30 s; the camera turns
    /// back and 3 s later takes _b_standin and _b_standin_zoom (the view 1.5 % smaller at 2.6 km).</item>
    /// </list>
    /// The run ends after the second pair (or 60 s with no swap: logged as such). Unforced in the sense that matters: the swap
    /// is the loader's rule acting on the player's distance; the test only chooses where the player stands.
    /// </summary>
    public class MarginLook : MissionBehavior
    {
        public static bool Running { get; private set; }
        private readonly string _id;
        private int _step;
        private float _t, _wait;
        private Vec2 _centre, _dir, _eye;
        private float _eyeZ, _camOut;
        private bool _away;   // step 7: the camera looks away from the settlement   // _camOut: metres the camera (the streaming anchor) stands beyond the eye
        private int _hides;
        private Camera _cam;

        public MarginLook()
        {
            Running = true;
            _id = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("marginlook:"))?.Substring(11);
            if (string.IsNullOrEmpty(_id)) Running = false;
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (!Running) return;
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive() || _t < 20f) return;
            float m = BattleSettings.StreamMarginStandinM;
            switch (_step)
            {
                case 0:
                {
                    var st = NativeSettlementLoader.State(_id);
                    if (st == null) { Done($"no settlement {_id}"); return; }
                    if (m <= 0f) { Done("stream_margin_standin_m is 0: nothing to see"); return; }
                    _centre = st.Value.Centre;
                    float townZ = Mission.Scene.GetTerrainHeight(_centre, true);
                    float eyeD = StreamMarginRules.EyeDistance(2500f, m);
                    // D066: only bearings whose eye and its 40 m step-out stand on the built terrain (run 20261125_003143's
                    // eye was 320 m past rm89vc6's edge and photographed the sea under the camera)
                    Mission.Scene.GetTerrainData(out Vec2i nodes, out float nodeSize, out int _, out int _);
                    float extX = nodes.X * nodeSize, extY = nodes.Y * nodeSize;
                    var lift = new float[24];
                    var inside = new bool[24];
                    for (int i = 0; i < lift.Length; i++)
                    {
                        Vec2 d = Bearing(i * 15f);
                        Vec2 e = _centre + d * eyeD, o = _centre + d * (eyeD + 43f);
                        lift[i] = Mission.Scene.GetTerrainHeight(e, true) - townZ;
                        inside[i] = StreamMarginRules.OnTerrain(e.x, e.y, extX, extY, 100f) && StreamMarginRules.OnTerrain(o.x, o.y, extX, extY, 100f);
                    }
                    int best = StreamMarginRules.BestBearing(lift, inside);
                    if (best < 0) { Done($"FAIL -- no bearing's eye {eyeD:F0} m out stands on the built terrain ({extX:F0} x {extY:F0} m)"); return; }
                    _dir = Bearing(best * 15f);
                    _eye = _centre + _dir * eyeD;
                    _eyeZ = Math.Max(Mission.Scene.GetTerrainHeight(_eye, true), Mission.Scene.GetTerrainHeight(_eye + _dir * 40f, true)) + 2f;
                    Log.Info($"autotest: marginlook {_id}: eye {eyeD:F0} m out on bearing {best * 15} deg from its centre ({_eye.x:F0},{_eye.y:F0}), " +
                             $"{lift[best]:F0} m above the town's ground (the highest of the bearings on the {extX:F0} x {extY:F0} m terrain); stream_margin_standin_m {m:F0}");
                    Stand(me, _centre + _dir * 2400f);
                    _step = 1;
                    _wait = 0f;
                    return;
                }
                case 1:   // inside the load radius until it is whole, +10 s
                {
                    Stand(me, _centre + _dir * 2400f);
                    var st = NativeSettlementLoader.State(_id);
                    if (st == null || !st.Value.Complete) { _wait = 0f; if (_t > 400f) Done($"{_id} never came in"); return; }
                    if ((_wait += dt) < 10f) return;
                    _step = 2; _wait = 0f;
                    return;
                }
                case 2:   // at the eye, inside the margin: the pieces
                    _camOut = 0f;
                    Stand(me, _eye);
                    Aim(60f);
                    if ((_wait += dt) < 10f) return;
                    Shot("a_pieces", 60f);
                    _step = 3; _wait = 0f;
                    return;
                case 3:
                    Stand(me, _eye);
                    Aim(12f);
                    if ((_wait += dt) < 3f) return;
                    Shot("a_pieces_zoom", 12f);
                    _hides = NativeSettlementLoader.MarginHides;
                    _step = 4; _wait = 0f;
                    return;
                case 4:   // 40 m further out, past the margin: the loader swaps it (the camera is the streaming anchor,
                          // FrameGovernor.Anchor: run 20261124_170731 moved only the player and the swap waited for the camera)
                    // Facing it, past the margin: it must NOT swap (StreamMarginRules: never in view); 8 s.
                    _camOut = 40f;
                    Stand(me, _eye + _dir * 40f);
                    Aim(60f);
                    _wait += dt;
                    if (NativeSettlementLoader.MarginHides > _hides && NativeSettlementLoader.MarginLast == _id)
                    {
                        Log.Info($"autotest:   marginlook {_id}: FAIL -- swapped in view, {_wait:F1} s after stepping out");
                        _step = 5; _wait = 0f; return;
                    }
                    if (_wait < 8f) return;
                    Log.Info($"autotest:   marginlook {_id}: held in view past the margin for 8 s (no swap): PASS; the camera turns away");
                    _step = 7; _wait = 0f;
                    return;
                case 7:   // looking away: now it swaps
                    Stand(me, _eye + _dir * 40f);
                    _away = true;
                    Aim(60f);
                    _wait += dt;
                    if (NativeSettlementLoader.MarginHides > _hides && NativeSettlementLoader.MarginLast == _id)
                    {
                        Log.Info($"autotest:   marginlook {_id}: swapped {_wait:F1} s after the camera looked away: PASS");
                        _away = false; _step = 5; _wait = 0f; return;
                    }
                    if (_wait > 30f) Done($"{_id} did not swap within 30 s of the camera looking away, at {(_eye + _dir * 40f - _centre).Length:F0} m");
                    return;
                case 5:
                    Stand(me, _eye + _dir * 40f);
                    Aim(60f);
                    if ((_wait += dt) < 3f) return;
                    Shot("b_standin", 60f);
                    _step = 6; _wait = 0f;
                    return;
                case 6:
                    Stand(me, _eye + _dir * 40f);
                    Aim(12f);
                    if ((_wait += dt) < 3f) return;
                    Shot("b_standin_zoom", 12f);
                    Done("both pairs taken");
                    return;
            }
        }

        private static Vec2 Bearing(float deg)
        {
            float r = deg * (float)Math.PI / 180f;
            return new Vec2((float)Math.Sin(r), (float)Math.Cos(r));   // compass, clockwise from +Y
        }

        private void Stand(Agent me, Vec2 at)
        {
            float g = Mission.Scene.GetTerrainHeight(at, true);
            // (3 m behind the camera, away from the town: at the camera itself the rider filled the frame, run 20261124_170731)
            at = at + _dir * 3f;
            g = Mission.Scene.GetTerrainHeight(at, true);
            if ((me.Position.AsVec2 - at).Length > 1f) me.TeleportToPosition(new Vec3(at.x, at.y, g + 0.2f));
            me.LookDirection = new Vec3(-_dir.x, -_dir.y, 0f);
        }

        private void Aim(float fov)
        {
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? Mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) return;
            if (_cam == null) _cam = Camera.CreateCamera();
            Vec2 look = _away ? _dir : new Vec2(-_dir.x, -_dir.y);
            float bearing = (float)Math.Atan2(look.x, look.y);
            float townZ = Mission.Scene.GetTerrainHeight(_centre, true) + 15f;   // aim at the town's walls, not its ground
            float pitch = (float)Math.Atan2(townZ - _eyeZ, (_centre - _eye).Length);
            Vec2 c = _eye + _dir * _camOut;
            _cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(new Vec3(c.x, c.y, _eyeZ), pitch, -bearing);
            _cam.SetFovVertical(fov * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = _cam;
        }

        private void Shot(string what, float fov)
        {
            Aim(fov);
            string name = $"marginlook_{_id}_{what}";
            try
            {
                string dir = Path.Combine(WorldData.Root, "screens");
                Directory.CreateDirectory(dir);
                Utilities.TakeScreenshotAsPng(Path.Combine(dir, name + ".png"));
            }
            catch (Exception) { }
            var st = NativeSettlementLoader.State(_id);
            Vec2 cam = _eye + _dir * _camOut;
            float ground = Mission.Scene.GetTerrainHeight(cam, true);
            if (!StreamMarginRules.AboveGround(_eyeZ, ground, 1f))
                Log.Info($"autotest:   marginlook {_id}: FAIL -- {name}'s camera {_eyeZ:F0} m is below the ground under it ({ground:F0} m)");
            Log.Info($"autotest:   {name}: player {(Mission.MainAgent.Position.AsVec2 - _centre).Length:F0} m from {_id}, camera {(_eye + _dir * _camOut - _centre).Length:F0} m, fov {fov:F0}; " +
                     $"{NativeSettlementLoader.MarginHides} swaps so far (last {NativeSettlementLoader.MarginLast ?? "-"}), whole {st?.Complete}");
        }

        private void Done(string why)
        {
            Log.Info($"autotest: marginlook {_id}: done -- {why}");
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? Mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen != null && _cam != null && screen.CustomCamera == _cam) screen.CustomCamera = null;
            Running = false;
        }
    }
}
