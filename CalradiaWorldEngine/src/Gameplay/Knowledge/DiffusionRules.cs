using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Knowledge
{
    /// <summary>
    /// One day's spread of one fact from place to place (KnowledgeBehavior.Diffuse; vc16/vc17 news_travels). Each place holds the
    /// hour it heard the news, backdated to when a traveller at caravan pace would have brought it. A holder passes the news on
    /// for <c>window</c> hours after it heard it (all its neighbours are within that reach).
    /// <para>Old (news_spread_chain=0): one pass a day. A place reached today waits for tomorrow's pass, but its window counts
    /// from its backdated hour, so on short hops each hop loses hours, and after three or four hops the window has closed before
    /// the place ever passes it on: news died about 130 map units (6.5 km) from where it happened (run 20261203_093208, Themys:
    /// 20 places, never Sargot at 401 units).</para>
    /// <para>Chain (news_spread_chain=1): earliest first, as a shortest-path pass up to now, so a place reached today passes it
    /// on today when it heard early enough. The window is then safe, and arrival is the true travel time (Themys to Sargot 4.3
    /// days).</para>
    /// </summary>
    public static class DiffusionRules
    {
        /// <param name="held">place id -> hour heard; added to.</param>
        /// <param name="neighbours">a place's neighbours (null or empty: none).</param>
        /// <param name="travelHours">hours from the first place to the second.</param>
        /// <param name="allowed">(to, from): whether the news may go there (local talk, regional reach).</param>
        /// <returns>The places added.</returns>
        public static int Spread(Dictionary<string, double> held, double now, double window, bool chain,
            Func<string, IList<string>> neighbours, Func<string, string, double> travelHours, Func<string, string, bool> allowed)
        {
            return chain ? SpreadChain(held, now, window, neighbours, travelHours, allowed) : SpreadOnce(held, now, window, neighbours, travelHours, allowed);
        }

        private static int SpreadOnce(Dictionary<string, double> held, double now, double window,
            Func<string, IList<string>> neighbours, Func<string, string, double> travelHours, Func<string, string, bool> allowed)
        {
            var add = new List<KeyValuePair<string, double>>();
            foreach (KeyValuePair<string, double> h in held)
            {
                if (now - h.Value > window) continue;
                IList<string> ns = neighbours(h.Key);
                if (ns == null) continue;
                foreach (string n in ns)
                {
                    if (held.ContainsKey(n) || !allowed(n, h.Key)) continue;
                    double travel = travelHours(h.Key, n);
                    if (now - h.Value >= travel) add.Add(new KeyValuePair<string, double>(n, h.Value + travel));
                }
            }
            int added = 0;
            foreach (KeyValuePair<string, double> a in add)
            {
                if (held.ContainsKey(a.Key)) continue;
                held[a.Key] = a.Value;
                added++;
            }
            return added;
        }

        private static int SpreadChain(Dictionary<string, double> held, double now, double window,
            Func<string, IList<string>> neighbours, Func<string, string, double> travelHours, Func<string, string, bool> allowed)
        {
            var queue = new SortedSet<(double Hour, string Id)>();
            var best = new Dictionary<string, double>();
            foreach (KeyValuePair<string, double> h in held)
                if (now - h.Value <= window) queue.Add((h.Value, h.Key));
            int added = 0;
            while (queue.Count > 0)
            {
                (double t, string k) = queue.Min;
                queue.Remove(queue.Min);
                if (!held.ContainsKey(k))
                {
                    if (!best.TryGetValue(k, out double b) || b != t) continue;   // (a later, slower route to it)
                    held[k] = t;
                    added++;
                }
                IList<string> ns = neighbours(k);
                if (ns == null) continue;
                foreach (string n in ns)
                {
                    if (held.ContainsKey(n) || !allowed(n, k)) continue;
                    double tn = t + travelHours(k, n);
                    if (tn > now) continue;   // (not there yet: a later day's pass)
                    if (best.TryGetValue(n, out double old) && old <= tn) continue;
                    if (best.ContainsKey(n)) queue.Remove((old, n));
                    best[n] = tn;
                    queue.Add((tn, n));
                }
            }
            return added;
        }
    }
}
