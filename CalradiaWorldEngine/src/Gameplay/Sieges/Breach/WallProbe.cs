using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>What a point on a settlement's walls offers a breach: the wall walk on top, the outer face, the ground at
    /// the foot, the height, the ladder that reaches it, the lane, and why not if it does not fit.</summary>
    public sealed class BreachSpot
    {
        public bool Ok;
        public string Reason = "";
        /// <summary>Where it was asked (x, y), and the settlement.</summary>
        public Vec2 At;
        public string SettlementId;
        /// <summary>On the wall walk, on its navmesh (the face's own height).</summary>
        public Vec3 Walk = Vec3.Invalid;
        /// <summary>The outer face of the wall at the walk's height, and the ground below it (outside).</summary>
        public Vec3 Edge = Vec3.Invalid, Foot = Vec3.Invalid;
        /// <summary>Horizontal, from the outside in (toward the settlement), across the wall.</summary>
        public Vec2 Inward;
        public float Height;
        /// <summary>The native ladder prefab length that reaches it (6, 7, 8, 11 or 14 m), 0 if none.</summary>
        public int Ladder;
        /// <summary>The lane: "left", "middle" or "right" (TeamAISiegeComponent's three sides).</summary>
        public string Side = "middle";
        /// <summary>The wall-walk face index and the ground-foot face index on the navmesh (-1: none).</summary>
        public int WalkFace = -1, FootFace = -1;
        /// <summary>Ground slope at the foot, degrees.</summary>
        public float Slope;

        public override string ToString() =>
            $"({At.x:F0},{At.y:F0}) {(Ok ? "FITS" : "rejected: " + Reason)}" +
            (Walk.IsValid ? $"; walk z {Walk.z:F1}, foot z {Foot.z:F1}, height {Height:F1} m, ladder {Ladder} m, slope {Slope:F0} deg, side {Side}" : "");
    }

    /// <summary>
    /// B1, the wall-top probe (tools/design/SIEGE_WISHLIST_PLAN.md "2. Player-chosen breach points"). From a point at or
    /// near a wall: across the wall along the settlement's radius, ray casts down find the wall's top and its outer face
    /// (where the hits drop to the ground), the wall walk is the navmesh face on top, the foot is the navmesh outside.
    /// It then picks the native ladder that reaches (the shortest of 6, 7, 8, 11, 14 m with a lean the native ladders
    /// use), checks the ground at the foot (slope), and keeps clear of gates and of other engines (10 m), and names the
    /// lane by the nearest native lane origin (the scene's *_attacker_origin tags near this settlement).
    /// </summary>
    public static class WallProbe
    {
        public static readonly int[] Ladders = { 6, 7, 8, 11, 14 };
        public const float MinWall = 3.5f, MaxSlope = 18f, EngineGap = 10f, GateGap = 14f;

        /// <summary>A straight wall piece of the layer (each carries a WallSegment): where it stands, which way is out, how
        /// thick and long it is and how high its top, from its own local bounding box and frame.</summary>
        public sealed class Stretch
        {
            public WallSegment Wall;
            public GameEntity Entity;
            public Vec3 Centre;
            public Vec2 Outward, Along;
            public float HalfThick, Length, TopZ;
        }

        private static readonly Dictionary<SiegeLayer, List<Stretch>> StretchCache = new Dictionary<SiegeLayer, List<Stretch>>();

        /// <summary>The layer's straight wall pieces: wall segments named *castle_wall* (not corners, towers, gates or the
        /// broken forms), plain ones (no solid / broken children). Those are the walls a siege shows: the layer replaces the
        /// peacetime copies, and the streamed world's roots carry no wall names at all (run 2026-10-17).</summary>
        public static List<Stretch> StretchesOf(SiegeLayer layer)
        {
            if (StretchCache.TryGetValue(layer, out var cached)) return cached;
            var list = new List<Stretch>();
            foreach (WallSegment w in layer.Objects.OfType<WallSegment>())
            {
                string name = (w.GameEntity.Name ?? "").ToLowerInvariant();
                if (!name.Contains("castle_wall") || name.Contains("corner") || name.Contains("tower") || name.Contains("gate") || name.Contains("broken")) continue;
                if (w.GameEntity.GetChildren().Any(c => c.HasTag("solid_child") || c.HasTag("broken_child"))) continue;
                GameEntity e = GameEntity.CreateFromWeakEntity(w.GameEntity);
                BoundingBox bb = e.GetLocalBoundingBox();
                Vec3 size = bb.max - bb.min;
                if (size.x <= 0.1f || size.y <= 0.1f || size.z < MinWall) continue;
                MatrixFrame f = e.GetGlobalFrame();
                bool xAcross = size.x < size.y;
                Vec3 lc = (bb.min + bb.max) * 0.5f;
                var st = new Stretch { Wall = w, Entity = e };
                st.Centre = f.TransformToParent(lc);
                Vec3 across = xAcross ? f.rotation.s : f.rotation.f;
                Vec2 o = across.AsVec2.LengthSquared > 1e-4f ? across.AsVec2.Normalized() : (st.Centre.AsVec2 - layer.Centre).Normalized();
                if (o.DotProduct(st.Centre.AsVec2 - layer.Centre) < 0f) o = -o;
                st.Outward = o;
                st.Along = new Vec2(-o.y, o.x);
                float sAxis = xAcross ? f.rotation.s.Length : f.rotation.f.Length, lAxis = xAcross ? f.rotation.f.Length : f.rotation.s.Length;
                st.HalfThick = (xAcross ? size.x : size.y) * sAxis * 0.5f;
                st.Length = (xAcross ? size.y : size.x) * lAxis;
                st.TopZ = f.TransformToParent(new Vec3(lc.x, lc.y, bb.max.z)).z;
                list.Add(st);
            }
            StretchCache[layer] = list;
            return list;
        }

        public static void Forget(SiegeLayer layer) => StretchCache.Remove(layer);

        /// <summary>The ground inside a wall: the navmesh well below its walk (from 1.5 m to 15 m under it), else invalid.</summary>
        public static Vec3 GroundBelow(Scene scene, Vec2 p, float walkZ) => FaceBetween(scene, p, walkZ - 1.5f, walkZ - 15f, out _);

        /// <summary>The ground at a point: the navmesh face nearest a height expected there (within 4 m above to 8 m
        /// below), else that height -- a town's ground is its own meshes, not the terrain.</summary>
        public static Vec3 GroundAt(Scene scene, Vec2 p, float nearZ)
        {
            Vec3 g = FaceBetween(scene, p, nearZ + 4f, nearZ - 8f, out _);
            return g.IsValid ? g : new Vec3(p.x, p.y, nearZ);
        }

        /// <summary>Diagnostics (probedump): what the probe sees at a point -- the wall pieces near it (box, top, thickness,
        /// which way is out), and across the wall through the point, every metre from 8 m outside to 16 m in: the terrain, the top of
        /// whatever stands there (a ray down), and the heights of the navmesh faces found from 15 m over its top down to 25 m
        /// under it.</summary>
        public static IEnumerable<string> Dump(Mission mission, SiegeLayer layer, Vec2 at)
        {
            Scene scene = mission.Scene;
            var near = StretchesOf(layer).Select(x => (x, d: (x.Centre.AsVec2 - at).Length)).Where(x => x.d < 25f).OrderBy(x => x.d).Take(3).ToList();
            yield return $"probe dump at ({at.x:F1},{at.y:F1}): {near.Count} wall pieces within 25 m of {StretchesOf(layer).Count}";
            foreach (var (w, d) in near)
            {
                BoundingBox bb = w.Entity.GetLocalBoundingBox();
                yield return $"  {w.Entity.Name} {d:F1} m off: centre ({w.Centre.x:F1},{w.Centre.y:F1},{w.Centre.z:F1}), top z {w.TopZ:F1}, " +
                             $"{w.HalfThick * 2f:F1} m thick, {w.Length:F1} m long, out ({w.Outward.x:F2},{w.Outward.y:F2}); local box {bb.min} .. {bb.max}";
            }
            if (near.Count == 0) yield break;
            Stretch s = near[0].x;
            // Across the wall through the asked point itself (a composite piece's box -- town_V1's european_castle_wall_a_l3,
            // 37 m "thick" with its towers -- puts the box's outer face 15 m out from the wall: run 2026-10-18).
            for (float inM = -8f; inM <= 16f; inM += 1f)
            {
                Vec2 p = at - s.Outward * inM;
                float terrain = scene.GetTerrainHeight(p, true);
                float top = TopAt(scene, p, Math.Max(terrain, s.TopZ - 30f));
                var zs = new SortedDictionary<float, int>();
                for (float z = s.TopZ + 15f; z >= s.TopZ - 25f; z -= 0.5f)
                {
                    var r = PathFaceRecord.NullFaceRecord;
                    scene.GetNavMeshFaceIndex(ref r, new Vec3(p.x, p.y, z), false);
                    if (r.FaceIndex < 0) continue;
                    var c = Vec3.Zero;
                    scene.GetNavMeshCenterPosition(r.FaceIndex, ref c);
                    zs[(float)Math.Round(c.z, 1)] = r.FaceGroupIndex;
                }
                // (A face's height is its centre's; the id tells the ladder's own faces from the walk's and the ground's.)
                yield return $"  {inM,5:F0} m in: terrain {terrain:F1}, top {top:F1}, faces at z " +
                             (zs.Count == 0 ? "none" : string.Join(" ", zs.Select(kv => $"{kv.Key:F1}#{kv.Value}")));
            }
        }

        public static Stretch NearestStretch(SiegeLayer layer, Vec2 at, float within) =>
            StretchesOf(layer).Where(x => (x.Centre.AsVec2 - at).Length < within).OrderBy(x => (x.Centre.AsVec2 - at).LengthSquared).FirstOrDefault();

        public static BreachSpot Probe(Mission mission, SiegeLayer layer, Vec2 at, IEnumerable<Vec3> otherSpots = null)
        {
            Stretch near = NearestStretch(layer, at, 15f);
            BreachSpot s = near != null ? ProbeStretch(mission, layer, near, at, otherSpots) : ProbeRadial(mission, layer, at, otherSpots);
            if (s.Ok || !NoWallFound(s)) return s;
            // The piece's box misled it (town_V1's european_castle_wall_a_l3: one prefab of wall and towers, 55 m long and
            // "37 m thick", whose box axes run neither along the wall nor across it -- run 2026-10-18): the wall's own
            // direction, found round the point.
            BreachSpot local = ProbeAround(mission, layer, at, otherSpots, near?.TopZ ?? float.NaN);
            if (local.Ok || !NoWallFound(local)) return local;
            s.Reason += $"; round the point: {local.Reason}";
            return s;
        }

        /// <summary>A probe that found no wall at all (as against a wall that is there but unfit: too high, too near a gate).</summary>
        private static bool NoWallFound(BreachSpot s) =>
            s.Reason.StartsWith("no wall walk") || s.Reason.StartsWith("no navmesh outside") || s.Reason.StartsWith("no wall here") || s.Reason.StartsWith("no ground outside");

        /// <summary>The wall's direction round a point: the nearest place, in 24 directions out to 14 m, where the wall
        /// stands -- its top within 3 m of the nearby piece's top when there is one (town_V1's level-3 walls stand 13.5 m:
        /// a fixed cap took a 4 m step for the wall, run 2026-10-18), else something MinWall to 16 m over the ground (not a
        /// tower) -- and the probe across it from there.</summary>
        public static BreachSpot ProbeAround(Mission mission, SiegeLayer layer, Vec2 at, IEnumerable<Vec3> otherSpots = null, float expectTopZ = float.NaN)
        {
            Scene scene = mission.Scene;
            float bestR = float.MaxValue;
            Vec2 toWall = Vec2.Invalid;
            for (int k = 0; k < 24; k++)
            {
                double a = k * Math.PI / 12.0;
                var d = new Vec2((float)Math.Cos(a), (float)Math.Sin(a));
                for (float r = 0.5f; r <= 14f && r < bestR; r += 0.5f)
                {
                    Vec2 p = at + d * r;
                    float g = scene.GetTerrainHeight(p, true);
                    float top = TopAt(scene, p, g);
                    float h = top - g;
                    if (h < MinWall) continue;
                    bool wall = float.IsNaN(expectTopZ) ? h <= 16f : Math.Abs(top - expectTopZ) < 3f;
                    if (wall) { bestR = r; toWall = d; break; }
                    if (float.IsNaN(expectTopZ) || top > expectTopZ) break;   // (a tower: what stands behind it is not this direction's wall)
                }
            }
            if (!toWall.IsValid) return new BreachSpot { At = at, SettlementId = layer.Id, Reason = "no wall here (nothing a wall's height within 14 m)" };
            // Probe from just outside the wall's face, straight across it.
            return ProbeAlong(mission, layer, at + toWall * Math.Max(0f, bestR - 3f), -toWall, otherSpots, expectTopZ);
        }

        /// <summary>A navmesh face at a point between two heights (tried from the top down every 0.5 m): its centre, or invalid.</summary>
        private static Vec3 FaceBetween(Scene scene, Vec2 p, float fromZ, float toZ, out int face)
        {
            face = -1;
            for (float z = fromZ; z >= toZ; z -= 0.5f)
            {
                var r = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref r, new Vec3(p.x, p.y, z), false);
                if (r.FaceIndex < 0) continue;
                var c = Vec3.Zero;
                scene.GetNavMeshCenterPosition(r.FaceIndex, ref c);
                if (c.z > fromZ + 0.5f || c.z < toZ - 0.5f || Math.Abs(c.z - z) > 1.2f) continue;
                face = r.FaceIndex;
                return new Vec3(p.x, p.y, c.z);
            }
            return Vec3.Invalid;
        }

        /// <summary>The probe on a wall piece: the outer face from its box, the ground outside and the wall walk from the
        /// navmesh (never the terrain: a town stands on its own ground meshes, metres above the terrain).</summary>
        public static BreachSpot ProbeStretch(Mission mission, SiegeLayer layer, Stretch w, Vec2 at, IEnumerable<Vec3> otherSpots = null)
        {
            var s = new BreachSpot { At = at, SettlementId = layer.Id, Inward = -w.Outward };
            Scene scene = mission.Scene;
            // Slide along the piece to the asked point (clamped to its length).
            float t = Math.Max(-w.Length * 0.4f, Math.Min(w.Length * 0.4f, (at - w.Centre.AsVec2).DotProduct(w.Along)));
            Vec2 mid = w.Centre.AsVec2 + w.Along * t;
            Vec2 edge2 = mid + w.Outward * w.HalfThick;
            // The ground outside: the first navmesh face well below the top, 1-3 m out.
            Vec3 foot = Vec3.Invalid;
            int footFace = -1;
            foreach (float outM in new[] { 1.0f, 1.6f, 2.2f, 3.0f })
            {
                foot = FaceBetween(scene, edge2 + w.Outward * outM, w.TopZ - MinWall, w.TopZ - 30f, out footFace);
                if (foot.IsValid) break;
            }
            if (!foot.IsValid) { s.Reason = $"no navmesh outside this wall (top z {w.TopZ:F1}, {w.HalfThick * 2f:F1} m thick)"; return s; }
            // The wall walk: a navmesh face on top, inside the outer face, at least MinWall above the foot.
            Vec3 walk = Vec3.Invalid;
            int walkFace = -1;
            foreach (float back in new[] { 0.8f, 1.4f, 2.0f, 2.6f, 3.2f, 4.0f, 5.0f, 6.0f })   // thick walls (town_V1: no walk within 3.2 m)
            {
                foreach (float side in new[] { 0f, 0.8f, -0.8f })
                {
                    Vec2 q = edge2 - w.Outward * back + w.Along * side;
                    walk = FaceBetween(scene, q, w.TopZ + 0.3f, foot.z + MinWall, out walkFace);
                    if (walk.IsValid) break;
                }
                if (walk.IsValid) break;
            }
            s.Foot = foot;
            s.FootFace = footFace;
            if (!walk.IsValid) { s.Reason = $"no wall walk on the navmesh (top {w.TopZ - foot.z:F1} m above the ground outside)"; return s; }
            s.Walk = walk;
            s.WalkFace = walkFace;
            s.Edge = new Vec3(edge2.x, edge2.y, walk.z);
            s.Height = walk.z - foot.z;
            s.Ladder = LadderFor(s.Height);
            if (s.Ladder == 0) { s.Reason = $"the wall is too {(s.Height < MinWall ? "low" : "high")} for a ladder ({s.Height:F1} m)"; return s; }
            return Clear(mission, layer, s, otherSpots);
        }

        /// <summary>The gate and engine gaps, and the lane.</summary>
        private static BreachSpot Clear(Mission mission, SiegeLayer layer, BreachSpot s, IEnumerable<Vec3> otherSpots)
        {
            foreach (CastleGate g in mission.ActiveMissionObjects.FindAllWithType<CastleGate>())
            {
                if ((g.GameEntity.GlobalPosition.AsVec2 - s.Foot.AsVec2).Length < GateGap) { s.Reason = "too close to a gate"; return s; }
            }
            foreach (Vec3 p in layer.Objects.OfType<SiegeWeapon>().Where(w => w is IPrimarySiegeWeapon).Select(w => w.GameEntity.GlobalPosition)
                         .Concat(otherSpots ?? Enumerable.Empty<Vec3>()))
            {
                if ((p.AsVec2 - s.Foot.AsVec2).Length < EngineGap) { s.Reason = "too close to another engine"; return s; }
            }
            s.Side = SideOf(mission, layer, s.Foot);
            s.Ok = true;
            return s;
        }

        /// <summary>The first probe (no wall piece near the point): across the wall along the settlement's radius.</summary>
        public static BreachSpot ProbeRadial(Mission mission, SiegeLayer layer, Vec2 at, IEnumerable<Vec3> otherSpots = null)
        {
            Vec2 radial = at - layer.Centre;
            if (radial.LengthSquared < 1f) return new BreachSpot { At = at, SettlementId = layer.Id, Reason = "at the centre" };
            return ProbeAlong(mission, layer, at, radial.Normalized(), otherSpots);
        }

        /// <summary>The probe across a wall in a given direction (outward): its outer face, the ground at its foot and the
        /// wall walk on the navmesh.</summary>
        public static BreachSpot ProbeAlong(Mission mission, SiegeLayer layer, Vec2 at, Vec2 outward, IEnumerable<Vec3> otherSpots = null, float expectTopZ = float.NaN)
        {
            var s = new BreachSpot { At = at, SettlementId = layer.Id };
            Scene scene = mission.Scene;
            s.Inward = -outward;
            // Across the wall, from 12 m inside to 20 m outside the asked point: the top of whatever stands there.
            float best = float.MinValue;
            Vec2 top = at;
            var samples = new List<(float Off, float Z, float Ground)>();
            for (float off = -12f; off <= 20f; off += 0.5f)
            {
                Vec2 p = at + outward * off;
                float ground = scene.GetTerrainHeight(p, true);
                float z = TopAt(scene, p, ground);
                samples.Add((off, z, ground));
                if (z - ground > best) { best = z - ground; top = p; }
            }
            if (best < MinWall) { s.Reason = $"no wall here (tallest {best:F1} m above the ground)"; return s; }
            // The wall: coming in from outside, the first sample a wall's height over the ground (not the tallest: a tower
            // behind the wall is taller, run 2026-10-18).
            // With the piece's top known, the first sample at it (a 4 m structure stands before town_V1's walls).
            var wallish = samples.Where(x => x.Z - x.Ground >= MinWall && (float.IsNaN(expectTopZ) || Math.Abs(x.Z - expectTopZ) < 3f)).ToList();
            if (wallish.Count == 0) { s.Reason = $"no wall here at its top (z {expectTopZ:F1}; tallest {best:F1} m above the ground)"; return s; }
            var first = wallish.OrderByDescending(x => x.Off).First();
            float topOff = first.Off;
            var outside = samples.Where(x => x.Off > topOff).OrderBy(x => x.Off).ToList();
            // (Within 2 m of the ground: stakes, rubble and the barricades outside a wall are not the wall.)
            int di = outside.FindIndex(x => x.Z - x.Ground < 2.0f || (!float.IsNaN(expectTopZ) && Math.Abs(x.Z - expectTopZ) >= 3f));
            if (di < 0)
            {
                s.Reason = $"no ground outside within 20 m (top {best:F1} m at {topOff:F1} m; outside heights " +
                           string.Join(" ", outside.Where((x, i) => i % 4 == 0).Select(x => (x.Z - x.Ground).ToString("F0"))) + ")";
                return s;
            }
            var drop = outside[di];
            Vec2 edge2 = at + outward * (drop.Off - 0.25f);
            // The wall walk: the navmesh face on top, a little inside the edge. A ray down hits the merlons above it, and a
            // face lookup answers the nearest face to the height asked: heights are tried from the top down (run
            // 2026-10-17: one lookup at the top found the ground below on most of the walls).
            Vec2 walk2 = edge2 - outward * 1.6f;
            float groundIn = scene.GetTerrainHeight(walk2, true);
            float zTop = TopAt(scene, walk2, groundIn);
            var rec = PathFaceRecord.NullFaceRecord;
            var centre = Vec3.Invalid;
            Vec2 along = new Vec2(-outward.y, outward.x);
            var tries = new List<Vec2>();
            foreach (float back in new[] { 1.6f, 2.2f, 1.0f, 2.8f, 3.4f, 4.0f })
                foreach (float side in new[] { 0f, 0.8f, -0.8f })
                    tries.Add(edge2 - outward * back + along * side);
            int looked = 0;
            foreach (Vec2 w2 in tries)
            {
                float g = scene.GetTerrainHeight(w2, true);
                float topHere = TopAt(scene, w2, g);
                for (float z = topHere + 0.3f; z > g + MinWall; z -= 0.5f)
                {
                    var r = PathFaceRecord.NullFaceRecord;
                    scene.GetNavMeshFaceIndex(ref r, new Vec3(w2.x, w2.y, z), false);
                    looked++;
                    if (r.FaceIndex < 0) continue;
                    var c = Vec3.Zero;
                    scene.GetNavMeshCenterPosition(r.FaceIndex, ref c);
                    if (c.z - g < MinWall || Math.Abs(c.z - z) > 1.2f) continue;
                    rec = r;
                    centre = c;
                    walk2 = w2;
                    break;
                }
                if (centre.IsValid) break;
            }
            if (!centre.IsValid) { s.Reason = $"no wall walk on the navmesh (top {zTop - groundIn:F1} m above the ground; {looked} face lookups at {tries.Count} points)"; return s; }
            s.WalkFace = rec.FaceIndex;
            s.Walk = new Vec3(walk2.x, walk2.y, centre.z);
            s.Edge = new Vec3(edge2.x, edge2.y, centre.z);
            Vec2 foot2 = edge2 + outward * 0.6f;
            float footZ = scene.GetTerrainHeight(foot2, true);
            var frec = PathFaceRecord.NullFaceRecord;
            scene.GetNavMeshFaceIndex(ref frec, new Vec3(foot2.x, foot2.y, footZ + 0.5f), false);
            if (frec.FaceIndex >= 0)
            {
                var fc = Vec3.Zero;
                scene.GetNavMeshCenterPosition(frec.FaceIndex, ref fc);
                if (Math.Abs(fc.z - footZ) < 2f) s.FootFace = frec.FaceIndex;
            }
            s.Foot = new Vec3(foot2.x, foot2.y, footZ);
            s.Height = s.Walk.z - footZ;
            if (s.FootFace < 0) { s.Reason = "no navmesh at the wall foot (water, a ditch, a cliff)"; return s; }
            s.Slope = Slope(scene, foot2 + outward * 2f);
            if (s.Slope > MaxSlope) { s.Reason = $"the ground at the foot is too steep ({s.Slope:F0} deg)"; return s; }
            s.Ladder = LadderFor(s.Height);
            if (s.Ladder == 0) { s.Reason = $"the wall is too high for a ladder ({s.Height:F1} m)"; return s; }
            foreach (CastleGate g in mission.ActiveMissionObjects.FindAllWithType<CastleGate>())
            {
                if ((g.GameEntity.GlobalPosition.AsVec2 - at).Length < GateGap) { s.Reason = "too close to a gate"; return s; }
            }
            foreach (Vec3 p in layer.Objects.OfType<SiegeWeapon>().Where(w => w is IPrimarySiegeWeapon).Select(w => w.GameEntity.GlobalPosition)
                         .Concat(otherSpots ?? Enumerable.Empty<Vec3>()))
            {
                if ((p.AsVec2 - s.Foot.AsVec2).Length < EngineGap) { s.Reason = "too close to another engine"; return s; }
            }
            s.Side = SideOf(mission, layer, s.Foot);
            s.Ok = true;
            return s;
        }

        /// <summary>The highest surface at a point: a ray cast down from 40 m above the ground (terrain or entity).</summary>
        private static float TopAt(Scene scene, Vec2 p, float ground)
        {
            var from = new Vec3(p.x, p.y, ground + 40f);
            var to = new Vec3(p.x, p.y, ground - 2f);
            return scene.RayCastForClosestEntityOrTerrain(from, to, out float d, 0.05f) ? from.z - d : ground;
        }

        private static float Slope(Scene scene, Vec2 p)
        {
            float h0 = scene.GetTerrainHeight(p + new Vec2(-1.5f, 0f), true), h1 = scene.GetTerrainHeight(p + new Vec2(1.5f, 0f), true);
            float h2 = scene.GetTerrainHeight(p + new Vec2(0f, -1.5f), true), h3 = scene.GetTerrainHeight(p + new Vec2(0f, 1.5f), true);
            float g = (float)Math.Sqrt(Math.Pow((h1 - h0) / 3f, 2) + Math.Pow((h3 - h2) / 3f, 2));
            return (float)(Math.Atan(g) * 180.0 / Math.PI);
        }

        /// <summary>The shortest native ladder whose top reaches the wall walk at a lean of 15-28 degrees off vertical
        /// (the native ladders' up states lie in that range); 0 if none.</summary>
        public static int LadderFor(float height)
        {
            float need = height + 0.8f;   // the top bar rests on the crenel, above the walk
            foreach (int l in Ladders)
            {
                double cos = need / l;
                if (cos > 1.0) continue;
                double lean = Math.Acos(cos) * 180.0 / Math.PI;
                if (lean >= 12.0 && lean <= 30.0) return l;
            }
            return 0;
        }

        /// <summary>The lane whose native attacker origin (left/middle/right_attacker_origin near this settlement) is nearest.</summary>
        public static string SideOf(Mission mission, SiegeLayer layer, Vec3 p)
        {
            string side = "middle";
            float bd = float.MaxValue;
            foreach (string s in new[] { "left", "middle", "right" })
            {
                foreach (GameEntity e in mission.Scene.FindEntitiesWithTag(s + "_attacker_origin"))
                {
                    if ((e.GlobalPosition.AsVec2 - layer.Centre).Length > layer.Outer + 250f) continue;
                    float d = (e.GlobalPosition.AsVec2 - p.AsVec2).LengthSquared;
                    if (d < bd) { bd = d; side = s; }
                }
            }
            return side;
        }

        /// <summary>Wall stretches for the probe test: up to n of the layer's wall segments (one stands on every wall piece)
        /// that are plain straight walls -- not gates, towers or corners -- spread round the walls.</summary>
        public static IEnumerable<Vec2> Stretches(SiegeLayer layer, int n)
        {
            var walls = StretchesOf(layer).Select(w => w.Centre.AsVec2)
              .OrderBy(p => Math.Atan2(p.y - layer.Centre.y, p.x - layer.Centre.x)).ToList();
            if (walls.Count == 0) return Ring(layer, n);
            int step = Math.Max(1, walls.Count / n);
            return walls.Where((p, i) => i % step == 0).Take(n).ToList();
        }

        /// <summary>Points around the walls for the probe test: n bearings at the walled interior's edge.</summary>
        public static IEnumerable<Vec2> Ring(SiegeLayer layer, int n)
        {
            float r = Math.Max(30f, layer.Radius - 30f);
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                yield return layer.Centre + new Vec2((float)Math.Cos(a), (float)Math.Sin(a)) * r;
            }
        }
    }
}
