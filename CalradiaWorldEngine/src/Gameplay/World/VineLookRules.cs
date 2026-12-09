using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>VineLook's rules, without the engine (offline tests: VineLookRulesTests). D063, R-127.
    /// Which entities are ours, and which of their sub-meshes lose the shine: only cwe_vineyard_* bays
    /// (CalradiaWorldEngine/Prefabs/cwe_vines.xml) and only the meshes drawn with native material vineyard_a. That
    /// material carries use_specular_from_diffuse: specular and gloss = the texel's brightness, on the bay's LOD0 trunk
    /// mesh and on its whole LOD1-4 mesh. Its wind leaves (vineyard_a_animated) are matte already, and the posts keep
    /// their own materials. Native vineyards (vineyard_a1-b3 in native villages) are never touched: settlements keep
    /// their native look.</summary>
    public static class VineLookRules
    {
        public const string OurPrefix = "cwe_vineyard_";
        public const string ShinyMaterial = "vineyard_a";
        public const string ShineFlag = "use_specular_from_diffuse";

        /// <summary>The baked root the world builder writes every land-growth piece under (tools/world/land_growth_build.py
        /// pieces_xml), the valley's vine bays among them: flat children, each a prefab reference. tools/check_data.py
        /// checks the builder still writes this name.</summary>
        public const string BakedRoot = "cwe_lg_farms";

        /// <summary>The baked pass's time per frame: the walk of cwe_lg_farms' children is spread over frames, never more
        /// than this much of one (a valley build holds ~5,600 pieces, ~3,300 of them bays).</summary>
        public const double BakedBudgetMs = 1.0;

        /// <summary>Whether the baked pass may take one more child this frame: always the first (so it always moves on),
        /// then while the frame's spent time is under the budget.</summary>
        public static bool BakedMayTakeMore(int takenThisFrame, double spentMs)
        {
            return takenThisFrame == 0 || spentMs < BakedBudgetMs;
        }

        /// <summary>One of our tinted bays (cwe_vineyard_a1 ... b3), by its prefab name.</summary>
        public static bool IsOurBay(string prefab)
        {
            return prefab != null && prefab.Length > OurPrefix.Length && prefab.StartsWith(OurPrefix, StringComparison.Ordinal);
        }

        /// <summary>A sub-mesh that gets the matte copy: drawn with vineyard_a itself (exactly: not the matte
        /// vineyard_a_animated, not a post's material).</summary>
        public static bool WantsMatte(string material)
        {
            return string.Equals(material, ShinyMaterial, StringComparison.Ordinal);
        }

        /// <summary>When the running count of bays goes in the log: the first few, then each order of magnitude, then
        /// every 2,000 (a valley build holds ~3,300 bays).</summary>
        public static bool LogAt(int bays)
        {
            return bays == 1 || bays == 10 || bays == 100 || bays == 1000 || (bays > 0 && bays % 2000 == 0);
        }
    }
}
