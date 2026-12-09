using System;
using System.Collections.Generic;
using System.Globalization;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>One real robbery on the campaign map: a village's party or a caravan beaten by bandits.</summary>
    public sealed class Robbery
    {
        /// <summary>Scene metres, and the campaign day.</summary>
        public float X, Y;
        public double Day;
        /// <summary>villagers or caravan; whose (a settlement's id); and the robbers' camp (a hideout's id), empty when it isn't known.</summary>
        public string Kind = "", Home = "", Camp = "";
        /// <summary>The id of the news of it (Knowledge), 0 when there is none.</summary>
        public int News;

        /// <summary>The same every time for the same robbery, saved or not: when and where it was, as its saved row writes them (a rounded number reads back
        /// as itself; a cut one, 12.96 saved as 13.0, would not).</summary>
        public string Id => string.Join("_", "rob", Day.ToString("F3", CultureInfo.InvariantCulture), X.ToString("F1", CultureInfo.InvariantCulture), Y.ToString("F1", CultureInfo.InvariantCulture));

        public string Row()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            return string.Join("|", X.ToString("F1", inv), Y.ToString("F1", inv), Day.ToString("F3", inv), Kind, Home, Camp, News.ToString(inv));
        }

        public static Robbery Parse(string row)
        {
            string[] f = (row ?? "").Split('|');
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (f.Length < 6 || !float.TryParse(f[0], NumberStyles.Float, inv, out float x) || !float.TryParse(f[1], NumberStyles.Float, inv, out float y)
                || !double.TryParse(f[2], NumberStyles.Float, inv, out double day)) return null;
            int news = 0;
            if (f.Length >= 7) int.TryParse(f[6], NumberStyles.Integer, inv, out news);
            return new Robbery { X = x, Y = y, Day = day, Kind = f[3], Home = f[4], Camp = f[5], News = news };
        }
    }

    /// <summary>
    /// R-125 (tools/design/LIVING_LAND.md section 11): the real robberies of the last days, for the meetings that speak of one. Nothing here makes one:
    /// the campaign does. Kept for <see cref="KeepDays"/> days and at most <see cref="Keep"/>, oldest out first (S5's two-year log has 1.4 a day
    /// within 8 km of Sargot, and 7.4 a day over the whole map). No game types: the xUnit project compiles it (LandMeetTests).
    /// </summary>
    public sealed class RobberyLog
    {
        public const int Keep = 150;
        public const double KeepDays = 12.0;
        private readonly List<Robbery> _all = new List<Robbery>();

        public int Count => _all.Count;
        public IReadOnlyList<Robbery> All => _all;

        public void Add(Robbery r, double now)
        {
            if (r == null) return;
            _all.Add(r);
            Trim(now);
        }

        public void Trim(double now)
        {
            _all.RemoveAll(r => now - r.Day > KeepDays);
            if (_all.Count > Keep) _all.RemoveRange(0, _all.Count - Keep);
        }

        /// <summary>The freshest within reach and days; a robbery in the future (another save's clock) is none.</summary>
        public Robbery Near(float x, float y, float reach, double days, double now)
        {
            Robbery best = null;
            foreach (Robbery r in _all)
            {
                double ago = now - r.Day;
                if (ago < 0.0 || ago > days) continue;
                float dx = r.X - x, dy = r.Y - y;
                if (dx * dx + dy * dy > reach * reach) continue;
                if (best == null || r.Day > best.Day) best = r;
            }
            return best;
        }

        /// <summary>Those within reach and days, freshest first, into the caller's list.</summary>
        public void Fresh(float x, float y, float reach, double days, double now, List<Robbery> into)
        {
            into.Clear();
            foreach (Robbery r in _all)
            {
                double ago = now - r.Day;
                float dx = r.X - x, dy = r.Y - y;
                if (ago >= 0.0 && ago <= days && dx * dx + dy * dy <= reach * reach) into.Add(r);
            }
            into.Sort((a, b) => b.Day.CompareTo(a.Day));
        }

        /// <summary>The robbery this news is of; null if none, or it has been forgotten.</summary>
        public Robbery OfNews(int id)
        {
            if (id <= 0) return null;
            foreach (Robbery r in _all) if (r.News == id) return r;
            return null;
        }

        public List<string> Rows()
        {
            var o = new List<string>(_all.Count);
            foreach (Robbery r in _all) o.Add(r.Row());
            return o;
        }

        public void Load(IEnumerable<string> rows)
        {
            _all.Clear();
            foreach (string row in rows ?? new string[0])
            {
                Robbery r = Robbery.Parse(row);
                if (r != null) _all.Add(r);
            }
        }
    }
}
