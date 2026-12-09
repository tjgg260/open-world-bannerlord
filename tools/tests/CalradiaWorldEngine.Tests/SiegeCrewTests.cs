using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>R-133 (BRIEF_SIEGE_WORKS): how many besiegers work, which job each does, and which stage of the works and engines a
    /// progress figure is at. The numbers are SiegeCampVisible's own; these tests pin them.</summary>
    public class SiegeCrewTests
    {
        [Theory]
        [InlineData(0.00f, 0)]
        [InlineData(0.24f, 0)]
        [InlineData(0.25f, 1)]
        [InlineData(0.50f, 2)]
        [InlineData(0.749f, 2)]
        [InlineData(0.75f, 3)]
        [InlineData(0.99f, 3)]
        [InlineData(1.00f, 4)]
        public void The_works_stage_is_a_quarter_of_the_preparations(float progress, int stage) =>
            Assert.Equal(stage, SiegeCrew.WorksStage(progress));

        [Theory]
        [InlineData(-0.1f, 0)]
        [InlineData(0.00f, 0)]
        [InlineData(0.25f, 1)]
        [InlineData(0.99f, 3)]
        [InlineData(1.00f, 3)]   // a finished engine is not a scaffold: the stage stops at native's last
        public void An_engine_scaffold_has_native_s_four_stages(float progress, int stage) =>
            Assert.Equal(stage, SiegeCrew.EngineStage(progress));

        [Theory]
        [InlineData(-1, 0, 0, 0)]
        [InlineData(-1, 1, 0, 3)]
        [InlineData(1, 2, 3, 6)]
        [InlineData(3, 4, 9, 12)]
        [InlineData(2, 2, 6, 6)]     // no new stage: nothing to place
        [InlineData(4, 4, 12, 12)]
        public void A_stage_places_its_quarter_of_the_barricades(int from, int to, int first, int end)
        {
            var (f, t) = SiegeCrew.Barricades(from, to);
            Assert.Equal((first, end), (f, t));
        }

        [Fact]
        public void The_five_stages_place_every_barricade_once()
        {
            int placed = 0, stage = -1;
            for (int s = 0; s <= 4; s++)
            {
                var (f, t) = SiegeCrew.Barricades(stage, s);
                Assert.Equal(placed, f);     // each stage starts where the last one ended
                placed = t;
                stage = s;
            }
            Assert.Equal(SiegeCrew.Works, placed);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(39, 0)]          // under one worker's share: nobody
        [InlineData(40, 1)]
        [InlineData(320, 8)]
        [InlineData(400, 8)]         // the cap
        [InlineData(5000, 8)]
        [InlineData(-5, 0)]
        public void One_worker_per_forty_besiegers_at_most_eight(int men, int workers) =>
            Assert.Equal(workers, SiegeCrew.WorkersWanted(men));

        [Fact]
        public void A_lower_cap_is_respected() => Assert.Equal(4, SiegeCrew.WorkersWanted(400, 4));

        [Theory]
        [InlineData(0, SiegeCrew.Job.Digger)]
        [InlineData(1, SiegeCrew.Job.Digger)]
        [InlineData(2, SiegeCrew.Job.Woodcutter)]
        [InlineData(3, SiegeCrew.Job.Digger)]
        [InlineData(4, SiegeCrew.Job.Digger)]
        [InlineData(5, SiegeCrew.Job.Woodcutter)]
        public void One_man_in_three_cuts_timber_the_rest_dig(int i, SiegeCrew.Job job) =>
            Assert.Equal(job, SiegeCrew.JobOf(i));

        [Fact]
        public void A_full_crew_is_two_diggers_to_each_woodcutter()
        {
            int wanted = SiegeCrew.WorkersWanted(400);
            int woodcutters = 0;
            for (int i = 0; i < wanted; i++) if (SiegeCrew.JobOf(i) == SiegeCrew.Job.Woodcutter) woodcutters++;
            Assert.Equal(8, wanted);
            Assert.Equal(2, woodcutters);
        }

        [Theory]
        [InlineData(true, true, true, true, false)]     // a fight: nobody works
        [InlineData(false, false, true, true, false)]   // night: they go
        [InlineData(false, true, false, false, false)]  // the works and the engines are done
        [InlineData(false, true, true, false, true)]    // works unfinished
        [InlineData(false, true, false, true, true)]    // only an engine unfinished
        public void The_men_work_by_day_while_anything_is_unfinished(bool fight, bool day, bool works, bool engine, bool expected) =>
            Assert.Equal(expected, SiegeCrew.WorkDay(fight, day, works, engine));
    }
}
