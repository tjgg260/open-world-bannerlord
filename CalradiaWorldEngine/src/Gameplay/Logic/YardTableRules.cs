using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// Where a shut tavern's drinkers' table (alive_tavern_yard) may stand before its door, apart from the game so the xUnit project compiles it
    /// (YardTableRulesTests). A candidate is a place in the door's own frame: <c>f</c> metres out from the door along its outward direction, <c>s</c> metres to
    /// its left. The strict four of TavernLife (the board table's mirror and three more) found no ground before Sargot's tavern door in the valley build
    /// (run 20261124_163320: "drinkers: no ground for their table before the door"; the same door's yard had only 5 standing places on the navmesh in all), so a
    /// wider grid, best first, is tried with a smaller footprint; the game side says what counts as ground at a point (the navmesh at the door's height, or clear terrain).
    /// </summary>
    public static class YardTableRules
    {
        /// <summary>The board game's table stands <see cref="BoardF"/> out and <see cref="BoardS"/> to the left (TavernLife.SetupYard); a drinkers' table keeps <see cref="Clearance"/> from it.</summary>
        public const float BoardF = 6f, BoardS = 5f, Clearance = 3.5f;

        /// <summary>Metres from the table's middle to a chair (along the side) and to where the third drinker stands (out from the door).</summary>
        public const float ChairSide = 1.2f, StandOut = 1.5f;

        /// <summary>A floor at the door's level, found by a ray down from <see cref="RayUp"/> m over the door's height (to <see cref="RayDown"/> m under it): what it
        /// meets must lie no more than <see cref="FloorBelow"/> under the door's height (a platform's boards stand a little under the step) and no more than
        /// <see cref="FloorAbove"/> over it -- so a low roof (the ray starts 2.0 m up: a seated drinker fits under it), a table top or a barrel (all higher) and the terrain far below a raised town (Sargot's tavern terrace
        /// stands about 9 m over its terrain, run 20261124_201538) are not floor. Ground the navmesh does not cover still counts: the drinkers sit, they do not walk.</summary>
        public const float RayUp = 2.0f, RayDown = 4f, FloorBelow = 1.3f, FloorAbove = 0.3f;

        /// <summary>The ray is thick (0.5 m): a barrel, a chair or a table of the town's own terrace beside the point is met first, and higher, so the place is not floor.</summary>
        public const float RayRadius = 0.5f, ThinRadius = 0.05f;

        /// <summary>Whether a ray's hit at <paramref name="hitZ"/> is a floor at the level of a door at <paramref name="doorZ"/> (NaN: no).</summary>
        public static bool IsFloor(float doorZ, float hitZ) => !float.IsNaN(hitZ) && !float.IsNaN(doorZ) && hitZ >= doorZ - FloorBelow && hitZ <= doorZ + FloorAbove;

        private static readonly float[] Outs = { 3f, 4.5f, 6f, 7.5f, 9f, 10.5f, 12f };
        private static readonly float[] Sides = { -9f, -6.75f, -4.5f, -2.25f, 2.25f, 4.5f, 6.75f, 9f };

        /// <summary>The candidate places (f, s), best first: about 7 m out, near the door's axis but not on it (the way in), clear of the board table. Always the same list.</summary>
        public static List<float[]> Candidates()
        {
            var list = new List<float[]>();
            foreach (float f in Outs)
            {
                foreach (float s in Sides)
                {
                    float df = f - BoardF, ds = s - BoardS;
                    if (df * df + ds * ds < Clearance * Clearance) continue;
                    list.Add(new[] { f, s });
                }
            }
            list.Sort((a, b) =>
            {
                float ca = Math.Abs(a[0] - 7f) + 0.6f * Math.Abs(a[1]), cb = Math.Abs(b[0] - 7f) + 0.6f * Math.Abs(b[1]);
                int c = ca.CompareTo(cb);
                if (c != 0) return c;
                c = a[0].CompareTo(b[0]);
                return c != 0 ? c : a[1].CompareTo(b[1]);
            });
            return list;
        }

        /// <summary>World point of a place in the door's frame: the door, <c>f</c> along the unit outward (ox, oy), <c>s</c> to its left (-oy, ox).</summary>
        public static (float X, float Y) At(float dx, float dy, float ox, float oy, float f, float s) => (dx + ox * f - oy * s, dy + oy * f + ox * s);

        /// <summary>The four points a table at (cx, cy) needs ground at: its middle, its two chairs and where the third drinker stands.</summary>
        public static (float X, float Y)[] Footprint(float cx, float cy, float ox, float oy) => new[]
        {
            (cx, cy),
            (cx - oy * ChairSide, cy + ox * ChairSide),
            (cx + oy * ChairSide, cy - ox * ChairSide),
            (cx + ox * StandOut, cy + oy * StandOut),
        };

        /// <summary>
        /// The best candidate whose whole footprint is ground by <paramref name="ground"/>; false when there is none. <paramref name="tested"/> counts the footprints tried
        /// and <paramref name="withMiddle"/> how many of them had ground at the table's own middle (what a log says when nothing fits).
        /// </summary>
        public static bool Pick(float dx, float dy, float ox, float oy, Func<float, float, bool> ground, out float x, out float y, out int tested, out int withMiddle)
        {
            x = y = 0f;
            tested = withMiddle = 0;
            float len = (float)Math.Sqrt(ox * ox + oy * oy);
            if (len < 1e-3f) { ox = 0f; oy = 1f; } else { ox /= len; oy /= len; }
            foreach (float[] c in Candidates())
            {
                (float cx, float cy) = At(dx, dy, ox, oy, c[0], c[1]);
                tested++;
                if (!ground(cx, cy)) continue;
                withMiddle++;
                bool all = true;
                foreach ((float px, float py) in Footprint(cx, cy, ox, oy))
                {
                    if (!ground(px, py)) { all = false; break; }
                }
                if (!all) continue;
                x = cx;
                y = cy;
                return true;
            }
            return false;
        }
    }
}
