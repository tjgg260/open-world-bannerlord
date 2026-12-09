using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>One row of a world's rooms table (interiors_in_buildings_&lt;world&gt;.tsv): where a settlement's room stands in its building.</summary>
    public sealed class RoomRow
    {
        /// <summary>"settlement|location", as InBuildings keys its rooms.</summary>
        public string Key = "";
        public float X, Y, Z, Yaw, Scale = 1f;
        /// <summary>The interior scene the placement was made for; null: the loader's own choice.</summary>
        public string Scene;
        /// <summary>An arena in its town's own ring (the ninth column "ring=cx,cy,ratio,rmax").</summary>
        public bool HasRing;
        public float RingCx, RingCy, RingRatio, RingRMax;
    }

    /// <summary>
    /// The rooms table's reader, apart from the game so the xUnit project compiles it (RoomRowsTests): settlement, location, x, y, z, yaw (radians), scale,
    /// optionally the scene and the ring column; '#' lines and blank lines skipped. interiors_extra_rows (0) adds a second file of the same shape whose rows
    /// apply only where the first has none for that room (<paramref name="onlyNew"/>), so a world's own row always wins.
    /// </summary>
    public static class RoomRows
    {
        /// <summary>
        /// Rows of a table's lines into <paramref name="into"/> by key. A row that cannot be read is named in <paramref name="bad"/> and skipped. A ring row is
        /// skipped when <paramref name="arenaInRing"/> is false (that arena stays a pocket). With <paramref name="onlyNew"/> a room already in
        /// <paramref name="into"/> keeps its row. Returns the rows taken.
        /// </summary>
        public static int Read(IEnumerable<string> lines, bool arenaInRing, Dictionary<string, RoomRow> into, bool onlyNew, List<string> bad)
        {
            int taken = 0;
            var inv = CultureInfo.InvariantCulture;
            foreach (string line in lines)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] t = line.Split('\t');
                if (t.Length < 7) continue;
                try
                {
                    bool ringRow = t.Length > 8 && t[8].Trim().StartsWith("ring=", StringComparison.Ordinal);
                    if (ringRow && !arenaInRing) continue;
                    var row = new RoomRow
                    {
                        Key = t[0] + "|" + t[1],
                        X = float.Parse(t[2], inv), Y = float.Parse(t[3], inv), Z = float.Parse(t[4], inv),
                        Yaw = float.Parse(t[5], inv), Scale = float.Parse(t[6], inv),
                    };
                    if (t.Length > 7 && t[7].Trim().Length > 0 && t[7].Trim() != "-") row.Scene = t[7].Trim();
                    if (ringRow)
                    {
                        string[] r = t[8].Trim().Substring(5).Split(',');
                        row.HasRing = true;
                        row.RingCx = float.Parse(r[0], inv);
                        row.RingCy = float.Parse(r[1], inv);
                        row.RingRatio = float.Parse(r[2], inv);
                        row.RingRMax = float.Parse(r[3], inv);
                    }
                    if (onlyNew && into.ContainsKey(row.Key)) continue;
                    into[row.Key] = row;
                    taken++;
                }
                catch (FormatException) { bad?.Add(line); }
                catch (IndexOutOfRangeException) { bad?.Add(line); }
            }
            return taken;
        }

        /// <summary>
        /// Where a room's exit marker stands in the world for a row: the room's local exit point (x, y, z in the interior's own frame) put through the row's yaw,
        /// scale and origin. The rooms gate's arithmetic for a row: the exit should stand on the building's door axis, inside, at the door's z.
        /// </summary>
        public static (float X, float Y, float Z) ExitInWorld(RoomRow row, float localX, float localY, float localZ)
        {
            double c = Math.Cos(row.Yaw), s = Math.Sin(row.Yaw);
            float lx = localX * row.Scale, ly = localY * row.Scale;
            return ((float)(row.X + lx * c - ly * s), (float)(row.Y + lx * s + ly * c), row.Z + localZ * row.Scale);
        }
    }
}
