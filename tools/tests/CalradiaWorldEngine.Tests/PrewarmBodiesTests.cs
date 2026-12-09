using System.Collections.Generic;
using System.IO;
using CalradiaWorldEngine;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D055 b: prewarm_prefab_bodies' rules (PrewarmBodiesRules): which placed prefabs' bodies the prewarm lacks.</summary>
    public class PrewarmBodiesTests
    {
        private const string Native = @"<prefabs>
  <game_entity name=""log_beech_a"" old_prefab_name="""">
    <physics shape=""bo_log_beech_a"" />
    <components><meta_mesh_component name=""log_beech_a"" /></components>
  </game_entity>
  <game_entity name=""stone_pile_c"">
    <children>
      <game_entity name=""s1""><physics shape=""bo_stone_a"" /></game_entity>
      <game_entity name=""s2""><physics shape=""bo_stone_b"" /></game_entity>
    </children>
  </game_entity>
  <game_entity name=""camp"">
    <children>
      <game_entity prefab=""log_beech_a""><transform position=""0,0,0"" /></game_entity>
      <game_entity prefab=""camp""><transform position=""9,0,0"" /></game_entity>
    </children>
  </game_entity>
  <game_entity name=""empty"" />
</prefabs>";

        private static Dictionary<string, PrewarmBodiesRules.Def> Defs(params string[] files)
        {
            var d = new Dictionary<string, PrewarmBodiesRules.Def>();
            foreach (string f in files) PrewarmBodiesRules.ReadDefs(new StringReader(f), d);
            return d;
        }

        [Fact]
        public void A_prefab_tree_gives_every_shape_in_it()
        {
            var d = Defs(Native);
            Assert.Equal(new[] { "bo_log_beech_a" }, d["log_beech_a"].Shapes);
            Assert.Equal(new[] { "bo_stone_a", "bo_stone_b" }, d["stone_pile_c"].Shapes);
            Assert.Equal(new[] { "log_beech_a", "camp" }, d["camp"].Placed);
            Assert.False(d.ContainsKey("empty"));   // nothing in it
        }

        [Fact]
        public void The_first_module_s_definition_wins()
        {
            string later = @"<prefabs><game_entity name=""log_beech_a""><physics shape=""bo_other"" /></game_entity></prefabs>";
            var d = Defs(Native, later);
            Assert.Equal(new[] { "bo_log_beech_a" }, d["log_beech_a"].Shapes);
        }

        [Fact]
        public void Only_shapes_the_prewarm_lacks_are_queued_through_nested_prefabs_and_cycles()
        {
            var d = Defs(Native);
            var placed = new HashSet<string>();
            PrewarmBodiesRules.AddPlaced(@"<game_entity prefab=""camp""><transform/></game_entity><game_entity prefab=""stone_pile_c""/>" +
                                         @"<game_entity prefab=""asset_only_thing""/>", placed);
            var already = new HashSet<string> { "bo_stone_a" };
            List<string> m = PrewarmBodiesRules.Missing(d, placed, already, out int unknown);
            Assert.Equal(new[] { "bo_log_beech_a", "bo_stone_b" }, m);   // camp -> log_beech_a (and camp again: cut), sorted
            Assert.Equal(1, unknown);
        }

        [Fact]
        public void Nothing_placed_nothing_queued()
        {
            Assert.Empty(PrewarmBodiesRules.Missing(Defs(Native), new string[0], new HashSet<string>(), out int unknown));
            Assert.Equal(0, unknown);
        }
    }
}
