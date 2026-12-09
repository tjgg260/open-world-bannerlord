using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.Sieges.Breach
{
    /// <summary>
    /// Navmesh face groups made at runtime for breach points (a generated ladder's climb, a rubble ramp, a tower's ramp
    /// bridge): quads in scene coordinates, written as an NMG9 navmesh prefab (the layout of tools/navmesh/nmg.py and
    /// <see cref="NavMeshWriter"/>; face ints (2, 0, group, 0, -1)), imported at a fresh dynamic id start and attached
    /// connected on an entity at the identity frame -- the siege layer's own import (SiegeLayer.ImportNav).
    /// <para>A connected attach re-floods the whole-map navmesh's islands (native 0x410A10: seconds, the sieges session's
    /// measurements), so every group a phase needs goes in ONE prefab, ONE import and ONE attach update
    /// (<see cref="ImportGroups"/>): the camp's ladders together as the layer loads or the assault begins, the rubble ramps
    /// of the likeliest breaches together at the assault's start (switched off until a wall falls). Faces are then only
    /// switched (SetAbilityOfFacesWithId, ~40 ms a walk).</para>
    /// <para>Prefab names: the engine only imports prefab names its modules had at start-up, and reads the file when it
    /// imports (play:navwrite, 2026-10-18: a new name imported no faces; a shipped placeholder overwritten while the game
    /// ran imported all of the new faces). So the faces go into this module's shipped placeholders,
    /// NavMeshPrefabs/cwe_breach_slot_00..15.bin, one slot a batch, free again when its groups are removed.</para>
    /// <para>Whether a connected attach joins these faces to the world's static faces is the open question B0
    /// (tools/design/SIEGE_WISHLIST_PLAN.md): <see cref="Joined"/> answers it per group in the log. Local ids never take
    /// the residue 1 (native's "inside the castle" test reads id % 10 == 1): generated faces are not inside.</para>
    /// </summary>
    public sealed class BreachNav
    {
        /// <summary>The faces' runtime id (import id start + the local group).</summary>
        public int Id { get; private set; } = -1;
        /// <summary>The group's quads (for the world faces under it).</summary>
        private IList<Vec3[]> _quads;
        /// <summary>The world's own faces this group lies over (<see cref="CoverUnder"/>): off while the group is on.</summary>
        public List<int> Under { get; } = new List<int>();
        private bool _on;

        /// <summary>Groups by runtime id, for switches made outside (LadderFaceGate switches ladder faces by id).</summary>
        private static readonly Dictionary<int, BreachNav> ById = new Dictionary<int, BreachNav>();
        public string Prefab { get; private set; }
        public int Faces { get; private set; }
        public long ImportMs { get; private set; }
        private Holder _holder;

        private sealed class Holder
        {
            public GameEntity Entity;
            public string Prefab;
            public int Live;
            public int Slot = -1;
        }

        public const int Slots = 16;
        private static readonly bool[] SlotBusy = new bool[Slots];

        /// <summary>The folder the engine indexed at start-up for this module (its own, where the slots ship).</summary>
        private static string SlotDirectory => Path.Combine(ModulePaths.Own, "NavMeshPrefabs");

        private static int TakeSlot()
        {
            for (int i = 0; i < Slots; i++)
            {
                if (SlotBusy[i] || !File.Exists(Path.Combine(SlotDirectory, $"cwe_breach_slot_{i:00}.bin"))) continue;
                SlotBusy[i] = true;
                return i;
            }
            return -1;
        }

        private static void FreeSlot(Holder h)
        {
            if (h.Slot >= 0 && h.Slot < Slots) SlotBusy[h.Slot] = false;
            h.Slot = -1;
        }

        private static int _serial;
        public static int Imports { get; private set; }
        public static long WorstImportMs { get; private set; }

        /// <summary>One face group (see <see cref="ImportGroups"/>).</summary>
        public static BreachNav Import(Mission mission, string what, IList<Vec3[]> quads) =>
            quads == null || quads.Count == 0 ? null : ImportGroups(mission, what, new List<IList<Vec3[]>> { quads })[0];

        /// <summary>Several face groups in one prefab, one import, one connected attach update. Returns one entry per
        /// group, in order (null for an empty group; Id -1 for one that did not come in).</summary>
        public static List<BreachNav> ImportGroups(Mission mission, string what, IList<IList<Vec3[]>> groups)
        {
            var result = new List<BreachNav>();
            if (groups == null || groups.Count == 0) return result;
            var sw = Stopwatch.StartNew();
            int idStart = mission.GetNextDynamicNavMeshIdStart();
            // Local ids 2, 3, ... skipping any whose runtime id would end in 1; an imported piece holds ids up to 49.
            var locals = new List<int>();
            for (int local = 2; locals.Count < groups.Count && local < 50; local++)
            {
                if ((idStart + local) % 10 != 1) locals.Add(local);
            }
            int slot = TakeSlot();
            if (slot < 0)
            {
                Log.Info($"breach: navmesh for {what}: no free prefab slot (cwe_breach_slot_00..{Slots - 1:00} in {SlotDirectory}: all {Slots} in use or missing)");
                result.AddRange(groups.Select(g => g == null || g.Count == 0 ? null : new BreachNav()));
                return result;
            }
            var holder = new Holder { Prefab = $"cwe_breach_slot_{slot:00}", Slot = slot };
            ++_serial;
            var write = new List<(IList<Vec3[]>, int)>();
            for (int i = 0; i < groups.Count; i++)
            {
                if (i >= locals.Count || groups[i] == null || groups[i].Count == 0) continue;
                write.Add((groups[i], locals[i]));
            }
            if (write.Count == 0)
            {
                FreeSlot(holder);
                result.AddRange(groups.Select(_ => (BreachNav)null));
                return result;
            }
            File.WriteAllBytes(Path.Combine(SlotDirectory, holder.Prefab + ".bin"), Write(write));
            mission.Scene.ImportNavigationMeshPrefab(holder.Prefab, idStart);
            holder.Entity = GameEntity.CreateEmpty(mission.Scene, false);
            MatrixFrame identity = MatrixFrame.Identity;
            holder.Entity.SetFrame(ref identity);
            int attached = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                if (i >= locals.Count || groups[i] == null || groups[i].Count == 0)
                {
                    result.Add(groups[i] == null || groups[i].Count == 0 ? null : new BreachNav { Prefab = holder.Prefab });
                    continue;
                }
                var n = new BreachNav { Prefab = holder.Prefab, Faces = groups[i].Count, _holder = holder, Id = idStart + locals[i], _quads = groups[i] };
                if (!mission.Scene.IsAnyFaceWithId(n.Id))
                {
                    Log.Info($"breach: navmesh {holder.Prefab}: no face carries id {n.Id}");
                    n.Id = -1;
                }
                else
                {
                    holder.Entity.AttachNavigationMeshFaces(n.Id, isConnected: true);
                    holder.Entity.SetUpdateValidtyOnFrameChangedOfFacesWithId(n.Id, true);
                    holder.Live++;
                    attached++;
                    ById[n.Id] = n;
                }
                result.Add(n);
            }
            holder.Entity.SetFrame(ref identity);
            long beforeUpdate = sw.ElapsedMilliseconds;
            holder.Entity.UpdateAttachedNavigationMeshFaces();   // the one re-flood
            long ms = sw.ElapsedMilliseconds;
            Log.Info($"breach: navmesh {holder.Prefab} timing -- import and {attached} connected attaches {beforeUpdate} ms, the attach update {ms - beforeUpdate} ms");
            foreach (BreachNav n in result.Where(x => x != null)) n.ImportMs = ms;
            Imports++;
            WorstImportMs = Math.Max(WorstImportMs, ms);
            Log.Info($"breach: navmesh {holder.Prefab} ({what}): {attached} groups ({write.Sum(w => w.Item1.Count)} faces) imported at {idStart} and attached connected " +
                     $"in ONE update, {ms} ms (ids {string.Join(",", result.Where(x => x != null && x.Id > 0).Select(x => x.Id))})");
            if (holder.Live == 0)
            {
                try { holder.Entity.Remove(0); } catch (Exception) { }
                FreeSlot(holder);
            }
            return result;
        }

        /// <summary>The group on or off; the world faces under it (<see cref="CoverUnder"/>) go the other way first, so
        /// two faces never lie over the same ground at once (that took the game down within seconds, siege runs 5, 6, 9).</summary>
        public void SetEnabled(Mission mission, bool on)
        {
            if (Id <= 0) return;
            if (on) Uncover(mission.Scene, false);
            mission.Scene.SetAbilityOfFacesWithId(Id, on);
            if (!on) Uncover(mission.Scene, true);
            _on = on;
        }

        /// <summary>Finds the world's own faces this group lies over (a ladder's ground and wall-walk pads, a ramp's
        /// ends); from then on they are switched against it. Returns how many.</summary>
        public int CoverUnder(Mission mission)
        {
            Under.Clear();
            if (Id > 0 && _quads != null) Under.AddRange(FacesUnder(mission.Scene, _quads, Id));
            return Under.Count;
        }

        /// <summary>As <see cref="CoverUnder(Mission)"/> for some of the group's quads only (native ladders: the wall-walk pad;
        /// the world's ground under the foot pad is what the connected attach joined the foot to).</summary>
        public int CoverUnder(Mission mission, IList<Vec3[]> only)
        {
            Under.Clear();
            if (Id > 0 && only != null) Under.AddRange(FacesUnder(mission.Scene, only, Id));
            return Under.Count;
        }

        /// <summary>A switch of this id made elsewhere (LadderFaceGate.Switch, before its own SetAbilityOfFacesWithId): the
        /// world faces under the group follow, the other way.</summary>
        public static void OnSwitched(Scene scene, int id, bool on)
        {
            if (!ById.TryGetValue(id, out BreachNav n) || n.Under.Count == 0) return;
            n.Uncover(scene, !on);
            n._on = on;
        }

        private void Uncover(Scene scene, bool worldOn)
        {
            for (int i = 0; i < Under.Count; i++)
            {
                try { scene.SetAbilityOfFaceWithIndex(Under[i], worldOn, i == Under.Count - 1); } catch (Exception) { }
            }
        }

        /// <summary>The world's own faces under quads: at points over each quad (its middle and its corners pulled in a
        /// little), the face there within 1 m of the quad's height that is not the group's own.</summary>
        public static List<int> FacesUnder(Scene scene, IList<Vec3[]> quads, int ownId)
        {
            var found = new HashSet<int>();
            foreach (Vec3[] q in quads)
            {
                Vec3 mid = (q[0] + q[1] + q[2] + q[3]) * 0.25f;
                foreach (Vec3 c in new[] { mid, Vec3.Lerp(q[0], mid, 0.3f), Vec3.Lerp(q[1], mid, 0.3f), Vec3.Lerp(q[2], mid, 0.3f), Vec3.Lerp(q[3], mid, 0.3f) })
                {
                    var rec = PathFaceRecord.NullFaceRecord;
                    scene.GetNavMeshFaceIndex(ref rec, c + new Vec3(0f, 0f, 0.3f), false);
                    if (rec.FaceIndex < 0 || rec.FaceGroupIndex == ownId) continue;
                    var fc = Vec3.Zero;
                    scene.GetNavMeshCenterPosition(rec.FaceIndex, ref fc);
                    if (Math.Abs(fc.z - c.z) <= 1.0f) found.Add(rec.FaceIndex);
                }
            }
            return found.ToList();
        }

        /// <summary>B0's answer for a group: from a point beyond one end to a point beyond the other, does a path exist
        /// over the faces (the planned path distance; 1e30 or false: no path, so the attach did not join).</summary>
        public static string Joined(Mission mission, Vec3 from, Vec3 to)
        {
            try
            {
                var a = new WorldPosition(mission.Scene, from);
                var b = new WorldPosition(mission.Scene, to);
                bool ok = mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.3f, out float d);
                float straight = (to - from).Length;
                return ok && d < 1e20f ? $"joined (path {d:F1} m for {straight:F1} m straight)" : "NOT joined (no path)";
            }
            catch (Exception e)
            {
                return $"unknown ({e.GetType().Name})";
            }
        }

        /// <summary><see cref="Joined"/>, and when there is no path, where it breaks: the group's faces (their heights), the
        /// ground face and the walk face found at the two ends, and whether the navmesh links ground to the group's lowest
        /// face, the lowest to the highest, and the highest to the walk (DoesPathExistBetweenFaces, disabled faces honoured).</summary>
        public string JoinReport(Mission mission, Vec3 ground, Vec3 walk)
        {
            string joined = Joined(mission, ground, walk);
            if (joined.StartsWith("joined") || Id <= 0) return joined;
            try
            {
                Scene scene = mission.Scene;
                int n = scene.GetNavmeshFaceCountBetweenTwoIds(Id, Id);
                if (n <= 0) return joined + "; the group has no faces";
                var recs = new PathFaceRecord[n];
                scene.GetNavmeshFaceRecordsBetweenTwoIds(Id, Id, recs);
                var zs = recs.Select(r => { var c = Vec3.Zero; scene.GetNavMeshCenterPosition(r.FaceIndex, ref c); return (r, c.z); }).OrderBy(x => x.z).ToList();
                PathFaceRecord low = zs[0].r, high = zs[zs.Count - 1].r;
                var g = PathFaceRecord.NullFaceRecord;
                var w = PathFaceRecord.NullFaceRecord;
                scene.GetNavMeshFaceIndex(ref g, ground, false);
                scene.GetNavMeshFaceIndex(ref w, walk, false);
                string Z(PathFaceRecord r) { if (r.FaceIndex < 0) return "none"; var c = Vec3.Zero; scene.GetNavMeshCenterPosition(r.FaceIndex, ref c); return $"z {c.z:F1} id {r.FaceGroupIndex}"; }
                bool gl = g.FaceIndex >= 0 && scene.DoesPathExistBetweenFaces(g.FaceIndex, low.FaceIndex, false);
                bool lh = scene.DoesPathExistBetweenFaces(low.FaceIndex, high.FaceIndex, false);
                bool hw = w.FaceIndex >= 0 && scene.DoesPathExistBetweenFaces(high.FaceIndex, w.FaceIndex, false);
                return $"{joined}: faces z {zs[0].z:F1}..{zs[zs.Count - 1].z:F1}; ground face {Z(g)}, walk face {Z(w)}; " +
                       $"ground->foot {gl}, foot->top {lh}, top->walk {hw}";
            }
            catch (Exception e)
            {
                return $"{joined}; report failed ({e.GetType().Name})";
            }
        }

        /// <summary>This group off; the shared holder (and the prefab file) go with the last of its groups.</summary>
        public void Remove(Mission mission)
        {
            if (Id > 0)
            {
                try { mission.Scene.SetAbilityOfFacesWithId(Id, false); } catch (Exception) { }
                if (_on) Uncover(mission.Scene, true);   // the world faces under it come back
                ById.Remove(Id);
            }
            Under.Clear();
            _on = false;
            Id = -1;
            if (_holder == null) return;
            if (--_holder.Live <= 0)
            {
                // (The slot's file stays: a name the engine did not index at start-up never imports again.)
                try { _holder.Entity?.Remove(0); } catch (Exception) { }
                FreeSlot(_holder);
            }
            _holder = null;
        }

        /// <summary>The NMG9 prefab bytes: shared vertices (1 mm keys), unique edges, CCW quads, each group's faces with its
        /// local id, trailer u32 32 + 256 zeros.</summary>
        internal static byte[] Write(IList<(IList<Vec3[]> Quads, int Group)> groups)
        {
            var vmap = new Dictionary<(int, int, int), int>();
            var verts = new List<Vec3>();
            var emap = new Dictionary<long, int>();
            var edges = new List<(int a, int b)>();
            var faces = new List<(int[] F, int Group)>();
            int V(Vec3 p)
            {
                var k = ((int)Math.Round(p.x * 1000), (int)Math.Round(p.y * 1000), (int)Math.Round(p.z * 1000));
                if (!vmap.TryGetValue(k, out int id))
                {
                    vmap[k] = id = verts.Count;
                    verts.Add(p);
                }
                return id;
            }
            int E(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!emap.TryGetValue(key, out int id))
                {
                    emap[key] = id = edges.Count;
                    edges.Add((a, b));
                }
                return id;
            }
            foreach ((IList<Vec3[]> quads, int group) in groups)
            {
                foreach (Vec3[] q0 in quads)
                {
                    if (q0 == null || q0.Length != 4) continue;
                    Vec3[] q = q0;
                    // Signed area seen from +Z: clockwise quads are turned round.
                    float area = 0f;
                    for (int k = 0; k < 4; k++) area += q[k].x * q[(k + 1) % 4].y - q[(k + 1) % 4].x * q[k].y;
                    if (area < 0f) q = new[] { q0[3], q0[2], q0[1], q0[0] };
                    int[] v = { V(q[0]), V(q[1]), V(q[2]), V(q[3]) };
                    if (v[0] == v[1] || v[1] == v[2] || v[2] == v[3] || v[3] == v[0]) continue;
                    faces.Add((new[] { v[0], v[1], v[2], v[3], E(v[0], v[1]), E(v[1], v[2]), E(v[2], v[3]), E(v[3], v[0]) }, group));
                }
            }
            using (var ms = new MemoryStream())
            using (var w = new System.IO.BinaryWriter(ms))
            {
                w.Write(0u);
                w.Write(new[] { (byte)'N', (byte)'M', (byte)'G', (byte)'9' });
                w.Write(verts.Count);
                foreach (Vec3 p in verts) { w.Write(p.x); w.Write(p.y); w.Write(p.z); }
                w.Write(edges.Count);
                foreach ((int a, int b) in edges) { w.Write(-1); w.Write(a); w.Write(b); w.Write(-1); w.Write(-1); w.Write(0); }
                w.Write(faces.Count);
                foreach ((int[] f, int group) in faces)
                {
                    w.Write(4);
                    for (int c = 0; c < 8; c++) w.Write(f[c]);
                    w.Write(2); w.Write(0); w.Write(group); w.Write(0); w.Write(-1);
                    w.Write((byte)0);
                }
                w.Write(32);
                w.Write(new byte[256]);
                w.Flush();
                byte[] data = ms.ToArray();
                BitConverter.GetBytes((uint)(data.Length - 4)).CopyTo(data, 0);
                return data;
            }
        }

        /// <summary>A strip of quads from a to b (each about step metres long), width wide, across the horizontal
        /// direction perpendicular to a -> b.</summary>
        public static List<Vec3[]> Strip(Vec3 a, Vec3 b, float width, float step)
        {
            var list = new List<Vec3[]>();
            Vec2 run = (b - a).AsVec2;
            Vec2 side = run.LengthSquared > 1e-4f ? new Vec2(-run.y, run.x).Normalized() * (width * 0.5f) : new Vec2(width * 0.5f, 0f);
            var s = new Vec3(side.x, side.y, 0f);
            int n = Math.Max(1, (int)Math.Ceiling((b - a).Length / Math.Max(0.25f, step)));
            for (int i = 0; i < n; i++)
            {
                Vec3 p0 = Vec3.Lerp(a, b, i / (float)n), p1 = Vec3.Lerp(a, b, (i + 1) / (float)n);
                list.Add(new[] { p0 - s, p1 - s, p1 + s, p0 + s });
            }
            return list;
        }
    }
}
