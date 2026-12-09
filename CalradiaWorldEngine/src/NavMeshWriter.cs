using System;
using System.Collections.Generic;
using System.IO;
using BinaryWriter = System.IO.BinaryWriter;
using Path = System.IO.Path;
using TaleWorlds.Library;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Writes Bannerlord NMG9 navmesh prefab files. Mirrors tools/navmesh/nmg.py + gen_tile.py, whose layout
    /// round-trips byte-exact on all 54 NMG9 files shipped with the game.
    /// </summary>
    internal static class NavMeshWriter
    {
        public static string PrefabDirectory => Path.Combine(ModulePaths.Data, "NavMeshPrefabs");

        /// <summary>Grid of (res+1)^2 local vertices, row-major (y rows). Steep quads are left out.</summary>
        public static byte[] FromGrid(Vec3[] local, int res, int faceGroupId, float maxSlopeDeg = 40f)
        {
            int n = res + 1;
            float quad = local[1].x - local[0].x;
            float maxRise = (float)Math.Tan(maxSlopeDeg * Math.PI / 180.0) * quad * 1.42f;

            var vertexMap = new Dictionary<int, int>();
            var vertices = new List<Vec3>();
            var edgeMap = new Dictionary<long, int>();
            var edges = new List<(int a, int b)>();
            var faces = new List<int[]>();

            int Vid(int i, int j)
            {
                int k = j * n + i;
                if (!vertexMap.TryGetValue(k, out int id))
                {
                    id = vertices.Count;
                    vertexMap[k] = id;
                    vertices.Add(local[k]);
                }
                return id;
            }

            int Eid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!edgeMap.TryGetValue(key, out int id))
                {
                    id = edges.Count;
                    edgeMap[key] = id;
                    edges.Add((a, b));
                }
                return id;
            }

            for (int j = 0; j < res; j++)
            {
                for (int i = 0; i < res; i++)
                {
                    float h0 = local[j * n + i].z, h1 = local[j * n + i + 1].z, h2 = local[(j + 1) * n + i + 1].z, h3 = local[(j + 1) * n + i].z;
                    float hi = Math.Max(Math.Max(h0, h1), Math.Max(h2, h3)), lo = Math.Min(Math.Min(h0, h1), Math.Min(h2, h3));
                    if (hi - lo > maxRise)
                    {
                        continue;
                    }
                    // CCW seen from +Z, as in every shipped NMG9 face.
                    int[] v = { Vid(i, j), Vid(i + 1, j), Vid(i + 1, j + 1), Vid(i, j + 1) };
                    faces.Add(new[] { v[0], v[1], v[2], v[3], Eid(v[0], v[1]), Eid(v[1], v[2]), Eid(v[2], v[3]), Eid(v[3], v[0]) });
                }
            }

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(0u); // payload size, patched below
                w.Write(new[] { (byte)'N', (byte)'M', (byte)'G', (byte)'9' });
                w.Write(vertices.Count);
                foreach (Vec3 v in vertices)
                {
                    w.Write(v.x); w.Write(v.y); w.Write(v.z);
                }
                w.Write(edges.Count);
                foreach ((int a, int b) in edges)
                {
                    w.Write(-1); w.Write(a); w.Write(b); w.Write(-1); w.Write(-1); w.Write(0);
                }
                w.Write(faces.Count);
                foreach (int[] f in faces)
                {
                    w.Write(4);
                    for (int c = 0; c < 8; c++)
                    {
                        w.Write(f[c]);
                    }
                    w.Write(2); w.Write(0); w.Write(faceGroupId); w.Write(0); w.Write(-1);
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
    }
}
