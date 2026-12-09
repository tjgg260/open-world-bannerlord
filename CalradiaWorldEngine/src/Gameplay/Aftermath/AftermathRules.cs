using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.Aftermath
{
    /// <summary>
    /// R-143, battle aftermath and camp life (tools/design/AFTERMATH.md): the rules, with no game types, so the offline tests
    /// (tools/tests, AftermathRulesTests) are the referee. The game code (BattleSites, VillageScars, AiCamps, PrisonWagons) calls
    /// these and only these for its counts, kinds, spots and the wagon's motion.
    /// </summary>
    public static class AftermathRules
    {
        // ------------------------------------------------------------------ loot sacks (aftermath_loot_sacks)

        /// <summary>At most this many sacks on one field.</summary>
        public const int MaxSacks = 8;
        /// <summary>A field with fewer dead than this was stripped where it lay: no sacks.</summary>
        public const int SackMinDead = 4;
        /// <summary>A purse (pb_money_bag) lies with the sacks where this many fell or more.</summary>
        public const int PurseMinDead = 20;

        /// <summary>The sacks on a field of <paramref name="dead"/> (the site's died rosters, as BattleSites counts them): the
        /// winners' looting gathered into sacks by the weapon heaps, one to ten dead, at most <see cref="MaxSacks"/>.</summary>
        public static int SacksFor(int dead) => dead < SackMinDead ? 0 : Math.Min(MaxSacks, 1 + dead / 10);

        public static bool PurseFor(int dead) => dead >= PurseMinDead;

        // ------------------------------------------------------------------ dead livestock (aftermath_livestock)

        public enum Beast { Cow, Sheep, Hog, Goose, Chicken }

        /// <summary>Our prefab for each carcass (CalradiaWorldEngine/Prefabs/cwe_aftermath.xml, PB's meshes).</summary>
        public static string Prefab(Beast b)
        {
            switch (b)
            {
                case Beast.Cow: return "cwe_carcass_cow";
                case Beast.Sheep: return "cwe_carcass_sheep";
                case Beast.Hog: return "cwe_carcass_hog";
                case Beast.Goose: return "cwe_carcass_goose";
                default: return "cwe_carcass_chicken";
            }
        }

        /// <summary>The footprint radius of each carcass in metres (for the ground check), from PB's meshes' sizes as items.</summary>
        public static float Radius(Beast b) => b == Beast.Cow ? 1.2f : b == Beast.Sheep || b == Beast.Hog ? 0.7f : 0.3f;

        /// <summary>The village's herd by its native type (Village.VillageType.StringId: cattle_farm, sheep_farm, swine_farm): cattle, sheep or hogs
        /// where it raises them, else poultry. Every village keeps hens.</summary>
        public static Beast HerdOf(string villageType)
        {
            string p = (villageType ?? "").ToLowerInvariant();
            if (p.Contains("cow") || p.Contains("cattle")) return Beast.Cow;
            if (p.Contains("sheep") || p.Contains("wool")) return Beast.Sheep;
            if (p.Contains("hog") || p.Contains("pig") || p.Contains("swine")) return Beast.Hog;
            if (p.Contains("goose")) return Beast.Goose;
            return Beast.Chicken;
        }

        /// <summary>At most this many carcasses in one looted village.</summary>
        public const int MaxCarcasses = 10;
        /// <summary>Native's ruins phase (VillageScars.Phase.Ruins) is a looted village under this many hit points.</summary>
        public const float RuinsBelow = 0.2f;

        /// <summary>The beasts the raiders killed and left in a looted village at <paramref name="hitPoints"/>: as many as
        /// <see cref="MaxCarcasses"/> just after the raid, fewer as the village heals (the villagers clear them), none once it is
        /// past the ruins. Six in ten are the village's herd, the rest its poultry (hens, then geese). The same seed gives the
        /// same beasts, so a village streamed out and in again shows the same field.</summary>
        public static List<Beast> RaidedLivestock(string villageType, float hitPoints, int seed)
        {
            var list = new List<Beast>();
            if (hitPoints >= RuinsBelow || hitPoints < 0f) return list;
            int n = (int)Math.Round(MaxCarcasses * (RuinsBelow - hitPoints) / RuinsBelow);
            n = Math.Max(2, Math.Min(MaxCarcasses, n));
            Beast herd = HerdOf(villageType);
            var rng = new Random(seed);
            for (int i = 0; i < n; i++)
            {
                double r = rng.NextDouble();
                list.Add(r < 0.6 ? herd : r < 0.85 ? Beast.Chicken : Beast.Goose);
            }
            return list;
        }

        // ------------------------------------------------------------------ the medic tent (camp_medic_tent)

        /// <summary>A camp pitches a surgeon's tent (pb_medic_tent) when it carries this many wounded or more.</summary>
        public const int MedicMinWounded = 5;
        /// <summary>At most this many wounded lie before one tent (posed visuals, no agents).</summary>
        public const int MaxWoundedShown = 6;

        public static bool MedicTent(int wounded) => wounded >= MedicMinWounded;

        /// <summary>How many wounded lie before the tent: one for four wounded, at most <see cref="MaxWoundedShown"/>.</summary>
        public static int WoundedShown(int wounded) => wounded < MedicMinWounded ? 0 : Math.Min(MaxWoundedShown, (wounded + 3) / 4);

        /// <summary>Where the i-th wounded man lies, in the tent's own frame (x right, y out of its door, metres): two rows of
        /// three in front of the door, 1.1 m apart, the first row 3 m out, heads to the tent.</summary>
        public static (float X, float Y) WoundedSpot(int i)
        {
            int row = i / 3, col = i % 3;
            return ((col - 1) * 1.1f, 3f + row * 2.2f);
        }

        // ------------------------------------------------------------------ the ground (the R-132 inspector's rules, run at placement)

        public enum Refusal { None, Settlement, Water, Road, Slope, Uneven }

        /// <summary>Inspector W8: nothing stands more than this far under water.</summary>
        public const float WaterTolerance = 0.2f;
        /// <summary>Inspector S1 for a piece laid flat on the ground: corners of its footprint more than this apart float or bury
        /// a part of it.</summary>
        public const float FloatTolerance = 0.3f;
        /// <summary>Inspector R2: nothing within this of a road's edge (the camps' RoadClear).</summary>
        public const float RoadClear = 5f;
        /// <summary>Inspector S5: no carcass, sack or tent on ground steeper than this (degrees; the camps' MaxSlope).</summary>
        public const float MaxSlope = 12f;

        /// <summary>Can a piece of footprint radius <paramref name="radius"/> lie here? <paramref name="roadMetres"/> is the
        /// distance to the nearest road's centre line, as RoadNetwork.NearestRoad gives it (float.MaxValue
        /// when there is no road graph); <paramref name="waterLevel"/> the water's level (NaN or below the ground for dry);
        /// <paramref name="corners"/> the ground's heights under the footprint (centre and corners).</summary>
        public static Refusal Spot(bool inSettlement, float waterLevel, float roadMetres, float radius, float slopeDeg, float[] corners)
        {
            if (inSettlement) return Refusal.Settlement;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (float h in corners)
            {
                if (h < lo) lo = h;
                if (h > hi) hi = h;
            }
            if (corners.Length == 0) lo = hi = 0f;
            if (!float.IsNaN(waterLevel) && waterLevel > lo + WaterTolerance) return Refusal.Water;
            if (roadMetres < RoadClear + radius) return Refusal.Road;
            if (slopeDeg > MaxSlope) return Refusal.Slope;
            if (hi - lo > FloatTolerance) return Refusal.Uneven;
            return Refusal.None;
        }

        /// <summary>The height a flat piece sits at: the lowest corner plus a third of the spread, so no corner floats more than
        /// two thirds of <see cref="FloatTolerance"/> and none is buried more than a third (S1, S2).</summary>
        public static float SitHeight(float[] corners)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (float h in corners)
            {
                if (h < lo) lo = h;
                if (h > hi) hi = h;
            }
            return corners.Length == 0 ? 0f : lo + (hi - lo) / 3f;
        }

        // ------------------------------------------------------------------ the prison wagon (party_prison_wagon)

        /// <summary>At most this many wagons in the world, the nearest parties' first.</summary>
        public const int MaxWagons = 4;
        /// <summary>A lord's party with this many prisoners or more, or any lord among them, brings a wagon.</summary>
        public const int WagonMinPrisoners = 10;
        /// <summary>PB's pb_prisoner_wagon: the hitch (pb_attach_point) is 4.521 m ahead of the prefab's origin, the rear axle
        /// 1.221 m behind it, the front axle 1.726 m ahead; the wheels' centres 0.871 m up (their radius).</summary>
        public const float HitchAhead = 4.521f, RearAxleBehind = 1.221f, FrontAxleAhead = 1.726f, WheelRadius = 0.871f;
        /// <summary>From the draught mule's centre back to the hitch.</summary>
        public const float Harness = 1.3f;
        public static float HitchToRear => HitchAhead + RearAxleBehind;

        public static bool WantsWagon(bool lordParty, bool inSettlement, bool atSea, int prisoners, int lordsHeld) =>
            lordParty && !inSettlement && !atSea && (lordsHeld > 0 || prisoners >= WagonMinPrisoners);

        /// <summary>A trailer's rear axle dragged by its hitch: it moves straight towards where the hitch now is, staying
        /// <paramref name="length"/> behind it (a rigid tow bar, no slip). A hitch on the axle leaves the axle where it was.</summary>
        public static (float X, float Y) DragRear(float hx, float hy, float rx, float ry, float length)
        {
            float dx = hx - rx, dy = hy - ry;
            float d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d < 1e-4f) return (rx, ry);
            return (hx - dx / d * length, hy - dy / d * length);
        }

        /// <summary>The wheels' new turn (radians, kept in [0, 2pi)) after rolling <paramref name="metres"/> (negative backs up).</summary>
        public static float WheelTurn(float angle, float metres)
        {
            double a = (angle + metres / WheelRadius) % (2.0 * Math.PI);
            if (a < 0) a += 2.0 * Math.PI;
            return (float)a;
        }

        /// <summary>The wagon's pitch (radians, nose up positive) from the ground under its axles.</summary>
        public static float Pitch(float zFront, float zRear) => (float)Math.Atan2(zFront - zRear, FrontAxleAhead + RearAxleBehind);

        /// <summary>A wagon that falls this far behind its mule (a teleport, a snag) is set right again, out of sight.</summary>
        public const float Snap = 12f;
    }
}
