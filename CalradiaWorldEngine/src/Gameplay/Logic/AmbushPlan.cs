using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>A point on the ground, metres (no game types: tools/unittests/RuleTests runs the ambush rules without the game).</summary>
    public struct Pt
    {
        public float X, Y;
        public Pt(float x, float y) { X = x; Y = y; }
        public static Pt operator -(Pt a, Pt b) => new Pt(a.X - b.X, a.Y - b.Y);
        public static Pt operator +(Pt a, Pt b) => new Pt(a.X + b.X, a.Y + b.Y);
        public static Pt operator *(Pt a, float s) => new Pt(a.X * s, a.Y * s);
        public float Length => (float)Math.Sqrt(X * X + Y * Y);
        public float LengthSquared => X * X + Y * Y;
        public static float Dot(Pt a, Pt b) => a.X * b.X + a.Y * b.Y;
    }

    /// <summary>
    /// ambush_parties (tools/design/LOOT_AND_AMBUSH.md 2): the choice of where a band lies in wait for a party, and the test for the
    /// quarry's passing, as plain numbers. A band takes a quarry that is within reach, that it outmatches, whose way to its
    /// destination passes a road site that is far enough ahead of it and within the corridor, which the band can reach with the cover
    /// time to spare before the quarry does; of those, the site the band reaches soonest.
    /// </summary>
    public static class AmbushPlan
    {
        public const float TargetReach = 4000f, Corridor = 250f, MinAhead = 400f, CoverHours = 0.3f, StrengthEdge = 1.1f, SpringMetres = 40f;

        /// <summary>How long a band waits at a spot, from when it sets out (campaign hours), and the hour it keeps over: a quarry is only planned for if it
        /// will have come by within the wait (run 20261123_010957: 7 of 13 plans waited 12 h for a quarry that was 1,600 to 2,900 m off).</summary>
        public const float HoldHours = 12f, SpareHours = 1f;

        /// <summary>Campaign hours in one dt of map time (native: a party moves Speed x dt map units, and one dt is 4320 seconds: MobileParty.ComputeNextMoveDistance and
        /// Campaign.RealTick, read 2026-11-23). Our plan read Speed as units an HOUR, 20 % too fast.</summary>
        public const float HoursPerDt = 1.2f;

        /// <summary>A party's metres in a campaign hour, from its native speed (map units a dt).</summary>
        public static float MetresPerHour(float speed, float metresPerMapUnit) => Math.Max(0.5f, speed) * metresPerMapUnit / HoursPerDt;

        public struct Quarry
        {
            public Pt At, To;
            public float Mph, Strength;
            /// <summary>R-125 (ambush_lurks): the sites its own path really passes, and how far along it (<see cref="OnWay"/>); null: the straight line to To.</summary>
            public List<(int Site, float Along)> Way;
        }

        public struct Choice
        {
            public int Quarry, Site;
            public float Hours;
        }

        /// <summary>The quarry and site a band should take, or null. <paramref name="siteInCover"/>[i] is where band men stand at site i
        /// (15 m off the road, on the cover side); the road's own point is <paramref name="sites"/>[i]. Speeds are metres an hour.</summary>
        public static Choice? Choose(Pt band, float bandMph, float bandStrength, IList<Quarry> quarries, IList<Pt> sites, IList<Pt> siteInCover, float maxQuarryHours = float.MaxValue)
        {
            Choice? best = null;
            float bestHours = float.MaxValue;
            for (int qi = 0; qi < quarries.Count; qi++)
            {
                Quarry q = quarries[qi];
                if ((q.At - band).LengthSquared > TargetReach * TargetReach) continue;
                if (q.Strength * StrengthEdge > bandStrength) continue;
                float quarryMph = Math.Max(0.5f, q.Mph);
                if (q.Way != null)
                {
                    foreach ((int at, float ahead) in q.Way)
                    {
                        if (ahead < MinAhead || (sites[at] - band).LengthSquared > TargetReach * TargetReach) continue;
                        float hours = (siteInCover[at] - band).Length / Math.Max(0.5f, bandMph);
                        if (ahead / quarryMph > maxQuarryHours || hours + CoverHours > ahead / quarryMph || hours >= bestHours) continue;
                        bestHours = hours;
                        best = new Choice { Quarry = qi, Site = at, Hours = hours };
                    }
                    continue;
                }
                Pt way = q.To - q.At;
                float len = way.Length;
                if (len < MinAhead + 300f) continue;
                Pt dir = way * (1f / len);
                for (int si = 0; si < sites.Count; si++)
                {
                    Pt s = sites[si];
                    if ((s - band).LengthSquared > TargetReach * TargetReach) continue;
                    Pt rel = s - q.At;
                    float along = Pt.Dot(rel, dir);
                    if (along < MinAhead || along > len - 300f) continue;
                    if (Math.Abs(rel.X * dir.Y - rel.Y * dir.X) > Corridor) continue;
                    float bandHours = (siteInCover[si] - band).Length / Math.Max(0.5f, bandMph);
                    if (along / quarryMph > maxQuarryHours || bandHours + CoverHours > along / quarryMph || bandHours >= bestHours) continue;
                    bestHours = bandHours;
                    best = new Choice { Quarry = qi, Site = si, Hours = bandHours };
                }
            }
            return best;
        }

        /// <summary>A site is on a path that passes this near it. On a road route the path is the road's, simplified to 128 points: its corners are at most
        /// about 100 m off the road (army-movement-build, 2026-11-22), so a road's site is on it within <see cref="OnRoadMetres"/>.</summary>
        public const float OnPathMetres = 30f, OnRoadMetres = 100f;

        /// <summary>The part of a path still ahead: where the quarry is, then the corners after the stretch of the path it is nearest. A path keeps corners
        /// already passed (run 20261123_001141: a quarry 664 m from a site "came by" while its corners said it was hours off), so they are cut by where it is,
        /// not by the path's own index. Of stretches as near as each other within <see cref="SameMetres"/> the last one counts: it has gone by the others.</summary>
        public static List<Pt> Ahead(Pt at, IList<Pt> corners)
        {
            var o = new List<Pt> { at };
            if (corners.Count == 0) return o;
            int from = 0;
            float best = (corners[0] - at).Length;
            for (int i = 1; i < corners.Count; i++)
            {
                Pt ab = corners[i] - corners[i - 1];
                float len2 = ab.LengthSquared;
                float t = len2 < 1e-4f ? 0f : Math.Max(0f, Math.Min(1f, Pt.Dot(at - corners[i - 1], ab) / len2));
                float d = (corners[i - 1] + ab * t - at).Length;
                if (d > best + SameMetres) continue;
                if (d < best) best = d;
                from = t > 0.001f ? i : i - 1;   // (nearest its first corner: that one is still to come)
            }
            for (int i = from; i < corners.Count; i++) o.Add(corners[i]);
            return o;
        }

        public const float SameMetres = 5f;

        /// <summary>The sites a path (its corners, the first where the quarry is) passes within reach, each with how far along the
        /// path it first does, less the last 300 m before its end, where the quarry is as good as there.</summary>
        public static List<(int Site, float Along)> OnWay(IList<Pt> path, IList<Pt> sites, float reach = OnPathMetres)
        {
            var o = new List<(int, float)>();
            float total = 0f, minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < path.Count; i++)
            {
                minX = Math.Min(minX, path[i].X); maxX = Math.Max(maxX, path[i].X);
                minY = Math.Min(minY, path[i].Y); maxY = Math.Max(maxY, path[i].Y);
                if (i > 0) total += (path[i] - path[i - 1]).Length;
            }
            for (int si = 0; si < sites.Count; si++)
            {
                Pt s = sites[si];
                if (s.X < minX - reach || s.X > maxX + reach || s.Y < minY - reach || s.Y > maxY + reach) continue;
                float run = 0f;
                for (int i = 1; i < path.Count; i++)
                {
                    Pt ab = path[i] - path[i - 1];
                    float len = ab.Length;
                    if (len > 1e-3f)
                    {
                        float t = Math.Max(0f, Math.Min(1f, Pt.Dot(s - path[i - 1], ab) / (len * len)));
                        if ((path[i - 1] + ab * t - s).LengthSquared <= reach * reach)
                        {
                            if (run + len * t <= total - 300f) o.Add((si, run + len * t));
                            break;
                        }
                    }
                    run += len;
                }
            }
            return o;
        }

        /// <summary>A road point is a site where the ground beside the road rises at least <see cref="MinRelief"/> m (a bank) or the road turns at least
        /// <see cref="MinBend"/> degrees over 120 m (a blind bend). A defile has a bank on the other side too.</summary>
        public const float MinRelief = 3f, MinBend = 35f;

        /// <summary>The time in cover a band needs before a rider comes, and how much longer a ride along a road takes than the straight line to the site (roads wind: O6 run
        /// 20261116_155849, the straight 1,927 m was 2,336 m of road, 1.21: the lure read the straight ride, found the band (365 m from cover at 1.61 m/s, 252 s with its 25 s) 11 s short of
        /// the rider's 241 s and never lured it, though he needed 292 s).</summary>
        public const float CoverSeconds = 25f, RoadWinding = 1.15f;

        /// <summary>Can a band <paramref name="bandDist"/> m from its cover, walking <paramref name="bandPace"/> m/s, be hidden <see cref="CoverSeconds"/> before a rider at
        /// <paramref name="riderPace"/> m/s who is <paramref name="rideStraight"/> m off in a straight line to the site (he follows a road: <see cref="RoadWinding"/>)?</summary>
        public static bool CanMakeCover(float bandDist, float bandPace, float rideStraight, float riderPace) =>
            bandPace > 0f && riderPace > 0f && bandDist / bandPace + CoverSeconds < rideStraight * RoadWinding / riderPace;


        public static bool SiteQualifies(float bankRelief, float bendDegrees) => bankRelief >= MinRelief || bendDegrees >= MinBend;

        public static bool IsDefile(float otherSideRelief) => otherSideRelief >= MinRelief;

        /// <summary>The site's score, best first: the bank (up to 15 m), the bend (up to 90 degrees, a point a 15 degrees), a main road's (tier 2 or better)
        /// extra point, and 3 for a defile.</summary>
        public static float SiteScore(float bankRelief, float bendDegrees, int tier, bool defile) =>
            Math.Min(bankRelief, 15f) + Math.Min(bendDegrees, 90f) / 15f + (tier >= 2 ? 1f : 0f) + (defile ? 3f : 0f);

        /// <summary>How close the quarry came to the site between its last position and this one (so a long step cannot skip the spring).</summary>
        public static float PassedWithin(Pt last, Pt now, Pt site)
        {
            Pt ab = now - last;
            float len2 = ab.LengthSquared;
            float t = len2 < 1e-4f ? 0f : Math.Max(0f, Math.Min(1f, Pt.Dot(site - last, ab) / len2));
            return (last + ab * t - site).Length;
        }
    }
}
