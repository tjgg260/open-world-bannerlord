using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using BinaryWriter = System.IO.BinaryWriter;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Pulls a vanilla scene (battle terrain, town, castle, village) apart so the world builder can stitch it into the
    /// open world: terrain heights, every entity with its prefab and frame, scene bounds, and its navmesh as an NMG
    /// prefab. Output: Modules/CalradiaWorldEngine/harvest/&lt;scene&gt;/.
    /// </summary>
    internal static class SceneHarvester
    {
        public static string HarvestRoot => Path.Combine(WorldData.Root, "harvest");

        private static string MeshNames(GameEntity e)
        {
            var names = new List<string>();
            int n = e.MultiMeshComponentCount;
            for (int i = 0; i < n; i++)
            {
                MetaMesh m = e.GetMetaMesh(i);
                if (m != null)
                {
                    names.Add(m.GetName());
                }
            }
            return string.Join(";", names);
        }

        private static string BodyName(GameEntity e)
        {
            try
            {
                return e.GetBodyShape()?.GetName() ?? "";
            }
            catch
            {
                return "";
            }
        }

        public static string Harvest(string sceneName, float sampleSpacing = 1f)
        {
            string dir = Path.Combine(HarvestRoot, sceneName);
            Directory.CreateDirectory(dir);
            Scene scene = Scene.CreateNewScene(true, false, DecalAtlasGroup.All, "CWE_Harvest_" + sceneName);
            var initData = new SceneInitializationData(initializeWithDefaults: true)
            {
                CreateOros = false,
                EnableFloraPhysics = false,
                UseTerrainMeshBlending = false,
                InitFloraNodes = false,
                LoadNavMesh = true
            };
            string readError = "";
            try
            {
                scene.Read(sceneName, ref initData);
            }
            catch (Exception e)
            {
                readError = e.GetType().Name + ": " + e.Message;
            }

            var inv = CultureInfo.InvariantCulture;
            // modules: what was loaded while harvesting. The builder only trusts prefabs seen in a War Sails harvest
            // (modules include NavalDLC) when it builds with the DLC (bake_entities.known_prefabs).
            var summary = new List<string> { $"scene={sceneName}", $"read_error={readError}",
                "modules=" + string.Join(",", TaleWorlds.Engine.Utilities.GetModulesNames()) };
            scene.GetSceneLimits(out Vec3 limMin, out Vec3 limMax);
            scene.GetBoundingBox(out Vec3 bbMin, out Vec3 bbMax);
            summary.Add(string.Format(inv, "scene_limits={0},{1},{2},{3}", limMin.x, limMin.y, limMax.x, limMax.y));
            summary.Add(string.Format(inv, "bounding_box={0},{1},{2},{3},{4},{5}", bbMin.x, bbMin.y, bbMin.z, bbMax.x, bbMax.y, bbMax.z));
            summary.Add($"has_terrain={scene.ContainsTerrain}");
            summary.Add($"water_level={scene.GetWaterLevel().ToString(inv)}");
            summary.Add($"soft_boundary_vertices={scene.GetSoftBoundaryVertexCount()} hard_boundary_vertices={scene.GetHardBoundaryVertexCount()}");

            // Terrain: sample heights over the terrain extent (node data is streamed, so query instead of reading nodes).
            if (scene.ContainsTerrain)
            {
                scene.GetTerrainData(out Vec2i nodeDim, out float nodeSize, out int layers, out _);
                float sx = nodeDim.X * nodeSize, sy = nodeDim.Y * nodeSize;
                int nx = (int)(sx / sampleSpacing) + 1, ny = (int)(sy / sampleSpacing) + 1;
                float lo = float.MaxValue, hi = float.MinValue;
                using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "heights.bin"))))
                {
                    for (int y = 0; y < ny; y++)
                    {
                        for (int x = 0; x < nx; x++)
                        {
                            float h = scene.GetTerrainHeight(new Vec2(x * sampleSpacing, y * sampleSpacing), false);
                            w.Write(h);
                            lo = Math.Min(lo, h);
                            hi = Math.Max(hi, h);
                        }
                    }
                }
                summary.Add(string.Format(inv, "terrain_nodes={0}x{1} node_size={2} layers={3} extent={4}x{5}", nodeDim.X, nodeDim.Y, nodeSize, layers, sx, sy));
                summary.Add(string.Format(inv, "heights={0}x{1} spacing={2} range={3}..{4}", nx, ny, sampleSpacing, lo, hi));
            }

            // Entities: prefab, name, global frame, tags.
            var entities = new List<GameEntity>();
            scene.GetEntities(ref entities);
            int withPrefab = 0;
            var prefabCounts = new Dictionary<string, int>();
            using (var w = new StreamWriter(Path.Combine(dir, "entities.tsv")))
            {
                w.WriteLine("prefab\tname\tox\toy\toz\tsx\tsy\tsz\tfx\tfy\tfz\tux\tuy\tuz\ttags\tparent_is_root\tmeshes\tbody");
                foreach (GameEntity e in entities)
                {
                    string prefab = e.GetPrefabName() ?? "";
                    if (prefab.Length > 0)
                    {
                        withPrefab++;
                        prefabCounts.TryGetValue(prefab, out int c);
                        prefabCounts[prefab] = c + 1;
                    }
                    MatrixFrame f = e.GetGlobalFrame();
                    Mat3 r = f.rotation;
                    w.WriteLine(string.Join("\t", prefab, e.Name ?? "",
                        f.origin.x.ToString(inv), f.origin.y.ToString(inv), f.origin.z.ToString(inv),
                        r.s.x.ToString(inv), r.s.y.ToString(inv), r.s.z.ToString(inv),
                        r.f.x.ToString(inv), r.f.y.ToString(inv), r.f.z.ToString(inv),
                        r.u.x.ToString(inv), r.u.y.ToString(inv), r.u.z.ToString(inv),
                        string.Join(" ", e.Tags), e.Parent == null ? "1" : "0", MeshNames(e), BodyName(e)));
                }
            }
            summary.Add($"entities={entities.Count} with_prefab={withPrefab} distinct_prefabs={prefabCounts.Count} root_entities={scene.RootEntityCount}");

            // Navmesh: count, then let the engine write it out as a prefab.
            int faces = scene.GetNavMeshFaceCount();
            summary.Add($"navmesh_faces={faces}");
            if (faces > 0)
            {
                try
                {
                    scene.SaveNavMeshPrefabWithFrame("cwe_h_" + sceneName, MatrixFrame.Identity);
                    summary.Add("navmesh_saved=cwe_h_" + sceneName);
                }
                catch (Exception e)
                {
                    summary.Add("navmesh_save_error=" + e.Message);
                }
            }
            File.WriteAllLines(Path.Combine(dir, "summary.txt"), summary);
            scene.ClearAll();
            Log.Info($"harvest {sceneName}: " + string.Join(" | ", summary));
            return string.Join(" | ", summary);
        }
    }
}
