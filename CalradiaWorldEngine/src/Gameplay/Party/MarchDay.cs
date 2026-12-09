using System;

namespace CalradiaWorldEngine.Gameplay.Party
{
    /// <summary>
    /// The march day (R-89 and R-30; tools/design/ARMY_MOVEMENT_TERRAIN.md 4.4-4.6, 4.10 and the campaign part of 4.12): who
    /// marches when, the midday halt, rest days, forced marches, a caravan's stages, ships at night, the day's friction, the
    /// campaign gait, and B's balance patches as functions of the measured pace. No game types (xUnit: MarchDayTests).
    /// </summary>
    public static class MarchDay
    {
        // ------------------------------------------------------------------ the sun (4.4)

        /// <summary>Dark is the sun below civil twilight (WorldClock.Sky.Dark).</summary>
        public const float DarkBelowDegrees = -6f;
        public const float MaxDeclination = 23.44f;

        /// <summary>Hours of the 24 the sun is above civil twilight at a latitude and declination (degrees): 9.8 h at midwinter,
        /// 13.2 h at the equinox and 17.0 h at midsummer at 46 degrees.</summary>
        public static float DayHours(float latitude, float declination)
        {
            double lat = latitude * Math.PI / 180.0, dec = declination * Math.PI / 180.0;
            double cos = (Math.Sin(DarkBelowDegrees * Math.PI / 180.0) - Math.Sin(lat) * Math.Sin(dec)) / (Math.Cos(lat) * Math.Cos(dec));
            if (cos <= -1.0) return 24f;
            if (cos >= 1.0) return 0f;
            return (float)(2.0 * Math.Acos(cos) * 180.0 / Math.PI / 15.0);
        }

        /// <summary>Hours a day a party marches: until dark; a host that camps stops an hour before it.</summary>
        public static float MarchHours(float dayHours, bool camps) => Math.Max(0f, dayHours - (camps ? CampBeforeDark : 0f));

        public const float CampBeforeDark = 1f;

        /// <summary>R-111 step 1 (camp_march_day): a host is in camp from an hour before dark until the sun is up, and all day on
        /// a rest day; never while it is chasing, fleeing or relieving. The same window as <see cref="Marches"/> gives a host, so
        /// the camp seen is the halt the campaign makes. A midday halt is no camp (no tents: the men sit by the road).</summary>
        public static bool InCamp(bool dark, float hoursToDark, bool restingToday, bool urgent) =>
            !urgent && (restingToday || dark || hoursToDark <= CampBeforeDark);

        /// <summary>Tests: the hours of a day (by the sun at this latitude and declination) a host is in camp, and when it pitches
        /// (hours after midnight, solar time). From sunset - 1 h to sunrise.</summary>
        public static float CampHours(float latitude, float declination, out float pitchAt)
        {
            float day = DayHours(latitude, declination);
            pitchAt = 12f + day / 2f - CampBeforeDark;
            return Math.Min(24f, 24f - day + CampBeforeDark);
        }

        public enum Traveller : byte { Host, Caravan, DesertCaravan, Villagers, Bandits, Ship }

        /// <summary>The share of its speed a party keeps at night with march_day: it halts.</summary>
        public const float NightShare = 0.02f;

        /// <summary>Whether a party is on the move now (option B: halt at night everywhere).
        /// <list type="bullet">
        /// <item>urgent (chasing, fleeing; a forced march still in its hours): always.</item>
        /// <item>Bandits and raiders keep moving at night (D2; native's -25 % is theirs).</item>
        /// <item>A desert caravan in summer marches by night and through the cool of the day, and rests 11:00-14:00 (D5).</item>
        /// <item>A ship sails on at night on open sea and puts in at night on coastal sea (D6).</item>
        /// <item>A host that camps stops an hour before dark.</item>
        /// </list>
        /// hoursToDark: negative or 0 when it is dark. solarHour: the hour by the sun, 12 = local noon.</summary>
        public static bool Marches(Traveller who, bool dark, float hoursToDark, float solarHour, bool urgent, bool camps, bool summer, bool coastalSea)
        {
            if (urgent) return true;
            switch (who)
            {
                case Traveller.Bandits: return true;
                case Traveller.Ship: return !dark || !coastalSea;
                case Traveller.DesertCaravan:
                    if (summer) return solarHour < 11f || solarHour >= 14f;
                    break;
            }
            if (dark) return false;
            return !(camps && who == Traveller.Host && hoursToDark <= CampBeforeDark);
        }

