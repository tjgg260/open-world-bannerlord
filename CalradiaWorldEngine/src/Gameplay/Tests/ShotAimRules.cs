using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Tests
{
    /// <summary>
    /// (the relay 12-02, roadmap/VC15_SHOT_REVIEW.md: ~20 of vc15's 47 tour spots missed what they were named for; three cameras
    /// under the sea, others inside rock or a tall weed, the quarry, ruin, farmstead or wheat out of frame) a tour spot that names its
    /// subject ("look:X,Y[,Z]" in pairs.tsv's ninth column) is aimed in game: cameras on rings 20-80 m round the subject, the
    /// spot's own bearing first, each refused when it stands in water, is inside geometry or has an occluder within 3 m, or cannot
    /// see the subject; the first that passes takes the shot, none = the spot is skipped and says why. No game types: tools/tests.
    /// </summary>
    public static class ShotAimRules
    {
        public static readonly float[] Radii = { 40f, 30f, 55f, 20f, 70f, 80f };
        public const float BearingStep = 30f, EyeHeight = 1.7f, ClearRadius = 3f, SeeSlack = 15f, MaxPitch = 25f;

        public struct Candidate { public float X, Y, Radius, Bearing; }

        /// <summary>Camera places round (sx, sy): for each radius, bearings from <paramref name="firstBearing"/> (compass degrees from
        /// the subject to the camera) outward both ways in <see cref="BearingStep"/> steps, so the spot's own side is tried first.</summary>
        public static List<Candidate> Candidates(float sx, float sy, float firstBearing, float minR = 20f, float maxR = 80f)
        {
            var o = new List<Candidate>();
            int steps = (int)(360f / BearingStep);
            foreach (float r0 in Radii)
            {
                // the default rings are 20-80 m; a big subject (a town, a castle on its rock) names its own band, the same shares of it
                float r = minR + (r0 - 20f) / 60f * (maxR - minR);
                for (int k = 0; k < steps; k++)
                {
                    int side = (k + 1) / 2 * (k % 2 == 1 ? 1 : -1);   // 0, +1, -1, +2, -2 ...
                    float b = Norm(firstBearing + side * BearingStep);
                    double a = b * Math.PI / 180.0;
                    o.Add(new Candidate { X = sx + (float)(Math.Sin(a) * r), Y = sy + (float)(Math.Cos(a) * r), Radius = r, Bearing = b });
                }
            }
            return o;
        }

        public static float Norm(float deg) { deg %= 360f; return deg < 0f ? deg + 360f : deg; }

        /// <summary>Compass bearing from (ax, ay) to (bx, by), degrees clockwise from +Y.</summary>
        public static float Bearing(float ax, float ay, float bx, float by) => Norm((float)(Math.Atan2(bx - ax, by - ay) * 180.0 / Math.PI));

        /// <summary>Pitch from the eye to the subject point, degrees, clamped to +-<see cref="MaxPitch"/>.</summary>
        public static float Pitch(float eyeZ, float subjectZ, float horizontal)
        {
            float p = (float)(Math.Atan2(subjectZ - eyeZ, Math.Max(1f, horizontal)) * 180.0 / Math.PI);
            return Math.Max(-MaxPitch, Math.Min(MaxPitch, p));
        }

        /// <summary>Why a camera place is refused, or null when it passes. <paramref name="water"/> is the water surface there (NaN or
        /// below the ground: none); <paramref name="near"/> the entities within <see cref="ClearRadius"/> m of the eye or whose box holds
        /// it; <paramref name="hitDistance"/> the first hit on the line from the eye to the subject (NaN: none), against
        /// <paramref name="subjectDistance"/>: a hit closer than the subject by more than <see cref="SeeSlack"/> m blocks the view (a building subject is hit on its near wall, up to ~15 m before its middle).</summary>
        public static string Refusal(float ground, float water, int near, float hitDistance, float subjectDistance)
        {
            if (!float.IsNaN(water) && water > ground) return "water";
            if (near > 0) return "inside or beside geometry";
            if (!float.IsNaN(hitDistance) && hitDistance < subjectDistance - Math.Max(SeeSlack, 0.3f * subjectDistance)) return "view blocked";   // a town 300 m off is hit on its walls ~250 m out
            return null;
        }

        /// <summary>"look:X,Y" or "look:X,Y,Z" -> the subject (Z NaN: its ground plus 3 m); false when the field is anything else.</summary>
        public static bool TryParseLook(string field, out float x, out float y, out float z) => TryParseLook(field, out x, out y, out z, out _, out _);

        /// <summary>"look:X,Y[,Z[,Rmin,Rmax]]": Z empty or "g" = the subject's ground plus 3 m; the camera band Rmin-Rmax m (default 20-80).</summary>
        public static bool TryParseLook(string field, out float x, out float y, out float z, out float minR, out float maxR)
        {
            minR = 20f; maxR = 80f;
            if (TryParseXyz(field, out x, out y, out z, out string[] p))
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                if (p.Length >= 5 && float.TryParse(p[3], System.Globalization.NumberStyles.Float, inv, out float a) &&
                    float.TryParse(p[4], System.Globalization.NumberStyles.Float, inv, out float b) && a > 0f && b >= a) { minR = a; maxR = b; }
                return true;
            }
            return false;
        }

        private static bool TryParseXyz(string field, out float x, out float y, out float z, out string[] p)
        {
            x = y = z = float.NaN; p = null;
            if (field == null || !field.StartsWith("look:", StringComparison.OrdinalIgnoreCase)) return false;
            p = field.Substring(5).Split(',');
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (p.Length < 2 || !float.TryParse(p[0], System.Globalization.NumberStyles.Float, inv, out x) ||
                !float.TryParse(p[1], System.Globalization.NumberStyles.Float, inv, out y)) { x = y = float.NaN; return false; }
            if (p.Length >= 3 && !float.TryParse(p[2], System.Globalization.NumberStyles.Float, inv, out z)) z = float.NaN;
            return true;
        }
    }
}
