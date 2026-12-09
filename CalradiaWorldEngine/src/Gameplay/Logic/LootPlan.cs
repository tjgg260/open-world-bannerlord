using System;
using System.Collections.Generic;
using System.Linq;

namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// loot_bodies level 1 (tools/design/LOOT_AND_AMBUSH.md), with no game types: which body each piece of the field's loot lies on.
    /// Items and kinds are plain ids (the caller maps ItemObject and ItemTypeEnum to them), so tools/unittests/RuleTests runs it
    /// without the game. The rule: the dearest piece first; a weapon or armour on a body that wore that very item and has not got it
    /// yet, else on one that wore its kind with fewer of that kind on him than he wore, else on the least laden body; goods and a piece
    /// nobody wore go to the least laden body. Among equals the least laden, then the first listed, so the field stays spread.
    /// </summary>
    public static class LootPlan
    {
        public struct Piece
        {
            public int Item, Kind, Value;
            public bool Wearable;
        }

        public sealed class Body
        {
            /// <summary>What he wore and carried when he fell (item ids and their kinds; the lists run together); null when not read.</summary>
            public List<int> WornItems, WornKinds;
            public int Laid;
            public readonly List<int> LaidItems = new List<int>();
            public readonly List<int> LaidKinds = new List<int>();
        }

        public sealed class Result
        {
            /// <summary>For each input piece, in the input's order, the index of the body it lies on.</summary>
            public int[] Body;
            public int OnWearer, OnKind, OnAnyone;
        }

        public static Result Lay(IList<Piece> pieces, IList<Body> bodies)
        {
            var result = new Result { Body = new int[pieces.Count] };
            if (bodies.Count == 0) return result;
            foreach (int i in Enumerable.Range(0, pieces.Count).OrderByDescending(i => pieces[i].Value).ThenBy(i => i))
            {
                Piece it = pieces[i];
                int pick = -1;
                if (it.Wearable)
                {
                    pick = Least(bodies, b => b.WornItems != null && b.WornItems.Contains(it.Item) && !b.LaidItems.Contains(it.Item));
                    if (pick >= 0) result.OnWearer++;
                    else
                    {
                        pick = Least(bodies, b => b.WornKinds != null && b.WornKinds.Count(k => k == it.Kind) > b.LaidKinds.Count(k => k == it.Kind));
                        if (pick >= 0) result.OnKind++;
                    }
                }
                if (pick < 0)
                {
                    pick = Least(bodies, b => true);
                    if (it.Wearable) result.OnAnyone++;
                }
                Body body = bodies[pick];
                body.Laid++;
                body.LaidItems.Add(it.Item);
                body.LaidKinds.Add(it.Kind);
                result.Body[i] = pick;
            }
            return result;
        }

        private static int Least(IList<Body> bodies, Func<Body, bool> where)
        {
            int best = -1, n = int.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!where(bodies[i]) || bodies[i].Laid >= n) continue;
                n = bodies[i].Laid;
                best = i;
            }
            return best;
        }
    }
}
