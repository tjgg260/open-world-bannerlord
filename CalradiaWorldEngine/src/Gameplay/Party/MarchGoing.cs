using System;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The going (R-89; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.1 and 4.2): what the ground, the slope and lying snow do to a
    /// party's speed, by its kind, and the time a path takes on that ground. No game types (xUnit: MarchGoingTests). The data is
    /// <see cref="GoingRaster"/>. Native's own effects stay native's: this only adds what native lacks.
    /// </summary>
    public static class MarchGoing
    {
        public enum Ground : byte { Open, Forest, Marsh, Dunes, Rock, Settlement }

        /// <summary>Native's seasons, in its order.</summary>
        public enum Season : byte { Spring, Summer, Autumn, Winter }

        /// <summary>How a party feels the ground (read from its roster).</summary>
        public enum Kind : byte { Foot, Mounted, Carts, SmallBand, Camels }

        public enum Effect : byte { Forest, Marsh, Dunes, Rock, Slope, Snow, Mud }

        public const float Least = 0.25f, Most = 1.10f;
        public const float ForestG = 0.8f, MarshG = 0.5f, DunesG = 0.65f, RockG = 0.7f, FlatDesertG = 0.9f;
        public const float SnowOffRoadG = 0.75f, SnowOnRoadG = 0.9f;
        public const int SmallBandUnder = 40;

        // Sensitivities, 1 = as a foot host: [kind, effect] in the enums' order.
        private static readonly float[,] Sensitivity =
        {
            //            forest marsh dunes rock  slope snow  mud
            /* foot    */ { 1f,   1f,   1f,   1f,   1f,   1f,   1f },
            /* mounted */ { 1.3f, 1.5f, 1f,   1.3f, 0.8f, 1f,   1f },
            /* carts   */ { 1.5f, 1.6f, 1.5f, 1.5f, 1.3f, 1.2f, 2f },
            /* small   */ { 0.7f, 0.7f, 0.7f, 0.7f, 0.8f, 0.8f, 0.7f },
            /* camels  */ { 1f,   1.5f, 0.3f, 1f,   1f,   1f,   1f },
        };

        public static float K(Kind kind, Effect effect) => Sensitivity[(int)kind, (int)effect];

        /// <summary>Carts set a host's kind; then an Aserai camel caravan; then a band under 40 men; then riders at half the
        /// men or more; else a foot host.</summary>
        public static Kind KindOf(int men, int riders, bool carts, bool camelCaravan)
        {
            if (carts) return Kind.Carts;
            if (camelCaravan) return Kind.Camels;
            if (men < SmallBandUnder) return Kind.SmallBand;
            return riders * 2 >= men ? Kind.Mounted : Kind.Foot;
        }

        /// <summary>A foot host's share of its speed on a grade (rise over run, positive uphill): Tobler's ratio climbing
        /// (0.84 at 5 %, 0.70 at 10 %, 0.50 at 20 %, 0.35 at 30 %); descending never above 1 (1.0 down to -10 %, 0.70 at -20 %):
        /// a column does not run downhill.</summary>
        public static float SlopeG(float grade)
        {
            if (float.IsNaN(grade)) return 1f;
            double ratio = Math.Exp(-3.5 * Math.Abs(grade + 0.05)) / Math.Exp(-3.5 * 0.05);
            return (float)Math.Min(1.0, ratio);
        }

        /// <summary>A foot host's share on a ground class, off the road.</summary>
        public static float GroundG(Ground ground)
        {
            switch (ground)
            {
                case Ground.Forest: return ForestG;
                case Ground.Marsh: return MarshG;
                case Ground.Dunes: return DunesG;
                case Ground.Rock: return RockG;
                default: return 1f;
            }
        }

        private static Effect EffectOf(Ground ground) =>
            ground == Ground.Forest ? Effect.Forest : ground == Ground.Marsh ? Effect.Marsh : ground == Ground.Dunes ? Effect.Dunes : Effect.Rock;

        /// <summary>The factor on a party's speed: the product, over the ground, the slope along its heading and lying snow, of
        /// 1 - k x (1 - g), held to 0.25-1.10.
        /// <para>On a road the road is the ground: the class is ignored, the caller gives the road's own grade, and lying snow
        /// is trodden (0.9). nativeForest: native has already taken its 20 % for a Forest face here, so only the extra
        /// (k - 1) x 0.2 of a kind that feels forest more is taken. nativeDesert: native has taken its 10 % for a Desert or
        /// Dune face, which is given back before the dunes' own.</para></summary>
        public static float Factor(Kind kind, Ground ground, float grade, bool lyingSnow, bool onRoad, bool nativeForest, bool nativeDesert)
        {
            float f = 1f;
            if (!onRoad && ground != Ground.Open && ground != Ground.Settlement)
            {
                float k = K(kind, EffectOf(ground));
                if (ground == Ground.Forest && nativeForest) f *= 1f - Math.Max(0f, k - 1f) * (1f - ForestG);
                else if (ground == Ground.Dunes && nativeDesert) f *= (1f - k * (1f - DunesG)) / FlatDesertG;
                else f *= 1f - k * (1f - GroundG(ground));
            }
            f *= 1f - K(kind, Effect.Slope) * (1f - SlopeG(grade));
            if (lyingSnow) f *= 1f - K(kind, Effect.Snow) * (1f - (onRoad ? SnowOnRoadG : SnowOffRoadG));
            return Math.Max(Least, Math.Min(Most, f));
        }

        /// <summary>The factor at a point of the raster for a party heading (hx, hy), off the road (a road's caller passes its
        /// own grade to <see cref="Factor"/>).</summary>
        public static float FactorAt(GoingRaster raster, float x, float y, float hx, float hy, Kind kind, Season season, bool nativeForest, bool nativeDesert) =>
            Factor(kind, raster.GroundAt(x, y), raster.GradeAlong(x, y, hx, hy), raster.LyingSnow(x, y, season), false, nativeForest, nativeDesert);

        /// <summary>Metres of open flat ground that take as long as this path off the road: each stretch of step m (50) divided
        /// by the going at its middle (4.2). xs and ys: the path's corners, n of them.</summary>
        public static float TimeOnGoing(GoingRaster raster, float[] xs, float[] ys, int n, Kind kind, Season season, float step = 50f)
        {
            float total = 0f;
            for (int i = 0; i + 1 < n; i++)
            {
                float dx = xs[i + 1] - xs[i], dy = ys[i + 1] - ys[i];
                float length = (float)Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-4f) continue;
                int parts = Math.Max(1, (int)Math.Ceiling(length / step));
                float part = length / parts;
                for (int p = 0; p < parts; p++)
                {
                    float t = (p + 0.5f) / parts;
                    total += part / FactorAt(raster, xs[i] + dx * t, ys[i] + dy * t, dx, dy, kind, season, false, false);
                }
            }
            return total;
        }

        /// <summary>RoadRouting's rule (4.2): the road route is taken when its time is within the slack of the off-road way's.
        /// Blind (as shipped in 0.1) the off-road way's time is its length and the slack 1.15.</summary>
        public static bool TakesRoad(float roadTime, float offRoadTime, float slack) => roadTime <= offRoadTime * slack;

        /// <summary>Where there is no going raster: the off-road way's time as its length times this. The straight way between
        /// two gates takes x1.27 its length on the going (median; cwe_naval_hyw, road_route_census.py, 2026-11-14).</summary>
        public const float BlindGoing = 1.27f;

        public static float RoadSlack(bool caravan) => caravan ? MarchDay.CaravanRoadSlack : MarchDay.HostRoadSlack;

        /// <summary>march_route_going: whether a party takes the road. offRoadOnGoing: its off-road way's time on the going
        /// (<see cref="TimeOnGoing"/>), or negative when the world has no going raster (then its length x <see cref="BlindGoing"/>).</summary>
        public static bool TakesRoad(float roadTime, float offRoadLength, float offRoadOnGoing, bool caravan) =>
            TakesRoad(roadTime, offRoadOnGoing >= 0f ? offRoadOnGoing : offRoadLength * BlindGoing, RoadSlack(caravan));
    }
}
