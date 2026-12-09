using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>A point or direction as plain floats, so these rules have no game types (tools/tests compiles them).</summary>
    public readonly struct FellVec
    {
        public readonly float X, Y, Z;
        public FellVec(float x, float y, float z) { X = x; Y = y; Z = z; }
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public FellVec Normalized() { float l = Length; return l > 1e-9f ? new FellVec(X / l, Y / l, Z / l) : new FellVec(0f, 0f, 0f); }
        public static FellVec operator +(FellVec a, FellVec b) => new FellVec(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static FellVec operator -(FellVec a, FellVec b) => new FellVec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static FellVec operator *(FellVec a, float k) => new FellVec(a.X * k, a.Y * k, a.Z * k);
        public static float Dot(FellVec a, FellVec b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static FellVec Cross(FellVec a, FellVec b) => new FellVec(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    /// <summary>One felled cell tree as the save keeps it.</summary>
    public sealed class FelledRow
    {
        public string Cell, Kind;
        public float X, Y, Z;
        public double FellHours;   // campaign hours when it came down
    }

    /// <summary>
    /// Felling the mod's own cell trees (R-137, tree_felling; TREE_FELLING_STUDY.md). Pure: no game types (FellingRulesTests).
    /// - A tree's stable id: its flora cell, its kind and its position to 0.05 m (never the record's index: road clearing can
    ///   reorder a cell's records).
    /// - The save: one string, "@scene;cell,kind,x,y,z,hours;..." (Mounds' pattern), at most <see cref="MaxRows"/> trees (the
    ///   oldest go first). A row that names a tree this world does not have matches nothing and is harmless.
    /// - Regrowth by age, no state: a stump for <see cref="RegrowDays"/> days, then the entry is dropped and the tree comes back
    ///   the next time its cell streams in (out of sight, as every cell tree does).
    /// - The fall: scripted, no physics body: the trunk turns about its base away from the axe, easing in, to the pitch the ground
    ///   along it gives, with a short damped bounce.
    /// </summary>
    public static class FellingRules
    {
        public const float KeyStep = 0.05f;
        public const int MaxRows = 300;
        public const double RegrowDays = 84.0;   // four seasons of 21 days
        public const int MaxFallsAtOnce = 4;
        public const float ReachMetres = 2.6f;   // how near the trunk the player must stand for "Fell"
        public const float FacingCos = 0.75f;    // and how squarely he must face it (about 41 degrees)
        public const float BounceSeconds = 1.0f;
        public const float BounceRadians = 0.07f;

        public static string Key(string cell, string kind, float x, float y) =>
            (cell ?? "") + "|" + (kind ?? "") + "|" + Q(x).ToString(CultureInfo.InvariantCulture) + "|" + Q(y).ToString(CultureInfo.InvariantCulture);

        public static string Key(FelledRow r) => Key(r.Cell, r.Kind, r.X, r.Y);

        /// <summary>Without the cell streamer: a stump comes back within this of the player, unseen.</summary>
        public const float StumpNearMetres = 350f;
        /// <summary>A stump goes past this from the player (unseen), or with the cell streamer once its cell is out.</summary>
        public const float StumpFarMetres = 550f;

        public enum StumpMove { Keep, Place, Remove }

        /// <summary>A stump's step (every 2 s). With the cell streamer (cells true) the stump streams with its cell, as the tree
        /// would have: placed while its cell's trees are in (cells come in far off: the stump comes with the rest of the cell),
        /// taken away once the cell is out and it is unseen or past <see cref="StumpFarMetres"/>; a regrown one is not placed, and
        /// one standing stays until its cell goes (the tree itself only comes back on the cell's next read). Without it, the old
        /// rule: placed within <see cref="StumpNearMetres"/> unseen; gone far off or regrown, unseen.</summary>
        public static StumpMove StumpStep(bool has, bool cells, bool cellIn, bool regrown, bool hidden, float metres)
        {
            if (!has)
            {
                if (regrown) return StumpMove.Keep;
                bool place = cells ? cellIn : hidden && metres <= StumpNearMetres;
                return place ? StumpMove.Place : StumpMove.Keep;
            }
            bool go = cells ? !cellIn && (hidden || metres > StumpFarMetres) : (metres > StumpFarMetres || regrown) && hidden;
            return go ? StumpMove.Remove : StumpMove.Keep;
        }

        private static long Q(float v) => (long)Math.Round(v / KeyStep);

        /// <summary>A stable 0-1 number from a key (a stump's turn: the same stump stands the same way when it comes back).</summary>
        public static double Hash01(string key) => WoodChopRules.Hash(key ?? "") / (double)uint.MaxValue;

        // ---------------------------------------------------------------- the save

        public static string Write(string scene, IEnumerable<FelledRow> rows)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append('@').Append(Clean(scene)).Append(';');
            foreach (FelledRow r in rows)
                sb.Append(Clean(r.Cell)).Append(',').Append(Clean(r.Kind)).Append(',')
                  .Append(r.X.ToString("R", inv)).Append(',').Append(r.Y.ToString("R", inv)).Append(',').Append(r.Z.ToString("R", inv)).Append(',')
                  .Append(r.FellHours.ToString("R", inv)).Append(';');
            return sb.ToString();
        }

        private static string Clean(string s) => (s ?? "").Replace(";", "").Replace(",", "").Replace("@", "");

        /// <summary>The rows of a saved string and the scene it was written in; bad rows are skipped, never thrown on.</summary>
        public static List<FelledRow> Parse(string saved, out string scene)
        {
            scene = "";
            var rows = new List<FelledRow>();
            if (string.IsNullOrEmpty(saved)) return rows;
            var inv = CultureInfo.InvariantCulture;
            foreach (string part in saved.Split(';'))
            {
                if (part.Length == 0) continue;
                if (part[0] == '@') { scene = part.Substring(1); continue; }
                string[] f = part.Split(',');
                if (f.Length != 6 || f[0].Length == 0 || f[1].Length == 0) continue;
                if (!float.TryParse(f[2], NumberStyles.Float, inv, out float x) || !float.TryParse(f[3], NumberStyles.Float, inv, out float y)
                    || !float.TryParse(f[4], NumberStyles.Float, inv, out float z) || !double.TryParse(f[5], NumberStyles.Float, inv, out double h)) continue;
                if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z) || double.IsNaN(h)) continue;
                rows.Add(new FelledRow { Cell = f[0], Kind = f[1], X = x, Y = y, Z = z, FellHours = h });
            }
            return rows;
        }

        /// <summary>The ledger kept to its cap and its regrowth: grown-back trees dropped, then the oldest past MaxRows, one row a
        /// key (the newest fell wins).</summary>
        public static List<FelledRow> Trim(IEnumerable<FelledRow> rows, double nowHours)
        {
            var byKey = new Dictionary<string, FelledRow>();
            foreach (FelledRow r in rows)
            {
                if (Regrown(r, nowHours)) continue;
                string k = Key(r);
                if (!byKey.TryGetValue(k, out FelledRow had) || had.FellHours < r.FellHours) byKey[k] = r;
            }
            var list = new List<FelledRow>(byKey.Values);
            list.Sort((a, b) => b.FellHours.CompareTo(a.FellHours));   // newest first
            if (list.Count > MaxRows) list.RemoveRange(MaxRows, list.Count - MaxRows);
            list.Reverse();
            return list;
        }

        public static bool Regrown(FelledRow r, double nowHours) => nowHours - r.FellHours >= RegrowDays * 24.0;

        // ---------------------------------------------------------------- the blows and the fall

        /// <summary>Blows of the axe loop to bring a tree down, by its height: 5 for a sapling, up to 12 for a 28 m pine. At native's
        /// lumberjack pace, a swing every ~6.5 s (vc15 run 20261202_090545: 60 hand-counted blows in ~420 s), that is half a minute
        /// to a minute and a half of chopping. (8-24 was set for vc12's ~1.2 s swings, without the clip: up to 2.6 min at native's.)</summary>
        public static int BlowsToFell(float heightMetres)
        {
            if (float.IsNaN(heightMetres) || heightMetres < 0f) heightMetres = 0f;
            return Math.Max(5, Math.Min(12, 5 + (int)Math.Round(heightMetres / 4f)));
        }

        /// <summary>How long the fall takes to the ground: a free fall's sqrt(height) shape, 2.2 s for a 15 m tree.</summary>
        public static float FallSeconds(float heightMetres) => 2.2f * (float)Math.Sqrt(Math.Max(2f, heightMetres) / 15f);

        /// <summary>The way the tree goes: horizontally away from the man with the axe (east if he stands on the trunk).</summary>
        public static FellVec FallDirection(FellVec player, FellVec trunk)
        {
            var d = new FellVec(trunk.X - player.X, trunk.Y - player.Y, 0f);
            return d.Length < 1e-4f ? new FellVec(1f, 0f, 0f) : d.Normalized();
        }

        /// <summary>The angle from upright (radians) at which the trunk comes to rest, from ground heights sampled along the fall
        /// direction at even steps from the base (heights[0] = the base): lying along the ground, downhill past level, uphill short
        /// of it; kept within 0.6 rad of level.</summary>
        public static float RestAngle(float[] heights, float step)
        {
            if (heights == null || heights.Length < 2 || step <= 0f) return (float)Math.PI / 2f;
            // Least-squares slope of the samples, through the base.
            double num = 0, den = 0;
            for (int i = 1; i < heights.Length; i++)
            {
                double x = i * step, y = heights[i] - heights[0];
                num += x * y;
                den += x * x;
            }
            float slope = (float)Math.Atan(num / den);   // + uphill along the fall
            float rest = (float)Math.PI / 2f - slope;
            return Math.Max((float)Math.PI / 2f - 0.6f, Math.Min((float)Math.PI / 2f + 0.6f, rest));
        }

        /// <summary>The trunk's angle from upright at time t into the fall: an ease-in (t/T)^2 to the rest angle at T, then a
        /// small bounce that dies away over BounceSeconds. Done when t &gt;= T + BounceSeconds.</summary>
        public static float Angle(float t, float fallSeconds, float rest)
        {
            if (t <= 0f) return 0f;
            if (t < fallSeconds) { float u = t / fallSeconds; return rest * u * u; }
            float tau = t - fallSeconds;
            if (tau >= BounceSeconds) return rest;
            return rest - BounceRadians * (float)Math.Exp(-4.0 * tau) * (float)Math.Abs(Math.Sin(9.0 * tau));
        }

        public static bool Done(float t, float fallSeconds) => t >= fallSeconds + BounceSeconds;

        /// <summary>v turned by angle (radians) about a unit axis (Rodrigues).</summary>
        public static FellVec Rotate(FellVec v, FellVec axis, float angle)
        {
            float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
            return v * c + FellVec.Cross(axis, v) * s + axis * (FellVec.Dot(axis, v) * (1f - c));
        }

        /// <summary>The axis the trunk turns about to fall along dir: horizontal, at right angles to dir (up x dir).</summary>
        public static FellVec Axis(FellVec dir) => FellVec.Cross(new FellVec(0f, 0f, 1f), dir).Normalized();
    }

    /// <summary>The felled trees, as an immutable set the flora worker reads while the main thread may swap in a new one
    /// (TREE_FELLING_STUDY.md risk 5: never edited in place).</summary>
    public sealed class FelledSet
    {
        private readonly HashSet<string> _keys;
        public static readonly FelledSet Empty = new FelledSet(new List<FelledRow>());

        public FelledSet(IEnumerable<FelledRow> rows)
        {
            _keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (FelledRow r in rows) _keys.Add(FellingRules.Key(r));
        }

        public int Count => _keys.Count;
        public bool Contains(string cell, string kind, float x, float y) => _keys.Count > 0 && _keys.Contains(FellingRules.Key(cell, kind, x, y));
    }
}
