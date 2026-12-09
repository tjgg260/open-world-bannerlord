using System;
using System.Collections.Generic;
using System.Threading;

namespace CalradiaWorldEngine.Gameplay.Sight
{
    /// <summary>
    /// The sight rules (tools/design/LINE_OF_SIGHT.md 3.2-3.4): one answer to "can A see B" for the player, scouts and AI parties,
    /// over <see cref="SightRaster"/>. No game types (the xUnit project compiles this file); no allocation in the checks, so any
    /// thread may call them.
    /// </summary>
    public static class SightRules
    {
        /// <summary>Metres of dense wood that thin a sight line to 1/e.</summary>
        public const float ForestMetres = 50f;
        /// <summary>A sight line lower than this above the ground is in the trees.</summary>
        public const float Canopy = 15f;
        /// <summary>A target stands "in forest" from this tree density (native's -30 % then applies).</summary>
        public const float InForestDensity = 0.3f, InForestFactor = 0.7f;
        /// <summary>Height advantage: +1 % range per 2.5 m above the target's ground, at most +50 %.</summary>
        public const float VantageMetres = 250f, VantageMax = 0.5f;
        /// <summary>Hysteresis: sight is gained at a score of 1 and kept down to 0.85; lost after this many failed checks in a row.</summary>
        public const float Gain = 1f, Keep = 0.85f;
        public const int MissesToLose = 2;

        // ------------------------------------------------------------------ eyes and targets

        public const float EyeFoot = 1.7f, EyeMounted = 2.5f, EyeTownWall = 14f, EyeCastleKeep = 18f, EyeTower = 15f;
        public const float TopFoot = 1.8f, TopRider = 2.6f, TopBanner = 5f, TopDust = 15f, TopSmoke = 25f, TopMast = 18f;
        /// <summary>A host raises dust when it has this many riders or this many men, moving, by day, on dry open ground.</summary>
        public const int DustRiders = 60, DustMen = 300;

        /// <summary>What there is to see of a party.</summary>
        public struct Target
        {
            public int Men, Riders;
            public bool Banner, Moving, Camp, Ship, Fighting;
        }

        /// <summary>The highest thing a watcher could see of the target, above its ground (m).</summary>
        public static float TargetTop(in Target t, bool day, bool dry, bool inForest)
        {
            float top = t.Riders > 0 ? TopRider : TopFoot;
            if (t.Banner) top = Math.Max(top, TopBanner);
            if (t.Ship) top = Math.Max(top, TopMast);
            if (day && dry && !inForest && (t.Moving || t.Fighting) && (t.Riders >= DustRiders || t.Men >= DustMen)) top = Math.Max(top, TopDust);
            if (day && t.Camp) top = Math.Max(top, TopSmoke);
            return top;
        }

        // ------------------------------------------------------------------ range

        /// <summary>Light 0-1 for sight: 1 by day; at night 0.3 moonless up to 0.5 under a full moon; twilight ramps with the
        /// sky's darkness (0 day .. 1 night).</summary>
        public static float Light(float darkness, float moon01)
        {
            float night = 0.3f + 0.2f * Clamp01(moon01);
            return 1f + (night - 1f) * Clamp01(darkness);
        }

        /// <summary>Rain and snow (0-1 each) shorten sight; fog is already in the native range (Weather/ModelPatches).</summary>
        public static float Weather(float rain01, float snow01) => Math.Max(0.3f, 1f - 0.2f * Clamp01(rain01) - 0.3f * Clamp01(snow01));

        /// <summary>Height advantage of the eye over the target's ground.</summary>
        public static float Vantage(float eyeZ, float targetGroundZ) => 1f + Math.Min(VantageMax, Math.Max(0f, eyeZ - targetGroundZ) / VantageMetres);

        /// <summary>Native's size rule (DefaultMapVisibilityModel): clamp(1.1 - 0.5 e^(-n/200), 0, 1).</summary>
        public static float Size(int men) => Clamp01(1.1f - 0.5f * (float)Math.Exp(-Math.Max(0, men) / 200f));

        /// <summary>The range (m) at which this watcher sees this target in the open: the day range (native's spotting range at
        /// its day base, in metres) times light, weather, vantage and size, and native's -30 % for a target in forest. A camp's
        /// fires show at night as by day.</summary>
        public static float Range(float dayRange, float light, float weather, float vantage, int men, bool targetInForest, bool litCamp)
        {
            float l = litCamp ? 1f : light;
            return Math.Max(0f, dayRange) * l * weather * vantage * Size(men) * (targetInForest ? InForestFactor : 1f);
        }

        /// <summary>Heard without sight: a fight 600 m, a host of 200+ 300 m, riders 150 m, men on foot 60 m.</summary>
        public static float HearMetres(int men, int riders, bool fighting) => fighting ? 600f : men >= 200 ? 300f : riders > 0 ? 150f : men > 0 ? 60f : 0f;

        // ------------------------------------------------------------------ the ray

