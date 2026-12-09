using CalradiaWorldEngine.Gameplay.World;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>D063: which vines lose the native shine (VineLookRules). Only our cwe_vineyard_* bays, only their
    /// vineyard_a meshes; native vineyards and every other material keep their look.</summary>
    public class VineLookRulesTests
    {
        [Theory]
        [InlineData("cwe_vineyard_a1")]
        [InlineData("cwe_vineyard_b3")]
        public void Our_bays_are_ours(string prefab) => Assert.True(VineLookRules.IsOurBay(prefab));

        [Theory]
        [InlineData("vineyard_a1")]          // native villages' vineyards keep their native look
        [InlineData("vineyard_end")]
        [InlineData("cwe_vineyard_")]        // the bare prefix is no bay
        [InlineData("CWE_VINEYARD_A1")]
        [InlineData("cwe_rock_lichen_boulder")]
        [InlineData("")]
        [InlineData(null)]
        public void Everything_else_is_not(string prefab) => Assert.False(VineLookRules.IsOurBay(prefab));

        [Fact]
        public void Only_the_shiny_material_is_swapped()
        {
            Assert.True(VineLookRules.WantsMatte("vineyard_a"));
            Assert.False(VineLookRules.WantsMatte("vineyard_a_animated"));   // the LOD0 wind leaves: matte already
            Assert.False(VineLookRules.WantsMatte("wood_a"));
            Assert.False(VineLookRules.WantsMatte("Vineyard_A"));
            Assert.False(VineLookRules.WantsMatte(null));
        }

        [Fact]
        public void The_flag_is_the_one_native_vineyard_a_carries()
        {
            // natural_plants material vineyard_a (Native materials.tpac): two_sided, bumpmap, no_alpha_blend, alpha_test,
            // use_specular_from_diffuse; standart.rsh compute_specularity reads USE_SPECULAR_FROM_DIFFUSE.
            Assert.Equal("use_specular_from_diffuse", VineLookRules.ShineFlag);
            Assert.Equal("vineyard_a", VineLookRules.ShinyMaterial);
        }

        [Fact]
        public void The_baked_pass_always_moves_on_and_stops_at_its_budget()
        {
            Assert.True(VineLookRules.BakedMayTakeMore(0, 50.0));                                 // a slow first child: still taken
            Assert.True(VineLookRules.BakedMayTakeMore(10, VineLookRules.BakedBudgetMs - 0.01));
            Assert.False(VineLookRules.BakedMayTakeMore(1, VineLookRules.BakedBudgetMs));
            Assert.False(VineLookRules.BakedMayTakeMore(500, 3.0));
            Assert.InRange(VineLookRules.BakedBudgetMs, 0.25, 2.0);                               // well inside a 33 ms frame
        }

        [Fact]
        public void The_baked_root_is_the_builders()
        {
            // tools/world/land_growth_build.py pieces_xml: <game_entity name="cwe_lg_farms" ...> (check_data.py checks the
            // builder side when the builder is in the tree)
            Assert.Equal("cwe_lg_farms", VineLookRules.BakedRoot);
        }

        [Fact]
        public void The_log_names_the_first_bays_and_then_thins_out()
        {
            int lines = 0;
            for (int n = 1; n <= 3500; n++) if (VineLookRules.LogAt(n)) lines++;
            Assert.True(VineLookRules.LogAt(1));
            Assert.False(VineLookRules.LogAt(0));
            Assert.Equal(5, lines);   // 1, 10, 100, 1000, 2000 over a valley build's ~3,300 bays
        }
    }
}
