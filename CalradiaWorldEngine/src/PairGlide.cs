using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// A pair run's camera ride (AutoTestPair, after its last shot), with no game types (tools/tests run it): "pairglide:x0,y0,x1,y1,up,speed"
    /// carries the camera along the line and reports the frame times per 360 m window; "pairglideset:key=v0|v1" rides once a value
    /// of that setting. Each pass holds still at its start for <see cref="Settle"/> seconds, uncounted.
    /// </summary>
    internal sealed class PairGlide
    {
        internal const float Settle = 25f, Window = 360f, ShortWindow = 36f;

        internal struct Step
        {
            public bool Over, PassStarted, WindowClosed;
            public int Pass;
            public string Value;            // the pass's value (null: as set)
            public float X, Y, From, To;
            public double[] Ms;             // the closed window's frames, sorted
        }

        internal readonly float X0, Y0, X1, Y1, Up, Speed, Length;
        internal readonly string Key;
        internal readonly string[] Values;
        private int _pass = -1, _window;
        internal int Pass => _pass;
        private float _hold, _done, _from;
        private readonly List<double> _ms = new List<double>();

        private PairGlide(float[] f, string set)
        {
            X0 = f[0]; Y0 = f[1]; X1 = f[2]; Y1 = f[3]; Up = f[4]; Speed = f[5];
            Length = (float)Math.Sqrt((X1 - X0) * (X1 - X0) + (Y1 - Y0) * (Y1 - Y0));
            int eq = set == null ? -1 : set.IndexOf('=');
            Key = eq > 0 ? set.Substring(0, eq) : null;
            Values = eq > 0 ? set.Substring(eq + 1).Split('|') : new string[] { null };
        }

        /// <summary>The ride the mode line asks for, or null (none, or not six numbers with a length and a speed).</summary>
        internal static PairGlide Parse(IEnumerable<string> arguments)
        {
            string line = arguments.FirstOrDefault(a => a.StartsWith("pairglide:", StringComparison.Ordinal));
            string set = arguments.FirstOrDefault(a => a.StartsWith("pairglideset:", StringComparison.Ordinal));
            if (line == null) return null;
            string[] w = line.Substring(10).Split(',');
            var f = new float[6];
            if (w.Length != 6) return null;
            for (int i = 0; i < 6; i++)
                if (!float.TryParse(w[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])) return null;
            var g = new PairGlide(f, set == null ? null : set.Substring(13));
            return g.Length > 1f && g.Speed > 0f ? g : null;
        }

        /// <summary>Whether the run ends once request k is up for count requests: past the last shot the ride comes first (2026-11-22:
        /// the run ended there and no ride ever started); a ride that threw moves k on once more and ends it.</summary>
        internal static bool Ends(int k, int count, bool ride)
        {
            return k > count || (k == count && !ride);
        }

        /// <summary>One frame of dt seconds that took ms (NaN: not measured).</summary>
        internal Step Tick(float dt, double ms)
        {
            var s = new Step();
            if (_pass < 0) Next(ref s);
            if (_pass >= Values.Length) { s.Over = true; s.Pass = _pass; return s; }
            s.Pass = _pass;
            s.Value = Values[_pass];
            bool holding = _hold > 0f;
            if (holding) _hold -= dt;
            else
            {
                if (!double.IsNaN(ms)) _ms.Add(ms);
                _done = Math.Min(Length, _done + Speed * Math.Min(dt, 0.1f));
            }
            float at = _done / Length;
            s.X = X0 + (X1 - X0) * at;
            s.Y = Y0 + (Y1 - Y0) * at;
            bool end = _done >= Length;
            float edge = (_window + 1) * Window;
            if (Length - edge < ShortWindow) edge = Length;     // (no window of a few frames at the end)
            if (!holding && (_done >= edge || end))
            {
                s.WindowClosed = true;
                s.From = _from;
                s.To = _done;
                _ms.Sort();
                s.Ms = _ms.ToArray();
                _ms.Clear();
                _from = _done;
                _window++;
            }
            if (end) Next(ref s);
            return s;
        }

        private void Next(ref Step s)
        {
            _pass++;
            _window = 0;
            _done = _from = 0f;
            _hold = Settle;
            _ms.Clear();
            s.PassStarted = _pass < Values.Length;
        }
    }
}
