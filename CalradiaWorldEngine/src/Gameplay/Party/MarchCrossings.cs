using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// Bridges, passes and fords as chokepoints (R-89; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.3 and 4.11): the halt on the far
    /// side while the tail closes up, a host caught astride a crossing, where bandits lurk, when a ford is in spate, a ford
    /// against a bridge, and the save fix for fords. No game types (xUnit: MarchCrossingsTests).
    /// </summary>
    public static class MarchCrossings
    {
        // ------------------------------------------------------------------ the halt (4.3)

        /// <summary>Men an hour through one lane: foot in 2.2 m ranks at 1.3 m/s; riders; a cart each 15 s.</summary>
        public const float FootALane = 2100f, RidersALane = 1000f, CartsALane = 240f;
        public const int RoadLanes = 4;

        /// <summary>Lanes on a bridge by its road's tier: a highway 4, a trade road 3, a track or an old bridge 2.</summary>
        public static int BridgeLanes(int roadTier) => roadTier == 1 ? 4 : roadTier == 2 ? 3 : 2;

        /// <summary>The halt on the far side of a bridge, in game hours: the extra time over the open road's four lanes (riders
        /// have half the foot's lanes), and the carts one by one.</summary>
        public static float BridgeHalt(int foot, int riders, int carts, int lanes)
        {
            lanes = Math.Max(1, lanes);
            float footHours = foot * (1f / (FootALane * lanes) - 1f / (FootALane * RoadLanes));
            float riderHours = riders * (1f / (RidersALane * Math.Max(0.5f, lanes / 2f)) - 1f / (RidersALane * RoadLanes / 2f));
            return Math.Max(0f, footHours) + Math.Max(0f, riderHours) + Math.Max(0, carts) / CartsALane;
        }

        /// <summary>A ford is wider and slower: lanes of 3 m for foot (wading at 0.6 m/s for 1.3) and of 5 m for riders (1.0
        /// for 1.7), one lane of carts, a cart each 30 s.</summary>
        public const float FordFootGait = 0.6f, FordRiderGait = 1.0f, FordCartsALane = 120f;

        public static float FordHalt(int foot, int riders, int carts, float width)
        {
            float footLanes = Math.Max(1f, width / 3f), riderLanes = Math.Max(1f, width / 5f);
            float footThrough = FootALane * footLanes * FordFootGait / MarchRules.FootGait;
            float riderThrough = RidersALane * riderLanes * FordRiderGait / MarchRules.HorseGait;
            float footHours = foot * (1f / footThrough - 1f / (FootALane * RoadLanes));
            float riderHours = riders * (1f / riderThrough - 1f / (RidersALane * RoadLanes / 2f));
            return Math.Max(0f, footHours) + Math.Max(0f, riderHours) + Math.Max(0, carts) / FordCartsALane;
        }

        /// <summary>A party's place at a crossing: the segment it is on (-1: none) and whether its halt has been charged.</summary>
        public struct Astride
        {
            public int Segment;
            public bool Charged;

            public static Astride None => new Astride { Segment = -1 };
        }

        /// <summary>Seen every tick with the crossing segment the party is on (-1: none). True once per crossing: the first
        /// time it is on that segment, not again until it has left it.</summary>
        public static bool Enters(ref Astride a, int segment)
        {
            if (segment < 0)
            {
                a.Segment = -1;
                a.Charged = false;
                return false;
            }
            if (a.Segment == segment && a.Charged) return false;
            a.Segment = segment;
            a.Charged = true;
            return true;
        }

        // ------------------------------------------------------------------ caught astride (4.3, 4.11)

        /// <summary>The share of a host across a crossing: a third when its halt begins to two-thirds at its end; at a ford
        /// never more than half.</summary>
        public static float AcrossShare(float elapsedHours, float haltHours, bool ford)
        {
            float t = haltHours <= 0f ? 1f : Math.Max(0f, Math.Min(1f, elapsedHours / haltHours));
            return 1f / 3f + t * ((ford ? 0.5f : 2f / 3f) - 1f / 3f);
        }

        /// <summary>march_crossings_sim: the scale on the defenders' simulated strike. 1 unless the defender is astride a
        /// crossing and the attacker took the initiative (not a meeting engagement).</summary>
        public static float DefenderScale(bool astride, bool attackerHasInitiative, float acrossShare) =>
            astride && attackerHasInitiative ? Math.Max(1f / 3f, Math.Min(2f / 3f, acrossShare)) : 1f;

        // ------------------------------------------------------------------ where bandits lurk (4.3)

        public const float LurkNear = 150f, LurkFar = 300f;

        /// <summary>A lurk point: off the far end of a crossing from the road's busier end, 150-300 m on along the way and a
        /// little to one side. (ax, ay) and (bx, by): the crossing's two ends; roll and side: 0-1.</summary>
        public static void LurkPoint(float ax, float ay, float bx, float by, bool busierIsA, float roll, float side, out float x, out float y)
        {
            float fx = busierIsA ? bx : ax, fy = busierIsA ? by : ay;       // the far end
            float nx = busierIsA ? ax : bx, ny = busierIsA ? ay : by;       // the near (busier) end
            float dx = fx - nx, dy = fy - ny;
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-3f) { dx = 1f; dy = 0f; length = 1f; }
            dx /= length;
            dy /= length;
            float on = LurkNear + (LurkFar - LurkNear) * Math.Max(0f, Math.Min(1f, roll));
            float off = (Math.Max(0f, Math.Min(1f, side)) - 0.5f) * 120f;   // up to 60 m off the road either way
            x = fx + dx * on - dy * off;
            y = fy + dy * on + dx * off;
        }

        // ------------------------------------------------------------------ fords: spate and frost (4.11)

        public enum FordState : byte { Fordable, Spate, Frozen }

        public const float SpateRainHours = 36f;
        public const int FrozenSnowDays = 5;

        /// <summary>A ford's state. In spate: the first half of spring (the whole spring for a river rising in mountain or snow
        /// country), or heavy rain, storm or blizzard at the ford in the last 36 hours. Frozen: winter in a snow region after
        /// five days of snow at the ford. seasonProgress: 0-1 through the season. hoursSinceHeavyWeather: negative = none.</summary>
        public static FordState StateOf(MarchGoing.Season season, float seasonProgress, bool mountainRiver, float hoursSinceHeavyWeather, bool snowRegion, int snowDays)
        {
            if (season == MarchGoing.Season.Winter && snowRegion && snowDays >= FrozenSnowDays) return FordState.Frozen;
            if (season == MarchGoing.Season.Spring && (mountainRiver || seasonProgress < 0.5f)) return FordState.Spate;
            if (hoursSinceHeavyWeather >= 0f && hoursSinceHeavyWeather <= SpateRainHours) return FordState.Spate;
            return FordState.Fordable;
        }

        /// <summary>A ford in spate is closed for ordinary travel; a party chasing or fleeing may force it.</summary>
        public static bool MayCross(FordState state, bool chasingOrFleeing) => state != FordState.Spate || chasingOrFleeing;

        /// <summary>Forcing a ford in spate: the share of the foot lost, of the carts' cargo lost, and added to the wounded.</summary>
        public const float ForcedFootLoss = 0.01f, ForcedCargoLoss = 0.03f, ForcedWounded = 0.05f;

        /// <summary>Native's -30 % "Fording" in the water; none on the ice.</summary>
        public static float WaterShare(FordState state) => state == FordState.Frozen ? 1f : 0.7f;

        // ------------------------------------------------------------------ a ford or a bridge (4.11)

        /// <summary>How a kind feels a ford's water (1 = a foot host): carts at the axle are slow, riders and light bands cross
        /// easily.</summary>
        public static float FordK(MarchGoing.Kind kind)
        {
            switch (kind)
            {
                case MarchGoing.Kind.Carts: return 1.6f;
                case MarchGoing.Kind.Mounted: return 0.8f;
                case MarchGoing.Kind.SmallBand: return 0.7f;
                default: return 1f;
            }
        }

        /// <summary>Hours a way by a crossing takes: its length at the party's speed (m/s on the walking clock, hoursPerSecond
        /// game hours a real second), the water's stretch slower by the kind, and the halt. A ford in spate cannot be taken
        /// (infinity), so the router leaves it out.</summary>
        public static float WayHours(float metres, float waterMetres, float speed, float hoursPerSecond, MarchGoing.Kind kind, bool ford, FordState state, float haltHours)
        {
            if (speed <= 0f) return float.PositiveInfinity;
            if (ford && state == FordState.Spate) return float.PositiveInfinity;
            float water = ford ? Math.Max(0f, Math.Min(metres, waterMetres)) : 0f;
            float waterShare = ford && state != FordState.Frozen ? Math.Max(MarchGoing.Least, 1f - FordK(kind) * 0.3f) : 1f;
            float seconds = (metres - water) / speed + water / (speed * waterShare);
            return seconds * hoursPerSecond + haltHours;
        }

        // ------------------------------------------------------------------ the save fix (4.11)

        /// <summary>A ford on the campaign: its navmesh face, and its two bank points (kept even when fords are off).</summary>
        public struct Ford
        {
            public int Face;
            public float Ax, Ay, Bx, By;
        }

        /// <summary>The ford set's hash, saved with the campaign: the same for the same fords in any order, another for any
        /// change of face or bank.</summary>
        public static string Hash(IEnumerable<Ford> fords)
        {
            var list = new List<Ford>(fords ?? new Ford[0]);
            list.Sort((a, b) => a.Face.CompareTo(b.Face));
            ulong h = 14695981039346656037UL;
            void Mix(int v)
            {
                unchecked
                {
                    for (int s = 0; s < 32; s += 8)
                    {
                        h ^= (byte)(v >> s);
                        h *= 1099511628211UL;
                    }
                }
            }
            Mix(list.Count);
            foreach (Ford f in list)
            {
                Mix(f.Face);
                Mix((int)Math.Round(f.Ax * 10f)); Mix((int)Math.Round(f.Ay * 10f));
                Mix((int)Math.Round(f.Bx * 10f)); Mix((int)Math.Round(f.By * 10f));
            }
            return h.ToString("x16");
        }

        /// <summary>The bank of a ford nearer a point.</summary>
        public static void NearerBank(Ford f, float x, float y, out float bx, out float by)
        {
            float da = (f.Ax - x) * (f.Ax - x) + (f.Ay - y) * (f.Ay - y), db = (f.Bx - x) * (f.Bx - x) + (f.By - y) * (f.By - y);
            bx = da <= db ? f.Ax : f.Bx;
            by = da <= db ? f.Ay : f.By;
        }

        /// <summary>On load, when the ford set is not the one the save was made with (or fords are off): a party standing on a
        /// face that was a ford and is one no longer goes to that ford's nearer bank, and a party heading for a point on such a
        /// face has its target reset so it paths again. saved: the save's fords by face; current: the faces that are fords now.
        /// Returns whether anything changed for this party.</summary>
        public static bool LoadFix(IReadOnlyDictionary<int, Ford> saved, ICollection<int> current, int positionFace, float x, float y, int targetFace,
            out bool moved, out float toX, out float toY, out bool resetTarget)
        {
            moved = false;
            toX = x;
            toY = y;
            resetTarget = false;
            if (saved == null || saved.Count == 0) return false;
            bool Gone(int face) => face >= 0 && saved.ContainsKey(face) && (current == null || !current.Contains(face));
            if (Gone(positionFace))
            {
                NearerBank(saved[positionFace], x, y, out toX, out toY);
                moved = true;
                resetTarget = true;
            }
            if (Gone(targetFace)) resetTarget = true;
            return moved || resetTarget;
        }

        /// <summary>No AI party ends its hour standing in a ford (a save made then would hold it on a wall face without the
        /// mod): one halting there steps on to the bank it is heading for. Returns false when it is not on a ford.</summary>
        public static bool StepOff(IReadOnlyDictionary<int, Ford> fords, int positionFace, float towardsX, float towardsY, out float toX, out float toY)
        {
            toX = toY = 0f;
            if (fords == null || positionFace < 0 || !fords.TryGetValue(positionFace, out Ford f)) return false;
            NearerBank(f, towardsX, towardsY, out toX, out toY);
            return true;
        }
    }
}
