using System;
using System.IO;
using BinaryWriter = System.IO.BinaryWriter;
using Path = System.IO.Path;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Phase 1: dumps the campaign map's terrain (heights + ground physics material per vertex), node by node,
    /// to Modules/CalradiaWorldEngine/export/. tools/world/build_world.py turns it into streamable cells.
    /// Triggered with F9 while on the campaign map.
    /// </summary>
    internal static class TerrainExporter
    {
        /// <summary>export/, or export_naval/ when the War Sails DLC is loaded: its Main_map is a different, larger map
        /// (tools/world/build_stitched_world.py --naval builds a separate world from it).</summary>
        public static string ExportDirectory => Path.Combine(ModulePaths.Data, NavalLoaded ? "export_naval" : "export");

        public static bool NavalLoaded => (_naval ?? (_naval = System.Array.IndexOf(Utilities.GetModulesNames(), "NavalDLC") >= 0)).Value;   // the module list cannot change while running

        private static bool? _naval;

        public static void ExportCampaignMap()
        {
            Scene scene = FindMapScene();
            if (scene == null)
            {
                Log.Info("export: campaign map scene not found", onScreen: true);
                return;
            }
            ExportScene(scene);
        }

        /// <summary>Loads the campaign map scene ("Main_map") on its own, the way SandBox's MapScene.Load does, and exports it.</summary>
        public static void ExportMainMapWithoutCampaign()
        {
            Scene scene = Scene.CreateNewScene(false, false, DecalAtlasGroup.Worldmap, "CWE_MapExport");
            var initData = new SceneInitializationData(initializeWithDefaults: true)
            {
                UsePhysicsMaterials = false,
                EnableFloraPhysics = false,
                UseTerrainMeshBlending = false,
                CreateOros = false
            };
            try
            {
                scene.Read("Main_map", ref initData);
            }
            catch (Exception e)
            {
                // Campaign-map script components (e.g. CampaignMapSiegePrefabEntityCache) need a running campaign;
                // the terrain itself is what we want.
                Log.Info("export: Main_map script init threw (expected without a campaign): " + e.GetType().Name + " " + e.Message);
            }
            Log.Info($"export: read Main_map, terrain={scene.ContainsTerrain}");
            // Terrain node data streams in on demand (forcing it with ForceLoadResources/Tick crashes a campaign-less
            // map scene), so sample heights through the terrain query instead when nodes aren't resident.
            scene.GetTerrainData(out Vec2i nodeDim, out float nodeSize, out _, out _);
            scene.GetTerrainNodeData(nodeDim.X / 2, nodeDim.Y / 2, out int vertexCount, out _, out _, out _);
            float size = nodeDim.X * nodeSize;
            Log.Info($"export: nodes {nodeDim.X}x{nodeDim.Y} @ {nodeSize}m, centre node vertices={vertexCount}, " +
                     $"probe heights: {scene.GetTerrainHeight(new Vec2(size * 0.25f, size * 0.25f), false):F2} " +
                     $"{scene.GetTerrainHeight(new Vec2(size * 0.5f, size * 0.5f), false):F2} {scene.GetTerrainHeight(new Vec2(size * 0.7f, size * 0.4f), false):F2}");
            ExportBattleSceneIndexMap(scene);
            if (vertexCount > 0)
            {
                ExportScene(scene);
            }
            else
            {
                ExportSampled(scene, nodeDim.X * nodeSize, nodeDim.Y * nodeSize, 0.5f);
            }
        }

        /// <summary>
        /// The campaign map's battle-scene index map: per cell, a byte scene index (matched against map_indices in
        /// sp_battle_scenes.xml) and a byte packing the normalised patch coordinates inside that scene (x low nibble,
        /// y high nibble, each /15). This is vanilla's "which battle scene is at this map position".
        /// </summary>
        public static void ExportBattleSceneIndexMap(Scene mapScene)
        {
            byte[] data = null;
            int w = 0, h = 0;
            TaleWorlds.MountAndBlade.MBMapScene.GetBattleSceneIndexMap(mapScene, ref data, ref w, ref h);
            Directory.CreateDirectory(ExportDirectory);
            File.WriteAllBytes(Path.Combine(ExportDirectory, "battle_index.bin"), data ?? new byte[0]);
            File.WriteAllLines(Path.Combine(ExportDirectory, "battle_index_meta.txt"), new[] { $"width={w}", $"height={h}", "bytes_per_cell=2" });
            Log.Info($"export: battle scene index map {w}x{h}");
        }

        /// <summary>
        /// Fallback when node data isn't resident: samples Scene.GetTerrainHeight on a regular grid and writes it in the
        /// same format as ExportScene, as one square node covering the whole terrain.
        /// </summary>
        public static void ExportSampled(Scene scene, float sizeX, float sizeY, float spacing)
        {
            Directory.CreateDirectory(ExportDirectory);
            float size = Math.Max(sizeX, sizeY);
            int vc = (int)Math.Round(size / spacing) + 1;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            float lo = float.MaxValue, hi = float.MinValue;
            using (var heights = new BinaryWriter(File.Create(Path.Combine(ExportDirectory, "terrain_heights.bin"))))
            using (var ground = new BinaryWriter(File.Create(Path.Combine(ExportDirectory, "terrain_ground.bin"))))
            {
                for (int y = 0; y < vc; y++)
                {
                    for (int x = 0; x < vc; x++)
                    {
                        float h = scene.GetTerrainHeight(new Vec2(x * spacing, y * spacing), false);
                        heights.Write(h);
                        ground.Write((short)0);
                        if (h < lo) lo = h;
                        if (h > hi) hi = h;
                    }
                }
            }
            using (var meta = new StreamWriter(Path.Combine(ExportDirectory, "terrain_meta.txt")))
            {
                meta.WriteLine($"scene={scene.GetName()}");
                meta.WriteLine("node_dim=1,1");
                meta.WriteLine($"node_size={(vc - 1) * spacing}");
                meta.WriteLine("layer_count=0");
                meta.WriteLine("layer_version=0");
                meta.WriteLine($"scene_limits=0,0,{sizeX},{sizeY}");
                meta.WriteLine($"water_level={scene.GetWaterLevel()}");
                meta.WriteLine("sampled=1");
                meta.WriteLine($"node=0,0,{vc},{spacing},{lo},{hi},{vc * vc},{vc * vc}");
            }
            Log.Info($"export: sampled {vc}x{vc} heights at {spacing}m in {sw.Elapsed.TotalSeconds:F1}s, range {lo:F2}..{hi:F2}");
        }

        public static void ExportScene(Scene scene)
        {
            Directory.CreateDirectory(ExportDirectory);
            scene.GetTerrainData(out Vec2i nodeDim, out float nodeSize, out int layerCount, out int layerVersion);
            scene.GetSceneLimits(out Vec3 limitMin, out Vec3 limitMax);
            string metaPath = Path.Combine(ExportDirectory, "terrain_meta.txt");
            using (var meta = new StreamWriter(metaPath))
            using (var heights = new BinaryWriter(File.Create(Path.Combine(ExportDirectory, "terrain_heights.bin"))))
            using (var ground = new BinaryWriter(File.Create(Path.Combine(ExportDirectory, "terrain_ground.bin"))))
            {
                meta.WriteLine($"scene={scene.GetName()}");
                meta.WriteLine($"node_dim={nodeDim.X},{nodeDim.Y}");
                meta.WriteLine($"node_size={nodeSize}");
                meta.WriteLine($"layer_count={layerCount}");
                meta.WriteLine($"layer_version={layerVersion}");
                meta.WriteLine($"scene_limits={limitMin.x},{limitMin.y},{limitMax.x},{limitMax.y}");
                for (int l = 0; l < layerCount; l++)
                {
                    PhysicsMaterial pm = scene.GetTerrainPhysicsMaterialAtLayer(l);
                    meta.WriteLine($"layer{l}={pm.Name}");
                }
                // One line per node: x,y,vertexCountAlongAxis,quadLength,minHeight,maxHeight,count. Data is
                // appended to the .bin files in the same order (float32 heights, int16 ground material).
                for (int y = 0; y < nodeDim.Y; y++)
                {
                    for (int x = 0; x < nodeDim.X; x++)
                    {
                        scene.GetTerrainNodeData(x, y, out int vertexCount, out float quadLength, out float minH, out float maxH);
                        float[] h = scene.GetTerrainHeightData(x, y);
                        short[] g = scene.GetTerrainPhysicsMaterialIndexData(x, y);
                        meta.WriteLine($"node={x},{y},{vertexCount},{quadLength},{minH},{maxH},{h.Length},{g.Length}");
                        foreach (float v in h) heights.Write(v);
                        foreach (short v in g) ground.Write(v);
                    }
                }
            }
            Log.Info($"export: {nodeDim.X}x{nodeDim.Y} nodes of {nodeSize}m from '{scene.GetName()}' -> {ExportDirectory}", onScreen: true);
        }

        /// <summary>Finds the map Scene on Campaign.Current.MapSceneWrapper by reflection (the wrapper type lives in SandBox).</summary>
        private static Scene FindMapScene()
        {
            object wrapper = Campaign.Current?.MapSceneWrapper;
            if (wrapper == null)
            {
                return null;
            }
            for (Type t = wrapper.GetType(); t != null; t = t.BaseType)
            {
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (typeof(Scene).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0)
                    {
                        return p.GetValue(wrapper) as Scene;
                    }
                }
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (typeof(Scene).IsAssignableFrom(f.FieldType))
                    {
                        return f.GetValue(wrapper) as Scene;
                    }
                }
            }
            return null;
        }
    }
}
