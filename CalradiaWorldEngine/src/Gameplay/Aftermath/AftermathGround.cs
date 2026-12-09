using System;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine.Gameplay.Aftermath
{
    /// <summary>
    /// R-143: the scene's answers for <see cref="AftermathRules.Spot"/> (settlement, water, road, slope, the ground under the
    /// footprint), and a frame that lays a piece on the ground at <see cref="AftermathRules.SitHeight"/>. A handful of terrain
    /// reads and one road look-up per spot: called only when a piece is planned, never per frame.
    /// </summary>
    internal static class AftermathGround
    {
        private static readonly float[] Corners = new float[5];
        public static int Refused { get; private set; }

        /// <summary>The ground's answer for a piece of radius <paramref name="radius"/> at <paramref name="at"/>; the heights
        /// under it are left in <see cref="Corners"/> for <see cref="Frame"/>.</summary>
        public static AftermathRules.Refusal Check(Scene scene, Vec2 at, float radius, bool inSettlementOk = false)
        {
            float r = Math.Max(0.3f, radius);
            Corners[0] = scene.GetTerrainHeight(at, true);
            Corners[1] = scene.GetTerrainHeight(at + new Vec2(r, 0f), true);
            Corners[2] = scene.GetTerrainHeight(at + new Vec2(-r, 0f), true);
            Corners[3] = scene.GetTerrainHeight(at + new Vec2(0f, r), true);
            Corners[4] = scene.GetTerrainHeight(at + new Vec2(0f, -r), true);
            float dx = (Corners[1] - Corners[2]) / (2f * r), dy = (Corners[3] - Corners[4]) / (2f * r);
            float slope = MathF.Atan(MathF.Sqrt(dx * dx + dy * dy)) * 180f / MathF.PI;
            bool inSettlement = !inSettlementOk && Society.LawLogic.SettlementHere(at) != null;
            float water = Naval.WorldWater.LevelAt(scene, at);
            float road = float.MaxValue;
            Roads.RoadNetwork net = Roads.RoadNetwork.Current;
            if (net != null && net.NearestRoad(at, AftermathRules.RoadClear + radius + 1f, out _, out _, out float d) && d < road) road = d;
            AftermathRules.Refusal why = AftermathRules.Spot(inSettlement, water, road, radius, slope, Corners);
            if (why != AftermathRules.Refusal.None) Refused++;
            return why;
        }

        /// <summary>The first spot of up to <paramref name="tries"/> round <paramref name="near"/> (within <paramref name="spread"/>)
        /// the ground accepts, or null.</summary>
        public static Vec2? Find(Scene scene, Vec2 near, float spread, float radius, Random rng, int tries = 6, bool inSettlementOk = false)
        {
            for (int k = 0; k < tries; k++)
            {
                Vec2 p = k == 0 ? near : near + new Vec2((float)(rng.NextDouble() * 2 - 1) * spread, (float)(rng.NextDouble() * 2 - 1) * spread);
                if (Check(scene, p, radius, inSettlementOk) == AftermathRules.Refusal.None) return p;
            }
            return null;
        }

        /// <summary>A frame on the ground just checked (call after a <see cref="Check"/> that passed, for the same spot).</summary>
        public static MatrixFrame Frame(Vec2 at, float yaw)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.rotation.RotateAboutUp(yaw);
            f.origin = new Vec3(at.x, at.y, AftermathRules.SitHeight(Corners));
            return f;
        }
    }
}
