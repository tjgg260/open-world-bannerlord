using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;
using static CalradiaWorldEngine.Gameplay.Logic.SiegeWorksPlan;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-136 (BRIEF_SIEGE_WORKS parts 1, 3, 5, 6): the engine yard by shape and stage, the men's places and jobs, the front
    /// raised with the works, the work's sounds. The layout rules stand in for the R-132 inspector here (props on the ground, not in
    /// each other, men not inside what they work at); every native id the plan names is checked by tools/check_data.py.</summary>
    public class SiegeWorksPlanTests
    {
        // Native's engine types (DefaultSiegeEngineTypes, 1.5.7).
        public static readonly string[] Engines =
        {
            "siege_tower_level1", "siege_tower_level2", "ballista", "fire_ballista", "catapult", "fire_catapult", "onager",
            "fire_onager", "bricole", "trebuchet", "fire_trebuchet", "ram", "improved_ram",
        };

        public static IEnumerable<object[]> EngineIds() => Engines.Select(e => new object[] { e });

        public static IEnumerable<object[]> ShapesAndStages()
        {
            foreach (Shape s in Enum.GetValues(typeof(Shape)))
                for (int stage = 0; stage <= Built; stage++)
                    foreach (bool finished in new[] { false, true })
                        foreach (bool pb in new[] { false, true })
                            yield return new object[] { s, stage, finished, pb };
        }

        private static string Finished(Shape s) => s switch
        {
            Shape.Ram => "batteringram_a", Shape.Tower => "siege_tower_9m", Shape.Trebuchet => "trebuchet_a",
            Shape.Mangonel => "mangonel_a", Shape.Ballista => "ballista_a", _ => null,
        };

        private static float Dist(float a1, float b1, float a2, float b2) => (float)Math.Sqrt((a1 - a2) * (a1 - a2) + (b1 - b2) * (b1 - b2));

        private static bool InFootprint(Shape s, float a, float b, float margin)
        {
            var (hl, hw) = Footprint(s);
            return Math.Abs(a) < hl + margin && Math.Abs(b) < hw + margin;
        }

        // ------------------------------------------------------------------ engines

        [Theory]
        [MemberData(nameof(EngineIds))]
        public void Every_native_engine_has_a_shape_and_a_finished_prefab(string id)
        {
            Assert.NotEqual(Shape.Other, ShapeOf(id));
            Assert.False(string.IsNullOrEmpty(FinishedPrefab(id)));
        }

        [Theory]
        [InlineData("ladder")]
        [InlineData("preparations")]
        [InlineData("a_modded_engine")]
        public void What_is_not_an_engine_gets_the_plain_scaffold(string id)
        {
            Assert.Equal(Shape.Other, ShapeOf(id));
            Assert.Null(FinishedPrefab(id));
        }

        [Theory]
        [InlineData("ram", Shape.Ram, "batteringram_a")]
        [InlineData("siege_tower_level2", Shape.Tower, "siege_tower_12m")]
        [InlineData("bricole", Shape.Trebuchet, "trebuchet_a")]
        [InlineData("fire_onager", Shape.Mangonel, "mangonel_a_fire")]
        [InlineData("fire_ballista", Shape.Ballista, "ballista_a_fire")]
        public void An_engine_is_built_as_its_own_kind(string id, Shape shape, string prefab)
        {
            Assert.Equal(shape, ShapeOf(id));
            Assert.Equal(prefab, FinishedPrefab(id));
        }

        [Theory]
        [InlineData(false, 0.0f, 0)]
        [InlineData(false, 0.5f, 2)]
        [InlineData(false, 1.0f, 3)]
        [InlineData(true, 0.3f, Built)]
        public void An_engine_s_stage_follows_its_construction(bool constructed, float progress, int stage) =>
            Assert.Equal(stage, StageOf(constructed, progress));

        [Theory]
        [MemberData(nameof(ShapesAndStages))]
        public void The_yard_s_pieces_stand_clear_of_the_engine_and_of_each_other(Shape s, int stage, bool finished, bool pb)
        {
            List<Piece> pieces = EnginePieces(s, stage, finished ? Finished(s) : null, pb);
            Assert.NotEmpty(pieces);
            // Timber, benches and heaps lie outside the engine's footprint (stage 0's planks are laid where it will stand).
            foreach (Piece p in pieces.Where(p => p.Kind == PieceKind.Bench || p.Kind == PieceKind.Kit || p.Kind == PieceKind.Cover || (p.Kind == PieceKind.Timber && stage > 0)))
                Assert.False(InFootprint(s, p.A, p.B, p.Radius - 0.75f), $"{s} stage {stage}: {p} inside the footprint");
            // No two non-engine pieces overlap.
            var loose = pieces.Where(p => p.Kind != PieceKind.Engine).ToList();
            for (int i = 0; i < loose.Count; i++)
                for (int j = i + 1; j < loose.Count; j++)
                    Assert.True(Dist(loose[i].A, loose[i].B, loose[j].A, loose[j].B) >= loose[i].Radius + loose[j].Radius - 1e-3f,
                        $"{s} stage {stage}: {loose[i]} overlaps {loose[j]}");
            // One engine at most, only from stage 3 and only when there is a prefab.
            int engines = pieces.Count(p => p.Kind == PieceKind.Engine);
            Assert.Equal(finished && Finished(s) != null && stage >= 3 ? 1 : 0, engines);
            // Frames are native's scaffold at one of its four stages (or, with PB's pieces, a tower's watchtower frame, which has
            // no stage); nothing else carries a stage. Only PB's pieces and the engine are placed bare.
            foreach (Piece p in pieces)
            {
                if (p.Kind == PieceKind.Frame && p.Prefab == PbTowerFrame) { Assert.True(pb && s == Shape.Tower); Assert.Equal(-1, p.Stage); }
                else if (p.Kind == PieceKind.Frame) { Assert.Equal(Scaffold, p.Prefab); Assert.InRange(p.Stage, 0, 3); }
                else Assert.Equal(-1, p.Stage);
                Assert.Equal(p.Kind == PieceKind.Engine || p.Prefab.StartsWith("pb_"), PlaceBare(p));
                if (!pb) Assert.False(IsPb(p.Prefab), $"{p}: a PB piece with the switch off");
            }
        }

        [Theory]
        [InlineData(Shape.Ram, 1, 2)]       // a long low pair
        [InlineData(Shape.Tower, 1, 1)]
        [InlineData(Shape.Trebuchet, 2, 1)]
        public void The_frames_take_the_engine_s_shape(Shape s, int stage, int frames) =>
            Assert.Equal(frames, EnginePieces(s, stage, null).Count(p => p.Kind == PieceKind.Frame));

        [Fact]
        public void A_tower_s_frame_stands_taller_than_a_ram_s_at_the_same_stage()
        {
            for (int stage = 1; stage <= 2; stage++)
                Assert.True(EnginePieces(Shape.Tower, stage, null).Where(p => p.Kind == PieceKind.Frame).Max(p => p.Stage) >
                            EnginePieces(Shape.Ram, stage, null).Where(p => p.Kind == PieceKind.Frame).Max(p => p.Stage));
        }

        [Fact]
        public void The_frames_grow_with_the_work()
        {
            foreach (Shape s in Enum.GetValues(typeof(Shape)))
            {
                int one = EnginePieces(s, 1, null).Where(p => p.Kind == PieceKind.Frame).Max(p => p.Stage);
                int two = EnginePieces(s, 2, null).Where(p => p.Kind == PieceKind.Frame).Max(p => p.Stage);
                int three = EnginePieces(s, 3, null).Where(p => p.Kind == PieceKind.Frame).Max(p => p.Stage);
                Assert.True(one <= two && two <= three, $"{s}: {one} {two} {three}");
            }
        }

        [Fact]
        public void A_built_engine_without_a_prefab_leaves_only_its_timber() =>
            Assert.All(EnginePieces(Shape.Other, Built, null), p => Assert.Equal(PieceKind.Timber, p.Kind));

        [Theory]
        [InlineData(0, 0, true)]
        [InlineData(2, 3, true)]
        [InlineData(3, 3, true)]
        [InlineData(3, 2, false)]
        public void The_scaffold_s_stages_add_up(int child, int stage, bool shows) => Assert.Equal(shows, ScaffoldShows(child, stage));

        [Fact]
        public void The_scaffold_s_stage_children_are_named_as_native_names_them() =>
            Assert.Equal(new[] { "castle_scaffold_a_00", "castle_scaffold_a_01", "castle_scaffold_a_02", "castle_scaffold_a_03" },
                         Enumerable.Range(0, 4).Select(ScaffoldChild));

        [Fact]
        public void The_yard_s_engines_stand_side_by_side_without_overlap()
        {
            var shapes = new[] { Shape.Trebuchet, Shape.Ram, Shape.Tower, Shape.Ballista, Shape.Mangonel };
            float[] at = YardOffsets(shapes);
            Assert.Equal(0f, at.First() + at.Last() - (YardWidth(shapes.First()) - YardWidth(shapes.Last())) / 2f, 3);   // centred
            for (int i = 0; i + 1 < shapes.Length; i++)
            {
                Assert.True(at[i] < at[i + 1]);
                Assert.True(at[i + 1] - at[i] >= (YardWidth(shapes[i]) + YardWidth(shapes[i + 1])) / 2f - 1e-3f);
            }
            Assert.Empty(YardOffsets(new Shape[0]));
            Assert.Equal(new[] { 0f }, YardOffsets(new[] { Shape.Ram }));
        }

        [Fact]
        public void An_engine_s_place_holds_its_planks_and_bench()
        {
            foreach (Shape s in Enum.GetValues(typeof(Shape)))
                foreach (Piece p in EnginePieces(s, 1, null))
                    Assert.True(Math.Abs(p.B) + p.Radius <= YardWidth(s) / 2f, $"{s}: {p} reaches past its place in the row");
        }

        // ------------------------------------------------------------------ the men's places and jobs

        [Theory]
        [MemberData(nameof(ShapesAndStages))]
        public void A_man_stands_clear_of_what_he_works_at_and_faces_it(Shape s, int stage, bool finished, bool pb)
        {
            List<Place> places = EnginePlaces(s, stage);
            if (stage >= Built) { Assert.Empty(places); return; }
            Assert.InRange(places.Count, 3, 4);
            List<Piece> pieces = EnginePieces(s, stage, finished ? Finished(s) : null, pb);
            foreach (Place p in places)
            {
                Assert.False(InFootprint(s, p.A, p.B, 0.3f), $"{s} stage {stage}: {p.Job} inside the engine");
                foreach (Piece q in pieces.Where(q => q.Kind != PieceKind.Engine && !(stage == 0 && q.Kind == PieceKind.Timber && Math.Abs(q.B) < 0.5f)))
                    Assert.True(Dist(p.A, p.B, q.A, q.B) >= q.Radius - 1e-3f, $"{s} stage {stage}: {p.Job} inside {q}");
                Assert.True(Dist(p.A, p.B, p.FaceA, p.FaceB) > 0.5f, $"{p.Job} faces nothing");
            }
            Assert.Equal(places.Count, places.Select(p => p.Job).Distinct().Count());
            Assert.Equal(stage >= 1, places.Any(p => p.Job == Job.HammerHigh));
        }

        [Fact]
        public void No_men_no_tasks() => Assert.Empty(Assign(0, null, true, true));

        [Fact]
        public void With_no_engines_and_no_barricades_the_crew_is_the_old_one()
        {
            List<Task> tasks = Assign(8, null, worksOpen: true, barricades: false);
            for (int i = 0; i < 8; i++)
            {
                var old = SiegeCrew.JobOf(i) == SiegeCrew.Job.Digger ? Job.Digger : Job.Woodcutter;
                Assert.Equal(old, tasks[i].Job);
            }
        }

        [Fact]
        public void Every_engine_gets_its_first_man_before_any_gets_a_second()
        {
            var engines = new List<List<Place>> { EnginePlaces(Shape.Ram, 1), EnginePlaces(Shape.Tower, 2), EnginePlaces(Shape.Mangonel, 0) };
            List<Task> tasks = Assign(40, engines, worksOpen: false, barricades: false);
            var atEngines = tasks.Where(t => t.Engine >= 0).ToList();
            Assert.Equal(engines.Sum(e => e.Count), atEngines.Count);   // every place filled, none twice
            Assert.Equal(atEngines.Count, atEngines.Select(t => t.Key).Distinct().Count());
            int lastSlot = 0;
            foreach (Task t in atEngines) { Assert.True(t.Slot >= lastSlot); lastSlot = t.Slot; }
            Assert.All(atEngines, t => Assert.Equal(engines[t.Engine][t.Slot].Job, t.Job));
            Assert.All(tasks.Where(t => t.Engine < 0), t => Assert.Equal(Job.Woodcutter, t.Job));   // the rest to the timber
        }

        [Fact]
        public void The_men_turn_about_between_the_engines_and_the_works()
        {
            var engines = new List<List<Place>> { EnginePlaces(Shape.Trebuchet, 1) };
            List<Task> tasks = Assign(6, engines, worksOpen: true, barricades: true);
            Assert.Equal(new[] { Job.Hammer, Job.Digger, Job.Woodcutter, Job.Sawyer, Job.StakeDriver, Job.Woodcutter }, tasks.Select(t => t.Job));
            Assert.Equal(tasks.Count, tasks.Select(t => t.Key).Distinct().Count());
        }

        [Fact]
        public void With_the_works_done_the_men_all_go_to_the_engines()
        {
            var engines = new List<List<Place>> { EnginePlaces(Shape.Ram, 2) };
            List<Task> tasks = Assign(5, engines, worksOpen: false, barricades: true);
            Assert.DoesNotContain(tasks, t => t.Job == Job.Digger || t.Job == Job.StakeDriver);
            Assert.Equal(4, tasks.Count(t => t.Engine == 0));
        }

        [Fact]
        public void A_task_keeps_its_name_when_more_men_come()
        {
            var engines = new List<List<Place>> { EnginePlaces(Shape.Ram, 1), EnginePlaces(Shape.Ballista, 1) };
            var few = Assign(4, engines, true, true).Select(t => t.Key).ToList();
            var many = Assign(12, engines, true, true).Select(t => t.Key).ToList();
            Assert.Equal(few, many.Take(few.Count));
        }

        [Theory]
        [InlineData(Job.Digger, "sp_npc_villager_shoveling")]
        [InlineData(Job.Hammer, "sp_villager_shipyard_repair")]
        [InlineData(Job.HammerHigh, "sp_npc_repair_upside_set")]
        [InlineData(Job.Sawyer, "sp_villager_sawing")]
        [InlineData(Job.Carrier, "sp_npc_pick_up_from_ground_set")]
        [InlineData(Job.StakeDriver, "sp_npc_repair_set")]
        [InlineData(Job.Woodcutter, "sp_villager_woodcutter")]
        public void Every_job_has_a_native_work_spot_and_loop(Job job, string prefab)
        {
            Spot spot = SpotOf(job);
            Assert.Equal(prefab, spot.Prefab);
            Assert.StartsWith("act_", spot.Loop);
        }

        [Fact]
        public void The_two_diggers_dig_differently() => Assert.NotEqual(SpotOf(Job.Digger, 0).Prefab, SpotOf(Job.Digger, 1).Prefab);

        // ------------------------------------------------------------------ the front

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_front_is_raised_a_quarter_at_a_time_and_adds_up_to_the_whole(bool pb)
        {
            var whole = FrontPieces(-1, 4, pb).Select(p => p.ToString()).OrderBy(x => x).ToList();
            var steps = new List<string>();
            for (int s = -1; s < 4; s++) steps.AddRange(FrontPieces(s, s + 1, pb).Select(p => p.ToString()));
            Assert.Equal(whole, steps.OrderBy(x => x));
            Assert.Equal(SiegeCrew.Works, whole.Count(x => x.StartsWith("sturgia_arena_stakes_a")));
            Assert.Equal(2 * FlankSections, whole.Count(x => x.StartsWith("battania_castle_keep_wood_stake_")));
            Assert.Empty(FrontPieces(2, 2));
            Assert.Empty(FrontPieces(4, 4));
            Assert.DoesNotContain(FrontPieces(-1, 2), p => p.Prefab.StartsWith("battania_"));   // the palisade from 75 %
            Assert.Equal(pb ? SiegeCrew.Works - 1 : 0, whole.Count(x => x.StartsWith("pb_buildable_earth_")));   // every gap closed
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_front_s_pieces_do_not_stand_in_each_other_or_in_the_barricades(bool pb)
        {
            List<Piece> front = FrontPieces(-1, 4, pb);
            for (int i = 0; i < front.Count; i++)
                for (int j = i + 1; j < front.Count; j++)
                    Assert.True(Dist(front[i].A, front[i].B, front[j].A, front[j].B) >= front[i].Radius + front[j].Radius - 0.2f, $"{front[i]} in {front[j]}");
            // SiegeCampVisible's barricades: S = (i - 5.5) * 9, O = (i % 2) * 2; the earth behind them at O = 3.5 + (i % 2) * 2.
            for (int i = 0; i < SiegeCrew.Works; i++)
            {
                float s = (i - (SiegeCrew.Works - 1) / 2f) * Spacing;
                foreach (float o in new[] { (i % 2) * 2f, 3.5f + (i % 2) * 2f })
                    Assert.All(front, p => Assert.True(Dist(p.A, p.B, s, o) >= p.Radius + 1.5f, $"{p} in the works at ({s},{o})"));
            }
        }

        [Fact]
        public void The_stake_drivers_stand_behind_the_stakes_of_the_quarter_being_raised()
        {
            for (int stage = 0; stage < 4; stage++)
            {
                List<Place> places = StakePlaces(stage);
                List<Piece> stakes = FrontPieces(stage, stage + 1).Where(p => p.Prefab == "sturgia_arena_stakes_a").ToList();
                Assert.Equal(stakes.Count, places.Count);
                for (int i = 0; i < places.Count; i++)
                {
                    Assert.Equal(stakes[i].A, places[i].FaceA, 3);
                    Assert.Equal(stakes[i].B, places[i].FaceB, 3);
                    Assert.True(places[i].B > stakes[i].B);   // on the camp's side of it
                    Assert.InRange(Dist(places[i].A, places[i].B, stakes[i].A, stakes[i].B), 1f, stakes[i].Radius + 0.5f);
                }
            }
            Assert.Empty(StakePlaces(4));
        }

        [Fact]
        public void A_gap_is_closed_only_once_both_its_barricades_stand()
        {
            for (int stage = 0; stage < 4; stage++)
            {
                var (_, end) = SiegeCrew.Barricades(-1, stage + 1);
                float lastBarricade = (end - 1 - (SiegeCrew.Works - 1) / 2f) * Spacing;
                foreach (Piece g in FrontPieces(-1, stage + 1, true).Where(p => p.Prefab.StartsWith("pb_buildable_earth_")))
                {
                    Assert.True(g.A < lastBarricade, $"stage {stage}: {g} past the last barricade raised");
                    Assert.Equal((float)Math.PI / 2f, g.Yaw, 3);   // turned along the line
                    Assert.True(PlaceBare(g));
                }
            }
        }

        [Fact]
        public void The_front_s_gabions_leave_the_stake_drivers_and_diggers_room()
        {
            List<Piece> gabions = FrontPieces(-1, 4, true).Where(p => p.Prefab.StartsWith("pb_")).ToList();
            for (int stage = 0; stage < 4; stage++)
                foreach (Place m in StakePlaces(stage))
                    Assert.All(gabions, g => Assert.True(Dist(m.A, m.B, g.A, g.B) >= g.Radius + 0.4f, $"{m.Job} in {g}"));
            // The diggers stand 6 m behind the line (SiegeCampVisible.Crews: O = +6).
            Assert.All(gabions, g => Assert.True(6f - g.B >= g.Radius + 0.4f));
        }

        // ------------------------------------------------------------------ Persistent Bannerlord's yard pieces

        [Fact]
        public void With_PB_s_pieces_a_tower_rises_in_the_watchtower_frame_and_the_rest_keep_native_s_scaffold()
        {
            for (int stage = 1; stage <= 2; stage++)
            {
                Assert.Single(EnginePieces(Shape.Tower, stage, null, true), p => p.Prefab == PbTowerFrame);
                Assert.DoesNotContain(EnginePieces(Shape.Tower, stage, null, true), p => p.Prefab == Scaffold);
                Assert.Contains(EnginePieces(Shape.Ram, stage, null, true), p => p.Prefab == Scaffold);
            }
            Assert.DoesNotContain(EnginePieces(Shape.Tower, 0, null, true), p => p.Prefab == PbTowerFrame);
            Assert.DoesNotContain(EnginePieces(Shape.Tower, 3, "siege_tower_9m", true), p => p.Prefab == PbTowerFrame);
        }

        [Fact]
        public void The_builder_s_kit_stands_by_an_engine_only_while_it_is_raised()
        {
            foreach (Shape s in Enum.GetValues(typeof(Shape)))
            {
                for (int stage = 0; stage < Built; stage++)
                    Assert.Single(EnginePieces(s, stage, Finished(s), true), p => p.Prefab == PbKit);
                Assert.DoesNotContain(EnginePieces(s, Built, Finished(s), true), p => p.Prefab == PbKit);
            }
        }

        [Theory]
        [InlineData(Shape.Trebuchet, true)]
        [InlineData(Shape.Mangonel, true)]
        [InlineData(Shape.Ballista, true)]
        [InlineData(Shape.Ram, false)]
        [InlineData(Shape.Tower, false)]
        public void Pavises_cover_an_engine_that_shoots_from_its_last_stage(Shape s, bool covered)
        {
            for (int stage = 0; stage <= Built; stage++)
            {
                var covers = EnginePieces(s, stage, Finished(s), true).Where(p => p.Kind == PieceKind.Cover).ToList();
                Assert.Equal(covered && stage >= 3 ? 2 : 0, covers.Count);
                foreach (Piece c in covers)
                {
                    Assert.Equal(PbPavise, c.Prefab);
                    Assert.True(c.A > Footprint(s).HalfLength, $"{c} not before the engine");   // between it and the walls
                }
            }
        }

        [Fact]
        public void A_pavise_s_shield_faces_the_walls()
        {
            // The shield faces local +y (its prop stick stands behind it on -y); turned by PaviseYaw it must face the frame's +x.
            double fx = -Math.Sin(PaviseYaw), fy = Math.Cos(PaviseYaw);
            Assert.Equal(1.0, fx, 3);
            Assert.Equal(0.0, fy, 3);
        }

        [Fact]
        public void The_ram_s_men_stand_outside_its_measured_width()
        {
            // batteringram_a's meshes reach x 3.27 (its half width across the frame); the hammer man was at 2.9 with the old 2.0.
            Assert.True(EnginePlaces(Shape.Ram, 1).All(p => Math.Abs(p.B) > 3.27f || Math.Abs(p.A) > 4.07f));
        }

        [Fact]
        public void A_broken_state_s_bodies_go_off_for_native_s_and_PB_s_prefabs()
        {
            Assert.Contains("destroyed", BrokenChildren);
            Assert.Contains("state2", BrokenChildren);   // the PB watchtower's broken state
        }

        // ------------------------------------------------------------------ sound

        [Theory]
        [InlineData(Job.Digger)]
        [InlineData(Job.Woodcutter)]
        [InlineData(Job.Hammer)]
        [InlineData(Job.HammerHigh)]
        [InlineData(Job.Sawyer)]
        [InlineData(Job.StakeDriver)]
        public void Every_tool_job_has_a_native_foley_event(Job job) => Assert.StartsWith("event:/mission/movement/foley/", FoleyOf(job));

        [Fact]
        public void Lifting_timber_makes_no_tool_sound() => Assert.Null(FoleyOf(Job.Carrier));

        [Fact]
        public void The_foley_stops_further_out_than_it_starts() => Assert.True(FoleyStop > FoleyReach);

        [Theory]
        [InlineData(0.0, 25f)]
        [InlineData(1.0, 60f)]
        [InlineData(-3.0, 25f)]
        [InlineData(7.0, 60f)]
        public void The_foreman_shouts_every_half_minute_or_so(double u, float gap) => Assert.Equal(gap, ShoutGap(u), 3);
    }
}
