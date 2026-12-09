using System;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The march order by danger, AI scouts and an army's broad front (R-89; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.8):
    /// which of three states a party marches in, what the column looks like in each, what scouts are worth off screen, and
    /// when an army marches in several columns. No game types (xUnit: MarchOrderTests).
    /// </summary>
    public static class MarchOrder
    {
        public enum Threat : byte { Open, Closed, Fighting }

        public const int FightingFromMen = 80;
        /// <summary>The fighting march is short and slow, as at Arsuf (D8).</summary>
        public const float FightingSpeed = 0.8f;

        /// <summary>The state, picked once a game hour and when a hostile party first comes within spotting range.
        /// hostileAt: the nearest hostile party's distance in the party's own spotting ranges (infinity: none).</summary>
        public static Threat Pick(bool enemyLand, float hostileAt, bool hostileEngaged, int men, bool hasFoot, bool fleeing)
        {
            if (hostileAt <= 1f && !hostileEngaged && men >= FightingFromMen && hasFoot && !fleeing) return Threat.Fighting;
            return enemyLand || hostileAt <= 2f ? Threat.Closed : Threat.Open;
        }

        /// <summary>The parts of a column, head first.</summary>
        public enum Part : byte { Van, Command, Foot, Ranged, Train, Rear }

        private static readonly Part[] OpenOrder = { Part.Van, Part.Command, Part.Foot, Part.Ranged, Part.Train, Part.Rear };
        private static readonly Part[] ClosedOrder = { Part.Van, Part.Command, Part.Train, Part.Foot, Part.Ranged, Part.Rear };

        /// <summary>Open: the train behind the main body. Closed and fighting: the train in the middle, between the command
        /// and the foot.</summary>
        public static Part[] Order(Threat threat) => threat == Threat.Open ? OpenOrder : ClosedOrder;

        /// <summary>How a column is laid out in a state.</summary>
        public struct Layout
        {
            /// <summary>Gaps between the parts against the open march's (7 m).</summary>
            public float GapShare;
            public bool TrainInMiddle;
            /// <summary>Riders in two files out on the flanks, and how far out (m).</summary>
            public int FlankRiders;
            public float FlankOut;
            /// <summary>Riders and foot of the rearguard.</summary>
            public int RearRiders, RearFoot;
            public int Scouts;
            /// <summary>The forward scouts' distances ahead (m).</summary>
            public float ScoutNear, ScoutFar;
            /// <summary>Men abreast (0: as the road and the host's size give it).</summary>
            public int Abreast;
            public bool OffRoad;
        }

        public const float FullTier = 350f;

        /// <summary>The lay-out. mapScale: 1 at 1x, 2 on the 2x map (a Strategikon screen a mile out is 220-320 m at 1x and twice
        /// that at 2x; scouts are kept inside the full tier, where men are shown). openGround: going 0.8 or better beside the road.</summary>
        public static Layout For(Threat threat, int men, int riders, int foot, float mapScale, bool openGround)
        {
            var l = new Layout { GapShare = 1f, FlankOut = 40f };
            int open = Math.Min(4, 1 + men / 60);
            if (threat == Threat.Open)
            {
                l.Scouts = Math.Min(open, riders / 2);
                l.RearRiders = men < 12 ? 0 : riders / 4;
                l.ScoutNear = 170f;
                l.ScoutFar = 250f;
                return l;
            }
            l.GapShare = 0.5f;
            l.TrainInMiddle = true;
            l.FlankRiders = Math.Min(12, riders / 3);
            l.RearRiders = riders / 4;
            l.RearFoot = foot / 10;
            l.Scouts = Math.Min(Math.Min(8, 2 * (1 + men / 60)), riders / 2);
            l.ScoutNear = Math.Min(FullTier, 250f * Math.Max(1f, mapScale));
            l.ScoutFar = Math.Min(FullTier, 320f * Math.Max(1f, mapScale));
            if (threat == Threat.Fighting)
            {
                l.Abreast = Math.Max(6, Math.Min(8, men / 40));
                l.OffRoad = openGround;
            }
            return l;
        }

        /// <summary>The fighting march: the foot on the side facing the threat (+1 right of the way, -1 left), the ranged men
        /// outermost, riders and train on the far side. (hx, hy): the column's heading; (tx, ty): the way to the threat.</summary>
        public static int FootSide(float hx, float hy, float tx, float ty)
        {
            float cross = hx * ty - hy * tx;   // > 0: the threat is to the left of the way
            return cross > 0f ? -1 : 1;
        }

        // ------------------------------------------------------------------ scouts off screen

        /// <summary>A host's spotting range with scouts out: +25 % a pair, +50 % at the most.</summary>
        public static float SpottingFactor(int scouts) => 1f + Math.Min(0.5f, 0.25f * Math.Max(0, scouts / 2));

        /// <summary>The chance a defender spots an attacker in time, by its spotting range in metres: native's own visibility
        /// curve, 1 - e^(-range / 200 m).</summary>
        public static float SpotsInTime(float rangeMetres) => rangeMetres <= 0f ? 0f : 1f - (float)Math.Exp(-rangeMetres / 200f);

        /// <summary>An AI attack has the initiative (march_crossings_sim) only if the defender failed to spot it first.
        /// roll: 0-1.</summary>
        public static bool HasInitiative(float defenderRangeMetres, double roll) => roll >= SpotsInTime(defenderRangeMetres);

        // ------------------------------------------------------------------ the broad front

        public const float ColumnsApartLeast = 150f, ColumnsApartMost = 400f;

        /// <summary>Whether an army marches in parallel columns: three or more parties, off the road on open ground (going 0.9
        /// or better); one file at a road, a bridge or a pass, on a fighting march, and when the leader is within two town
        /// spacings of his target. A Khuzait army on steppe takes the broad front whatever the road.</summary>
        public static bool BroadFront(int parties, bool openGround, bool onRoad, bool atCrossing, Threat threat, bool nearTarget, bool khuzaitOnSteppe)
        {
            if (parties < 3 || atCrossing || threat == Threat.Fighting || nearTarget) return false;
            if (khuzaitOnSteppe) return true;
            return openGround && !onRoad;
        }

        /// <summary>Columns for an army: two for three to five parties, three for six or more.</summary>
        public static int Columns(int parties) => parties >= 6 ? 3 : parties >= 3 ? 2 : 1;

        /// <summary>A party's column (0 is the leader's) and its place behind that column's head, by its place in the army.</summary>
        public static void Place(int index, int parties, out int column, out int rank)
        {
            int columns = Columns(parties);
            column = index % columns;
            rank = index / columns;
        }

        /// <summary>Metres a column marches to the right of the army's way: the columns stand apart (150-400 m), centred on it.</summary>
        public static float ColumnOffset(int column, int columns, float apart)
        {
            apart = Math.Max(ColumnsApartLeast, Math.Min(ColumnsApartMost, apart));
            return (column - (columns - 1) / 2f) * apart;
        }
    }
}
