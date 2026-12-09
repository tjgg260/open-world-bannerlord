using System;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Naval
{
    /// <summary>
    /// Where ships can go in and come out of the water in the world (tools/re/NAVAL_WISHLIST.md 2.2-2.3). War Sails'
    /// own shore rule is face types only (a land face next to a naval face); in the world it must also be physical:
    /// <list type="bullet">
    /// <item>water: the local water surface (WorldWater: a river reach's or harbour's plane, else the sea) at
    /// least <see cref="MinDepth"/> m deep at the ship's spot and along its length seaward, near the player;</item>
    /// <item>the campaign agrees: the spot's map position is naval-valid (NavigationHelper), so the party at sea there
    /// is where War Sails expects ships;</item>
    /// <item>land: a navmesh face above the water within reach of a ship (for going ashore).</item>
    /// </list>
    /// The upper reaches of rivers have their own water planes above sea level: too shallow for ships, so not found.
    /// </summary>
    public static class NavalShore
    {
        public static float MinDepth = 2.5f, ShipLength = 24f;

        public struct Spot
        {
            public Vec2 Water;          // where the ship goes (scene)
            public Vec2 Seaward;        // its heading, away from the land
            public float Depth;
            public CampaignVec2 Map;    // the party's position at sea (naval-valid)
            public float Distance;      // from where the search started
        }

        /// <summary>Deep water within <paramref name="reach"/> m of a point ashore, the nearest first.</summary>
        public static bool FindWater(Scene scene, Vec2 from, float reach, out Spot spot, out string why)
        {
            spot = default;
            why = "no water deep enough within " + reach.ToString("F0") + " m";
            float Depth(Vec2 q) => WorldWater.DepthAt(scene, q);
            float best = float.MaxValue;
            for (float r = 6f; r <= reach; r += 4f)
            {
                int n = Math.Max(12, (int)(r * 0.6f));
                for (int k = 0; k < n; k++)
                {
                    float a = k * 2f * (float)Math.PI / n;
                    Vec2 dir = new Vec2((float)Math.Cos(a), (float)Math.Sin(a));
                    Vec2 p = from + dir * r;
                    float depth = Depth(p);
                    if (depth < MinDepth) continue;
                    // The hull's length seaward and its beam must be in water too (not a pool in a hollow).
                    if (Depth(p + dir * (ShipLength * 0.6f)) < MinDepth) continue;
                    Vec2 side = dir.LeftVec() * 5f;
                    if (Depth(p + side) < 1f || Depth(p - side) < 1f) continue;
                    // The ship sits a little out from the edge: its middle half a length out.
                    Vec2 at = p + dir * (ShipLength * 0.3f);
                    if (!NavalAt(at, out CampaignVec2 map)) { why = "deep water here, but the campaign map has land there"; continue; }
                    if (r < best)
                    {
                        best = r;
                        spot = new Spot { Water = at, Seaward = dir, Depth = depth, Map = map, Distance = r };
                    }
                }
                if (best < float.MaxValue)
                {
                    AlongRiver(ref spot);
                    return true;   // the nearest ring with water wins
                }
            }
            return false;
        }

        /// <summary>On a river (RiverLanes, river_ships): the ship goes on the lane's centreline, along the river and
        /// heading downstream, not across a channel a few lengths wide.</summary>
        private static void AlongRiver(ref Spot spot)
        {
            if (!BattleSettings.RiverShips || TaleWorlds.MountAndBlade.Mission.Current == null) return;
            RiverLanes.Node n = RiverLanes.On(TaleWorlds.MountAndBlade.Mission.Current.SceneName, spot.Water, 30f);
            if (n == null || n.Mouth) return;
            spot.Water = n.At;
            spot.Seaward = n.Downstream;
            spot.Depth = n.Depth;
            if (NavalAt(n.At, out CampaignVec2 map)) spot.Map = map;
        }

        /// <summary>The campaign's naval position at a scene point (or a few metres around it).</summary>
        public static bool NavalAt(Vec2 scenePoint, out CampaignVec2 map)
        {
            map = new CampaignVec2(LivingWorld.SceneToMap(scenePoint), false);
            if (NavigationHelper.IsPositionValidForNavigationType(map, MobileParty.NavigationType.Naval)) return true;
            for (int k = 0; k < 8; k++)
            {
                float a = k * (float)Math.PI / 4f;
                Vec2 p = scenePoint + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * 15f;
                map = new CampaignVec2(LivingWorld.SceneToMap(p), false);
                if (NavigationHelper.IsPositionValidForNavigationType(map, MobileParty.NavigationType.Naval)) return true;
            }
            return LaneStep(scenePoint, ref map);
        }

        /// <summary>naval_shore_lane_step: on a river lane, the map position in 20 m steps toward the lane's centreline (up
        /// to half its width, then the centreline itself). Only the party's map position moves; the ship stays put.</summary>
        private static bool LaneStep(Vec2 scenePoint, ref CampaignVec2 map)
        {
            if (!BattleSettings.NavalShoreLaneStep || !BattleSettings.RiverShips || TaleWorlds.MountAndBlade.Mission.Current == null) return false;
            RiverLanes.Node n = RiverLanes.On(TaleWorlds.MountAndBlade.Mission.Current.SceneName, scenePoint, 30f);
            if (n == null) return false;
            Vec2 to = n.At - scenePoint;
            float d = to.Length;
            if (d < 1f) return false;
            Vec2 dir = to * (1f / d);
            float limit = Math.Min(d, Math.Max(20f, n.Width * 0.5f));
            for (float s = 20f; ; s += 20f)
            {
                Vec2 p = scenePoint + dir * Math.Min(s, limit);
                var m = new CampaignVec2(LivingWorld.SceneToMap(p), false);
                if (NavigationHelper.IsPositionValidForNavigationType(m, MobileParty.NavigationType.Naval)) { map = m; LaneSteps++; return true; }
                if (s >= limit) break;
            }
            if (limit < d)
            {
                var c = new CampaignVec2(LivingWorld.SceneToMap(n.At), false);
                if (NavigationHelper.IsPositionValidForNavigationType(c, MobileParty.NavigationType.Naval)) { map = c; LaneSteps++; return true; }
            }
            return false;
        }

        /// <summary>How many map positions <see cref="LaneStep"/> found (the riverships test reports it).</summary>
        public static int LaneSteps;

        /// <summary>Dry ground with a navmesh face within <paramref name="reach"/> m of a ship: where the party steps ashore.</summary>
        public static bool FindLand(Scene scene, Vec2 from, float reach, out Vec3 land, out CampaignVec2 map)
        {
            land = Vec3.Invalid;
            map = CampaignVec2.Invalid;
            for (float r = 4f; r <= reach; r += 3f)
            {
                int n = Math.Max(12, (int)(r * 0.6f));
                for (int k = 0; k < n; k++)
                {
                    float a = k * 2f * (float)Math.PI / n;
                    Vec2 p = from + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
                    float h = scene.GetTerrainHeight(p, true);
                    if (h < WorldWater.LevelAt(scene, p) + 0.4f) continue;
                    var face = PathFaceRecord.NullFaceRecord;
                    Vec3 at = new Vec3(p.x, p.y, h + 0.3f);
                    scene.GetNavMeshFaceIndex(ref face, at, true);
                    if (!face.IsValid()) continue;
                    // The campaign map's coast is not the world's to the metre: ground it calls water is no landing.
                    var m_ = new CampaignVec2(LivingWorld.SceneToMap(p), true);
                    if (!NavigationHelper.IsPositionValidForNavigationType(m_, MobileParty.NavigationType.Default)) continue;
                    land = at;
                    map = m_;
                    return true;
                }
            }
            return false;
        }

        /// <summary>A level frame at the water spot, heading seaward.</summary>
        public static MatrixFrame FrameAt(Scene scene, Spot spot)
        {
            MatrixFrame f = MatrixFrame.Identity;
            f.origin = new Vec3(spot.Water.x, spot.Water.y, WorldWater.SurfaceAt(scene, spot.Water));
            f.rotation.f = new Vec3(spot.Seaward.x, spot.Seaward.y, 0f);
            f.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            return f;
        }
    }
}
