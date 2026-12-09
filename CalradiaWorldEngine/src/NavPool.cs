using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Recycled navmesh tiles. Every imported navmesh face stays in the scene forever, and the engine's connection search
    /// scans all of them, so importing a tile per streamed cell makes each load slower the further you travel. Instead a
    /// fixed set of full-grid tiles ("cwe_pool_tile", interior group + connected ring) is reused: a tile is moved to its
    /// new cell, its vertices get the cell's heights, and quads that are water or too steep are switched off.
    /// Verified in-game: moving an attached tile + UpdateAttachedNavigationMeshFaces keeps the face count flat.
    /// </summary>
    internal sealed class NavPool
    {
        public const string PoolTilePrefab = "cwe_pool_tile";

        internal sealed class Tile
        {
            public GameEntity Entity;
            public int Group, RingGroup;
            public PathFaceRecord[] QuadFaces;   // [j * res + i]
            public int[] VertexIndex;            // [j * (res + 1) + i] -> attached vertex index
            public bool Consistent;
        }

        private readonly Mission _mission;
        private readonly int _res;
        private readonly float _quad;
        private readonly Stack<Tile> _free = new Stack<Tile>();
        public int Created { get; private set; }
        public int Reused { get; private set; }
        public double LastAcquireMs { get; private set; }
        private int _heightChecks;

        private static object _iGameEntity;
        private static MethodInfo _setPositions, _getVertexIndices;

        public NavPool(Mission mission, int res, float cellSize)
        {
            _mission = mission;
            _res = res;
            _quad = cellSize / res;
            if (_iGameEntity == null)
            {
                Assembly engine = typeof(GameEntity).Assembly;
                Type eai = engine.GetType("TaleWorlds.Engine.EngineApplicationInterface");
                Type iface = engine.GetType("TaleWorlds.Engine.IGameEntity");
                _iGameEntity = eai.GetField("IGameEntity", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetValue(null);
                _setPositions = iface.GetMethod("SetPositionsForAttachedNavmeshVertices");
                _getVertexIndices = iface.GetMethod("GetAttachedNavmeshFaceVertexIndices");
            }
        }

        /// <summary>A tile placed at <paramref name="frame"/> with local vertex heights and per-quad walkability.</summary>
        public Tile Acquire(MatrixFrame frame, Vec3[] localGrid, bool[] walkableQuads)
        {
            var sw = Stopwatch.StartNew();
            Tile tile;
            if (_free.Count > 0)
            {
                tile = _free.Pop();
                tile.Entity.SetFrame(ref frame);
                Reused++;
            }
            else
            {
                tile = Create(frame);
                Created++;
            }
            if (tile.Consistent)
            {
                SetHeights(tile, localGrid);
            }
            tile.Entity.UpdateAttachedNavigationMeshFaces();
            Scene scene = _mission.Scene;
            int n = tile.QuadFaces.Length;
            for (int k = 0; k < n; k++)
            {
                bool walk = walkableQuads == null || walkableQuads[k];
                scene.SetAbilityOfFaceWithIndex(tile.QuadFaces[k].FaceIndex, walk, k == n - 1);
            }
            LastAcquireMs = sw.Elapsed.TotalMilliseconds;
            if (_heightChecks++ < 4 && tile.Consistent)
            {
                // Which coordinate space do vertex positions use? Compare the engine's z for quad (0,0) corner 0.
                float engineZ = scene.GetNavMeshFaceFirstVertexZ(tile.QuadFaces[0].FaceIndex);
                Log.Info($"navpool: acquire #{_heightChecks} ({(Reused > 0 ? "reused" : "new")}) {LastAcquireMs:F1}ms; " +
                         $"quad0 z engine={engineZ:F2} expected world={frame.origin.z + localGrid[0].z:F2} local={localGrid[0].z:F2}");
            }
            return tile;
        }

        public void Release(Tile tile)
        {
            _mission.Scene.SetAbilityOfFacesWithId(tile.Group, false);
            _mission.Scene.SetAbilityOfFacesWithId(tile.RingGroup, false);
            _free.Push(tile);
        }

        private Tile Create(MatrixFrame frame)
        {
            Scene scene = _mission.Scene;
            int idStart = _mission.GetNextDynamicNavMeshIdStart();
            scene.ImportNavigationMeshPrefab(PoolTilePrefab, idStart);
            GameEntity e = GameEntity.CreateEmpty(scene, false);
            e.SetFrame(ref frame);
            e.AttachNavigationMeshFaces(idStart + 1, isConnected: false);
            e.AttachNavigationMeshFaces(idStart + 2, isConnected: true);
            var tile = new Tile { Entity = e, Group = idStart + 1, RingGroup = idStart + 2 };
            MapFaces(tile, frame);
            return tile;
        }

        /// <summary>
        /// Works out which attached face is which quad (from face centres) and which attached vertex is which grid point
        /// (from the face's corner order, CCW from (i,j) as written by gen_tile), then checks shared corners agree.
        /// </summary>
        private void MapFaces(Tile tile, MatrixFrame frame)
        {
            Scene scene = _mission.Scene;
            int count = tile.Entity.GetAttachedNavmeshFaceCount();
            var records = new PathFaceRecord[count];
            tile.Entity.GetAttachedNavmeshFaceRecords(records);
            tile.QuadFaces = new PathFaceRecord[_res * _res];
            tile.VertexIndex = new int[(_res + 1) * (_res + 1)];
            for (int i = 0; i < tile.VertexIndex.Length; i++) tile.VertexIndex[i] = -1;
            bool consistent = count == _res * _res;
            var corners = new int[4];
            foreach (PathFaceRecord r in records)
            {
                Vec3 c = Vec3.Zero;
                scene.GetNavMeshCenterPosition(r.FaceIndex, ref c);
                int qi = (int)Math.Floor((c.x - frame.origin.x) / _quad), qj = (int)Math.Floor((c.y - frame.origin.y) / _quad);
                if (qi < 0 || qj < 0 || qi >= _res || qj >= _res)
                {
                    consistent = false;
                    continue;
                }
                tile.QuadFaces[qj * _res + qi] = r;
                _getVertexIndices.Invoke(_iGameEntity, new object[] { tile.Entity.Pointer, r, corners });
                int[] grid = { qj * (_res + 1) + qi, qj * (_res + 1) + qi + 1, (qj + 1) * (_res + 1) + qi + 1, (qj + 1) * (_res + 1) + qi };
                for (int k = 0; k < 4; k++)
                {
                    int prev = tile.VertexIndex[grid[k]];
                    if (prev >= 0 && prev != corners[k]) consistent = false;
                    tile.VertexIndex[grid[k]] = corners[k];
                }
            }
            tile.Consistent = consistent;
            Log.Info($"navpool: new tile groups {tile.Group}/{tile.RingGroup}, {count} faces, corner mapping consistent={consistent}");
        }

        private void SetHeights(Tile tile, Vec3[] localGrid)
        {
            int n = tile.VertexIndex.Length;
            var idx = new int[n];
            var pos = new Vec3[n];
            for (int k = 0; k < n; k++)
            {
                idx[k] = tile.VertexIndex[k];
                pos[k] = localGrid[k];
            }
            _setPositions.Invoke(_iGameEntity, new object[] { tile.Entity.Pointer, idx, n, pos });
        }
    }
}
