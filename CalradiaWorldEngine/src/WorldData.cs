using System;
using System.Collections.Generic;
using System.IO;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The built world from tools/world/build_world.py, when present in the module folder: world_meta.txt,
    /// cells/h_cx_cy.bin heights, and NavMeshPrefabs/cwe_cx_cy.bin navmesh tiles.
    /// </summary>
    internal sealed class WorldData
    {
        public static string Root => ModulePaths.Data;

        public float CellSize { get; private set; }
        public int Res { get; private set; }
        public int CellsX { get; private set; }
        public int CellsY { get; private set; }
        public float Scale { get; private set; }

        public static WorldData TryLoad()
        {
            string metaPath = Path.Combine(Root, "world_meta.txt");
            if (!File.Exists(metaPath))
            {
                return null;
            }
            var kv = new Dictionary<string, string>();
            foreach (string line in File.ReadAllLines(metaPath))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) kv[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
            string[] cells = kv["cells"].Split(',');
            return new WorldData
            {
                CellSize = float.Parse(kv["cell"], System.Globalization.CultureInfo.InvariantCulture),
                Res = int.Parse(kv["res"]),
                CellsX = int.Parse(cells[0]),
                CellsY = int.Parse(cells[1]),
                Scale = float.Parse(kv["scale"], System.Globalization.CultureInfo.InvariantCulture),
            };
        }

        public bool Contains(int cx, int cy) => cx >= 0 && cy >= 0 && cx < CellsX && cy < CellsY;

        /// <summary>Heights relative to the world base, (res+1)^2 row-major, or null outside the world.</summary>
        public float[] ReadHeights(int cx, int cy)
        {
            string path = Path.Combine(Root, "cells", $"h_{cx}_{cy}.bin");
            if (!File.Exists(path))
            {
                return null;
            }
            byte[] raw = File.ReadAllBytes(path);
            var h = new float[raw.Length / 4];
            Buffer.BlockCopy(raw, 0, h, 0, raw.Length);
            return h;
        }

        public static string NavTileName(int cx, int cy) => $"cwe_{cx}_{cy}";
    }
}
