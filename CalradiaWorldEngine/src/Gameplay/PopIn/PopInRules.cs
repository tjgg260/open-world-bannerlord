using System;

namespace CalradiaWorldEngine.Gameplay.PopIn
{
    /// <summary>A point or direction in world metres, as plain floats so this file has no game types and the xUnit project
    /// can compile it (tools/tests). The game side converts from Vec3.</summary>
    public readonly struct PopVec3
    {
        public readonly float X, Y, Z;
        public PopVec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public static PopVec3 operator -(PopVec3 a, PopVec3 b) => new PopVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static float Dot(PopVec3 a, PopVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }

    /// <summary>The pop-in gate's rules (look_qa POPIN.md section 3; the relay's ruling of 11-27). Pure: no game types.
    ///
    /// An event is VISIBLE when the thing is in the camera's view, not occluded, and at least MinPixels tall on screen
    /// (1080 lines, vertical field VerticalFovDeg). A VISIBLE event that is not faded is a POP, and the gate fails on it.
    /// There is no fog or draw-distance cut: the 9 km sky fog is not the limit. The distance at which a thing stops being
    /// visible comes from its height (VisibleDistance), so a 10 m house stops counting near 2.3 km at 60 degrees vertical.</summary>
    public static class PopInRules
    {
        /// <summary>The smallest on-screen height, in pixels at 1080 lines, that counts as seen (the relay's ruling 11-27).</summary>
        public const float MinPixels = 4f;

        /// <summary>The screen height the gate measures against.</summary>
        public const float ScreenHeightPx = 1080f;

        /// <summary>The vertical field of view the gate assumes when a caller gives none (the tests). The game reads the live camera's
        /// field (PopLog: MissionScreen.CombatCamera, once a second) and passes it in.</summary>
        public const float VerticalFovDeg = 60f;

        /// <summary>Extra half-angle added to the view cone, so a thing just off the edge of the picture still counts as in view.</summary>
        public const float ViewMarginDeg = 10f;

        /// <summary>A fade shorter than this (seconds) counts as no fade: a pop.</summary>
        public const float MinFadeSeconds = 0.5f;

        /// <summary>Pixel height of an object of heightM metres at distanceM, with a vertical field of vFovDeg over ScreenHeightPx lines.
        /// Infinite at zero distance.</summary>
        public static float PixelHeight(float heightM, float distanceM, float vFovDeg = VerticalFovDeg)
        {
            if (distanceM <= 0f) return float.PositiveInfinity;
            return (float)(heightM * ScreenHeightPx / (2.0 * distanceM * Math.Tan(Radians(vFovDeg) * 0.5)));
        }

        /// <summary>The distance at which an object of heightM metres is exactly minPixels tall. Beyond it the object is not visible.</summary>
        public static float VisibleDistance(float heightM, float vFovDeg = VerticalFovDeg, float minPixels = MinPixels)
        {
            return (float)(heightM * ScreenHeightPx / (2.0 * minPixels * Math.Tan(Radians(vFovDeg) * 0.5)));
        }

        /// <summary>Half-angle, in degrees, of the cone from the eye that holds the whole picture (the diagonal half-angle) for a
        /// vertical field of vFovDeg and a width-over-height aspect.</summary>
        public static float ViewConeDeg(float vFovDeg = VerticalFovDeg, float aspect = 16f / 9f)
        {
            double tanV = Math.Tan(Radians(vFovDeg) * 0.5);
            double tanH = tanV * aspect;
            return (float)(Math.Atan(Math.Sqrt(tanV * tanV + tanH * tanH)) * 180.0 / Math.PI);
        }

        /// <summary>True when a thing (a sphere of radiusM about at) lies inside the view cone from cam along unit dir, widened by
        /// ViewMarginDeg. A thing whose sphere holds the eye counts as in view.</summary>
        public static bool InView(PopVec3 cam, PopVec3 dir, PopVec3 at, float radiusM, float coneDeg)
        {
            PopVec3 d = at - cam;
            float dist = d.Length;
            if (dist <= radiusM) return true;
            double cos = Math.Max(-1.0, Math.Min(1.0, PopVec3.Dot(d, dir) / dist));
            double angle = Math.Acos(cos);
            double angular = Math.Asin(Math.Min(1.0, radiusM / dist));
            return angle - angular <= Radians(coneDeg + ViewMarginDeg);
        }

        /// <summary>Visible: in the view, not occluded, and at least minPixels tall.</summary>
        public static bool Visible(bool inView, bool occluded, float pixelHeight, float minPixels = MinPixels)
        {
            return inView && !occluded && pixelHeight >= minPixels;
        }

        /// <summary>Faded: the change runs over at least MinFadeSeconds. A zero or short fade is a pop.</summary>
        public static bool Faded(float fadeSeconds) => fadeSeconds >= MinFadeSeconds;

        /// <summary>A pop: visible and not faded. The gate fails on any pop.</summary>
        public static bool IsPop(bool visible, bool faded) => visible && !faded;

        /// <summary>The whole rule for one spawn or despawn event, from geometry: the eye, its unit view direction, the thing's
        /// centre, its height and radius, whether a solid thing hides it, and the length of its fade (0 for none).</summary>
        public static bool IsPop(PopVec3 cam, PopVec3 dir, PopVec3 at, float heightM, float radiusM, bool occluded,
                                 float fadeSeconds, float aspect = 16f / 9f, float vFovDeg = VerticalFovDeg)
        {
            float dist = (at - cam).Length;
            bool inView = InView(cam, dir, at, radiusM, ViewConeDeg(vFovDeg, aspect));
            bool visible = Visible(inView, occluded, PixelHeight(heightM, dist, vFovDeg));
            return IsPop(visible, Faded(fadeSeconds));
        }

        private static double Radians(double degrees) => degrees * Math.PI / 180.0;
    }
}