        /// <summary>
        /// The sight line from an eye (eyeAbove metres over the ground at ex, ey) to the target's top (topAbove over the ground
        /// at tx, ty). False if terrain or a wall stands above the line, or the trees under the line thin it below minT.
        /// Samples are spaced evenly (at most half a cell apart) and the same both ways, so with equal eyes and tops A sees B
        /// exactly when B sees A. The half cell next to each end is not sampled (the eye's and the target's own ground).
        /// Each end stands on the higher of its own ground and the ground half a cell toward the other end: the map averages a
        /// sharp crest with its reverse slope, and a man standing on the crest must not sink below the crest cell beside him
        /// (SightTests.Crest_TargetOnTopIsSeen_BehindTheCrestIsNot caught it). The same both ways, so symmetry holds.
        /// </summary>
        public static bool Ray(SightRaster r, float ex, float ey, float eyeAbove, float tx, float ty, float topAbove, float minT,
                               out float transmission, out int steps)
        {
            transmission = 1f;
            steps = 0;
            float dx = tx - ex, dy = ty - ey;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            float half = r.Cell * 0.5f;
            if (d <= half) return true;
            float ux = dx / d * half, uy = dy / d * half;
            float ez = Math.Max(r.HeightAt(ex, ey), r.HeightAt(ex + ux, ey + uy)) + eyeAbove;
            float tz = Math.Max(r.HeightAt(tx, ty), r.HeightAt(tx - ux, ty - uy)) + topAbove;
            int n = (int)Math.Ceiling(d / half);
            float segment = d / n;
            float thin = segment / ForestMetres;
            for (int k = 1; k < n; k++)
            {
                float s = segment * k;
                if (s < half || d - s < half) continue;
                float f = s / d;
                float x = ex + dx * f, y = ey + dy * f;
                steps++;
                byte c = r.CoverAt(x, y);
                float ground = r.HeightAt(x, y);
                float line = ez + (tz - ez) * f;
                if (ground + SightRaster.BuiltHeight(c) > line) return false;
                if (c > 0 && c <= SightRaster.MaxTree && line < ground + Canopy)
                {
                    transmission *= (float)Math.Exp(-SightRaster.TreeDensity(c) * thin);
                    if (transmission < minT) return false;
                }
            }
            return true;
        }

        /// <summary>The score of a sighting: range x thinning / distance (1 or more is seen).</summary>
        public static float Score(float range, float transmission, float distance) => distance <= 0.01f ? float.MaxValue : range * transmission / distance;

        /// <summary>One check: can the eye see the target now. wasSeen keeps a sighting down to <see cref="Keep"/>.</summary>
        public static bool Sees(SightRaster r, float ex, float ey, float eyeAbove, float tx, float ty, float topAbove, float range, bool wasSeen,
                                out float score, out int steps)
        {
            score = 0f;
            steps = 0;
            float dx = tx - ex, dy = ty - ey;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            float need = wasSeen ? Keep : Gain;
            if (!(range > 0f) || d * need > range) return false;   // (too far even in the open)
            if (!Ray(r, ex, ey, eyeAbove, tx, ty, topAbove, need * d / range, out float t, out steps)) return false;
            score = Score(range, t, d);
            return score >= need;
        }

        /// <summary>Whether a party stands in forest (the cover under it).</summary>
        public static bool InForest(SightRaster r, float x, float y) => SightRaster.TreeDensity(r.CoverAt(x, y)) >= InForestDensity;

        // ------------------------------------------------------------------ seen, lost

        /// <summary>A watcher's hold on a target: seen with hysteresis (gain at 1, keep to 0.85, lost after two misses).</summary>
        public struct Contact
        {
            public bool Seen;
            public byte Misses;
        }

        /// <summary>Folds one check into the contact; true while seen.</summary>
        public static bool Update(ref Contact c, bool clear, float score)
        {
            if (!c.Seen)
            {
                if (clear && score >= Gain)
                {
                    c.Seen = true;
                    c.Misses = 0;
                }
                return c.Seen;
            }
            if (clear && score >= Keep) c.Misses = 0;
            else if (++c.Misses >= MissesToLose)
            {
                c.Seen = false;
                c.Misses = 0;
            }
            return c.Seen;
        }

        // ------------------------------------------------------------------ words

        /// <summary>A rough count of men, sharper with Scouting (skill 0-1): to 10 from 0.66, to 25 from 0.33, else in words.</summary>
        public static string RoughCount(int men, float skill01)
        {
            if (men <= 0) return "no one";
            if (skill01 >= 0.66f) return men < 10 ? $"{men} men" : $"about {Math.Max(10, (int)Math.Round(men / 10.0) * 10)} men";
            if (skill01 >= 0.33f) return men < 25 ? "a score or so" : $"about {Math.Max(25, (int)Math.Round(men / 25.0) * 25)} men";
            return men < 10 ? "a handful" : men < 30 ? "a score or so" : men < 100 ? "dozens" : men < 300 ? "a hundred or more" : men < 1000 ? "several hundred" : "a thousand or more";
        }

