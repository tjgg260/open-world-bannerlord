using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// cloud_probe (tests): how far the cloud-shadow pattern jumps under the camera from one frame to the next, from what the
    /// shader reads (shadow_functions.rsh compute_cloud_shadow_at): uv = xy x 0.006 x scale + normalize(-wind) x speed x
    /// time x 0.07 x scale. In world metres at the camera's xy p:
    /// - zoom: a scale change moves the pattern by |p| x d(scale) / scale (exact, no time in it);
    /// - scroll: normalize(wind) x speed x time x 11.67 m; its change beyond the smooth drift (the time step) is
    ///   |d(direction x speed)| x time x 11.67. The shader's time (g_time_var) is not readable here: the mission's time stands
    ///   in for it (an assumption, labelled in the line), and the time-free factor is logged too.
    /// The wind direction is taken both from the velocity and from the strength vector (which one the engine hands the
    /// shader is not known). One line every 10 s.
    /// </summary>
    public static class CloudProbe
    {
        private static float _lastScale = float.NaN;
        private static Vec2 _lastVel = Vec2.Invalid, _lastStr = Vec2.Invalid;
        private static float _timer = 10f, _maxZoom, _maxScrollV, _maxScrollS, _maxFactorV, _maxFactorS, _sumZoom;
        private static int _frames, _zoomJumps, _scrollJumps;
        // flora wind (grass.rsh:106): the shader vector is direction x magnitude; its jump per frame x time x 0.08
        private static Vec2 _lastLive = Vec2.Invalid, _lastRendered = Vec2.Invalid;
        private static float _maxLive, _maxRendered, _sumLive, _sumRendered;
        private static int _liveJumps, _renderedJumps, _windWrites;

        public static void Reset() { _lastScale = float.NaN; _lastVel = _lastStr = _lastLive = _lastRendered = Vec2.Invalid; Clear(); _timer = 10f; }

        private static void Clear() { _maxZoom = _maxScrollV = _maxScrollS = _maxFactorV = _maxFactorS = _sumZoom = 0f; _frames = _zoomJumps = _scrollJumps = 0; _maxLive = _maxRendered = _sumLive = _sumRendered = 0f; _liveJumps = _renderedJumps = _windWrites = 0; }

        public static void Frame(Scene scene, float dt)
        {
            if (!BattleSettings.CloudProbe || scene == null || Mission.Current == null) return;
            IntPtr block = AtmosphereBlock.Ptr(scene) + AtmosphereBlock.Block;
            float scale = AtmosphereBlock.ReadFloat(block + CloudShadows.Scale), speed = AtmosphereBlock.ReadFloat(block + CloudShadows.Speed);
            Vec2 vel = scene.GetGlobalWindVelocity(), str = scene.GetGlobalWindStrengthVector();
            Vec3 cam = Mission.Current.MainAgent?.Position ?? Vec3.Zero;
            float t = Mission.Current.CurrentTime;
            Vec2 sv = Dir(vel) * speed, ss = Dir(str) * speed;
            if (!float.IsNaN(_lastScale) && scale > 1e-4f)
            {
                float zoom = cam.AsVec2.Length * Math.Abs(scale - _lastScale) / scale;
                float fv = _lastVel.IsValid ? (sv - _lastVel).Length : 0f, fs = _lastStr.IsValid ? (ss - _lastStr).Length : 0f;
                float scrollV = fv * t * 11.67f, scrollS = fs * t * 11.67f;
                _maxZoom = Math.Max(_maxZoom, zoom); _sumZoom += zoom;
                _maxFactorV = Math.Max(_maxFactorV, fv); _maxFactorS = Math.Max(_maxFactorS, fs);
                _maxScrollV = Math.Max(_maxScrollV, scrollV); _maxScrollS = Math.Max(_maxScrollS, scrollS);
                if (zoom > 0.5f) _zoomJumps++;
                if (Math.Max(scrollV, scrollS) > 0.5f) _scrollJumps++;
                _frames++;
            }
            _lastScale = scale; _lastVel = sv; _lastStr = ss;
            IntPtr liveObj = WindRenderPatch.LiveObject(scene);
            if (liveObj != IntPtr.Zero)
            {
                Vec2 live = WindVec(liveObj), rendered = WindRenderPatch.Block != IntPtr.Zero ? WindVec(WindRenderPatch.Block) : live;
                if (_lastLive.IsValid)
                {
                    float jl = (live - _lastLive).Length * t * 0.08f, jr = (rendered - _lastRendered).Length * t * 0.08f;
                    if ((live - _lastLive).LengthSquared > 0f) _windWrites++;
                    _maxLive = Math.Max(_maxLive, jl); _maxRendered = Math.Max(_maxRendered, jr); _sumLive += jl; _sumRendered += jr;
                    if (jl > 0.01f) _liveJumps++;
                    if (jr > 0.01f) _renderedJumps++;
                }
                _lastLive = live; _lastRendered = rendered;
            }
            if ((_timer -= dt) > 0f) return;
            _timer = 10f;
            Log.Info($"cloud probe: {_frames} frames at ({cam.x:F0},{cam.y:F0}), scale {scale:F4}, speed {speed:F4}, wind {vel.Length:F1} m/s at " +
                     $"{MBMath.ToDegrees(MathF.Atan2(vel.y, vel.x)):F1} deg (strength vector at {MBMath.ToDegrees(MathF.Atan2(str.y, str.x)):F1}); " +
                     $"zoom shift per frame max {_maxZoom:F2} m (sum {_sumZoom:F1} m, {_zoomJumps} frames over 0.5 m); " +
                     $"scroll jump per frame max {_maxScrollV:F2} m by the velocity's direction, {_maxScrollS:F2} m by the strength's " +
                     $"({_scrollJumps} frames over 0.5 m; time taken as mission time {t:F0} s, an assumption; time-free factor max {_maxFactorV:F5} / {_maxFactorS:F5})");
            Log.Info($"wind probe: {_windWrites} frames with a wind change; grass pattern jump per frame (wind-texture uv, d(wind) x t x 0.08): " +
                     $"live max {_maxLive:F3} (sum {_sumLive:F2}, {_liveJumps} frames over 0.01), what the shaders read max {_maxRendered:F3} " +
                     $"(sum {_sumRendered:F2}, {_renderedJumps} over 0.01); flora_wind_fixed {WindRenderPatch.Status}{(WindRenderPatch.Holding ? ", held" : "")}");
            Clear();
        }

        private static Vec2 WindVec(IntPtr obj) => new Vec2(AtmosphereBlock.ReadFloat(obj + 4), AtmosphereBlock.ReadFloat(obj + 8)) * AtmosphereBlock.ReadFloat(obj + 12);

        private static Vec2 Dir(Vec2 w) => w.LengthSquared > 1e-8f ? w * (1f / w.Length) : Vec2.Zero;
    }
}
