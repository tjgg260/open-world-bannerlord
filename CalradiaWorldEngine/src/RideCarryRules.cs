using System;
using System.Collections.Generic;
using System.Text;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The ride's "ridecarry" test word (R-121, light-4, 2026-11-24): per 360 m window, what the settlement loader holds, from its
    /// own records (no scene walk, unlike rootcensus's 0.3-0.5 s census). Asked by the relay after run 20261124_124122: its
    /// 3.6-5.4 km stretch drew 31-37k render objects a frame against 14k for a standing frameab at the same spot (20261124_135514).
    /// From the logs, the live piece count stays flat (1.4-2.1k, no leak), and the extra ~15k objects come and go with town_B5:
    /// loaded at 2,496 m (12:27:55), held while the rider is between StreamIn 2,500 m and StreamOut 3,200 m, removed 12:32:31. A
    /// standing view placed there never loads it. This line names such units: "held" is a unit beyond its load radius but
    /// inside its removal radius, which only a moving player has.
    /// </summary>
    internal static class RideCarryRules
    {
        /// <summary>One streamed unit with live pieces: its id, whether it is a battle tile or flora cell, its distance from the
        /// player, its load radius, and its live piece groups.</summary>
        internal struct Unit
        {
            public string Id;
            public bool Tile;
            public float Dist, InM;
            public int Groups;
            public bool Hidden;   // stream_margin_standin_m: its pieces hidden behind its stand-in
        }

        /// <summary>"ridecarry: U units live, P pieces (T tile, O other); held by the margin H units, Q pieces: a (n, d m), ..."
        /// with the top units held, by pieces, then id.</summary>
        public static string Line(IEnumerable<Unit> units, int top = 3)
        {
            int n = 0, pieces = 0, tiles = 0, heldN = 0, heldP = 0, hidN = 0, hidP = 0;
            var held = new List<Unit>();
            foreach (Unit u in units)
            {
                if (u.Groups <= 0) continue;
                n++;
                pieces += u.Groups;
                if (u.Tile) tiles += u.Groups;
                if (u.Hidden) { hidN++; hidP += u.Groups; }
                if (u.Dist > u.InM)
                {
                    heldN++;
                    heldP += u.Groups;
                    held.Add(u);
                }
            }
            held.Sort((a, b) => a.Groups != b.Groups ? b.Groups.CompareTo(a.Groups) : string.CompareOrdinal(a.Id, b.Id));
            var sb = new StringBuilder();
            sb.Append("ridecarry: ").Append(n).Append(" units live, ").Append(pieces).Append(" pieces (").Append(tiles)
              .Append(" tile, ").Append(pieces - tiles).Append(" other); held by the margin ").Append(heldN).Append(" units, ")
              .Append(heldP).Append(" pieces");
            for (int i = 0; i < held.Count && i < top; i++)
                sb.Append(i == 0 ? ": " : ", ").Append(held[i].Id).Append(" (").Append(held[i].Groups).Append(", ")
                  .Append(Math.Round(held[i].Dist)).Append(" m, in ").Append(Math.Round(held[i].InM)).Append(held[i].Hidden ? ", stand-in" : "").Append(')');
            if (hidN > 0) sb.Append("; behind their stand-in (stream_margin_standin_m) ").Append(hidN).Append(" units, ").Append(hidP).Append(" pieces");
            return sb.ToString();
        }
    }
}
