using System.Collections.Generic;
using CalradiaWorldEngine.Gameplay.Logic;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>board_valley_jobs (D085): a valley board posts only jobs whose places lie on the land.</summary>
    public class JobReachRulesTests
    {
        // The valley's land (rm89vc11/12: 6 x 1628 m from the scene's corner).
        private static readonly WindowBox Valley = new WindowBox(0f, 0f, 9768f, 9768f);

        [Fact]
        public void A_job_inside_the_valley_is_posted()
        {
            Assert.True(JobReachRules.Reachable(Valley, new List<(float X, float Y)> { (4400f, 4200f), (2500f, 7000f) }));
        }

        [Fact]
        public void A_job_naming_one_place_outside_is_held_back()
        {
            // Sargot's gate, and Epicrotea far to the east (map 776 x 50 - 11396 = 27404 m east of the corner).
            Assert.False(JobReachRules.Reachable(Valley, new List<(float X, float Y)> { (4400f, 4200f), (27404f, -2280f) }));
        }

        [Fact]
        public void A_target_at_the_very_edge_is_still_reachable()
        {
            Assert.True(JobReachRules.Reachable(Valley, new List<(float X, float Y)> { (0f, 9768f), (9768f, 10f) }));
        }

        [Fact]
        public void Unknown_points_and_no_places_do_not_count_against_a_job()
        {
            Assert.True(JobReachRules.Reachable(Valley, new List<(float X, float Y)> { (float.NaN, 100f) }));
            Assert.True(JobReachRules.Reachable(Valley, new List<(float X, float Y)>()));
            Assert.True(JobReachRules.Reachable(Valley, null));
        }

        [Fact]
        public void A_whole_map_world_posts_every_job()
        {
            Assert.True(JobReachRules.Reachable(null, new List<(float X, float Y)> { (40000f, 30000f) }));
        }

        [Fact]
        public void The_board_says_what_it_holds_back()
        {
            Assert.Null(JobReachRules.HeldBackLine(0));
            Assert.StartsWith("One more notice", JobReachRules.HeldBackLine(1));
            Assert.StartsWith("3 more notices", JobReachRules.HeldBackLine(3));
        }
    }
}
