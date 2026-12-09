using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// Dresses the roads (native_roads_&lt;scene&gt;.tsv, polylines laid into the terrain by tools/world/roads.py) with
    /// vanilla dirt-floor meshes every few metres, tilted to the ground, streamed in 256 m cells around the player.
    /// </summary>
    public class RoadStreamer : MissionBehavior
    {
        private const float Spacing = 3f;
        private const float CellSize = 256f;
        private const float LoadRadius = 600f;
        private const float UnloadRadius = 900f;
        private const int PerFrame = 150;
        private static readonly string[] Meshes = { "floor_dirt_d", "floor_dirt_a" };

        private sealed class Cell
        {
            public Vec2 Centre;
            public List<(Vec2 At, Vec2 Dir)> Points = new List<(Vec2, Vec2)>();
            public List<GameEntity> Live;
            public int Next;
        }

        private Dictionary<(int, int), Cell> _cells;
        private float _check;
        private readonly Random _rng = new Random(11);

        /// <summary>Tests (frame-time A/B): false removes every live patch and stops streaming until set again.</summary>
        public static bool Enabled = BattleSettings.RoadPatches;
        private bool _cleared;

        /// <summary>Dirt patches in the world now.</summary>
        public int Live => _cells == null ? 0 : System.Linq.Enumerable.Sum(_cells.Values, c => c.Live?.Count ?? 0);

        public int Spawned { get; private set; }
        public int Failed { get; private set; }
        public int CellCount => _cells?.Count ?? 0;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (_failed || FrameBudgetAb.Frozen) return;
            long perfStart = Perf.Start();
            try { MissionTickBody(dt); }
            catch (Exception e)
            {
                _failed = true;   // optional: off for the session (WorldHealth's failure policy)
                Gameplay.World.WorldHealth.Fail(nameof(RoadStreamer), e);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private bool _failed;

        private void MissionTickBody(float dt)
        {
            // Off (road_patches=0, the default): nothing loaded and nothing walked. Loading the 627k patch points anyway
            // was ~115-185 ms of the world's first frame, and walking the 3,815 cells to find none live 0.2 ms a frame.
            if (!Enabled)
            {
                if (_cells != null && !_cleared)
                {
                    foreach (Cell c in _cells.Values)
                    {
                        if (c.Live == null) continue;
                        foreach (GameEntity e in c.Live) { Gameplay.World.StreamFade.Forget(e); e.Remove(0); }
                        c.Live = null;
                    }
                    _cleared = true;
                }
                return;
            }
            _cleared = false;
            if (_cells == null)
            {
                Load();
            }
            Agent player = Mission.MainAgent;
            if (_cells.Count == 0 || player == null)
            {
                return;
            }
            Vec2 me = Gameplay.World.FrameGovernor.Anchor.IsValid ? Gameplay.World.FrameGovernor.Anchor : player.Position.AsVec2;   // the one anchor
            if ((_check -= dt) <= 0f)
            {
                _check = 0.5f;
                foreach (Cell c in _cells.Values)
                {
                    float d = (c.Centre - me).Length;
                    if (c.Live == null && d < LoadRadius)
                    {
                        c.Live = new List<GameEntity>(c.Points.Count);
                        c.Next = 0;
                    }
                    else if (c.Live != null && d > UnloadRadius)
                    {
                        foreach (GameEntity e in c.Live) { Gameplay.World.StreamFade.Forget(e); e.Remove(0); }
                        c.Live = null;
                    }
                }
            }
            int budget = PerFrame;
            // At most PerFrame patches, and within the frame governor's road grant (checked every 16 patches).
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double grant = Gameplay.World.FrameGovernor.On ? Gameplay.World.FrameGovernor.Grant(Gameplay.World.FrameGovernor.Slice.Roads) : double.MaxValue;
            foreach (Cell c in _cells.Values)
            {
                if (c.Live == null || c.Next >= c.Points.Count) continue;
                Gameplay.World.FrameGovernor.Want(Gameplay.World.FrameGovernor.Slice.Roads, 1.0);
                if ((budget & 15) == 0 && clock.Elapsed.TotalMilliseconds >= grant) break;
                for (; c.Next < c.Points.Count && budget > 0 && ((budget & 15) != 0 || clock.Elapsed.TotalMilliseconds < grant); c.Next++, budget--)
                {
                    GameEntity e = Lay(c.Points[c.Next]);
                    if (e != null)
                    {
                        if (Gameplay.World.StreamFade.Roads) Gameplay.World.StreamFade.In(e);
                        c.Live.Add(e);
                        Spawned++;
                    }
                    else
                    {
                        Failed++;
                    }
                }
                if (budget == 0) break;
            }
            Gameplay.World.FrameGovernor.Spent(Gameplay.World.FrameGovernor.Slice.Roads, clock.Elapsed.TotalMilliseconds);
        }

        private GameEntity Lay((Vec2 At, Vec2 Dir) p)
        {
            Scene scene = Mission.Scene;
            float h = scene.GetTerrainHeight(p.At, true);
            // Ground normal from the terrain around the point; the patch is turned along the road with some jitter.
            float hx = scene.GetTerrainHeight(p.At + new Vec2(1f, 0f), true) - scene.GetTerrainHeight(p.At - new Vec2(1f, 0f), true);
            float hy = scene.GetTerrainHeight(p.At + new Vec2(0f, 1f), true) - scene.GetTerrainHeight(p.At - new Vec2(0f, 1f), true);
            Vec3 up = new Vec3(-hx / 2f, -hy / 2f, 1f).NormalizedCopy();
            float jitter = ((float)_rng.NextDouble() - 0.5f) * 0.6f;
            Vec2 d = p.Dir.TransformToParentUnitF(new Vec2(MathF.Cos(jitter), MathF.Sin(jitter)));
            Vec3 f = new Vec3(d.x, d.y, 0f);
            Vec3 s = Vec3.CrossProduct(f, up).NormalizedCopy();
            f = Vec3.CrossProduct(up, s).NormalizedCopy();
            float scale = 2.0f + (float)_rng.NextDouble() * 0.6f;
            var frame = new MatrixFrame(new Mat3(s * scale, f * scale, up), new Vec3(p.At.x, p.At.y, h + 0.03f));
            return NativeSettlementLoader.CreateMeshEntity(scene, Meshes[_rng.Next(Meshes.Length)], null, frame);
        }

        private void Load()
        {
            _cells = new Dictionary<(int, int), Cell>();
            string path = Path.Combine(WorldData.Root, $"native_roads_{Mission.SceneName}.tsv");
            if (!File.Exists(path))
            {
                return;
            }
            var inv = CultureInfo.InvariantCulture;
            int points = 0;
            foreach (string line in File.ReadAllLines(path))
            {
                var pts = new List<Vec2>();
                foreach (string xy in line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] c = xy.Split(',');
                    pts.Add(new Vec2(float.Parse(c[0], inv), float.Parse(c[1], inv)));
                }
                // Resample the polyline every Spacing metres.
                float carry = 0f;
                for (int i = 1; i < pts.Count; i++)
                {
                    Vec2 a = pts[i - 1], b = pts[i];
                    float len = (b - a).Length;
                    if (len < 1e-3f) continue;
                    Vec2 dir = (b - a) / len;
                    for (float t = carry; t < len; t += Spacing)
                    {
                        Vec2 at = a + dir * t;
                        var key = ((int)Math.Floor(at.x / CellSize), (int)Math.Floor(at.y / CellSize));
                        if (!_cells.TryGetValue(key, out Cell cell))
                        {
                            _cells[key] = cell = new Cell { Centre = new Vec2((key.Item1 + 0.5f) * CellSize, (key.Item2 + 0.5f) * CellSize) };
                        }
                        // Two staggered patches across the road's width.
                        Vec2 side = new Vec2(-dir.y, dir.x) * 1.4f;
                        cell.Points.Add((at + side, dir));
                        cell.Points.Add((at - side + dir * (Spacing / 2f), dir));
                        points += 2;
                    }
                    carry = (carry - len) % Spacing;
                    if (carry < 0f) carry += Spacing;
                }
            }
            Log.Info($"roads: {points} dirt patches along the roads in {_cells.Count} cells, streamed within {LoadRadius:F0} m");
        }
    }
}
