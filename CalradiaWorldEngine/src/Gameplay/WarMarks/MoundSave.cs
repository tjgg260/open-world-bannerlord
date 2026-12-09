using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.WarMarks
{
    /// <summary>
    /// The battle mounds' save string (BattleMounds.SyncData's format, moved here unchanged so tools/tests can check it):
    /// "id|x|y|born|attackers|defenders;" per battle, numbers in the invariant culture ("R": they read back exactly). A row
    /// with fewer than six fields or an unreadable position or time is skipped on load; unreadable counts read as 0.
    /// </summary>
    public static class MoundSave
    {
        public struct Row
        {
            public string Id;
            public float X, Y;
            public double Born;
            public int Attackers, Defenders;
        }

        public static string Write(IEnumerable<Row> rows)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            foreach (Row e in rows)
                sb.Append(e.Id).Append('|').Append(e.X.ToString("R", inv)).Append('|').Append(e.Y.ToString("R", inv)).Append('|').Append(e.Born.ToString("R", inv))
                  .Append('|').Append(e.Attackers).Append('|').Append(e.Defenders).Append(';');
            return sb.ToString();
        }

        public static List<Row> Parse(string saved)
        {
            var rows = new List<Row>();
            var cult = CultureInfo.InvariantCulture;
            foreach (string row in (saved ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = row.Split('|');
                if (f.Length < 6 || !float.TryParse(f[1], NumberStyles.Float, cult, out float x) || !float.TryParse(f[2], NumberStyles.Float, cult, out float y) ||
                    !double.TryParse(f[3], NumberStyles.Float, cult, out double born)) continue;
                int.TryParse(f[4], out int a);
                int.TryParse(f[5], out int d);
                rows.Add(new Row { Id = f[0], X = x, Y = y, Born = born, Attackers = a, Defenders = d });
            }
            return rows;
        }
    }
}
