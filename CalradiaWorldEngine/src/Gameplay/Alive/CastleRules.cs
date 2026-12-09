using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>
    /// The pure rules of a castle's garrison seen from outside (R-119 and R-121 week 5, P6a: tools/design/CASTLE_POPULATION.md section 2 and SARGOT_PEOPLE.md): how many of its men stand on their posts by the hour, which
    /// posts keep a man at night, when the watch changes, how many carry a torch, and when the outside population steps aside. No game types, so tests/CalradiaWorldEngine.Tests runs it; the runtime that spawns
    /// the men out of view, on Team.Invalid, is CastleWatch (switches castle_garrison_outside, castle_watch, castle_night, default 0). The numbers are the design's proposals, to be judged by the noon and night
    /// pair at Usanc (castle_V1) and castle_EW5, not measured.
    /// </summary>
    public static class CastleRules
    {
        /// <summary>The day phases by the number RoutineClock.DayPhase has (Night, Dawn, Morning, Afternoon, Evening): the caller passes <c>(int)RoutineClock.Phase</c>.</summary>
        public const int Night = 0, Dawn = 1, Morning = 2, Afternoon = 3, Evening = 4;

        /// <summary>The most men one castle holds by day and by night (CASTLE_POPULATION.md section 3: 40 and 14 for the whole population; the garrison alone is capped at 24), the sentries a closed gate keeps by night, the
        /// torches at the gate, and the distance within which a castle is dressed at all (450 m of its nearest spot).</summary>
        public const int GarrisonCap = 24, NightCap = 14, SentriesAtNight = 2, GateTorches = 2;
        public const float DressedWithinMetres = 450f;   // (beyond PartyPresence.PopDistance, 200 m, where nothing is seen appearing: a castle is filled while its rider is still far, not when he stands before its gate)

        /// <summary>The garrison's men shown on their posts: the roster's troops (heroes are not in that roster), the guard spots the castle's scene has, the day phase. By day (and at dawn and evening, when the
        /// relief and the relieved stand together) every spot a man is on, up to the cap; by night about half, never fewer than the sentries and never more than <see cref="NightCap"/>. Never more men than spots or than the roster.</summary>
        public static int GarrisonShown(int roster, int postSpots, int phase)
        {
            int day = Math.Max(0, Math.Min(Math.Min(roster, postSpots), GarrisonCap));
            if (phase != Night) return day;
            if (day == 0) return 0;
            int half = (day + 1) / 2;
            return Math.Min(Math.Min(day, NightCap), Math.Max(half, Math.Min(SentriesAtNight, day)));
        }

        /// <summary>The watch changes when the day phase turns to Dawn (the night's men go off, the day's come on) and to Evening (the day's men are relieved). Both turns a day, never at any other.</summary>
        public static bool WatchChanges(int fromPhase, int toPhase) => (fromPhase == Night && toPhase == Dawn) || (fromPhase == Afternoon && toPhase == Evening);

        /// <summary>How many of the men on post carry a torch: two at the gate by night, none by day, never more than there are men.</summary>
        public static int Torches(int shown, int phase) => phase == Night || phase == Evening ? Math.Min(GateTorches, Math.Max(0, shown)) : 0;

        /// <summary>The importance of a post, by its spot prefab, for who keeps a post at night: the gate first, then the hall's gate, a patrol beat, an ordinary guard, a prison guard last (nobody guards an empty
        /// cell at night first). Unknown names rank as an ordinary guard. Lower is more important.</summary>
        public static int PostRank(string prefab)
        {
            if (string.IsNullOrEmpty(prefab)) return 3;
            string p = prefab.ToLowerInvariant();
            if (p.Contains("gate") && !p.Contains("lords_hall")) return 0;
            if (p.Contains("lords_hall_gate")) return 1;
            if (p.Contains("patrol")) return 2;
            if (p.Contains("prison")) return 4;
            return 3;
        }

        /// <summary>The indices (into <paramref name="posts"/>) of the posts that keep a man when <paramref name="keep"/> of them are manned: the most important first, ties in the order given. All of them when
        /// <paramref name="keep"/> is at least the number of posts; none for zero or fewer. The same call gives the same posts every time, so a reload shows the same men on the same posts.</summary>
        public static List<int> PostsKept(IReadOnlyList<string> posts, int keep)
        {
            var kept = new List<int>();
            if (posts == null || keep <= 0) return kept;
            var order = new List<int>(posts.Count);
            for (int i = 0; i < posts.Count; i++) order.Add(i);
            // a stable insertion sort by rank (the lists are tens of spots, once per phase change)
            for (int i = 1; i < order.Count; i++)
            {
                int v = order[i], j = i - 1;
                while (j >= 0 && PostRank(posts[order[j]]) > PostRank(posts[v])) { order[j + 1] = order[j]; j--; }
                order[j + 1] = v;
            }
            for (int k = 0; k < order.Count && kept.Count < keep; k++) kept.Add(order[k]);
            return kept;
        }

        /// <summary>The outside population of a castle stands at all only when nobody is visiting it (a visit hands the castle to SettlementPeople), it is not besieged (it shows its siege), and the player is within the
        /// dressed ring.</summary>
        public static bool Dressed(bool visited, bool underSiege, float metresFromPlayer) => !visited && !underSiege && metresFromPlayer <= DressedWithinMetres;
    }
}
