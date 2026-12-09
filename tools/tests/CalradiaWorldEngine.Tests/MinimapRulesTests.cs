using System;
using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-162 the minimap and R-163 B2 the map-UI adapter (Logic/MinimapRules; tools/design/MOD_MAP_UI.md): when the disc hides, the
    /// projection and the turn, the rim, which places it draws, the merge of everything tracked, the mod's name, and the caption.</summary>
    [Collection("BattleSettings")]
    public class MinimapRulesTests
    {
        [Fact]
        public void The_switches_are_on_in_the_profile()
        {
            Assert.True(BattleSettings.Minimap);
            Assert.True(BattleSettings.ModMapUi);
            Assert.True(BattleSettings.MinimapRotate);
            Assert.Equal(900f, BattleSettings.MinimapRadiusM);
            Assert.Equal("NumpadMultiply", BattleSettings.MinimapKey);
        }

        // ---------------- when it shows ----------------

        private static MinimapScene Clear() => new MinimapScene { SwitchOn = true, HasSheet = true, HasPlayer = true };

        [Fact]
        public void A_clear_scene_shows_the_disc() => Assert.Null(MinimapRules.HiddenWhy(Clear()));

        [Fact]
        public void Each_reason_hides_it_and_says_why()
        {
            var cases = new List<(Func<MinimapScene, MinimapScene> Set, string Why)>
            {
                (s => { s.SwitchOn = false; return s; }, "switched off"),
                (s => { s.HiddenByPlayer = true; return s; }, "hidden by the player"),
                (s => { s.HasSheet = false; return s; }, "no baked sheet"),
                (s => { s.HasPlayer = false; return s; }, "no player"),
                (s => { s.Conversation = true; return s; }, "a conversation"),
                (s => { s.Battle = true; return s; }, "a battle"),
                (s => { s.Menu = true; return s; }, "a menu"),
                (s => { s.Prisoner = true; return s; }, "a prisoner"),
                (s => { s.Inquiry = true; return s; }, "a pop-up"),
                (s => { s.OtherScreen = true; return s; }, "a screen is open"),
                (s => { s.WorldMapOpen = true; return s; }, "the world map is open"),
                (s => { s.PhotoMode = true; return s; }, "photo mode"),
                (s => { s.Indoors = true; return s; }, "indoors"),
            };
            foreach (var c in cases) Assert.Equal(c.Why, MinimapRules.HiddenWhy(c.Set(Clear())));
        }

        // ---------------- the projection ----------------

        [Theory]
        [InlineData(0f, 1f, 0f)]
        [InlineData(1f, 0f, 90f)]
        [InlineData(0f, -1f, 180f)]
        [InlineData(-1f, 0f, 270f)]
        [InlineData(1f, 1f, 45f)]
        public void Headings_are_from_north_clockwise(float dx, float dy, float heading) => Assert.Equal(heading, MinimapRules.HeadingOf(dx, dy), 3);

        [Theory]
        [InlineData(90f, true, -90f)]
        [InlineData(270f, true, 90f)]
        [InlineData(0f, true, 0f)]
        [InlineData(135f, false, 0f)]
        public void The_sheet_turns_by_minus_the_heading_or_not_at_all(float heading, bool rotate, float turn) =>
            Assert.Equal(turn, MinimapRules.MapTurnDeg(heading, rotate), 3);

        [Fact]
        public void A_clockwise_turn_takes_east_to_south_on_a_y_down_screen()
        {
            MinimapRules.Turn(1f, 0f, 90f, out float x, out float y);
            Assert.Equal(0f, x, 4);
            Assert.Equal(1f, y, 4);
        }

        [Fact]
        public void Facing_east_a_thing_to_the_east_is_straight_up()
        {
            float turn = MinimapRules.MapTurnDeg(90f, true);
            // 0.01 UV east (+u) at 10,000 px per UV: 100 px east of the player.
            Assert.True(MinimapRules.Place(0.01f, 0f, 10000f, turn, 200f, false, out float x, out float y, out bool rim));
            Assert.False(rim);
            Assert.Equal(0f, x, 3);
            Assert.Equal(-100f, y, 3);
        }

        [Fact]
        public void North_up_a_thing_to_the_north_is_up_and_one_to_the_south_down()
        {
            Assert.True(MinimapRules.Place(0f, -0.01f, 10000f, 0f, 200f, false, out float x, out float y, out _));
            Assert.Equal(-100f, y, 3);
            Assert.True(MinimapRules.Place(0f, 0.01f, 10000f, 0f, 200f, false, out x, out y, out _));
            Assert.Equal(100f, y, 3);
            Assert.Equal(0f, x, 3);
        }

        [Fact]
        public void Beyond_the_disc_a_tracked_thing_sits_on_the_rim_on_its_bearing_and_a_place_is_not_drawn()
        {
            Assert.False(MinimapRules.Place(0.05f, 0f, 10000f, 0f, 100f, false, out _, out _, out _));
            Assert.True(MinimapRules.Place(0.05f, 0f, 10000f, 0f, 100f, true, out float x, out float y, out bool rim));
            Assert.True(rim);
            Assert.Equal(100f - MinimapRules.RimInsetPx, x, 3);
            Assert.Equal(0f, y, 3);
            // on a diagonal: the same distance from the middle, the same bearing
            Assert.True(MinimapRules.Place(0.05f, 0.05f, 10000f, 0f, 100f, true, out x, out y, out rim));
            Assert.Equal(100f - MinimapRules.RimInsetPx, (float)Math.Sqrt(x * x + y * y), 3);
            Assert.Equal(x, y, 3);
        }

        [Fact]
        public void The_sheet_square_covers_the_disc_at_any_turn()
        {
            float px = MinimapRules.PxPerUV(100f, 0.02f);
            Assert.Equal(5000f, px, 2);
            float half = MinimapRules.SheetHalfUV(100f, px);
            Assert.Equal(100f * (float)Math.Sqrt(2.0), half * px, 2);   // the circumscribed square's half side, in pixels
            Assert.Equal(0f, MinimapRules.PxPerUV(100f, 0f));
        }

        [Theory]
        [InlineData(30f, 1, 30f)]
        [InlineData(30f, -1, -30f)]
        public void The_engines_value_follows_map_arrow_sign(float visual, int sign, float engine) => Assert.Equal(engine, MinimapRules.EngineDeg(visual, sign));

        [Fact]
        public void The_arrow_is_up_when_the_player_walks_where_he_looks_and_the_heading_on_a_north_up_disc()
        {
            Assert.Equal(0f, MinimapRules.ArrowDeg(120f, MinimapRules.MapTurnDeg(120f, true)), 3);
            Assert.Equal(30f, MinimapRules.ArrowDeg(150f, MinimapRules.MapTurnDeg(120f, true)), 3);   // the horse goes 30 degrees right of the camera
            Assert.Equal(120f, MinimapRules.ArrowDeg(120f, MinimapRules.MapTurnDeg(120f, false)), 3);
        }

        // ---------------- what is drawn ----------------

        [Theory]
        [InlineData("town", 500f, false, false, true)]
        [InlineData("castle", 900f, false, false, true)]
        [InlineData("village", 980f, false, false, true)]     // the icon's margin past the rim
        [InlineData("village", 1000f, false, false, false)]
        [InlineData("hideout", 300f, false, true, false)]     // not spotted
        [InlineData("hideout", 300f, true, false, false)]     // cleared
        [InlineData("hideout", 300f, true, true, true)]
        [InlineData("ruin", 100f, true, true, false)]
        public void Places_drawn(string kind, float dist, bool spotted, bool infested, bool drawn) =>
            Assert.Equal(drawn, MinimapRules.DrawsPlace(kind, dist, 900f, spotted, infested));

        [Fact]
        public void Icons_by_kind()
        {
            Assert.Equal("town", MinimapRules.PlaceIcon("town").Cell);
            Assert.True(MinimapRules.PlaceIcon("town").SizePx > MinimapRules.PlaceIcon("village").SizePx);
            Assert.Equal("banner", MinimapRules.TrackIcon(TrackKind.Party));
            Assert.Equal("army", MinimapRules.TrackIcon(TrackKind.Army));
            Assert.Equal("pin", MinimapRules.TrackIcon(TrackKind.Hero));
            Assert.Equal("pin", MinimapRules.TrackIcon(TrackKind.Marker));
            Assert.Equal("pin", MinimapRules.TrackIcon(TrackKind.Other));
        }

        // ---------------- the merge ----------------

        private static TrackedThing T(string key, TrackKind k, float x, float y, string label = null, string source = null, bool giver = false) =>
            new TrackedThing { Key = key, Kind = k, X = x, Y = y, Label = label, Source = source, IsGiver = giver };

        [Fact]
        public void One_mark_per_key_the_trackers_label_kept_the_mods_name_filled_in()
        {
            var trackers = new List<TrackedThing> { T("town_V1", TrackKind.Settlement, 100, 0, "Sargot") };
            var places = new List<TrackedThing> { T("town_V1", TrackKind.Settlement, 100, 0, "Rats in the granary", "WeeklyQuests", true) };
            List<TrackedThing> m = MinimapRules.Merge(trackers, places, 0, 0);
            Assert.Single(m);
            Assert.Equal("Sargot", m[0].Label);
            Assert.Equal("WeeklyQuests", m[0].Source);
            Assert.True(m[0].IsGiver);
        }

        [Fact]
        public void A_mod_places_marker_with_no_key_joins_a_tracked_thing_of_its_kind_on_the_same_spot()
        {
            var trackers = new List<TrackedThing> { T("lord_1", TrackKind.Hero, 1000, 1000, "Lord Ismund") };
            var places = new List<TrackedThing>
            {
                T(null, TrackKind.Hero, 1010, 1010, "Find the lord", "WeeklyQuests"),      // 14 m off: the same man
                T(null, TrackKind.Settlement, 1000, 1000, "Find the lord", "WeeklyQuests"), // another kind: its own mark
                T(null, TrackKind.Hero, 1100, 1000, "Another", "Dramalord"),               // 100 m off: its own
            };
            List<TrackedThing> m = MinimapRules.Merge(trackers, places, 0, 0);
            Assert.Equal(3, m.Count);
            Assert.Equal("WeeklyQuests", m.Find(t => t.Key == "lord_1").Source);
        }

        [Fact]
        public void Nearest_first_and_capped()
        {
            var trackers = new List<TrackedThing>();
            for (int i = 0; i < 15; i++) trackers.Add(T("p" + i, TrackKind.Party, 1000f * (15 - i), 0));
            List<TrackedThing> m = MinimapRules.Merge(trackers, null, 0, 0);
            Assert.Equal(MinimapRules.MaxTracked, m.Count);
            Assert.Equal("p14", m[0].Key);
            for (int i = 1; i < m.Count; i++) Assert.True(Math.Abs(m[i].X) >= Math.Abs(m[i - 1].X));
            Assert.Equal(3, MinimapRules.Merge(trackers, null, 0, 0, 3).Count);
        }

        [Fact]
        public void A_thing_with_no_place_is_dropped_and_nothing_tracked_is_an_empty_list()
        {
            Assert.Empty(MinimapRules.Merge(new List<TrackedThing> { T("x", TrackKind.Other, float.NaN, 0) }, null, 0, 0));
            Assert.Empty(MinimapRules.Merge(null, null, 0, 0));
        }

        [Theory]
        [InlineData("TaleWorlds.CampaignSystem", null)]
        [InlineData("SandBox.View", null)]
        [InlineData("CalradiaWorldEngine", null)]
        [InlineData("0Harmony", null)]
        [InlineData("System.Core", null)]
        [InlineData("BetterBanditsPlus", "BetterBanditsPlus")]
        [InlineData("Bannerlord.Diplomacy.1.5.7", "Diplomacy")]
        [InlineData("Education.v1.5.7", "Education")]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void The_mod_behind_a_trackable_type(string assembly, string mod) => Assert.Equal(mod, MinimapRules.SourceOfAssembly(assembly));

        // ---------------- the caption ----------------

        [Theory]
        [InlineData(0f, 50f, "Bandits, here")]
        [InlineData(640f, 0f, "Bandits, 650 m east")]
        [InlineData(0f, -30f, "Bandits, here")]
        [InlineData(-20f, -400f, "Bandits, 400 m south")]
        [InlineData(1697.06f, 1697.06f, "Bandits, 2.4 km north-east")]
        [InlineData(-12000f, 0f, "Bandits, 12.0 km west")]
        public void The_line_under_the_disc(float dx, float dy, string line) => Assert.Equal(line, MinimapRules.Caption("Bandits", dx, dy));

        [Fact]
        public void A_thing_with_no_name_is_your_errand() => Assert.Equal("Your errand, 200 m north", MinimapRules.Caption(null, 0f, 200f));

        [Theory]
        [InlineData(0f, 1f, "north")]
        [InlineData(1f, 1f, "north-east")]
        [InlineData(1f, -0.2f, "east")]
        [InlineData(-1f, 1f, "north-west")]
        public void Winds(float dx, float dy, string wind) => Assert.Equal(wind, MinimapRules.Wind(dx, dy));
    }
}
