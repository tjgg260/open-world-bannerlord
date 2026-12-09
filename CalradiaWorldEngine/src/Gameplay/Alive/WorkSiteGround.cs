using System;

namespace CalradiaWorldEngine.Gameplay.Alive
{
    /// <summary>The height a countryside work spot (WorkSites.Layout) stands at, and so the prop the worker uses there: the
    /// cart, the barrel, the basket (R-140, 2026-11-29). Before: the spot was Ambush.Hiding.OnNavmesh's probe point (the
    /// terrain + <see cref="ProbeLift"/>) put through AlivePeople.Ground (+ <see cref="GroundLift"/>), so every work-site
    /// prop stood 0.35 m above the terrain (the inspector's spawned layer: thousands of S1 floating findings on vc11).
    /// With worksite_ground on, the spot is the terrain itself (Scene.GetTerrainHeight, the ground every other ported
    /// spawner seats on). No TaleWorlds types: tools/tests compiles it.</summary>
    internal static class WorkSiteGround
    {
        /// <summary>Ambush.Hiding.OnNavmesh asks for a navmesh face at the terrain + this (Detection.cs).</summary>
        public const float ProbeLift = 0.3f;

        /// <summary>AlivePeople.Ground's lift over a point it keeps (AliveSpots.cs).</summary>
        public const float GroundLift = 0.05f;

        /// <summary>The spot's z from the navmesh probe's z and the terrain's z under it: the old AlivePeople.Ground answer
        /// when off (bit for bit), the terrain when on.</summary>
        public static float SpotZ(float probeZ, float terrainZ, bool onGround)
        {
            if (onGround) return terrainZ;
            return terrainZ > probeZ + 3f ? terrainZ : probeZ + GroundLift;
        }

        /// <summary>worksite_slope: the most a spot's prop may be moved up or down to meet the ground (m). A prefab's props
        /// (sp_villager_filling_cart's barrel and baskets, 0.6-0.9 m from its origin) are authored level with the spot; on a
        /// slope they float downhill and sink uphill (D137: castle_village_V1_1's quarry, the ground 0.6 m up over 0.8 m, its
        /// basket half under). Within this step each prop is settled; past it the ground is too steep for level props (one
        /// side of a barrel would hang) and the spot is refused.</summary>
        public const float SlopeMaxStep = 0.25f;

        /// <summary>Each child's move to the ground: dz[i] = childTerrain[i] - rootTerrain (the spot stands on rootTerrain and its
        /// children keep their authored height over it, so each moves by the ground's rise between the two). False when any
        /// |dz| is over <paramref name="maxStep"/>, or a height is not a number: refuse the spot.</summary>
        public static bool SettleChildren(float rootTerrain, float[] childTerrain, float[] dz, float maxStep = SlopeMaxStep)
        {
            if (float.IsNaN(rootTerrain)) return false;
            bool ok = true;
            for (int i = 0; i < childTerrain.Length; i++)
            {
                float d = childTerrain[i] - rootTerrain;
                if (float.IsNaN(d) || Math.Abs(d) > maxStep) { ok = false; d = 0f; }
                dz[i] = d;
            }
            return ok;
        }
    }
}
