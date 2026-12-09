using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// The portage a test word (play:riverportage, RiverPortageTest) asks of a world: two shores, A to launch from and B to
    /// launch again at, with a neck of land between them that rises into a ridge. Pure rules, no TaleWorlds types, so the
    /// xUnit tests hold them (tools/tests: PortageRouteRulesTests). The word measures the world (shore spots, ground
    /// heights, ports) and asks <see cref="Choose"/> for the best pair.
    /// A pair is a portage when:
    /// <list type="bullet">
    /// <item>both waters lie at the sea's level (<see cref="SeaTolerance"/>): ships float on the global water, and a river's
    /// upper reaches have their own planes above it that float nothing;</item>
    /// <item>both shores are at least <see cref="PortClear"/> from any port (going ashore within War Sails' dock radius
    /// docks the fleet instead of hauling);</item>
    /// <item>the land between them is <see cref="MinLand"/>-<see cref="MaxLand"/> m straight, dry all the way, and rises at
    /// least <see cref="MinRise"/> m over the higher shore (the ridge), no steeper than <see cref="MaxGrade"/> between
    /// samples (men can drag a hull up it);</item>
    /// <item>the straight line from water A to water B crosses land: the two waters are not one open reach (else it is a
    /// short sail, not a portage).</item>
    /// </list>
    /// Score: a river shore first (A on a river over B on a river), then the shorter haul, then a ridge near
    /// <see cref="GoodRise"/> m.
    /// </summary>
    public static class PortageRouteRules
    {
        public const float MinLand = 120f, MaxLand = 400f, MinRise = 4f, GoodRise = 12f, MaxGrade = 0.35f;
        public const float PortClear = 500f, SeaTolerance = 0.5f, Step = 10f, DryMargin = 0.3f;

        public struct Shore
        {
            public float LandX, LandY, LandZ;    // where the party stands (scene metres)
            public float WaterX, WaterY, Level;  // where the ship lies, and the water's level there
            public bool River;                   // the water is a river lane's
        }

        public struct Pick
        {
            public int A, B;
            public float Land, Rise, Grade, Score;
        }

        /// <summary>Why pairs were turned down, for the word's log line.</summary>
        public sealed class Tally
        {
            public int Shores, Upland, NearPort, Pairs, TooNear, TooFar, Wet, Flat, Steep, OneWater, Good;
            public override string ToString() =>
                $"{Shores} shores ({Upland} on water above the sea, {NearPort} near a port); {Pairs} pairs: {TooNear} under {MinLand:F0} m, {TooFar} over {MaxLand:F0} m, " +
                $"{Wet} wet between, {Flat} no ridge of {MinRise:F0} m, {Steep} steeper than {MaxGrade:P0}, {OneWater} one open water; {Good} portages";
        }

        /// <summary>Whether a shore can be used at all (its water at the sea's level, clear of the ports).</summary>
        public static bool Usable(Shore s, float sea, IList<float[]> ports, Tally t)
        {
            if (Math.Abs(s.Level - sea) > SeaTolerance) { if (t != null) t.Upland++; return false; }
            if (ports != null)
                foreach (float[] p in ports)
                    if (Dist(s.LandX, s.LandY, p[0], p[1]) < PortClear) { if (t != null) t.NearPort++; return false; }
            return true;
        }

        /// <summary>The pair a to b as a portage, or false with the cause counted in <paramref name="t"/>.</summary>
        public static bool Judge(Shore a, Shore b, Func<float, float, float> ground, float sea, out Pick pick, Tally t)
        {
            pick = default;
            float land = Dist(a.LandX, a.LandY, b.LandX, b.LandY);
            if (land < MinLand) { if (t != null) t.TooNear++; return false; }
            if (land > MaxLand) { if (t != null) t.TooFar++; return false; }
            int n = Math.Max(2, (int)Math.Ceiling(land / Step));
            float top = float.MinValue, grade = 0f, prev = a.LandZ;
            for (int i = 1; i < n; i++)
            {
                float f = i / (float)n;
                float h = ground(a.LandX + (b.LandX - a.LandX) * f, a.LandY + (b.LandY - a.LandY) * f);
                if (h < sea + DryMargin) { if (t != null) t.Wet++; return false; }
                top = Math.Max(top, h);
                grade = Math.Max(grade, Math.Abs(h - prev) / (land / n));
                prev = h;
            }
            grade = Math.Max(grade, Math.Abs(b.LandZ - prev) / (land / n));
            float rise = top - Math.Max(a.LandZ, b.LandZ);
            if (rise < MinRise) { if (t != null) t.Flat++; return false; }
            if (grade > MaxGrade) { if (t != null) t.Steep++; return false; }
            if (!LandBetween(a.WaterX, a.WaterY, b.WaterX, b.WaterY, ground, sea)) { if (t != null) t.OneWater++; return false; }
            float score = (a.River ? 1000f : 0f) + (b.River ? 500f : 0f) - land - 2f * Math.Abs(rise - GoodRise);
            pick = new Pick { Land = land, Rise = rise, Grade = grade, Score = score };
            if (t != null) t.Good++;
            return true;
        }

        /// <summary>The best portages among <paramref name="shores"/>, best first (at most <paramref name="max"/>), each pair once
        /// with its better launch end as A. Empty when none.</summary>
        public static List<Pick> Choose(IList<Shore> shores, Func<float, float, float> ground, float sea, IList<float[]> ports, int max, Tally t)
        {
            var ok = new List<int>();
            for (int i = 0; i < shores.Count; i++)
                if (Usable(shores[i], sea, ports, t)) ok.Add(i);
            if (t != null) t.Shores = shores.Count;
            var picks = new List<Pick>();
            for (int x = 0; x < ok.Count; x++)
                for (int y = x + 1; y < ok.Count; y++)
                {
                    Shore a = shores[ok[x]], b = shores[ok[y]];
                    int ia = ok[x], ib = ok[y];
                    if (b.River && !a.River) { Shore s = a; a = b; b = s; int k = ia; ia = ib; ib = k; }
                    if (t != null) t.Pairs++;
                    if (!Judge(a, b, ground, sea, out Pick p, t)) continue;
                    p.A = ia;
                    p.B = ib;
                    picks.Add(p);
                }
            picks.Sort((p, q) => q.Score.CompareTo(p.Score));
            // One pick per launch shore: the next best uses another A, so a world with one bad shore still gets a second try.
            var best = new List<Pick>();
            var usedA = new HashSet<int>();
            foreach (Pick p in picks)
            {
                if (best.Count >= max) break;
                if (!usedA.Add(p.A)) continue;
                best.Add(p);
            }
            return best;
        }

        /// <summary>The straight line between two water points crosses ground over the sea (a neck of land between them).</summary>
        public static bool LandBetween(float ax, float ay, float bx, float by, Func<float, float, float> ground, float sea)
        {
            float d = Dist(ax, ay, bx, by);
            int n = Math.Max(2, (int)Math.Ceiling(d / Step));
            for (int i = 1; i < n; i++)
            {
                float f = i / (float)n;
                if (ground(ax + (bx - ax) * f, ay + (by - ay) * f) > sea + DryMargin) return true;
            }
            return false;
        }

        private static float Dist(float ax, float ay, float bx, float by) => (float)Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
    }
}
