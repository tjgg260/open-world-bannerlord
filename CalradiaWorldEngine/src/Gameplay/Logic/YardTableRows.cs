using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// yard_planned_table: the drinkers' table of a shut tavern's yard (alive_tavern_yard) as a row of the world's own data, planned offline from the navmesh faces that exist
    /// before the door (tools/world/yard_table_plan.py), instead of searched for at run time (four tries found no ground before Sargot's door in run 20261124_201538: the
    /// forecourt's navmesh is patches between furniture). File <c>yard_tables_&lt;scene&gt;.tsv</c>, tab separated, # comments:
    /// <code>settlement  location  door_x  door_y  table_x  table_y  [note]</code> in the world's scene metres. A row is matched by its door's place (within <see cref="Match"/> m),
    /// so a world whose door moved takes no stale row. Pure: the xUnit project compiles it (YardTableRowsTests).
    /// </summary>
    public static class YardTableRows
    {
        public sealed class Row
        {
            public string Settlement, Location;
            public float DoorX, DoorY, TableX, TableY;
        }

        /// <summary>A row belongs to a door when its door lies within this many metres of the game's.</summary>
        public const float Match = 0.6f;

        /// <summary>The rows of a file's lines; a line that does not parse is added to <paramref name="bad"/> (with why) and skipped.</summary>
        public static List<Row> Read(IEnumerable<string> lines, List<string> bad)
        {
            var rows = new List<Row>();
            if (lines == null) return rows;
            int n = 0;
            foreach (string raw in lines)
            {
                n++;
                string line = raw?.TrimEnd('\r', '\n');
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                string[] f = line.Split('\t');
                if (f.Length < 6) { bad?.Add($"line {n}: {f.Length} columns, 6 wanted"); continue; }
                if (!F(f[2], out float dx) || !F(f[3], out float dy) || !F(f[4], out float tx) || !F(f[5], out float ty)) { bad?.Add($"line {n}: a coordinate is not a number"); continue; }
                rows.Add(new Row { Settlement = f[0], Location = f[1], DoorX = dx, DoorY = dy, TableX = tx, TableY = ty });
            }
            return rows;
        }

        /// <summary>The planned table for the door at (doorX, doorY), or false when no row's door is within <see cref="Match"/> m of it.</summary>
        public static bool TryFind(IEnumerable<Row> rows, float doorX, float doorY, out float tableX, out float tableY)
        {
            tableX = tableY = 0f;
            Row best = null;
            float bd = Match * Match;
            if (rows != null)
            {
                foreach (Row r in rows)
                {
                    float d = (r.DoorX - doorX) * (r.DoorX - doorX) + (r.DoorY - doorY) * (r.DoorY - doorY);
                    if (d <= bd) { bd = d; best = r; }
                }
            }
            if (best == null) return false;
            tableX = best.TableX;
            tableY = best.TableY;
            return true;
        }

        private static bool F(string s, out float v) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