        private static readonly string[] Points = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        /// <summary>The compass point of a direction (x east, y north).</summary>
        public static string Compass(float dx, float dy)
        {
            double a = Math.Atan2(dx, dy) * 180.0 / Math.PI;
            if (a < 0) a += 360.0;
            return Points[(int)Math.Round(a / 45.0) % 8];
        }

        // ------------------------------------------------------------------ scouts' crest

        /// <summary>The best place to look from near (cx, cy): of the centre and 8 points at radius, the highest ground, less
        /// for trees (a scout in a wood sees nothing). Ties keep the centre.</summary>
        public static void BestCrest(SightRaster r, float cx, float cy, float radius, out float x, out float y)
        {
            x = cx;
            y = cy;
            float best = Lookout(r, cx, cy);
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4.0;
                float px = cx + radius * (float)Math.Sin(a), py = cy + radius * (float)Math.Cos(a);
                float v = Lookout(r, px, py);
                if (v > best + 0.5f) { best = v; x = px; y = py; }
            }
        }

        private static float Lookout(SightRaster r, float x, float y) => r.HeightAt(x, y) - 40f * SightRaster.TreeDensity(r.CoverAt(x, y));

        private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    }

    /// <summary>
    /// The AI's answers, kept a while (LINE_OF_SIGHT.md 5): one long a slot holding (watcher, target, time, seen), written and
    /// read atomically, so worker threads may share it without locks. A torn or stale slot is just a miss. Time is in tenths
    /// of a second (23 bits, wraps after about nine days).
    /// </summary>
    public sealed class SightPairCache
    {
        private const long IdMask = 0xFFFFF, StampMask = 0x7FFFFF;
        private readonly long[] _slots;
        private readonly int _mask;

        public SightPairCache(int slots)
        {
            int n = 1;
            while (n < slots) n <<= 1;
            _slots = new long[n];
            _mask = n - 1;
        }

        public int Slots => _slots.Length;

        private int Index(int a, int b) => (int)((uint)(a * 73856093 ^ b * 19349663) & (uint)_mask);

        private static long Pack(int a, int b, int stamp, bool seen) =>
            ((long)a & IdMask) | (((long)b & IdMask) << 20) | (((long)stamp & StampMask) << 40) | (seen ? 1L << 63 : 0L);

        /// <summary>The kept answer for (a sees b), if written within maxAge tenths of a second.</summary>
        public bool TryGet(int a, int b, int now, int maxAge, out bool seen)
        {
            seen = false;
            long v = Volatile.Read(ref _slots[Index(a, b)]);
            if (v == 0L || (v & IdMask) != (a & IdMask) || ((v >> 20) & IdMask) != (b & IdMask)) return false;
            int stamp = (int)((v >> 40) & StampMask);
            int age = (int)((now - stamp) & StampMask);
            if (age > maxAge) return false;
            seen = v < 0L;
            return true;
        }

        public void Put(int a, int b, int now, bool seen) => Volatile.Write(ref _slots[Index(a, b)], Pack(a, b, now, seen));

        public void Clear() => Array.Clear(_slots, 0, _slots.Length);
    }

    /// <summary>Where a party was last seen or heard (LINE_OF_SIGHT.md 3.4).</summary>
    public struct LastKnown
    {
        public float X, Y, HeadingX, HeadingY;
        public int Men;
        public double Hours;
        public bool Heard;
    }

    /// <summary>The player's last-known book: one record a party, replaced by each new sighting, dropped after a day or when
    /// the book is full (oldest first).</summary>
    public sealed class LastKnownBook<TKey>
    {
        private readonly Dictionary<TKey, LastKnown> _book = new Dictionary<TKey, LastKnown>();
        private readonly List<TKey> _drop = new List<TKey>();
        public readonly int Capacity;
        public readonly double KeepHours;

        public LastKnownBook(int capacity = 400, double keepHours = 24.0)
        {
            Capacity = capacity;
            KeepHours = keepHours;
        }

        public int Count => _book.Count;
        public IEnumerable<KeyValuePair<TKey, LastKnown>> All => _book;

        public void Note(TKey key, LastKnown k)
        {
            if (_book.TryGetValue(key, out LastKnown old) && k.Heard && !old.Heard && k.Hours - old.Hours < 0.05) return;   // (a sound doesn't blur a fresh sighting)
            _book[key] = k;
            if (_book.Count > Capacity) Trim(k.Hours, true);
        }

        public bool TryGet(TKey key, out LastKnown k) => _book.TryGetValue(key, out k);

        public void Forget(TKey key) => _book.Remove(key);

        /// <summary>Drops records older than a day (and, when full, the oldest until it fits).</summary>
        public void Trim(double now, bool full = false)
        {
            _drop.Clear();
            foreach (var kv in _book) if (now - kv.Value.Hours > KeepHours) _drop.Add(kv.Key);
            foreach (TKey k in _drop) _book.Remove(k);
            while (full && _book.Count > Capacity)
            {
                TKey oldest = default;
                double at = double.MaxValue;
                foreach (var kv in _book) if (kv.Value.Hours < at) { at = kv.Value.Hours; oldest = kv.Key; }
                _book.Remove(oldest);
            }
        }
    }
}
