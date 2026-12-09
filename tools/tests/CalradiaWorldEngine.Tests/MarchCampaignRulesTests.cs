using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Party;
using Xunit;
using Ground = CalradiaWorldEngine.Gameplay.Party.MarchGoing.Ground;
using GoKind = CalradiaWorldEngine.Gameplay.Party.MarchGoing.Kind;
using Season = CalradiaWorldEngine.Gameplay.Party.MarchGoing.Season;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-89, ARMY_MOVEMENT_TERRAIN.md 4.1 and 4.2: the going and the going raster.</summary>
    public class MarchGoingTests
    {
        private static float F(GoKind kind, Ground ground, float grade = 0f, bool snow = false, bool road = false, bool nativeForest = false, bool nativeDesert = false) =>
            MarchGoing.Factor(kind, ground, grade, snow, road, nativeForest, nativeDesert);

        [Fact]
        public void Open_flat_ground_is_one_for_every_kind()
        {
            foreach (GoKind k in Enum.GetValues(typeof(GoKind)))
            {
                Assert.Equal(1f, F(k, Ground.Open), 4);
                Assert.Equal(1f, F(k, Ground.Settlement), 4);
            }
        }

        [Fact]
        public void The_tables_rows()
        {
            Assert.Equal(0.8f, F(GoKind.Foot, Ground.Forest), 3);
            Assert.Equal(0.5f, F(GoKind.Foot, Ground.Marsh), 3);
            Assert.Equal(0.65f, F(GoKind.Foot, Ground.Dunes), 3);
            Assert.Equal(0.7f, F(GoKind.Foot, Ground.Rock), 3);
            Assert.Equal(0.75f, F(GoKind.Foot, Ground.Open, snow: true), 3);
            Assert.Equal(0.9f, F(GoKind.Foot, Ground.Open, snow: true, road: true), 3);
            // By kind: through forest with carts 0.7; a small band 0.86; camels on sand 0.895; riders in a bog 0.25.
            Assert.Equal(0.7f, F(GoKind.Carts, Ground.Forest), 3);
            Assert.Equal(0.86f, F(GoKind.SmallBand, Ground.Forest), 3);
            Assert.Equal(0.895f, F(GoKind.Camels, Ground.Dunes), 3);
            Assert.Equal(0.25f, F(GoKind.Mounted, Ground.Marsh), 3);
            Assert.Equal(1f - 0.8f * (1f - 0.705f), F(GoKind.Mounted, Ground.Open, 0.10f), 2);   // horses climb well
            // Effects multiply: forest on a 10 % climb.
            Assert.Equal(0.8f * MarchGoing.SlopeG(0.10f), F(GoKind.Foot, Ground.Forest, 0.10f), 3);
        }

        [Fact]
        public void The_clamp()
        {
            Assert.Equal(MarchGoing.Least, F(GoKind.Carts, Ground.Marsh), 4);   // 1 - 1.6 x 0.5 = 0.2: "go round"
            Assert.Equal(MarchGoing.Least, F(GoKind.Foot, Ground.Marsh, 0.5f, true), 4);
            foreach (GoKind k in Enum.GetValues(typeof(GoKind)))
                foreach (Ground g in Enum.GetValues(typeof(Ground)))
                    for (float grade = -0.6f; grade <= 0.6f; grade += 0.05f)
                        foreach (bool snow in new[] { false, true })
                            foreach (bool road in new[] { false, true })
                                foreach (bool nf in new[] { false, true })
                                    foreach (bool nd in new[] { false, true })
                                        Assert.InRange(F(k, g, grade, snow, road, nf, nd), MarchGoing.Least, MarchGoing.Most);
        }

        [Fact]
        public void A_road_is_its_own_ground()
        {
            foreach (Ground g in Enum.GetValues(typeof(Ground))) Assert.Equal(1f, F(GoKind.Carts, g, road: true), 4);
            Assert.Equal(MarchGoing.SlopeG(0.10f), F(GoKind.Foot, Ground.Marsh, 0.10f, road: true), 4);   // the road's own grade counts
        }

        [Fact]
        public void Natives_forest_and_desert_are_not_counted_twice()
        {
            Assert.Equal(1f, F(GoKind.Foot, Ground.Forest, nativeForest: true), 4);
            Assert.Equal(1f, F(GoKind.SmallBand, Ground.Forest, nativeForest: true), 4);
            Assert.Equal(1f - 0.3f * 0.2f, F(GoKind.Mounted, Ground.Forest, nativeForest: true), 4);   // only the extra (k - 1) x 0.2
            Assert.Equal(1f - 0.5f * 0.2f, F(GoKind.Carts, Ground.Forest, nativeForest: true), 4);
            // Dunes on a Desert face: native's 0.9 times ours comes to the dunes' 0.65.
            Assert.Equal(0.65f, 0.9f * F(GoKind.Foot, Ground.Dunes, nativeDesert: true), 3);
        }

        [Fact]
        public void Toblers_ratio()
        {
            var table = new (float Grade, float Share)[] { (0.05f, 0.84f), (0.10f, 0.70f), (0.15f, 0.59f), (0.20f, 0.50f), (0.30f, 0.35f), (-0.10f, 1f), (-0.20f, 0.70f), (0f, 1f), (-0.05f, 1f) };
            foreach (var row in table) Assert.Equal(row.Share, MarchGoing.SlopeG(row.Grade), 2);
            for (float g = -0.30f; g <= 0.30f; g += 0.01f)
            {
                double formula = Math.Min(1.0, Math.Exp(-3.5 * Math.Abs(g + 0.05)) / Math.Exp(-3.5 * 0.05));
                Assert.Equal((float)formula, MarchGoing.SlopeG(g), 4);
                if (g > 0f) Assert.True(MarchGoing.SlopeG(g + 0.01f) < MarchGoing.SlopeG(g), "it falls as the climb rises");
            }
        }

        [Theory]
        [InlineData(100, 0, false, false, GoKind.Foot)]
        [InlineData(100, 49, false, false, GoKind.Foot)]
        [InlineData(100, 50, false, false, GoKind.Mounted)]
        [InlineData(39, 39, false, false, GoKind.SmallBand)]
        [InlineData(30, 30, false, true, GoKind.Camels)]
        [InlineData(300, 300, true, false, GoKind.Carts)]
        public void Kind_from_the_roster(int men, int riders, bool carts, bool camels, GoKind kind) =>
            Assert.Equal(kind, MarchGoing.KindOf(men, riders, carts, camels));

        /// <summary>4 x 3 cells of 50 m from (100, 200): row 1 is forest, cell (3, 2) marsh with winter snow, cell (0, 0) climbs east
        /// 10 % and north 20 %, cell (1, 0) has snow in the shoulder seasons.</summary>
        private static GoingRaster Fixture()
        {
            var ground = new byte[12];
            var grade = new sbyte[24];
            for (int i = 0; i < 4; i++) ground[4 + i] = (byte)Ground.Forest;
            ground[2 * 4 + 3] = (byte)((byte)Ground.Marsh | GoingRaster.SnowWinter);
            ground[1] = GoingRaster.SnowShoulder;
            grade[0] = 10;
            grade[1] = 20;
            return new GoingRaster(4, 3, 50f, 100f, 200f, ground, grade);
        }

        [Fact]
        public void The_raster_round_trips_and_reads_open_and_flat_outside()
        {
            GoingRaster r = Fixture();
            byte[] file = r.Write();
            Assert.Equal(GoingRaster.HeaderBytes + 12 * 3, file.Length);
            Assert.Equal("CWGO", System.Text.Encoding.ASCII.GetString(file, 0, 4));
            GoingRaster back = GoingRaster.Read(file);
            Assert.Equal(file, back.Write());
            Assert.Equal(4, back.Width);
            Assert.Equal(50f, back.Cell);
            Assert.Equal(Ground.Forest, back.GroundAt(100f + 75f, 200f + 60f));
            Assert.Equal(Ground.Open, back.GroundAt(100f + 75f, 200f + 10f));
            Assert.Equal(Ground.Marsh, back.GroundAt(100f + 199f, 200f + 149f));
            // Outside: open, flat, no snow.
            foreach (var p in new[] { (99f, 210f), (301f, 210f), (150f, 199f), (150f, 351f), (-1e6f, 1e6f) })
            {
                Assert.Equal(Ground.Open, back.GroundAt(p.Item1, p.Item2));
                Assert.Equal(0f, back.GradeAlong(p.Item1, p.Item2, 1f, 0f));
                Assert.False(back.LyingSnow(p.Item1, p.Item2, Season.Winter));
            }
            // The grade: north-east positive.
            Assert.Equal(0.10f, back.GradeAlong(110f, 210f, 1f, 0f), 4);
            Assert.Equal(-0.10f, back.GradeAlong(110f, 210f, -5f, 0f), 4);
            Assert.Equal(0.20f, back.GradeAlong(110f, 210f, 0f, 1f), 4);
            Assert.Equal(0.30f / (float)Math.Sqrt(2.0), back.GradeAlong(110f, 210f, 1f, 1f), 4);
            Assert.Equal(0f, back.GradeAlong(110f, 210f, 0f, 0f));
            // Snow by season.
            Assert.True(back.LyingSnow(299f, 349f, Season.Winter));
            Assert.False(back.LyingSnow(299f, 349f, Season.Spring));
            Assert.True(back.LyingSnow(160f, 210f, Season.Autumn));
            Assert.True(back.LyingSnow(160f, 210f, Season.Winter));
            Assert.False(back.LyingSnow(160f, 210f, Season.Summer));
            // Bad files.
            Assert.Throws<InvalidDataException>(() => GoingRaster.Read(new byte[10]));
            byte[] bad = (byte[])file.Clone();
            bad[3] = (byte)'X';
            Assert.Throws<InvalidDataException>(() => GoingRaster.Read(bad));
            Assert.Throws<InvalidDataException>(() => GoingRaster.Read(file.Take(file.Length - 1).ToArray()));
        }

        [Fact]
        public void A_paths_time_on_the_going()
        {
            // 10 cells in a row, the eastern five forest: 500 m of path is 250 m of meadow and 250 m of forest.
            var ground = new byte[10];
            for (int i = 5; i < 10; i++) ground[i] = (byte)Ground.Forest;
            var r = new GoingRaster(10, 1, 50f, 0f, 0f, ground, new sbyte[20]);
            float[] xs = { 0f, 500f }, ys = { 25f, 25f };
            Assert.Equal(250f + 250f / 0.8f, MarchGoing.TimeOnGoing(r, xs, ys, 2, GoKind.Foot, Season.Summer), 1);
            Assert.Equal(250f + 250f / 0.7f, MarchGoing.TimeOnGoing(r, xs, ys, 2, GoKind.Carts, Season.Summer), 1);
            Assert.Equal(0f, MarchGoing.TimeOnGoing(r, xs, ys, 1, GoKind.Foot, Season.Summer));
        }

        [Fact]
        public void The_route_choice_with_the_going_counted()
        {
            float road = 1200f / 1.2f;   // 1,200 m of highway at +20 %: 1,000
            Assert.Equal(1.5f, MarchDay.HostRoadSlack);
            Assert.Equal(2.0f, MarchDay.CaravanRoadSlack);
            // The rule shipped in 0.1: the road's time against the off-road way's bare length x 1.15.
            Assert.True(MarchGoing.TakesRoad(road, 1000f, 1.15f));
            Assert.False(MarchGoing.TakesRoad(road, 860f, 1.15f));    // a road 16 % longer than the straight line: never taken
            // The census's median trip: the road x1.56 the straight line, x1.21 its time on the going. Shipped: no. Realistic: yes.
            Assert.False(MarchGoing.TakesRoad(1560f, 1000f, 1.15f));
            Assert.True(MarchGoing.TakesRoad(1560f, 1000f, 1560f / 1.21f, false));
            // A forest shortcut of 1,000 m is 1,250 on the going: the road.
            Assert.True(MarchGoing.TakesRoad(road, 1000f, 1000f / 0.8f, false));
            // A meadow cut 10 % shorter: a host keeps to the road all the same; one 40 % shorter it takes; a caravan still does not.
            Assert.True(MarchGoing.TakesRoad(road, 900f, 900f, false));
            Assert.False(MarchGoing.TakesRoad(road, 600f, 600f, false));
            Assert.True(MarchGoing.TakesRoad(road, 600f, 600f, true));
            Assert.False(MarchGoing.TakesRoad(road, 450f, 450f, true));
            // A world with no going raster: the off-road way's length x 1.27 stands for its time.
            Assert.True(MarchGoing.TakesRoad(road, 600f, -1f, false));     // 600 x 1.27 x 1.5 = 1,143
            Assert.False(MarchGoing.TakesRoad(road, 500f, -1f, false));    // 500 x 1.27 x 1.5 = 952
            Assert.Equal(MarchGoing.TakesRoad(road, 700f, 700f * MarchGoing.BlindGoing, false), MarchGoing.TakesRoad(road, 700f, -1f, false));
        }
    }

    /// <summary>R-89, ARMY_MOVEMENT_TERRAIN.md 4.4-4.6, 4.10 and the campaign part of 4.12.</summary>
    public class MarchDayTests
    {
        [Fact]
        public void The_marching_window_by_the_sun_at_46_degrees()
        {
            Assert.Equal(9.8f, MarchDay.DayHours(46f, -23.44f), 1);
            Assert.Equal(13.2f, MarchDay.DayHours(46f, 0f), 1);
            Assert.Equal(17.0f, MarchDay.DayHours(46f, 23.44f), 1);
            Assert.Equal(12.2f, MarchDay.MarchHours(MarchDay.DayHours(46f, 0f), true), 1);
            // The year's mean share of the day is B's 0.55.
            double mean = Enumerable.Range(0, 365).Average(d => MarchDay.DayHours(46f, 23.44f * (float)Math.Sin(2 * Math.PI * d / 365.0)) / 24.0);
            Assert.InRange(mean, 0.54, 0.57);
            Assert.Equal(24f, MarchDay.DayHours(80f, 23.44f));
            Assert.Equal(0f, MarchDay.DayHours(89f, -23.44f));
        }

        [Fact]
        public void Who_marches_when()
        {
            var host = MarchDay.Traveller.Host;
            Assert.True(MarchDay.Marches(host, false, 5f, 10f, false, true, false, false));
            Assert.False(MarchDay.Marches(host, true, 0f, 23f, false, true, false, false));          // halt at night
            Assert.False(MarchDay.Marches(host, false, 0.5f, 18f, false, true, false, false));       // a camping host stops an hour before dark
            Assert.True(MarchDay.Marches(host, false, 0.5f, 18f, false, false, false, false));
            Assert.True(MarchDay.Marches(host, true, 0f, 23f, true, true, false, false));            // chases and flights are exempt
            Assert.True(MarchDay.Marches(MarchDay.Traveller.Caravan, false, 0.5f, 18f, false, true, false, false));
            Assert.False(MarchDay.Marches(MarchDay.Traveller.Villagers, true, 0f, 1f, false, false, false, false));
            Assert.True(MarchDay.Marches(MarchDay.Traveller.Bandits, true, 0f, 1f, false, false, false, false));   // D2
            // D5: a desert caravan in summer goes by night and rests 11:00-14:00; otherwise as everyone.
            var desert = MarchDay.Traveller.DesertCaravan;
            Assert.True(MarchDay.Marches(desert, true, 0f, 2f, false, false, true, false));
            Assert.False(MarchDay.Marches(desert, false, 6f, 12f, false, false, true, false));
            Assert.True(MarchDay.Marches(desert, false, 4f, 14f, false, false, true, false));
            Assert.False(MarchDay.Marches(desert, true, 0f, 2f, false, false, false, false));
            // D6: ships sail on at night on open sea and put in on coastal sea.
            Assert.True(MarchDay.Marches(MarchDay.Traveller.Ship, true, 0f, 2f, false, false, false, false));
            Assert.False(MarchDay.Marches(MarchDay.Traveller.Ship, true, 0f, 2f, false, false, false, true));
            Assert.True(MarchDay.Marches(MarchDay.Traveller.Ship, false, 3f, 12f, false, false, false, true));
        }

        /// <summary>R-111 step 1 (camp_march_day): the camp is the halt the campaign makes.</summary>
        [Fact]
        public void A_hosts_night_camp_follows_the_march_day()
        {
            Assert.False(MarchDay.InCamp(false, 5f, false, false));      // marching
            Assert.True(MarchDay.InCamp(false, 1f, false, false));       // an hour before dark: pitched
            Assert.True(MarchDay.InCamp(false, 0.5f, false, false));
            Assert.True(MarchDay.InCamp(true, 0f, false, false));        // the night
            Assert.True(MarchDay.InCamp(false, 8f, true, false));        // a rest day: all day
            Assert.False(MarchDay.InCamp(true, 0f, true, true));         // chasing, fleeing, relieving: never
            // The same window Marches gives a camping host: in camp exactly when it does not march.
            for (float toDark = 0f; toDark <= 12f; toDark += 0.25f)
                foreach (bool dark in new[] { false, true })
                {
                    if (dark && toDark > 0f) continue;
                    Assert.Equal(!MarchDay.Marches(MarchDay.Traveller.Host, dark, toDark, 12f, false, true, false, false), MarchDay.InCamp(dark, toDark, false, false));
                }
            // At 46 degrees: pitched at 17:36 at the equinox, 15:54 at midwinter, 19:30 at midsummer; in camp 11.8 h, 15.2 h, 8.0 h.
            float hours = MarchDay.CampHours(46f, 0f, out float pitch);
            Assert.Equal(17.6f, pitch, 1);
            Assert.Equal(11.8f, hours, 1);
            hours = MarchDay.CampHours(46f, -23.44f, out pitch);
            Assert.Equal(15.9f, pitch, 1);
            Assert.Equal(15.2f, hours, 1);
            hours = MarchDay.CampHours(46f, 23.44f, out pitch);
            Assert.Equal(19.5f, pitch, 1);
            Assert.Equal(8.0f, hours, 1);
        }

        [Fact]
        public void The_midday_halt()
        {
            Assert.Equal(1f, MarchDay.MiddayHours(300, Season.Spring, false, false));
            Assert.Equal(1f, MarchDay.MiddayHours(300, Season.Summer, false, false));
            Assert.Equal(3f, MarchDay.MiddayHours(300, Season.Summer, true, false));
            Assert.Equal(1f, MarchDay.MiddayHours(300, Season.Autumn, true, false));
            Assert.Equal(0f, MarchDay.MiddayHours(300, Season.Winter, false, false));
            Assert.Equal(0f, MarchDay.MiddayHours(99, Season.Spring, false, false));
            Assert.Equal(0f, MarchDay.MiddayHours(300, Season.Summer, true, true));
            Assert.True(MarchDay.InMidday(12f, 1f));
            Assert.True(MarchDay.InMidday(12.49f, 1f));
            Assert.False(MarchDay.InMidday(12.5f, 1f));
            Assert.False(MarchDay.InMidday(11.4f, 1f));
            Assert.True(MarchDay.InMidday(11f, 3f));
            Assert.True(MarchDay.InMidday(13.99f, 3f));
            Assert.False(MarchDay.InMidday(14f, 3f));
            Assert.False(MarchDay.InMidday(10.9f, 3f));
            Assert.False(MarchDay.InMidday(12f, 0f));
        }

        private static MarchDay.Evening Eve(int marched, bool enemy = false, bool forced = false, bool urgent = false, float food = 10f, float healthy = 1f, float morale = 50f,
            bool spate = false, int waited = 0, bool storm = false) =>
            new MarchDay.Evening { Marched = marched, EnemyLand = enemy, ForcedLately = forced, Urgent = urgent, FoodDays = food, HealthyShare = healthy, Morale = morale,
                FordInSpate = spate, FordWaited = waited, StormWithCarts = storm };

        [Fact]
        public void Rest_days()
        {
            Assert.Equal(4, MarchDay.RestAfter(Eve(0)));
            Assert.Equal(2, MarchDay.RestAfter(Eve(0, enemy: true)));
            Assert.Equal(2, MarchDay.RestAfter(Eve(0, forced: true)));
            Assert.Equal(2, MarchDay.RestAfter(Eve(0, food: 2.9f)));
            Assert.Equal(2, MarchDay.RestAfter(Eve(0, healthy: 0.49f)));
            Assert.Equal(2, MarchDay.RestAfter(Eve(0, morale: 29f)));
            Assert.False(MarchDay.RestsTomorrow(Eve(3)));
            Assert.True(MarchDay.RestsTomorrow(Eve(4)));
            Assert.False(MarchDay.RestsTomorrow(Eve(1, enemy: true)));
            Assert.True(MarchDay.RestsTomorrow(Eve(2, enemy: true)));
            // Never while chasing, fleeing or relieving.
            Assert.False(MarchDay.RestsTomorrow(Eve(10, urgent: true)));
            Assert.False(MarchDay.RestsTomorrow(Eve(10, urgent: true, spate: true, storm: true)));
            // A ford in spate: it waits, two days at the most.
            Assert.True(MarchDay.RestsTomorrow(Eve(0, spate: true, waited: 0)));
            Assert.True(MarchDay.RestsTomorrow(Eve(0, spate: true, waited: 1)));
            Assert.False(MarchDay.RestsTomorrow(Eve(0, spate: true, waited: 2)));
            // A storm day with carts is spent in camp and counts as the rest.
            Assert.True(MarchDay.RestsTomorrow(Eve(1, storm: true)));
            Assert.Equal(0, MarchDay.MarchedAfter(3, true));
            Assert.Equal(4, MarchDay.MarchedAfter(3, false));
            Assert.Equal(255, MarchDay.MarchedAfter(255, false));   // (a byte in the save)
        }

        [Fact]
        public void Forced_marches()
        {
            Assert.True(MarchDay.MayForce(true, false, false, false));
            Assert.True(MarchDay.MayForce(false, true, false, false));
            Assert.True(MarchDay.MayForce(false, false, true, false));
            Assert.True(MarchDay.MayForce(false, false, false, true));
            Assert.False(MarchDay.MayForce(false, false, false, false));
            Assert.True(MarchDay.ForcedNow(true, 0f));
            Assert.True(MarchDay.ForcedNow(true, 2.9f));
            Assert.False(MarchDay.ForcedNow(true, 3f));        // three hours at the most
            Assert.False(MarchDay.ForcedNow(true, -1f));
            Assert.False(MarchDay.ForcedNow(false, 1f));
            MarchDay.ForcedCost(1, out float speed, out float loss);
            Assert.Equal(0.85f, speed, 3);
            Assert.Equal(0.01f, loss, 4);
            MarchDay.ForcedCost(2, out speed, out loss);        // two nights double it
            Assert.Equal(0.70f, speed, 3);
            Assert.Equal(0.02f, loss, 4);
            MarchDay.ForcedCost(5, out speed, out loss);
            Assert.Equal(0.70f, speed, 3);
            MarchDay.ForcedCost(0, out speed, out loss);        // a rested night
            Assert.Equal(1f, speed);
            Assert.Equal(0f, loss);
        }

        [Fact]
        public void A_caravans_stages()
        {
            Assert.True(MarchDay.StaysTheNight(2f, 3f));
            Assert.False(MarchDay.StaysTheNight(3f, 2f));
            Assert.True(MarchDay.TurnsIn(1.5f, 1f));
            Assert.False(MarchDay.TurnsIn(3f, 1f));     // not yet within two hours of dark
            Assert.False(MarchDay.TurnsIn(1.5f, 2f));   // it cannot reach it before dark
            Assert.False(MarchDay.TurnsIn(0f, 0f));
        }

        [Fact]
        public void The_days_friction()
        {
            Assert.Equal(0.25f, MarchDay.CampHours(50));
            Assert.Equal(0.5f, MarchDay.CampHours(100));
            Assert.Equal(0.5f, MarchDay.CampHours(299));
            Assert.Equal(1f, MarchDay.CampHours(300));
            Assert.InRange(MarchDay.ColumnHours(1000) * 60f, 14f, 15f);    // 1,000 men: 15 min
            Assert.Equal(1.2f, MarchDay.ColumnHours(5000), 1);         // 5,000 men: 1.2 h
            Assert.Equal(13.2f - 1f - 1f - 0.238f - 1f, MarchDay.FrictionHours(13.2f, 1000, 1f), 2);
            Assert.Equal(0f, MarchDay.FrictionHours(2f, 5000, 3f));
        }

        [Fact]
        public void The_campaign_gait_replaces_the_size_term_only()
        {
            float units = 3.91f / 1.4f;   // (the reference party's 3.91 is 1.4 m/s)
            Assert.Equal(3.63f, MarchRules.FootGait * units, 2);   // foot 1.3 m/s = native 3.63
            foreach (int men in new[] { 20, 100, 300, 1000, 2000, 5000 })
            {
                double size = 4.6 * Math.Pow(200.0 / (200 + men), 0.4);
                // A foot host: native's size term times the factor is the gait.
                Assert.Equal(1.3f * units, (float)size * MarchDay.GaitFactor(MarchRules.Kind.Foot, men, 0f, 0f, 4.6f, units), 3);
                // All riders: native's cavalry bonus is taken out too.
                Assert.Equal(1.7f * units, (float)(size * 1.3) * MarchDay.GaitFactor(MarchRules.Kind.Mounted, men, 0.3f, 0f, 4.6f, units), 3);
                // Native's other factors stay: a host at 0.8 of its speed for cargo and wounded is at 0.8 of the gait.
                Assert.Equal(0.8f * 1.3f * units, (float)(size * 0.8) * MarchDay.GaitFactor(MarchRules.Kind.Foot, men, 0f, 0f, 4.6f, units), 3);
            }
            // The 4.12 table: native's gait 0.8 m/s for 1,000 men becomes 1.3.
            Assert.Equal(1.3f / 0.80f, MarchDay.GaitFactor(MarchRules.Kind.Foot, 1000, 0f, 0f, 4.6f, units), 1);
        }

        [Fact]
        public void The_balance_patches_by_the_measured_pace()
        {
            Assert.Equal(-1.1f, MarchDay.CohesionADay(0.55f), 2);
            Assert.Equal(1.8f, MarchDay.FoodPerTrip(0.55f), 1);
            Assert.Equal(1.5f, MarchDay.SiegePreparation(0.55f), 1);
            Assert.Equal(1.8f, MarchDay.GatheringTimeout(0.55f), 1);
            Assert.Equal(-0.74f, MarchDay.CohesionADay(0.37f), 2);
            Assert.Equal(2.7f, MarchDay.FoodPerTrip(0.37f), 1);
            Assert.Equal(2.1f, MarchDay.SiegePreparation(0.37f), 1);
            Assert.Equal(2.7f, MarchDay.GatheringTimeout(0.37f), 1);
            Assert.Equal(2.7f, MarchDay.EscortTimer(0.37f), 1);
            Assert.Equal(1f, MarchDay.SiegePreparation(1f), 4);   // native's pace: nothing changes
        }

        [Fact]
        public void A_sixty_day_march()
        {
            // A campaign that mixes home and enemy land: 0.68 of B's pace.
            Assert.InRange(MarchDay.SyntheticPace(60, 13.2f, 300, Season.Spring, false, 2), 0.65f, 0.71f);
            // At home: a rest in five and the midday hour.
            Assert.InRange(MarchDay.SyntheticPace(60, 13.2f, 300, Season.Spring, false, 0), 0.70f, 0.76f);
            // In enemy land throughout: a rest in three.
            Assert.InRange(MarchDay.SyntheticPace(60, 13.2f, 300, Season.Spring, false, 1), 0.58f, 0.64f);
            // A small party takes no midday halt, but this rule's rest days are a host's: the caller only asks for hosts.
            Assert.True(MarchDay.SyntheticPace(60, 13.2f, 50, Season.Spring, false, 0) > MarchDay.SyntheticPace(60, 13.2f, 300, Season.Spring, false, 0));
        }
    }

    /// <summary>R-89, ARMY_MOVEMENT_TERRAIN.md 4.3 and 4.11.</summary>
    public class MarchCrossingsTests
    {
        [Fact]
        public void The_bridge_halt()
        {
            Assert.Equal(4, MarchCrossings.BridgeLanes(1));
            Assert.Equal(3, MarchCrossings.BridgeLanes(2));
            Assert.Equal(2, MarchCrossings.BridgeLanes(3));
            Assert.Equal(2, MarchCrossings.BridgeLanes(0));
            Assert.InRange(MarchCrossings.BridgeHalt(300, 0, 0, 2) * 60f, 1.9f, 2.4f);          // 300 foot on a 2-lane bridge: +2 game minutes
            Assert.InRange(MarchCrossings.BridgeHalt(1000, 0, 0, 2) * 60f, 6.8f, 7.5f);         // a 1,000-man army: +7 minutes
            Assert.Equal(6.25f, (MarchCrossings.BridgeHalt(1000, 0, 25, 2) - MarchCrossings.BridgeHalt(1000, 0, 0, 2)) * 60f, 1);   // +6 more for 25 carts
            Assert.InRange(MarchCrossings.BridgeHalt(7000, 3000, 0, 2), 2.0f, 2.7f);            // Stirling: about 2.5 hours
            Assert.Equal(0f, MarchCrossings.BridgeHalt(5000, 2000, 0, 4));                      // a bridge as wide as the road: none
        }

        [Fact]
        public void The_ford_halt_wider_but_slower()
        {
            // About the same for foot, easier for riders, slow for carts.
            Assert.InRange(MarchCrossings.FordHalt(300, 0, 0, 24f) * 60f, 0f, 1f);
            Assert.True(MarchCrossings.FordHalt(0, 300, 0, 24f) < MarchCrossings.BridgeHalt(0, 300, 0, 2));
            Assert.InRange(MarchCrossings.FordHalt(0, 0, 25, 24f) * 60f, 11.5f, 13f);            // 25 carts: about 12 minutes
            Assert.True(MarchCrossings.FordHalt(0, 0, 25, 24f) > MarchCrossings.BridgeHalt(0, 0, 25, 2));
        }

        [Fact]
        public void A_crossing_is_charged_once()
        {
            MarchCrossings.Astride a = MarchCrossings.Astride.None;
            Assert.False(MarchCrossings.Enters(ref a, -1));
            Assert.True(MarchCrossings.Enters(ref a, 5));
            for (int tick = 0; tick < 100; tick++) Assert.False(MarchCrossings.Enters(ref a, 5));   // not per tick
            Assert.False(MarchCrossings.Enters(ref a, -1));
            Assert.True(MarchCrossings.Enters(ref a, 5));       // back again: a new crossing
            Assert.False(MarchCrossings.Enters(ref a, 5));
            Assert.True(MarchCrossings.Enters(ref a, 7));       // straight on to another
        }

        [Fact]
        public void Caught_astride()
        {
            Assert.Equal(1f / 3f, MarchCrossings.AcrossShare(0f, 1f, false), 4);
            Assert.Equal(0.5f, MarchCrossings.AcrossShare(0.5f, 1f, false), 4);
            Assert.Equal(2f / 3f, MarchCrossings.AcrossShare(1f, 1f, false), 4);
            Assert.Equal(2f / 3f, MarchCrossings.AcrossShare(9f, 1f, false), 4);
            Assert.Equal(0.5f, MarchCrossings.AcrossShare(1f, 1f, true), 4);    // a ford: never more than half across
            Assert.Equal(1f, MarchCrossings.DefenderScale(false, true, 0.5f));  // not astride
            Assert.Equal(1f, MarchCrossings.DefenderScale(true, false, 0.5f));  // a meeting engagement
            Assert.Equal(0.5f, MarchCrossings.DefenderScale(true, true, 0.5f));
            for (float s = -1f; s <= 2f; s += 0.1f) Assert.InRange(MarchCrossings.DefenderScale(true, true, s), 1f / 3f, 2f / 3f);
        }

        [Fact]
        public void Bandits_lurk_off_the_far_end()
        {
            var rng = new Random(4);
            for (int i = 0; i < 200; i++)
            {
                // A bridge from (0, 0) to (100, 0); the busier end is A, so the far end is B.
                MarchCrossings.LurkPoint(0f, 0f, 100f, 0f, true, (float)rng.NextDouble(), (float)rng.NextDouble(), out float x, out float y);
                Assert.InRange(x, 100f + 150f, 100f + 300f);
                Assert.InRange(y, -60f, 60f);
                MarchCrossings.LurkPoint(0f, 0f, 100f, 0f, false, (float)rng.NextDouble(), (float)rng.NextDouble(), out x, out y);
                Assert.InRange(x, -300f, -150f);
            }
            MarchCrossings.LurkPoint(0f, 0f, 0f, 80f, true, 0f, 0.5f, out float px, out float py);
            Assert.Equal(0f, px, 3);
            Assert.Equal(80f + 150f, py, 3);
        }

        [Fact]
        public void A_fords_state()
        {
            var S = MarchCrossings.FordState.Spate;
            var F = MarchCrossings.FordState.Fordable;
            Assert.Equal(S, MarchCrossings.StateOf(Season.Spring, 0.2f, false, -1f, false, 0));       // snowmelt: the first half of spring
            Assert.Equal(F, MarchCrossings.StateOf(Season.Spring, 0.7f, false, -1f, false, 0));
            Assert.Equal(S, MarchCrossings.StateOf(Season.Spring, 0.7f, true, -1f, false, 0));        // a mountain river: all spring
            Assert.Equal(S, MarchCrossings.StateOf(Season.Summer, 0.5f, false, 10f, false, 0));       // heavy rain 10 hours ago
            Assert.Equal(S, MarchCrossings.StateOf(Season.Summer, 0.5f, false, 36f, false, 0));
            Assert.Equal(F, MarchCrossings.StateOf(Season.Summer, 0.5f, false, 37f, false, 0));
            Assert.Equal(F, MarchCrossings.StateOf(Season.Summer, 0.5f, false, -1f, false, 0));
            Assert.Equal(MarchCrossings.FordState.Frozen, MarchCrossings.StateOf(Season.Winter, 0.5f, false, 5f, true, 5));
            Assert.Equal(S, MarchCrossings.StateOf(Season.Winter, 0.5f, false, 5f, true, 4));
            Assert.Equal(F, MarchCrossings.StateOf(Season.Winter, 0.5f, false, -1f, false, 9));
            Assert.True(MarchCrossings.MayCross(F, false));
            Assert.False(MarchCrossings.MayCross(S, false));
            Assert.True(MarchCrossings.MayCross(S, true));     // a party chasing or fleeing may force it
            Assert.True(MarchCrossings.MayCross(MarchCrossings.FordState.Frozen, false));
            Assert.Equal(0.7f, MarchCrossings.WaterShare(F));
            Assert.Equal(1f, MarchCrossings.WaterShare(MarchCrossings.FordState.Frozen));
        }

        [Fact]
        public void A_ford_or_a_bridge()
        {
            float hours = 24f / 2820f;   // game hours a real second at 1x
            var open = MarchCrossings.FordState.Fordable;
            // The same two ways: by a ford with 30 m of water, or 25 m further round by a 2-lane bridge.
            // A host with 25 carts (1.0 m/s): the bridge.
            float fordCarts = MarchCrossings.WayHours(1000f, 30f, 1.0f, hours, GoKind.Carts, true, open, MarchCrossings.FordHalt(200, 0, 25, 24f));
            float bridgeCarts = MarchCrossings.WayHours(1025f, 0f, 1.0f, hours, GoKind.Carts, false, open, MarchCrossings.BridgeHalt(200, 0, 25, 2));
            Assert.True(bridgeCarts < fordCarts, $"carts: bridge {bridgeCarts} h, ford {fordCarts} h");
            // A light band (30 men at 1.3 m/s): the ford.
            float fordBand = MarchCrossings.WayHours(1000f, 30f, 1.3f, hours, GoKind.SmallBand, true, open, MarchCrossings.FordHalt(30, 0, 0, 24f));
            float bridgeBand = MarchCrossings.WayHours(1025f, 0f, 1.3f, hours, GoKind.SmallBand, false, open, MarchCrossings.BridgeHalt(30, 0, 0, 2));
            Assert.True(fordBand < bridgeBand, $"a band: ford {fordBand} h, bridge {bridgeBand} h");
            // In spate the ford is left out.
            Assert.True(float.IsPositiveInfinity(MarchCrossings.WayHours(1000f, 30f, 1.3f, hours, GoKind.SmallBand, true, MarchCrossings.FordState.Spate, 0f)));
            Assert.False(float.IsInfinity(MarchCrossings.WayHours(1025f, 0f, 1.3f, hours, GoKind.SmallBand, false, MarchCrossings.FordState.Spate, 0f)));
            // On the ice: no slower than the road.
            Assert.Equal(MarchCrossings.WayHours(1000f, 0f, 1.3f, hours, GoKind.Foot, false, open, 0f),
                MarchCrossings.WayHours(1000f, 30f, 1.3f, hours, GoKind.Foot, true, MarchCrossings.FordState.Frozen, 0f), 4);
        }

        private static MarchCrossings.Ford Ford(int face, float ax, float ay, float bx, float by) => new MarchCrossings.Ford { Face = face, Ax = ax, Ay = ay, Bx = bx, By = by };

        [Fact]
        public void The_ford_sets_hash()
        {
            var a = new[] { Ford(10, 0f, 0f, 50f, 0f), Ford(22, 5f, 5f, 5f, 60f), Ford(3, 1f, 2f, 3f, 4f) };
            string h = MarchCrossings.Hash(a);
            Assert.Equal(16, h.Length);
            Assert.Equal(h, MarchCrossings.Hash(a.Reverse()));                 // any order
            Assert.Equal(h, MarchCrossings.Hash(a.ToList()));
            Assert.NotEqual(h, MarchCrossings.Hash(a.Take(2)));                // a ford gone
            var moved = (MarchCrossings.Ford[])a.Clone();
            moved[1].By = 61f;
            Assert.NotEqual(h, MarchCrossings.Hash(moved));                    // a bank moved
            moved = (MarchCrossings.Ford[])a.Clone();
            moved[0].Face = 11;
            Assert.NotEqual(h, MarchCrossings.Hash(moved));
            Assert.Equal(MarchCrossings.Hash(null), MarchCrossings.Hash(new MarchCrossings.Ford[0]));
            Assert.NotEqual(h, MarchCrossings.Hash(null));
        }

        [Fact]
        public void The_load_fix()
        {
            var saved = new Dictionary<int, MarchCrossings.Ford> { [10] = Ford(10, 0f, 0f, 50f, 0f), [22] = Ford(22, 5f, 5f, 5f, 60f) };
            var off = new HashSet<int>();   // fords off, or the set changed: neither is a ford now
            // Standing in a ford that is one no longer: to its nearer bank, target reset.
            Assert.True(MarchCrossings.LoadFix(saved, off, 10, 10f, 0f, 3, out bool moved, out float x, out float y, out bool reset));
            Assert.True(moved);
            Assert.True(reset);
            Assert.Equal(0f, x);
            Assert.Equal(0f, y);
            Assert.True(MarchCrossings.LoadFix(saved, off, 10, 40f, 1f, 3, out moved, out x, out y, out reset));
            Assert.Equal(50f, x);
            // Heading for a point in one: the target is reset, the party stays.
            Assert.True(MarchCrossings.LoadFix(saved, off, 2, 300f, 300f, 22, out moved, out x, out y, out reset));
            Assert.False(moved);
            Assert.True(reset);
            Assert.Equal(300f, x);
            // Elsewhere: untouched.
            Assert.False(MarchCrossings.LoadFix(saved, off, 2, 300f, 300f, 4, out moved, out x, out y, out reset));
            Assert.False(moved);
            Assert.False(reset);
            // The same set: nothing to fix. One ford kept, one gone: only the gone one.
            Assert.False(MarchCrossings.LoadFix(saved, new HashSet<int> { 10, 22 }, 10, 10f, 0f, 22, out moved, out x, out y, out reset));
            Assert.True(MarchCrossings.LoadFix(saved, new HashSet<int> { 10 }, 22, 5f, 50f, 10, out moved, out x, out y, out reset));
            Assert.True(moved);
            Assert.Equal(60f, y);
            // No saved fords (an old save): nothing.
            Assert.False(MarchCrossings.LoadFix(null, off, 10, 10f, 0f, 10, out moved, out x, out y, out reset));
            Assert.False(MarchCrossings.LoadFix(saved, null, -1, 10f, 0f, -1, out moved, out x, out y, out reset));
        }

        [Fact]
        public void No_party_ends_its_hour_in_a_ford()
        {
            var fords = new Dictionary<int, MarchCrossings.Ford> { [10] = Ford(10, 0f, 0f, 50f, 0f) };
            Assert.True(MarchCrossings.StepOff(fords, 10, 400f, 0f, out float x, out float y));   // on to the bank it is heading for
            Assert.Equal(50f, x);
            Assert.True(MarchCrossings.StepOff(fords, 10, -400f, 0f, out x, out y));
            Assert.Equal(0f, x);
            Assert.False(MarchCrossings.StepOff(fords, 11, 400f, 0f, out x, out y));
            Assert.False(MarchCrossings.StepOff(null, 10, 400f, 0f, out x, out y));
        }
    }

    /// <summary>R-89, ARMY_MOVEMENT_TERRAIN.md 4.8.</summary>
    public class MarchOrderTests
    {
        private const float None = float.PositiveInfinity;

        [Fact]
        public void The_state_pickers_table()
        {
            var open = MarchOrder.Threat.Open;
            var closed = MarchOrder.Threat.Closed;
            var fighting = MarchOrder.Threat.Fighting;
            Assert.Equal(open, MarchOrder.Pick(false, None, false, 200, true, false));
            Assert.Equal(closed, MarchOrder.Pick(true, None, false, 200, true, false));          // enemy land
            Assert.Equal(open, MarchOrder.Pick(false, 3f, false, 200, true, false));             // a hostile party at 3 x spotting
            Assert.Equal(closed, MarchOrder.Pick(false, 1.5f, false, 200, true, false));
            Assert.Equal(fighting, MarchOrder.Pick(false, 0.5f, false, 200, true, false));
            Assert.Equal(fighting, MarchOrder.Pick(true, 0.5f, false, 200, true, false));
            Assert.Equal(closed, MarchOrder.Pick(false, 0.5f, false, 50, true, false));          // too small to march fighting
            Assert.Equal(closed, MarchOrder.Pick(false, 0.5f, true, 200, true, false));          // already engaged
            Assert.Equal(closed, MarchOrder.Pick(false, 0.5f, false, 200, true, true));          // fleeing
            Assert.Equal(closed, MarchOrder.Pick(false, 0.5f, false, 200, false, false));        // no foot
            Assert.Equal(0.8f, MarchOrder.FightingSpeed);
        }

        [Fact]
        public void The_lay_out_per_state()
        {
            // The order of parts and the train's place.
            Assert.Equal(new[] { MarchOrder.Part.Van, MarchOrder.Part.Command, MarchOrder.Part.Foot, MarchOrder.Part.Ranged, MarchOrder.Part.Train, MarchOrder.Part.Rear }, MarchOrder.Order(MarchOrder.Threat.Open));
            MarchOrder.Part[] closed = MarchOrder.Order(MarchOrder.Threat.Closed);
            Assert.Equal(Array.IndexOf(closed, MarchOrder.Part.Command) + 1, Array.IndexOf(closed, MarchOrder.Part.Train));
            Assert.Equal(Array.IndexOf(closed, MarchOrder.Part.Train) + 1, Array.IndexOf(closed, MarchOrder.Part.Foot));
            Assert.Equal(closed, MarchOrder.Order(MarchOrder.Threat.Fighting));

            MarchOrder.Layout o = MarchOrder.For(MarchOrder.Threat.Open, 90, 24, 66, 1f, true);
            Assert.Equal(1f, o.GapShare);
            Assert.False(o.TrainInMiddle);
            Assert.Equal(0, o.FlankRiders);
            Assert.Equal(2, o.Scouts);
            Assert.Equal(170f, o.ScoutNear);
            Assert.Equal(250f, o.ScoutFar);

            MarchOrder.Layout c = MarchOrder.For(MarchOrder.Threat.Closed, 90, 24, 66, 1f, true);
            Assert.Equal(0.5f, c.GapShare);          // gaps halved
            Assert.True(c.TrainInMiddle);
            Assert.Equal(8, c.FlankRiders);          // a third of the riders
            Assert.Equal(40f, c.FlankOut);
            Assert.Equal(6, c.RearRiders);           // a quarter of the riders
            Assert.Equal(6, c.RearFoot);             // a tenth of the foot
            Assert.Equal(4, c.Scouts);               // doubled
            Assert.Equal(250f, c.ScoutNear);
            Assert.Equal(320f, c.ScoutFar);
            Assert.Equal(0, c.Abreast);
            // The caps: 12 flank riders, 8 scouts; and at 2x the forward scouts stay inside the full tier.
            MarchOrder.Layout big = MarchOrder.For(MarchOrder.Threat.Closed, 300, 60, 240, 2f, true);
            Assert.Equal(12, big.FlankRiders);
            Assert.Equal(8, big.Scouts);
            Assert.Equal(MarchOrder.FullTier, big.ScoutNear);
            Assert.Equal(MarchOrder.FullTier, big.ScoutFar);
            // Scouts are riders: a host with none sends none.
            Assert.Equal(0, MarchOrder.For(MarchOrder.Threat.Closed, 300, 0, 300, 1f, true).Scouts);

            // The fighting march: 6-8 abreast, off the road where the ground allows, the foot facing the threat.
            Assert.Equal(6, MarchOrder.For(MarchOrder.Threat.Fighting, 200, 40, 160, 1f, true).Abreast);
            Assert.Equal(8, MarchOrder.For(MarchOrder.Threat.Fighting, 400, 40, 360, 1f, true).Abreast);
            Assert.True(MarchOrder.For(MarchOrder.Threat.Fighting, 200, 40, 160, 1f, true).OffRoad);
            Assert.False(MarchOrder.For(MarchOrder.Threat.Fighting, 200, 40, 160, 1f, false).OffRoad);
            Assert.Equal(1, MarchOrder.FootSide(0f, 1f, 1f, 0f));     // marching north, the threat to the east: the foot on the right
            Assert.Equal(-1, MarchOrder.FootSide(0f, 1f, -1f, 0f));
            Assert.Equal(-1, MarchOrder.FootSide(1f, 0f, 0f, 1f));    // marching east, the threat to the north: on the left
        }

        [Fact]
        public void Scouts_off_screen()
        {
            Assert.Equal(1f, MarchOrder.SpottingFactor(0));
            Assert.Equal(1f, MarchOrder.SpottingFactor(1));       // a pair counts
            Assert.Equal(1.25f, MarchOrder.SpottingFactor(2));
            Assert.Equal(1.5f, MarchOrder.SpottingFactor(4));
            Assert.Equal(1.5f, MarchOrder.SpottingFactor(8));     // +50 % at the most
            Assert.Equal(0f, MarchOrder.SpotsInTime(0f));
            Assert.Equal(0.632f, MarchOrder.SpotsInTime(200f), 3);
            Assert.Equal(0.950f, MarchOrder.SpotsInTime(600f), 3);
            Assert.False(MarchOrder.HasInitiative(600f, 0.9));    // a host with scouts in the open is seldom surprised
            Assert.True(MarchOrder.HasInitiative(600f, 0.96));
            Assert.True(MarchOrder.HasInitiative(0f, 0.0));
        }

        [Fact]
        public void An_armys_broad_front()
        {
            var open = MarchOrder.Threat.Open;
            Assert.True(MarchOrder.BroadFront(3, true, false, false, open, false, false));
            Assert.False(MarchOrder.BroadFront(2, true, false, false, open, false, false));
            Assert.False(MarchOrder.BroadFront(3, false, false, false, open, false, false));
            Assert.False(MarchOrder.BroadFront(3, true, true, false, open, false, false));            // one file at a road,
            Assert.False(MarchOrder.BroadFront(3, true, false, true, open, false, false));            // a bridge or a pass,
            Assert.False(MarchOrder.BroadFront(3, true, false, false, MarchOrder.Threat.Fighting, false, false));   // on a fighting march,
            Assert.False(MarchOrder.BroadFront(3, true, false, false, open, true, false));            // and near its target
            Assert.True(MarchOrder.BroadFront(4, false, true, false, open, false, true));             // Khuzait on steppe
            Assert.False(MarchOrder.BroadFront(4, false, true, false, open, true, true));
            Assert.Equal(1, MarchOrder.Columns(2));
            Assert.Equal(2, MarchOrder.Columns(3));
            Assert.Equal(2, MarchOrder.Columns(5));
            Assert.Equal(3, MarchOrder.Columns(6));
            // Three members: two columns; the third behind the leader.
            var places = Enumerable.Range(0, 3).Select(i => { MarchOrder.Place(i, 3, out int c, out int r); return (c, r); }).ToArray();
            Assert.Equal(new[] { (0, 0), (1, 0), (0, 1) }, places);
            places = Enumerable.Range(0, 6).Select(i => { MarchOrder.Place(i, 6, out int c, out int r); return (c, r); }).ToArray();
            Assert.Equal(new[] { (0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (2, 1) }, places);
            Assert.Equal(-100f, MarchOrder.ColumnOffset(0, 2, 200f));
            Assert.Equal(100f, MarchOrder.ColumnOffset(1, 2, 200f));
            Assert.Equal(new[] { -200f, 0f, 200f }, Enumerable.Range(0, 3).Select(c => MarchOrder.ColumnOffset(c, 3, 200f)).ToArray());
            Assert.Equal(-75f, MarchOrder.ColumnOffset(0, 2, 50f));      // 150 m apart at the least
            Assert.Equal(200f, MarchOrder.ColumnOffset(1, 2, 900f));     // 400 m at the most
        }
    }
}
