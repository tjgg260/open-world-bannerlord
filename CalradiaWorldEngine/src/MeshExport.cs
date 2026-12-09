using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "meshdump &lt;meta mesh&gt; ...": the vertices of meta meshes the world bake drops but settlement props stand on (a
    /// settlement scene's outer mesh used as a crag, e.g. battania_castle_b's outer_mesh_a), for
    /// settlements.apply_supports. Each mesh of the meta mesh (its own local frame applied) is copied into an editable
    /// mesh (ManagedMeshEditOperations.AddMesh); AddVertex then returns the next free index, i.e. how many vertices
    /// the copy holds, so the positions are read without guessing the count. Written to
    /// support_meshes/&lt;meta mesh&gt;.tsv (x y z per line, the meta mesh's frame); tools/world turns it into .npz.
    /// </summary>
    internal static class MeshExport
    {
        /// <summary>"meshdump materials": every native material in use, from every meta mesh the engine knows
        /// (MetaMesh.GetAllMultiMeshes): native_materials.tsv in the module folder (not support_meshes: the world builder reads every tsv there as vertices) -- material, meshes using it, shader, diffuse
        /// texture, an example meta mesh. The list for new assets' material names (tools/design/NEW_ASSETS_PIPELINE.md).</summary>
        public static string Materials()
        {
            var all = new List<MetaMesh>();
            MetaMesh.GetAllMultiMeshes(ref all);
            var rows = new Dictionary<string, (int n, string shader, string diffuse, string example)>();
            foreach (MetaMesh mm in all)
            {
                if (mm == null) continue;
                for (int i = 0; i < mm.MeshCount; i++)
                {
                    try
                    {
                        Material m = mm.GetMeshAtIndex(i)?.GetMaterial();
                        if (m == null) continue;
                        string name = m.Name;
                        if (rows.TryGetValue(name, out var r)) { rows[name] = (r.n + 1, r.shader, r.diffuse, r.example); continue; }
                        rows[name] = (1, m.GetShader()?.Name ?? "", m.GetTexture(Material.MBTextureType.DiffuseMap)?.Name ?? "", mm.GetName());
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            string dir = ModulePaths.Own;
            var sb = new StringBuilder("material\tmeshes\tshader\tdiffuse\texample_meta_mesh\n");
            foreach (var kv in rows) sb.Append($"{kv.Key}\t{kv.Value.n}\t{kv.Value.shader}\t{kv.Value.diffuse}\t{kv.Value.example}\n");
            File.WriteAllText(Path.Combine(dir, "native_materials.tsv"), sb.ToString());
            return $"materials: {rows.Count} materials in {all.Count} meta meshes -> native_materials.tsv{Environment.NewLine}";
        }

        /// <summary>"meshdump physics &lt;shape&gt; ...": the collision triangles of physics shapes (the prefabs' &lt;physics shape="bo_..."&gt;),
        /// for the interiors-in-buildings study: is a building's passage door open in its collision, and where are its walls.
        /// support_physics/&lt;shape&gt;.tsv, one triangle a line (ax ay az bx by bz cx cy cz, the shape's frame), then its spheres and
        /// capsules as "#" lines. Not support_meshes: the world builder reads every tsv there as vertices.</summary>
        public static string Physics(IEnumerable<string> names)
        {
            string dir = Path.Combine(ModulePaths.Own, "support_physics");
            Directory.CreateDirectory(dir);
            var report = new StringBuilder();
            var t = new Vec3[3];
            // The first try (S1's run 2, 2026-11-04) crashed in the engine on the first shape read at the menu (0x4A1601, a null
            // member at +0x40 of the rglPhysics_shape): a shape not yet loaded. Preloaded first, as FloraBodies does, and each name
            // logged before it is read, so a crash names its shape.
            var list = new List<string>(names);
            foreach (string name in list) PhysicsShape.AddPreloadQueueWithName(name, new Vec3(1f, 1f, 1f));
            PhysicsShape.ProcessPreloadQueue();
            foreach (string name in list)
            {
                try
                {
                    Log.Info($"meshdump physics: {name}");
                    PhysicsShape shape = PhysicsShape.GetFromResource(name, true);
                    if (shape == null)
                    {
                        report.AppendLine($"{name}: no such physics shape");
                        continue;
                    }
                    var sb = new StringBuilder();
                    int meshes = shape.TriangleMeshCount(), total = 0;
                    for (int m = 0; m < meshes; m++)
                    {
                        int n = shape.TriangleCountInTriangleMesh(m);
                        for (int k = 0; k < n; k++)
                        {
                            shape.GetTriangle(t, m, k);
                            for (int c = 0; c < 3; c++)
                                sb.Append(t[c].x.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                                  .Append(t[c].y.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                                  .Append(t[c].z.ToString("F3", CultureInfo.InvariantCulture)).Append(c < 2 ? '\t' : '\n');
                        }
                        total += n;
                    }
                    sb.Append($"# spheres {shape.SphereCount()} capsules {shape.CapsuleCount()}\n");
                    File.WriteAllText(Path.Combine(dir, name + ".tsv"), sb.ToString());
                    report.AppendLine($"{name}: {meshes} triangle meshes, {total} triangles, {shape.SphereCount()} spheres, {shape.CapsuleCount()} capsules");
                }
                catch (Exception e)
                {
                    report.AppendLine($"{name}: failed {e.GetType().Name}: {e.Message}");
                }
            }
            return report.ToString();
        }

        public static string Run(IEnumerable<string> names)
        {
            string dir = Path.Combine(ModulePaths.Own, "support_meshes");
            Directory.CreateDirectory(dir);
            var report = new StringBuilder();
            foreach (string name in names)
            {
                try
                {
                    MetaMesh mm = MetaMesh.GetCopy(name, false, true);
                    if (mm == null)
                    {
                        report.AppendLine($"{name}: no such meta mesh");
                        continue;
                    }
                    var sb = new StringBuilder();
                    int total = 0, meshes = mm.MeshCount;
                    var counts = new List<string>();
                    for (int i = 0; i < meshes; i++)
                    {
                        Mesh src = mm.GetMeshAtIndex(i);
                        if (src == null) continue;
                        // Highest-detail meshes only: the LOD mask's lowest bit is LOD 0.
                        int lods = mm.GetLodMaskForMeshAtIndex(i);
                        if (lods != 0 && (lods & 1) == 0) continue;
                        Mesh copy = Mesh.CreateMesh(true);
                        ManagedMeshEditOperations op = ManagedMeshEditOperations.Create(copy);
                        op.AddMesh(src, src.GetLocalFrame());
                        int n = op.AddVertex(Vec3.Zero);   // the next index = vertices copied
                        counts.Add($"{src.Name}:{n}v/{src.GetFaceCount()}f lods 0x{lods:X}");
                        for (int k = 0; k < n; k++)
                        {
                            Vec3 p = op.GetPositionOfVertex(k);
                            sb.Append(p.x.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                              .Append(p.y.ToString("F3", CultureInfo.InvariantCulture)).Append('\t')
                              .Append(p.z.ToString("F3", CultureInfo.InvariantCulture)).Append('\n');
                        }
                        total += n;
                    }
                    BoundingBox bb = mm.GetBoundingBox();
                    File.WriteAllText(Path.Combine(dir, name + ".tsv"), sb.ToString());
                    report.AppendLine($"{name}: {meshes} meshes, {total} vertices written ({string.Join(", ", counts)}); " +
                                      $"bounds ({bb.min.x:F0},{bb.min.y:F0},{bb.min.z:F0})..({bb.max.x:F0},{bb.max.y:F0},{bb.max.z:F0})");
                }
                catch (Exception e)
                {
                    report.AppendLine($"{name}: failed {e.GetType().Name}: {e.Message}");
                }
            }
            return report.ToString();
        }
    }
}
