using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CalradiaWorldEngine.Gameplay.PopIn
{
    /// <summary>
    /// The pop-in gate's count per kind of thing (R-129; the audit of 2026-11-27, popin 3 / tests 1): every spawn and despawn PopLog checks, by kind --
    /// party, townsfolk, field gang, animal, flock, ship, camp, torch, track, flora cell, piece, stand-in, far shell -- how many there were, how many
    /// were seen (in the camera's cone and at least 4 px tall: a change there is a pop unless it fades), how many of those faded, and how many were
    /// POPs (seen, not faded, not behind anything). A "0 POP" from the gate then says which kinds it looked at. No game types (PopTallyTests).
    /// </summary>
    public sealed class PopTally
    {
        private sealed class Row
        {
            public int Spawns, Despawns, Seen, Faded, Pops;
            public float NearestPopM = float.MaxValue;
        }

        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>(StringComparer.Ordinal);
        private readonly List<string> _order = new List<string>();

        public int Events { get; private set; }
        public int Pops { get; private set; }

        /// <summary>One checked event. <paramref name="seen"/>: in view and big enough; <paramref name="faded"/>: its change fades;
        /// <paramref name="pop"/>: seen, not faded and not occluded (the gate's POP).</summary>
        public void Add(string kind, bool spawn, bool seen, bool faded, bool pop, float distanceM)
        {
            if (kind == null) kind = "?";
            if (!_rows.TryGetValue(kind, out Row r))
            {
                r = new Row();
                _rows[kind] = r;
                _order.Add(kind);
            }
            if (spawn) r.Spawns++; else r.Despawns++;
            Events++;
            if (seen) r.Seen++;
            if (seen && faded) r.Faded++;
            if (pop)
            {
                r.Pops++;
                Pops++;
                if (distanceM < r.NearestPopM) r.NearestPopM = distanceM;
            }
        }

        public int EventsOf(string kind) => _rows.TryGetValue(kind ?? "?", out Row r) ? r.Spawns + r.Despawns : 0;
        public int PopsOf(string kind) => _rows.TryGetValue(kind ?? "?", out Row r) ? r.Pops : 0;
        public int Kinds => _rows.Count;

        /// <summary>The kinds seen so far, in the order they first came.</summary>
        public IList<string> KindsSeen => _order.AsReadOnly();

        public void Clear()
        {
            _rows.Clear();
            _order.Clear();
            Events = Pops = 0;
        }

        /// <summary>One line per kind ("animal: 12 in, 9 out, 4 seen (1 faded), 3 POP, nearest 140 m"), in a fixed order: the kinds the caller names first
        /// (a kind named but never met says "none"), then any others as they came.</summary>
        public string Table(IList<string> kinds = null)
        {
            var sb = new StringBuilder();
            var done = new HashSet<string>(StringComparer.Ordinal);
            if (kinds != null)
                foreach (string k in kinds)
                {
                    if (!done.Add(k)) continue;
                    Line(sb, k);
                }
            foreach (string k in _order)
                if (done.Add(k)) Line(sb, k);
            sb.Append(string.Format(CultureInfo.InvariantCulture, "all: {0} events, {1} POP", Events, Pops));
            return sb.ToString();
        }

        private void Line(StringBuilder sb, string k)
        {
            if (!_rows.TryGetValue(k, out Row r))
            {
                sb.Append(k).Append(": none\n");
                return;
            }
            sb.Append(string.Format(CultureInfo.InvariantCulture, "{0}: {1} in, {2} out, {3} seen ({4} faded), {5} POP", k, r.Spawns, r.Despawns, r.Seen, r.Faded, r.Pops));
            if (r.Pops > 0) sb.Append(string.Format(CultureInfo.InvariantCulture, ", nearest {0:F0} m", r.NearestPopM));
            sb.Append('\n');
        }
    }
}
