using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>
    /// The layer's own (native) ladders climb on generated faces, as the breach points' ladders do. The climbs the layer
    /// imports from the settlement scene (siege_layer.py, OnWallNavMeshId) no longer join the rebuilt world: one face,
    /// an unjoined edge, island -1, no path foot -> ladder -> top, so 176 queued men stood at a raised ladder and none
    /// stepped on (round 3, 2026-10-18), while the breach session's <see cref="BreachNav"/> strips (vertices on the world's
    /// ground and wall walk) join. Per ladder: <see cref="WallProbe.Probe"/> at its foot, then a ground pad, the run to
    /// the wall's outer edge and a lip to the world wall walk's own outer boundary (<see cref="BuildQuads"/>), all
    /// ladders in one import and one connected attach. The ladder, both its queue managers and the ladder mark then
    /// point at the generated id; the imported faces go off. Runs as the layer finishes loading (the camp phase), before
    /// the ladder face gate is made. Switch: siege_generated_climbs (default on).
    /// <para>The climbs outlive their layer: switched off when it unloads and taken up again when the layer loads anew
    /// for the next assault. Faces never leave the navmesh once imported (the holder's removal leaves them, off), so a
    /// fresh import for the second assault lay exactly over the first one's faces -- its connected attach joined the
    /// new faces to the old, and one climb lost its own run (town_V1's second load: "foot->top False").</para>
    /// </summary>
    public static class NativeClimbs
    {
        private static readonly BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private sealed class Climb
        {
            public Vec3 Foot;
            public BreachNav Nav;
            /// <summary>Beyond the ground pad, and points on the world's wall walk beside the climb's top (the join check).</summary>
            public Vec3 Ground;
            public List<Vec3> Walks = new List<Vec3>();
            /// <summary>How the top meets the walk ("lip 0.8/0.9 m to the walk's edge", or the fallback pad).</summary>
            public string Top = "";
            public float Height;
        }

        /// <summary>The climbs of the layer now loaded, by layer (switched off as it unloads).</summary>
        private static readonly Dictionary<SiegeLayer, List<Climb>> ByLayer = new Dictionary<SiegeLayer, List<Climb>>();
        /// <summary>Every settlement's climbs, kept for its next layer load (in this mission).</summary>
        private static readonly Dictionary<string, (Mission Mission, List<Climb> Climbs)> Kept = new Dictionary<string, (Mission, List<Climb>)>();
        internal static readonly bool WorldStateKept = WorldStatics.Register("NativeClimbs.Kept", Kept);

        /// <summary>The generated climbs go off with the layer (kept for its next load).</summary>
        public static void OnUnload(Mission mission, SiegeLayer layer)
        {
            if (!ByLayer.TryGetValue(layer, out var climbs)) return;
            ByLayer.Remove(layer);
            foreach (Climb c in climbs)
            {
                try { c.Nav.SetEnabled(mission, false); } catch (Exception) { }
            }
        }

        public static string Replace(Mission mission, SiegeLayer layer)
        {
            if (!BattleSettings.SiegeGeneratedClimbs) return "off";
            List<SiegeLadder> ladders = layer.Objects.OfType<SiegeLadder>().Where(l => !l.IsDisabled).ToList();
            if (ladders.Count == 0) return "no ladders";
            var notes = new List<string>();
            if (Kept.TryGetValue(layer.Id, out var kept) && kept.Mission != mission)
            {
                Kept.Remove(layer.Id);
                kept = (null, null);
            }
            var pairs = new List<(SiegeLadder Ladder, Climb Climb)>();
            if (kept.Climbs != null && ladders.All(l => kept.Climbs.Any(c => (c.Foot - l.GameEntity.GlobalPosition).LengthSquared < 0.25f)))
            {
                // The layer loaded anew: the climbs made at its first load, no import.
                foreach (SiegeLadder l in ladders)
                    pairs.Add((l, kept.Climbs.OrderBy(c => (c.Foot - l.GameEntity.GlobalPosition).LengthSquared).First()));
                notes.Add($"{pairs.Count} climbs from the layer's last load taken up again");
            }
            else
            {
                if (kept.Climbs != null) notes.Add("the layer's last climbs no longer fit its ladders: made anew");
                var plans = new List<(SiegeLadder Ladder, Climb Climb, List<Vec3[]> Quads)>();
                _pendingCover.Clear();
                var ladderIds = new HashSet<int>(ladders.Select(x => x.OnWallNavMeshId));
                foreach (SiegeLadder l in ladders)
                {
                    Vec3 foot = l.GameEntity.GlobalPosition;
                    var c = new Climb { Foot = foot };
                    List<Vec3[]> quads = FromAuthored(mission, layer, l, c, ladderIds, out string why);
                    if (quads == null)
                    {
                        BreachSpot s = WallProbe.Probe(mission, layer, foot.AsVec2);
                        if (!s.Walk.IsValid || !s.Edge.IsValid)
                        {
                            notes.Add($"ladder {l.OnWallNavMeshId} at ({foot.x:F0},{foot.y:F0}): {why}; no wall found ({s.Reason})");
                            continue;
                        }
                        c.Height = s.Height;
                        quads = BuildQuads(mission, s, foot, c);
                        c.Top = $"{why}, so probed: {c.Top}";
                    }
                    plans.Add((l, c, quads));
                }
                if (plans.Count == 0) return string.Join("; ", notes);
                List<BreachNav> navs = BreachNav.ImportGroups(mission, "native ladders", plans.Select(p => (IList<Vec3[]>)p.Quads).ToList());
                for (int i = 0; i < plans.Count; i++)
                {
                    BreachNav nav = i < navs.Count ? navs[i] : null;
                    if (nav == null || nav.Id <= 0)
                    {
                        notes.Add($"ladder {plans[i].Ladder.OnWallNavMeshId}: the generated climb did not import");
                        continue;
                    }
                    plans[i].Climb.Nav = nav;
                    pairs.Add((plans[i].Ladder, plans[i].Climb));
                }
                int covered = CoverPending(mission);
                if (covered > 0) notes.Add($"{covered} world faces under fallback pads switched against them");
                Kept[layer.Id] = (mission, pairs.Select(p => p.Climb).ToList());
            }
            ByLayer[layer] = pairs.Select(p => p.Climb).ToList();
            foreach ((SiegeLadder l, Climb c) in pairs)
            {
                int old = l.OnWallNavMeshId;
                try
                {
                    Repoint(mission, l, c.Nav.Id);
                    if (old != c.Nav.Id) mission.Scene.SetAbilityOfFacesWithId(old, false);
                    c.Nav.SetEnabled(mission, true);   // on for the path check, then as the ladder stands
                    string joined = Check(mission, c);
                    c.Nav.SetEnabled(mission, l.State == SiegeLadder.LadderState.OnWall);
                    notes.Add($"ladder {old} -> {c.Nav.Id} ({c.Nav.Faces} faces, wall {c.Height:F1} m, top: {c.Top}): {joined}");
                }
                catch (Exception e)
                {
                    notes.Add($"ladder {old}: {e.GetType().Name}: {e.Message}");
                }
            }
            return string.Join("; ", notes);
        }

        /// <summary>From beyond the ground pad to the WORLD's wall walk beside the climb (not to the climb's own top, which
        /// proved only ground -> climb: town_V1's ladder 1000153 read "top->walk True" with the walk face its own pad).</summary>
        private static string Check(Mission mission, Climb c)
        {
            if (c.Walks.Count == 0) return "no world wall walk found beside the top to check against";
            string first = null;
            foreach (Vec3 w in c.Walks)
            {
                string j = BreachNav.Joined(mission, c.Ground, w);
                if (j.StartsWith("joined")) return $"{j} to the wall walk at ({w.x:F1},{w.y:F1},{w.z:F1})";
                first = first ?? c.Nav.JoinReport(mission, c.Ground, w);
            }
            return $"{first} (none of {c.Walks.Count} wall-walk points reached)";
        }

        /// <summary>A ground pad, the run from the ladder's foot to the wall's outer edge at the walk's height, and a lip
        /// from there to the world wall walk's outer boundary (each side found on its own, by bisection to 3 mm), so the
        /// top's vertices lie on the walk's faces without the climb lying over them. Every strip shares one side vector
        /// (across the wall), so the strips share their vertices (BreachNav.Strip turns its sides with each run's direction:
        /// a run off the inward line left the strips unjoined). With no walk boundary found within 3 m: the old pad onto the
        /// walk, the world faces under it switched against the climb (<see cref="BreachNav.CoverUnder(Mission, IList{Vec3[]})"/>).</summary>
        private static List<Vec3[]> BuildQuads(Mission mission, BreachSpot s, Vec3 foot, Climb c)
        {
            Scene scene = mission.Scene;
            var in3 = new Vec3(s.Inward.x, s.Inward.y, 0f).NormalizedCopy();
            var side = new Vec3(-in3.y, in3.x, 0f) * 0.6f;
            Vec3 baseP = WallProbe.GroundAt(scene, foot.AsVec2, foot.z);
            Vec3 g0 = WallProbe.GroundAt(scene, (baseP - in3 * 1.4f).AsVec2, baseP.z);
            Vec3 edgeTop = new Vec3(s.Edge.x, s.Edge.y, s.Walk.z);
            float z = s.Walk.z;
            c.Ground = WallProbe.GroundAt(scene, (baseP - in3 * 2f).AsVec2, baseP.z);
            var along = new Vec3(-in3.y, in3.x, 0f);
            foreach (Vec3 w in new[] { s.Walk + in3 * 0.8f, s.Walk + along * 2.5f, s.Walk - along * 2.5f, s.Walk + in3 * 1.6f })
            {
                if (WorldWalkAt(scene, w, z, out float wz)) c.Walks.Add(new Vec3(w.x, w.y, wz));
            }

            var quads = new List<Vec3[]> { Quad(g0, baseP, side) };
            int n = Math.Max(1, (int)Math.Ceiling((edgeTop - baseP).Length / 1.5f));
            for (int i = 0; i < n; i++) quads.Add(Quad(Vec3.Lerp(baseP, edgeTop, i / (float)n), Vec3.Lerp(baseP, edgeTop, (i + 1) / (float)n), side));

            Vec3 eL = edgeTop - side, eR = edgeTop + side;
            float? tL = Boundary(scene, eL, in3, z), tR = Boundary(scene, eR, in3, z);
            if (tL.HasValue && tR.HasValue)
            {
                if (tL.Value < 0.02f && tR.Value < 0.02f)
                {
                    c.Top = "the run's top edge already on the walk";
                    return quads;
                }
                float l = Math.Max(tL.Value, 0.02f), r = Math.Max(tR.Value, 0.02f);
                quads.Add(new[] { eL, eR, eR + in3 * r, eL + in3 * l });
                c.Top = $"lip {l:F2}/{r:F2} m to the walk's edge";
                return quads;
            }
            // Fallback: a pad onto the walk, the world faces under it off while the climb is on (cover set up once imported).
            var pad = new List<Vec3[]>();
            Vec3 padEnd = s.Walk + in3 * 0.6f;
            padEnd.z = z;
            pad.Add(Quad(edgeTop, padEnd, side));
            quads.AddRange(pad);
            c.Top = $"no walk edge found within 3 m (sides {(tL.HasValue ? "found" : "none")}/{(tR.HasValue ? "found" : "none")}): a pad onto the walk";
            _pendingCover.Add((c, pad));
            return quads;
        }

        /// <summary>The climb on the ladder's own authored face (siege_layer.py 'climb' lines), as the scene has it: one quad
        /// from the foot up past the parapet (its top edge ~1.5 m over the walk), then native's steep lip down onto the walk.
        /// The generated climbs before this stopped at the walk's height at the wall's outer face: town_EN1's climbers
        /// stood still on the rungs for minutes, the top man against the parapet (run 153905). Of several authored quads
        /// (town_V1: one per wall level) the one whose top stands 0.5-2.8 m over a walk just inside, nearest 1.5 m.
        /// <para>The foot goes down (or up) the ladder's own line to the physical ground: the world's navmesh and the
        /// ladder's foot lie up to 1.5 m over the ground at some wall feet (town_EN1's east ladder: men at z 62.4 under a
        /// foot at 63.5, on its face for minutes, never climbing). A pad 1.4 m out joins the foot to the world navmesh.</para>
        /// <para>The top: a lip from the top edge in and down to the walk's outer boundary (bisection), or, with the top
        /// edge already over the walk, the old fallback pad onto the walk with the faces under it switched against it.</para></summary>
        private static List<Vec3[]> FromAuthored(Mission mission, SiegeLayer layer, SiegeLadder l, Climb c, HashSet<int> ladderIds, out string why)
        {
            Scene scene = mission.Scene;
            Vec3 at = l.GameEntity.GlobalPosition;
            if (layer.ClimbQuads.Count == 0)
            {
                why = "the layer carries no authored climbs";
                return null;
            }
            int authored = layer.NavIds.Where(kv => kv.Value == l.OnWallNavMeshId).Select(kv => kv.Key).DefaultIfEmpty(int.MinValue).First();
            List<Vec3[]> cands = layer.ClimbQuads.Where(q => q.Authored == authored).Select(q => q.Quad).ToList();
            if (cands.Count == 0)
                cands = layer.ClimbQuads.Select(q => q.Quad).Where(q => (Mid(q[0], q[1], q[2], q[3]).AsVec2 - at.AsVec2).Length < 6f).ToList();
            if (cands.Count == 0)
            {
                why = $"no authored climb for id {authored} nor within 6 m";
                return null;
            }
            Vec3 f0 = Vec3.Invalid, f1 = Vec3.Invalid, t0 = Vec3.Invalid, t1 = Vec3.Invalid, in3 = Vec3.Zero;
            float walkZ = 0f, bestScore = float.MaxValue;
            var tried = new List<string>();
            foreach (Vec3[] q in cands)
            {
                Vec3[] byZ = q.OrderBy(v => v.z).ToArray();
                Vec3 a0 = byZ[0], a1 = byZ[1], b0 = byZ[2], b1 = byZ[3];
                if ((b1 - b0).AsVec2.DotProduct((a1 - a0).AsVec2) < 0f) (b0, b1) = (b1, b0);
                Vec3 fm = (a0 + a1) * 0.5f, tm = (b0 + b1) * 0.5f;
                Vec2 run = (tm - fm).AsVec2;
                if (run.Length < 0.2f || tm.z - fm.z < 2f) continue;
                Vec2 r = run.Normalized();
                var dir = new Vec3(r.x, r.y, 0f);
                if (!WalkBelow(scene, tm, dir, ladderIds, out float wz))
                {
                    tried.Add($"top z {tm.z:F1}: no walk below");
                    continue;
                }
                float drop = tm.z - wz;
                tried.Add($"top z {tm.z:F1}: walk {drop:F1} m below");
                float score = Math.Abs(drop - 1.5f);
                if (score < bestScore)
                {
                    bestScore = score;
                    (f0, f1, t0, t1, in3, walkZ) = (a0, a1, b0, b1, dir, wz);
                }
            }
            if (!f0.IsValid)
            {
                why = $"authored climb {authored}: none of {cands.Count} quads has a walk under its top ({string.Join(", ", tried)})";
                return null;
            }
            Vec3 footMid = (f0 + f1) * 0.5f, topMid = (t0 + t1) * 0.5f;
            c.Height = topMid.z - footMid.z;

            // The foot along the ladder's line to the physical ground.
            float ground = PhysicalGround(scene, footMid, new Vec3(-in3.y, in3.x, 0f));
            float dz = ground - footMid.z;
            string footNote = "foot on the ground";
            if (Math.Abs(dz) > 0.15f)
            {
                float t = Math.Max(-0.3f, Math.Min(0.4f, dz / (topMid.z - footMid.z)));
                f0 += (t0 - f0) * t;
                f1 += (t1 - f1) * t;
                footNote = $"foot {(dz < 0f ? "down" : "up")} {Math.Abs(dz):F1} m to the ground";
            }
            footMid = (f0 + f1) * 0.5f;
            // The pad's outer edge and the join check on the walkable ground where the men stand: the enabled face (not a
            // ladder's own) nearest the foot's height. WallProbe.GroundAt took the first face from 4 m over it, disabled ones
            // too: town_EN1's ladder 888 joined something else, its ground->walk path 634 m round the town (run 20261021_141243).
            Vec3 o0 = GroundNear(scene, (f0 - in3 * 1.4f).AsVec2, footMid.z, ladderIds);
            Vec3 o1 = GroundNear(scene, (f1 - in3 * 1.4f).AsVec2, footMid.z, ladderIds);
            c.Ground = GroundNear(scene, (footMid - in3 * 2f).AsVec2, footMid.z, ladderIds);

            var quads = new List<Vec3[]> { new[] { o0, f0, f1, o1 }, new[] { f0, t0, t1, f1 } };
            var along = new Vec3(-in3.y, in3.x, 0f);
            float? bL = Boundary(scene, t0, in3, walkZ, ladderIds, out float zL), bR = Boundary(scene, t1, in3, walkZ, ladderIds, out float zR);
            float reach;
            if (bL.HasValue && bR.HasValue && bL.Value >= 0.25f && bR.Value >= 0.25f)
            {
                var lip = new List<Vec3[]> { new[] { t0, t1, new Vec3(t1.x + in3.x * bR.Value, t1.y + in3.y * bR.Value, zR), new Vec3(t0.x + in3.x * bL.Value, t0.y + in3.y * bL.Value, zL) } };
                quads.AddRange(lip);
                // The world's copy of native's lip lies exactly here: off while the climb is on (no overlapping faces).
                _pendingCover.Add((c, lip));
                reach = Math.Max(bL.Value, bR.Value);
                c.Top = $"authored {authored} ({footNote}; top {c.Height:F1} m up, {topMid.z - walkZ:F1} m over the walk): lip {bL.Value:F2}/{bR.Value:F2} m to the walk's edge";
            }
            else
            {
                var pad = new List<Vec3[]> { new[] { t0, t1, new Vec3(t1.x + in3.x * 0.6f, t1.y + in3.y * 0.6f, walkZ), new Vec3(t0.x + in3.x * 0.6f, t0.y + in3.y * 0.6f, walkZ) } };
                quads.AddRange(pad);
                _pendingCover.Add((c, pad));
                reach = 0.6f;
                c.Top = $"authored {authored} ({footNote}; top {c.Height:F1} m up, {topMid.z - walkZ:F1} m over the walk): " +
                        $"walk edge {(bL.HasValue ? bL.Value.ToString("F2") : "none")}/{(bR.HasValue ? bR.Value.ToString("F2") : "none")} m in, so a pad onto the walk";
            }
            foreach (Vec3 w in new[] { topMid + in3 * (reach + 0.8f), topMid + in3 * (reach + 0.5f) + along * 2.5f, topMid + in3 * (reach + 0.5f) - along * 2.5f, topMid + in3 * (reach + 1.6f) })
            {
                if (WalkAt(scene, w, walkZ, ladderIds, out float wz)) c.Walks.Add(new Vec3(w.x, w.y, wz));
            }
            why = "";
            return quads;
        }

        private static Vec3 Mid(Vec3 a, Vec3 b, Vec3 c, Vec3 d) => (a + b + c + d) * 0.25f;

        /// <summary>An enabled face at p, not one of the ladders', its centre nearest z within +-3 m (z itself if none).</summary>
        private static Vec3 GroundNear(Scene scene, Vec2 p, float z, HashSet<int> exclude)
        {
            float best = float.MaxValue, bz = z;
            for (float q = z + 2.5f; q >= z - 3f; q -= 0.25f)
            {
                var rec = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref rec, new Vec3(p.x, p.y, q), true);
                if (rec.FaceIndex < 0 || exclude.Contains(rec.FaceGroupIndex)) continue;
                var fc = Vec3.Zero;
                scene.GetNavMeshCenterPosition(rec.FaceIndex, ref fc);
                float d = Math.Abs(fc.z - z);
                if (d < best && d <= 3f)
                {
                    best = d;
                    bz = fc.z;
                }
            }
            return new Vec3(p.x, p.y, bz);
        }

        /// <summary>The ground a man stands on beside the foot: rays down from 1 m over points 1 m to either side of it (the
        /// terrain or a ground mesh; each the terrain if it hits nothing), the lower. Not on the foot itself: the ladder lies
        /// there (OnLand) -- run 20261020_022458's ray stopped on it, "foot down 0.2 m" with the men at the foot 1.1 m lower.</summary>
        private static float PhysicalGround(Scene scene, Vec3 p, Vec3 across)
        {
            float lowest = float.MaxValue;
            foreach (float s in new[] { -1f, 1f })
            {
                Vec3 q = p + across * s;
                var from = new Vec3(q.x, q.y, p.z + 1f);
                var to = new Vec3(q.x, q.y, p.z - 6f);
                float z = scene.RayCastForClosestEntityOrTerrain(from, to, out float d, 0.05f) ? from.z - d : scene.GetTerrainHeight(q.AsVec2, true);
                lowest = Math.Min(lowest, z);
            }
            return lowest;
        }

        /// <summary>The walk under the top, just inside it (0.3-2 m along the climb's direction): the LOWEST face 0.2-3.2 m
        /// under the top at the first distance with any. The world keeps native's own lip (the sloped face from the ladder's
        /// top edge down to the walk), whose centre lies ~0.7 m under the top: taken for the walk in run 20261020_022458
        /// ("0.5-0.8 m over the walk"), the pad then floated 0.9 m over the real walk.</summary>
        private static bool WalkBelow(Scene scene, Vec3 top, Vec3 in3, HashSet<int> exclude, out float walkZ)
        {
            walkZ = 0f;
            foreach (float d in new[] { 0.3f, 0.6f, 1.0f, 1.5f, 2.0f })
            {
                Vec3 p = top + in3 * d;
                bool any = false;
                float lowest = float.MaxValue;
                for (float z = top.z - 0.3f; z >= top.z - 3.0f; z -= 0.25f)
                {
                    var rec = PathFaceRecord.NullFaceRecord;
                    scene.GetNavMeshFaceIndex(ref rec, new Vec3(p.x, p.y, z), true);
                    if (rec.FaceIndex < 0 || exclude.Contains(rec.FaceGroupIndex)) continue;
                    var fc = Vec3.Zero;
                    scene.GetNavMeshCenterPosition(rec.FaceIndex, ref fc);
                    if (fc.z > top.z - 0.2f || fc.z < top.z - 3.2f) continue;
                    any = true;
                    lowest = Math.Min(lowest, fc.z);
                }
                if (!any) continue;
                walkZ = lowest;
                return true;
            }
            return false;
        }

        /// <summary><see cref="Boundary(Scene, Vec3, Vec3, float)"/> over any enabled face but the ladders' own (the walk may be
        /// a layer face: town_EN1's west walk is WallSegment id 1000160), with the face's height where it begins.</summary>
        private static float? Boundary(Scene scene, Vec3 p, Vec3 in3, float z, HashSet<int> exclude, out float faceZ)
        {
            if (WalkAt(scene, p, z, exclude, out faceZ)) return 0f;
            float prev = 0f;
            for (float t = 0.1f; t <= 3.0f + 1e-4f; t += 0.1f)
            {
                if (!WalkAt(scene, p + in3 * t, z, exclude, out _))
                {
                    prev = t;
                    continue;
                }
                float lo = prev, hi = t;
                for (int k = 0; k < 5; k++)
                {
                    float m = (lo + hi) * 0.5f;
                    if (WalkAt(scene, p + in3 * m, z, exclude, out _)) hi = m;
                    else lo = m;
                }
                WalkAt(scene, p + in3 * hi, z, exclude, out faceZ);
                return hi;
            }
            faceZ = z;
            return null;
        }

        /// <summary>An enabled face under p, not one of the ladders' own, within 0.45 m of the walk's height z (native's sloped
        /// lip, its centre ~0.7 m over the walk, is not the walk).</summary>
        private static bool WalkAt(Scene scene, Vec3 p, float z, HashSet<int> exclude, out float faceZ)
        {
            faceZ = z;
            var rec = PathFaceRecord.NullFaceRecord;
            scene.GetNavMeshFaceIndex(ref rec, new Vec3(p.x, p.y, z + 0.3f), true);
            if (rec.FaceIndex < 0 || exclude.Contains(rec.FaceGroupIndex)) return false;
            var fc = Vec3.Zero;
            scene.GetNavMeshCenterPosition(rec.FaceIndex, ref fc);
            faceZ = fc.z;
            return Math.Abs(fc.z - z) <= 0.45f;
        }

        private static readonly List<(Climb Climb, List<Vec3[]> Pad)> _pendingCover = new List<(Climb, List<Vec3[]>)>();

        /// <summary>The fallback pads' cover, once their climbs have ids (called after the import).</summary>
        internal static int CoverPending(Mission mission)
        {
            int n = 0;
            foreach ((Climb c, List<Vec3[]> pad) in _pendingCover)
            {
                if (c.Nav != null && c.Nav.Id > 0) n += c.Nav.CoverUnder(mission, pad);
            }
            _pendingCover.Clear();
            return n;
        }

        private static Vec3[] Quad(Vec3 a, Vec3 b, Vec3 side) => new[] { a - side, b - side, b + side, a + side };

        /// <summary>How far in from p (at the walk's height z) the world's wall walk begins: 0 if p is on it already, null if
        /// it does not begin within 3 m.</summary>
        private static float? Boundary(Scene scene, Vec3 p, Vec3 in3, float z)
        {
            if (WorldWalkAt(scene, p, z, out _)) return 0f;
            float prev = 0f;
            for (float t = 0.1f; t <= 3.0f + 1e-4f; t += 0.1f)
            {
                if (!WorldWalkAt(scene, p + in3 * t, z, out _))
                {
                    prev = t;
                    continue;
                }
                float lo = prev, hi = t;
                for (int k = 0; k < 5; k++)
                {
                    float m = (lo + hi) * 0.5f;
                    if (WorldWalkAt(scene, p + in3 * m, z, out _)) hi = m;
                    else lo = m;
                }
                return hi;
            }
            return null;
        }

        /// <summary>An enabled face of the world's own navmesh (not a runtime import: ids under 1,000,000) under p within
        /// 2 m of the walk's height (the face's centre: town_EN1's wall-walk faces are long, their centres off the walk's
        /// height by more than 0.6 m -- 3 of 4 climbs found no edge; the ground lies ~10 m below).</summary>
        private static bool WorldWalkAt(Scene scene, Vec3 p, float z, out float faceZ)
        {
            faceZ = z;
            var rec = PathFaceRecord.NullFaceRecord;
            scene.GetNavMeshFaceIndex(ref rec, new Vec3(p.x, p.y, z + 0.3f), true);
            if (rec.FaceIndex < 0 || rec.FaceGroupIndex >= 1000000) return false;
            var fc = Vec3.Zero;
            scene.GetNavMeshCenterPosition(rec.FaceIndex, ref fc);
            faceZ = fc.z;
            return Math.Abs(fc.z - z) <= 2f;
        }

        /// <summary>The ladder (OnWallNavMeshId), its attackers' and defenders' queue managers (ManagedNavigationFaceId)
        /// and the ladder mark (Scene.MarkFacesWithIdAsLadder) onto the generated id.</summary>
        private static void Repoint(Mission mission, SiegeLadder l, int id)
        {
            FieldInfo idField = typeof(SiegeLadder).GetField("<OnWallNavMeshId>k__BackingField", Any)
                ?? throw new MissingFieldException("SiegeLadder.OnWallNavMeshId");
            idField.SetValue(l, id);
            foreach (string q in new[] { "_queueManagerForAttackers", "_queueManagerForDefenders" })
            {
                if (typeof(SiegeLadder).GetField(q, Any)?.GetValue(l) is LadderQueueManager m) m.ManagedNavigationFaceId = id;
            }
            mission.Scene.MarkFacesWithIdAsLadder(id, true);
        }
    }
}
