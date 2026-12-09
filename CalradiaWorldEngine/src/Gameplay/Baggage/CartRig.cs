using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Baggage
{
    /// <summary>
    /// A wagon kitbashed from native props (WISHLIST_WORLD.md 9, "wagons: spike first"): a static cart body
    /// (bd_cart_a) and two wheels (bd_cart_wheel_a) placed each frame behind its draught animal, on the ground: the body
    /// pitched by the heights under its front and rear, the wheels at the rear axle turning by the distance travelled.
    /// No physics, no navmesh (people walk through it). The body's size is measured from its bounding box once, turned
    /// along x. If the props are missing the rig is empty and the train shows pack animals only (the doc's fallback).
    /// </summary>
    public sealed class CartRig
    {
        public static string BodyPrefab = "bd_cart_a", WheelPrefab = "bd_cart_wheel_a";
        public GameEntity Body;
        private GameEntity _left, _right;
        private float _length = 3.6f, _beam = 1.8f, _wheelR = 0.55f, _spin;
        private Vec2 _last = Vec2.Invalid;
        public Vec2 At { get; private set; }
        public float Length => _length;
        public bool Valid => Body != null;

        public static CartRig Create(Scene scene, Vec2 at)
        {
            var r = new CartRig();
            try
            {
                r.Body = GameEntity.Instantiate(scene, BodyPrefab, true);
                if (r.Body == null) return r;
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = new Vec3(at.x, at.y, scene.GetTerrainHeight(at, true));
                r.Body.SetGlobalFrame(in f);
                Vec3 lo = r.Body.GlobalBoxMin, hi = r.Body.GlobalBoxMax;
                if (hi.x - lo.x > 1.5f && hi.x - lo.x < 10f) r._length = hi.x - lo.x;
                if (hi.y - lo.y > 0.8f && hi.y - lo.y < 5f) r._beam = hi.y - lo.y;
                r._left = GameEntity.Instantiate(scene, WheelPrefab, true);
                r._right = GameEntity.Instantiate(scene, WheelPrefab, true);
                if (r._left != null)
                {
                    r._left.SetGlobalFrame(in f);
                    Vec3 wl = r._left.GlobalBoxMin, wh = r._left.GlobalBoxMax;
                    float d = Math.Max(wh.z - wl.z, Math.Max(wh.x - wl.x, wh.y - wl.y));
                    if (d > 0.4f && d < 2.5f) r._wheelR = d * 0.5f;
                }
            }
            catch (Exception e)
            {
                Log.Info($"baggage: cart props could not be placed: {e.GetType().Name}: {e.Message}");
            }
            return r;
        }

        /// <summary>The cart behind a point (its draught animal), facing along <paramref name="heading"/>.</summary>
        public void Place(Scene scene, Vec2 front, Vec2 heading)
        {
            if (Body == null) return;
            if (!heading.IsNonZero()) heading = new Vec2(1f, 0f);
            heading = heading.Normalized();
            Vec2 centre = front - heading * (_length * 0.5f + 1.2f);
            Vec2 fr = centre + heading * (_length * 0.4f), rr = centre - heading * (_length * 0.3f);
            float zf = scene.GetTerrainHeight(fr, true), zr = scene.GetTerrainHeight(rr, true);
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(centre.x, centre.y, (zf + zr) * 0.5f + 0.05f);
            f.rotation.f = new Vec3(heading.x, heading.y, (zf - zr) / Math.Max(0.5f, _length * 0.7f));
            f.rotation.f.Normalize();
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            Body.SetGlobalFrame(in f);
            if (_last.IsValid) _spin += (centre - _last).Length / Math.Max(0.2f, _wheelR);
            _last = centre;
            At = centre;
            Wheel(_left, f, rr, 1f, zr);
            Wheel(_right, f, rr, -1f, zr);
        }

        private void Wheel(GameEntity w, MatrixFrame body, Vec2 axle, float side, float z)
        {
            if (w == null) return;
            Vec3 s = body.rotation.s;
            MatrixFrame f = body;
            f.origin = new Vec3(axle.x + s.x * side * _beam * 0.5f, axle.y + s.y * side * _beam * 0.5f, z + _wheelR);
            f.rotation.RotateAboutSide(_spin);
            w.SetGlobalFrame(in f);
        }

        public void Remove()
        {
            Body?.Remove(0);
            _left?.Remove(0);
            _right?.Remove(0);
            Body = _left = _right = null;
        }
    }
}