        // ------------------------------------------------------------------ the midday halt (4.10)

        public const int HostFrom = 100;

        /// <summary>Hours a host halts at noon: 1 on a normal day, 3 (11:00-14:00) in summer heat, none in winter, none for a
        /// party under 100 men or one that is chasing, fleeing or relieving.</summary>
        public static float MiddayHours(int men, MarchGoing.Season season, bool hotGround, bool urgent)
        {
            if (urgent || men < HostFrom || season == MarchGoing.Season.Winter) return 0f;
            return season == MarchGoing.Season.Summer && hotGround ? 3f : 1f;
        }

        /// <summary>Whether the hour by the sun is in the halt: the 1-hour halt is centred on noon, the 3-hour one is 11:00-14:00.</summary>
        public static bool InMidday(float solarHour, float haltHours)
        {
            if (haltHours <= 0f) return false;
            if (haltHours >= 3f) return solarHour >= 11f && solarHour < 14f;
            return solarHour >= 12f - haltHours / 2f && solarHour < 12f + haltHours / 2f;
        }

        // ------------------------------------------------------------------ rest days (4.10)

        public const int RestAfterAtHome = 4, RestAfterHard = 2, FordWaitDaysMost = 2;

        /// <summary>What a host knows of itself in the evening, when it camps.</summary>
        public struct Evening
        {
            /// <summary>Days marched since its last rest.</summary>
            public int Marched;
            public bool EnemyLand, ForcedLately, Urgent;
            public float FoodDays, HealthyShare, Morale;
            /// <summary>A ford in spate on its way with no bridge within half a day, and the days it has waited there already.</summary>
            public bool FordInSpate;
            public int FordWaited;
            /// <summary>A storm or heavy rain at dawn, and the host has carts.</summary>
            public bool StormWithCarts;
        }

        public static bool HardStretch(Evening e) => e.ForcedLately || e.FoodDays < 3f || e.HealthyShare < 0.5f || e.Morale < 30f;

        /// <summary>Marching days before a rest: 4 in its own or allied land, 2 in enemy land or on a hard stretch.</summary>
        public static int RestAfter(Evening e) => e.EnemyLand || HardStretch(e) ? RestAfterHard : RestAfterAtHome;

        /// <summary>Whether tomorrow is a day in camp. Never while chasing, fleeing, relieving a siege or late for a muster.</summary>
        public static bool RestsTomorrow(Evening e)
        {
            if (e.Urgent) return false;
            if (e.FordInSpate) return e.FordWaited < FordWaitDaysMost;
            if (e.StormWithCarts) return true;
            return e.Marched >= RestAfter(e);
        }

        /// <summary>The counter after a day: a day in camp (a rest, a storm day, a wait at a ford) counts as the rest.</summary>
        public static int MarchedAfter(int marched, bool rested) => rested ? 0 : Math.Min(255, marched + 1);

        public const float RestMorale = 2f;

        // ------------------------------------------------------------------ forced marches (4.5)

        public const float ForcedHoursMost = 3f, ForcedSlow = 0.15f, ForcedLoss = 0.01f;

        /// <summary>Who may march on past dark: a party chasing or fleeing, one going to a besieged friendly settlement, one in
        /// an army whose leader is behind its gathering time.</summary>
        public static bool MayForce(bool chasing, bool fleeing, bool relieving, bool behindMuster) => chasing || fleeing || relieving || behindMuster;

        /// <summary>Whether a forced march still runs, this many hours past dark: three at the most.</summary>
        public static bool ForcedNow(bool mayForce, float hoursPastDark) => mayForce && hoursPastDark >= 0f && hoursPastDark < ForcedHoursMost;

        /// <summary>The morning after: the day's speed share, and the share of mounts lost and of the foot left behind (wounded).
        /// Two forced nights running double it; a rested night (0) clears it.</summary>
        public static void ForcedCost(int nightsRunning, out float speedShare, out float lossShare)
        {
            int n = Math.Max(0, Math.Min(2, nightsRunning));
            speedShare = 1f - ForcedSlow * n;
            lossShare = ForcedLoss * n;
        }

        // ------------------------------------------------------------------ caravans' stages and ships (4.6)

