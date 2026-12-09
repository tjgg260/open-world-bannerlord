using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// naval_mirror_pool's rules (D117; NavalPartyMirror's pool of ownerless ships), game-free (xUnit MirrorPoolRulesTests). A passing
    /// fleet's ship was spawned in play in one frame (vc9 run 20261127_074415: an armed convoy shown in 124 ms, a 197.9 ms frame). With
    /// the pool, ships of the hulls the nearest fleets sail are spawned under the loading screen and parked in War Sails' removed-ship
    /// pool (NavalWorldLogic.Park, as the raider camps' naval_ship_pool); a fleet coming into reach takes one of its own hull, else one
    /// of the same size class, and gives it back when it goes. A fleet with neither is prepared over frames (ShipPrewarm) and spawned
    /// at the next tick, then kept in an empty slot when it goes. Its crew boards a few men a frame.
    /// </summary>
    public static class MirrorPoolRules
    {
        /// <summary>The most ships pooled (NavalPartyMirror.MaxLive is 8; a parked hull is still in memory).</summary>
        public const int MaxSize = 6;

        /// <summary>Crew spawned a frame while the pool is on (a deck crew of 10 came in one frame before).</summary>
        public const int CrewPerFrame = 3;

        /// <summary>The pool's size from the switch: 0 (off) to <see cref="MaxSize"/>.</summary>
        public static int Size(int setting) => Math.Max(0, Math.Min(MaxSize, setting));

        /// <summary>A fleet at sea at fill time: its flagship's hull, the hull's size class (ShipHull.ShipType: 0 light, 1 medium,
        /// 2 heavy) and its distance from the player.</summary>
        public struct Fleet
        {
            public string Hull;
            public int Type;
            public float Distance;
            public Fleet(string hull, int type, float distance) { Hull = hull; Type = type; Distance = distance; }
        }

        /// <summary>The hulls to pool, at most <paramref name="size"/>: first the nearest fleet's hull of each size class there is
        /// (so any fleet later finds at least its class), nearest class first; then the nearest fleets' hulls in order (two
        /// fleets of one hull near the player get two ships). Fleets with no hull are skipped. Fewer fleets than slots: fewer hulls.</summary>
        public static List<string> PickHulls(IReadOnlyList<Fleet> fleets, int size)
        {
            var picked = new List<string>();
            if (fleets == null || size <= 0) return picked;
            var order = new List<int>();
            for (int i = 0; i < fleets.Count; i++)
                if (!string.IsNullOrEmpty(fleets[i].Hull)) order.Add(i);
            order.Sort((a, b) => fleets[a].Distance != fleets[b].Distance ? fleets[a].Distance.CompareTo(fleets[b].Distance) : a.CompareTo(b));
            var used = new bool[fleets.Count];
            var classes = new HashSet<int>();
            foreach (int i in order)
            {
                if (picked.Count >= size) break;
                if (classes.Add(fleets[i].Type)) { picked.Add(fleets[i].Hull); used[i] = true; }
            }
            foreach (int i in order)
            {
                if (picked.Count >= size) break;
                if (!used[i]) picked.Add(fleets[i].Hull);
            }
            return picked;
        }

        /// <summary>A parked slot for a fleet (its index), or -1: one of the fleet's own hull first, else one of its size class.</summary>
        public static int Take(ShipPoolRules.Slot[] slots, string[] hulls, int[] types, string hull, int type)
        {
            if (slots == null || hulls == null || types == null) return -1;
            int n = Math.Min(slots.Length, Math.Min(hulls.Length, types.Length));
            for (int i = 0; i < n; i++)
                if (slots[i] == ShipPoolRules.Slot.Parked && hulls[i] == hull) return i;
            for (int i = 0; i < n; i++)
                if (slots[i] == ShipPoolRules.Slot.Parked && types[i] == type) return i;
            return -1;
        }

        /// <summary>An empty slot for a ship spawned in play to stay in when it goes (its index), or -1. Dead slots (a park that
        /// failed) are never used again.</summary>
        public static int Adopt(ShipPoolRules.Slot[] slots) => slots == null ? -1 : Array.IndexOf(slots, ShipPoolRules.Slot.Empty);

        /// <summary>How many crew to spawn now: what this ship still waits for, within what is left of the frame's budget.</summary>
        public static int CrewNow(int waiting, int budgetLeft) => Math.Max(0, Math.Min(waiting, budgetLeft));

        public enum PrepStep { Wait, Spawn, Drop }

        /// <summary>A fleet prepared over frames (no pooled ship for it): dropped when no longer wanted (landed, in a battle, claimed,
        /// shown already, out of reach), spawned once its preparation can be, else it waits. Its spot was unseen when it was chosen.</summary>
        public static PrepStep PrepNext(bool stillWanted, bool canSpawn) => !stillWanted ? PrepStep.Drop : canSpawn ? PrepStep.Spawn : PrepStep.Wait;
    }
}
