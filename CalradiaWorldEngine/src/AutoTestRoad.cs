using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using Path = System.IO.Path;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// "roadview &lt;scene&gt; &lt;road index&gt;": stands on a road (native_roads_&lt;scene&gt;.tsv, one polyline per line)
    /// at 35% and 70% of its length, looking along it, and takes a screenshot at each; logs whether the spot is on
    /// navmesh and how far the ground is from the road's line.
    /// </summary>
    public class AutoTestRoad : MissionBehavior
    {
        private readonly List<string> _results = new List<string>();
        private float _t, _next = 14f;
        private int _phase;
        private List<Vec2> _road;
        private bool _endCheckDisabled, _deployFinishRequested;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!_endCheckDisabled && Mission.GetMissionBehavior<BattleEndLogic>() is BattleEndLogic end)
            {
                end.ChangeCanCheckForEndCondition(false);
                _endCheckDisabled = true;
            }
            if (!Mission.IsDeploymentFinished && _t > 8f && !_deployFinishRequested)
            {
                _deployFinishRequested = true;
                Mission.GetMissionBehavior<DeploymentHandler>()?.FinishDeployment();
            }
            Agent player = Mission.MainAgent;
            if (_phase == 999 || player == null || _t < _next)
            {
                return;
            }
            if (_phase == 0 && AutoTest.Mode == "terraincheck")
            {
                // Every terrain node as the engine sees it: vertex count, quad length, min/max height, and its own
                // height data's range (to compare with what build_native_scene wrote).
                _phase = 999;
                try
                {
                Vec2i dim = Vec2i.Zero; float nodeSize = 0f; int layers = 0, ver = 0;
                Mission.Scene.GetTerrainData(out dim, out nodeSize, out layers, out ver);
                var lines = new List<string> { $"nodes {dim.X}x{dim.Y} size {nodeSize} layers {layers}" };
                for (int y = 0; y < dim.Y; y++)
                {
                    for (int x = 0; x < dim.X; x++)
                    {
                        Mission.Scene.GetTerrainNodeData(x, y, out int verts, out float quad, out float mn, out float mx);
                        // (GetTerrainHeightData hangs the engine for nodes that are not resident; sample heights instead.)
                        float hmin = float.MaxValue, hmax = float.MinValue;
                        for (int k = 0; k <= 8; k++)
                        {
                            for (int m = 0; m <= 8; m++)
                            {
                                float hh = Mission.Scene.GetTerrainHeight(new Vec2((x + k / 8f) * nodeSize, (y + m / 8f) * nodeSize), false);
                                hmin = Math.Min(hmin, hh); hmax = Math.Max(hmax, hh);
                            }
                        }
                        lines.Add($"{x}	{y}	{verts}	{quad:F3}	{mn:F2}	{mx:F2}	{hmin:F2}	{hmax:F2}	81");
                    }
                }
                File.WriteAllLines(Path.Combine(WorldData.Root, $"terraincheck_{Mission.SceneName}.tsv"), lines);
                Record($"terrain check: {dim.X * dim.Y} nodes written");
                }
                catch (Exception ex)
                {
                    Record($"terrain check failed: {ex.GetType().Name}: {ex.Message}");
                }
                Record("AUTOTEST DONE");
                Utilities.QuitGame();
                return;
            }
            if (_phase == 0)
            {
                Mission.Boundaries.Clear();
                foreach (Agent a in Mission.Agents.ToList())
                {
                    if (a != player && a != player.MountAgent && a.IsActive()) a.FadeOut(true, true);
                }
                int k = AutoTest.Arguments.Length > 1 && int.TryParse(AutoTest.Arguments[1], out int n) ? n : 0;
                string[] lines = File.ReadAllLines(Path.Combine(WorldData.Root, $"native_roads_{Mission.SceneName}.tsv"));
                var inv = CultureInfo.InvariantCulture;
                _road = lines[Math.Min(k, lines.Length - 1)].Split(' ').Select(p => p.Split(','))
                    .Select(p => new Vec2(float.Parse(p[0], inv), float.Parse(p[1], inv))).ToList();
                Record($"road {k} of {lines.Length}: {_road.Count} points");
                _phase = 1;
            }
            if (_phase == 1 || _phase == 3)
            {
                float f = _phase == 1 ? 0.35f : 0.7f;
                int i = Math.Max(1, (int)(f * (_road.Count - 1)));
                Vec2 at = _road[i], ahead = (_road[Math.Min(_road.Count - 1, i + 3)] - _road[i - 1]).Normalized();
                bool aerial = AutoTest.Arguments.Length > 2 && AutoTest.Arguments[2] == "aerial";
                // Aerial: dropped from 45 m, looking almost straight down; the shot is taken half a second into the fall.
                player.TeleportToPosition(new Vec3(at.x - ahead.x * (aerial ? 15f : 4f), at.y - ahead.y * (aerial ? 15f : 4f),
                                                   Mission.Scene.GetTerrainHeight(at, true) + (aerial ? 45f : 0.5f)));
                player.LookDirection = new Vec3(ahead.x * (aerial ? 0.35f : 1f), ahead.y * (aerial ? 0.35f : 1f), aerial ? -1f : -0.12f).NormalizedCopy();
                Vec3 p = new Vec3(at.x, at.y, Mission.Scene.GetTerrainHeight(at, true) + 0.4f);
                RoadStreamer rs = Mission.GetMissionBehavior<RoadStreamer>();
                Record($"at {f * 100:F0}% ({at.x:F0},{at.y:F0}) ground {p.z - 0.4f:F1} on navmesh {Mission.Scene.GetNavigationMeshForPosition(p) != UIntPtr.Zero}; " +
                       $"road patches spawned so far {rs?.Spawned}, failed {rs?.Failed}; floor_dirt_d mesh {(MetaMesh.GetCopy("floor_dirt_d", false, true) != null ? "found" : "MISSING")}");
                _phase++;
                _next = _t + (AutoTest.Arguments.Length > 2 && AutoTest.Arguments[2] == "aerial" ? 0.5f : 3f);
                return;
            }
            if (_phase == 2 || _phase == 4)
            {
                try
                {
                    string dir = Path.Combine(WorldData.Root, "screens");
                    Directory.CreateDirectory(dir);
                    Utilities.TakeScreenshotAsPng(Path.Combine(dir, $"road_{(_phase == 2 ? "a" : "b")}.png"));
                    if (_phase == 2)
                    {
                        foreach (string big in Mission.GetMissionBehavior<NativeSettlementLoader>()?.LargeProps(300f) ?? Enumerable.Empty<string>())
                            Record("large prop: " + big);
                    }
                }
                catch (Exception)
                {
                }
                _phase++;
                _next = _t + 1.5f;
                if (_phase == 5)
                {
                    Record("AUTOTEST DONE");
                    _phase = 999;
                    Utilities.QuitGame();
                }
            }
        }

        private void Record(string line)
        {
            _results.Add(line);
            Log.Info("autotest: " + line);
            try
            {
                File.WriteAllLines(Path.Combine(ModulePaths.Own, "autotest_result.txt"), _results);
            }
            catch (IOException)
            {
            }
        }
    }
}