        /// <summary>A caravan in a village or town on its route stays the night if it cannot reach its next stage before dark
        /// (Sigeric's stages, caravanserais).</summary>
        public static bool StaysTheNight(float hoursToDark, float hoursToNextStage) => hoursToNextStage > hoursToDark;

        /// <summary>A caravan on the road within two hours of dark turns in at a settlement it can reach before dark.</summary>
        public static bool TurnsIn(float hoursToDark, float hoursToSettlement) => hoursToDark <= 2f && hoursToDark > 0f && hoursToSettlement <= hoursToDark;

        /// <summary>How much longer than the off-road way (its time on the going) a road route may be and still be taken. A host
        /// keeps to the road unless the country is half as long again (1.5); a caravan where a road reaches at all (2.0).
        /// Set from the road census of cwe_naval_hyw, 2026-11-14 (tools/world/road_route_census.py): the road between two gates
        /// takes x1.21 the straight way's time on the going (median; x1.56 its bare length), so at 1.5 the road is taken on 77 %
        /// of trips and at 2.0 on 92 %. The design's first figures (1.03 and 1.5, D7) took it on 20 % and 77 %: too few for
        /// hosts, which marched by road. Applied overnight under the user's 11-14 instruction.</summary>
        public const float CaravanRoadSlack = 2.0f, HostRoadSlack = 1.5f;

        // ------------------------------------------------------------------ the day's friction and the campaign gait (4.12)

        /// <summary>Hours a day lost to breaking and making camp: 0.25 under 100 men, 0.5 for 100-299, 1 for 300 or more.</summary>
        public static float CampHours(int men) => men < 100 ? 0.25f : men < 300 ? 0.5f : 1f;

        /// <summary>Hours before the tail of a column starts after its head: 4,200 foot an hour pass on a 4-lane road. An army
        /// counts its total.</summary>
        public static float ColumnHours(int men) => Math.Max(0, men) / 4200f;

        /// <summary>The hours a host really marches in a day with the campaign gait: the sun's hours less the camp, the column,
        /// the midday halt.</summary>
        public static float FrictionHours(float dayHours, int men, float middayHours) =>
            Math.Max(0f, dayHours - CampBeforeDark - CampHours(men) - ColumnHours(men) - middayHours);

        /// <summary>march_gait: the factor on native's base speed that replaces its size term (and its cavalry and
        /// mounted-footmen bonuses) with the kind's gait: gait in native units over base x (200 / (200 + men))^0.4 x
        /// (1 + cavalry + mounted footmen). Native's other factors (cargo, herd, wounded, prisoners, morale) stay as they are.</summary>
        public static float GaitFactor(MarchRules.Kind kind, int men, float cavalryBonus, float mountedFootBonus, float baseSpeed, float unitsPerMetre)
        {
            double native = baseSpeed * Math.Pow(200.0 / (200.0 + Math.Max(0, men)), 0.4) * (1.0 + cavalryBonus + mountedFootBonus);
            return native <= 0.0 ? 1f : (float)(MarchRules.Gait(kind) * unitsPerMetre / native);
        }

        // ------------------------------------------------------------------ B's patches, by the measured pace P (4.10)

        public static float CohesionADay(float pace) => -2f * pace;
        public static float FoodPerTrip(float pace) => 1f / pace;
        public static float SiegePreparation(float pace) => 1f + 0.625f * (1f / pace - 1f);
        public static float GatheringTimeout(float pace) => 1f / pace;
        public static float EscortTimer(float pace) => 1f / pace;

        /// <summary>The pace of a synthetic march against B's (a camping host's hours every day): the rules above over days of
        /// fixed conditions. enemyEvery: every n-th day's evening is in enemy land (0: never).</summary>
        public static float SyntheticPace(int days, float dayHours, int men, MarchGoing.Season season, bool hotGround, int enemyEvery)
        {
            float marched = 0f, b = 0f;
            int since = 0;
            bool rest = false;
            for (int d = 0; d < days; d++)
            {
                b += MarchHours(dayHours, true);
                if (!rest) marched += MarchHours(dayHours, true) - MiddayHours(men, season, hotGround, false);
                since = MarchedAfter(since, rest);
                rest = RestsTomorrow(new Evening { Marched = since, EnemyLand = enemyEvery > 0 && d % enemyEvery == 0, FoodDays = 10f, HealthyShare = 1f, Morale = 50f });
            }
            return b <= 0f ? 0f : marched / b;
        }
    }
}
