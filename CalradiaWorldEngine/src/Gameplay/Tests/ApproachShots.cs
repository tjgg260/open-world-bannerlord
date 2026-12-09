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
    /// "approachshots:x0,y0,x1,y1[,speed[,every[,pitch]]]" (the living test): the buildings' "flicker when you approach"
    /// (the user, 2026-11-03), seen moving. Once a settlement is in (and 30 s have passed), the player is put at
    /// (x0, y0) and left 25 s; then the player and a free camera 1.7 m over the ground glide in a straight line to
    /// (x1, y1) at <c>speed</c> m/s (12, a horse at a canter), facing the way, pitch <c>pitch</c> degrees (2), with a
    /// screenshot every <c>every</c> seconds (0.25) of travel: screens/approach_NNN.png, each logged with its distance
    /// to (x1, y1) and the last frame's ms. The run ends at (x1, y1). "standinwatch" alongside logs the stand-ins.
    /// </summary>
    public class ApproachShots : MissionBehavior
    {
        public static bool Running { get; private set; }
        private readonly Vec2 _from, _to;
        private readonly float _speed = 12f, _every = 0.25f, _pitch = 2f;
        private float _t, _since = -1f, _ridden, _shotWait;
        private int _shot;
        private Camera _cam;
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        public ApproachShots()
        {
            Running = true;
            string arg = AutoTest.Arguments.FirstOrDefault(a => a.StartsWith("approachshots:"));
            string[] f = arg?.Substring(14).Split(',') ?? new string[0];
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (f.Length < 4) { Running = false; return; }
            _from = new Vec2(float.Parse(f[0], inv), float.Parse(f[1], inv));
            _to = new Vec2(float.Parse(f[2], inv), float.Parse(f[3], inv));
            if (f.Length >= 5) _speed = float.Parse(f[4], inv);
            if (f.Length >= 6) _every = float.Parse(f[5], inv);
            if (f.Length >= 7) _pitch = float.Parse(f[6], inv);
        }

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            float wall = (float)_clock.Elapsed.TotalMilliseconds;
            _clock.Restart();
            if (!Running) return;
            _t += dt;
            Agent me = Mission.MainAgent;
            if (me == null || !me.IsActive()) return;
            Vec2 way = _to - _from;
            float length = way.Length;
            if (length < 1f) { Running = false; return; }
            Vec2 dir = way * (1f / length);
            if (_since < 0f)
            {
                if (_t < 30f || NativeSettlementLoader.SettlementsIn == 0) return;
                _since = 0f;
                Place(me, _from, dir);
                Log.Info($"autotest: approach from ({_from.x:F0},{_from.y:F0}) to ({_to.x:F0},{_to.y:F0}), {length:F0} m at {_speed:F1} m/s, a shot every {_every:F2} s");
                return;
            }
            _since += dt;
            if (_since < 25f) { Place(me, _from, dir); return; }
            _ridden = Math.Min(length, _ridden + _speed * Math.Min(dt, 0.1f));
            Vec2 at = _from + dir * _ridden;
            Place(me, at, dir);
            if ((_shotWait -= Math.Min(dt, 0.1f)) <= 0f)
            {
                _shotWait = _every;
                string name = $"approach_{++_shot:D3}";
                Utilities.TakeScreenshotAsPng(Path.Combine(WorldData.Root, "screens", name + ".png"));
                Log.Info($"autotest:   {name} at ({at.x:F1},{at.y:F1}), {length - _ridden:F1} m to go, last frame {wall:F1} ms");
            }
            if (_ridden >= length)
            {
                Log.Info($"autotest: approach done, {_shot} shots");
                Release();
                Running = false;
            }
        }

        private void Place(Agent me, Vec2 at, Vec2 dir)
        {
            float g = Mission.Scene.GetTerrainHeight(at, true);
            me.TeleportToPosition(new Vec3(at.x, at.y, g + 0.2f));
            me.LookDirection = new Vec3(dir.x, dir.y, 0f);
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? Mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen == null) return;
            if (_cam == null) _cam = Camera.CreateCamera();
            float bearing = (float)Math.Atan2(dir.x, dir.y);   // compass, clockwise from +Y
            _cam.Frame = Camera.ConstructCameraFromPositionElevationBearing(new Vec3(at.x, at.y, g + 1.7f), _pitch * (float)Math.PI / 180f, -bearing);
            _cam.SetFovVertical(60f * (float)Math.PI / 180f, Screen.AspectRatio, 0.1f, 12500f);
            screen.CustomCamera = _cam;
        }

        private void Release()
        {
            MissionScreen screen = TaleWorlds.ScreenSystem.ScreenManager.TopScreen as MissionScreen
                                   ?? Mission.MissionBehaviors.OfType<TaleWorlds.MountAndBlade.View.MissionViews.MissionView>().FirstOrDefault()?.MissionScreen;
            if (screen != null && screen.CustomCamera == _cam) screen.CustomCamera = null;
        }
    }
}
