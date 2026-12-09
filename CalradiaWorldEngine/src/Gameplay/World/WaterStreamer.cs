using System;
using System.Collections.Generic;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The world's water planes only near the player (playtest 3, 2026-10-19): the water fill (tools/world/water_fill.py)
    /// bakes every settlement's water and river reach as static planes in one group, cwe_water -- 48,778 on the first
    /// build -- and the engine drew all of them every frame, render-thread bound. Here a plane is shown while it is
    /// within <see cref="BattleSettings.WaterDrawRadius"/> of the player (its half-size added), hidden beyond, checked
    /// round-robin within a frame budget and switched only when that changes, as the settlements stream.
    /// Streamed mode (a build with --water-stream): the planes are not in the scene at all but listed in
    /// water_planes_&lt;scene&gt;.tsv, and each is created (module prefab cwe_water_plane) when it comes within the radius and
    /// removed beyond it plus <see cref="RemoveMargin"/> -- 40k planes under one root cost the engine's per-frame entity
    /// passes ~5 ms (native frame profile, 2026-10-19).
    /// </summary>
    public class WaterStreamer : MissionBehavior
    {
        private static readonly string[] Groups = { "cwe_water", "cwe_rivers" };
        private const double BudgetMs = 0.5;

        private List<GameEntity> _planes;
        private Vec2[] _at;
        private float[] _reach;
        private bool[] _shown;
        private int _cursor, _visible;
        private float _radius, _logIn = 30f;
        private const string PlanePrefab = "cwe_water_plane";
        private const float RemoveMargin = 300f;
        private const double SpawnBudgetMs = 1.0;
        private const float IdleMove = 50f;
        private bool _passDone;
        private int _passLeft = int.MaxValue;
        private Vec2 _passFrom;
        private float[] _rows;            // streamed mode: cx, cy, z, sx, sy per plane
        private GameEntity[] _live;
        private int _spawned, _removed;
        private bool _failed;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        public override void OnMissionTick(float dt)
        {
            if (Mission.Scene == null || _failed) return;
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e)
            {
                // Off for the session (WorldHealth's failure policy). Before, the streamed mode (_rows) kept running and
                // threw again every frame.
                _failed = true;
                WorldHealth.Fail(nameof(WaterStreamer), e);
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        private void Tick(float dt)
        {
            if (_planes == null) Collect();
            if (_rows != null) { StreamTick(dt); return; }
            if (_planes.Count == 0 || _radius <= 0f) return;
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = FrameGovernor.Anchor.IsValid ? FrameGovernor.Anchor : me.Position.AsVec2;   // the one anchor
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double grant = FrameGovernor.On ? FrameGovernor.Grant(FrameGovernor.Slice.Water) : BudgetMs;
            FrameGovernor.Want(FrameGovernor.Slice.Water, BudgetMs);
            for (int n = 0; n < _planes.Count && (n < 64 || clock.Elapsed.TotalMilliseconds < grant); n++)
            {
                int k = _cursor;
                _cursor = (_cursor + 1) % _planes.Count;
                bool want = (_at[k] - here).Length - _reach[k] < _radius;
                if (want == _shown[k]) continue;
                if (StreamFade.Water) { if (want) StreamFade.Show(_planes[k]); else StreamFade.Hide(_planes[k]); }
                else _planes[k].SetVisibilityExcludeParents(want);
                _shown[k] = want;
                _visible += want ? 1 : -1;
            }
            FrameGovernor.Spent(FrameGovernor.Slice.Water, clock.Elapsed.TotalMilliseconds);
            if ((_logIn -= dt) <= 0f)
            {
                _logIn = 120f;
                Log.Info($"water streamer: {_visible} of {_planes.Count} water planes shown (within {_radius:F0} m)");
            }
        }

        private void StreamTick(float dt)
        {
            Agent me = Mission.MainAgent;
            if (me == null) return;
            Vec2 here = FrameGovernor.Anchor.IsValid ? FrameGovernor.Anchor : me.Position.AsVec2;   // the one anchor
            int n = _live.Length;
            float radius = _radius > 0f ? _radius : 1500f;
            // Idle until the player has moved: a full pass over every plane, started where the player stood, settles all
            // of them for that spot; another pass is only needed once the player is IdleMove from it (the 300 m removal
            // margin covers the slack). Scanning all 8,608 planes round-robin every frame cost 0.36 ms a frame standing still.
            if ((_logIn -= dt) <= 0f)
            {
                _logIn = 120f;
                Log.Info($"water streamer: {_visible} of {n} streamed water planes live (within {radius:F0} m; {_spawned} created, {_removed} removed so far)");
            }
            if (_passLeft == int.MaxValue) { _passLeft = n; _passFrom = here; }   // the first pass
            if (_passDone && (here - _passFrom).Length < IdleMove) return;
            if (_passDone) { _passDone = false; _passFrom = here; _passLeft = n; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double grant = FrameGovernor.On ? FrameGovernor.Grant(FrameGovernor.Slice.Water) : SpawnBudgetMs;
            FrameGovernor.Want(FrameGovernor.Slice.Water, SpawnBudgetMs);
            for (int c = 0; c < n && _passLeft > 0 && (c < 256 || clock.Elapsed.TotalMilliseconds < grant); c++)
            {
                _passLeft--;
                if (_passLeft == 0) _passDone = true;
                int k = _cursor;
                _cursor = (_cursor + 1) % n;
                int o = k * 5;
                float dx = _rows[o] - here.x, dy = _rows[o + 1] - here.y;
                float d = (float)Math.Sqrt(dx * dx + dy * dy) - _reach[k];
                if (_live[k] == null && d < radius)
                {
                    MatrixFrame f = MatrixFrame.Identity;
                    f.origin = new Vec3(_rows[o], _rows[o + 1], _rows[o + 2]);
                    if (_rot != null && !float.IsNaN(_rot[k * 2]))
                    {
                        // A tilted sheet (--water-sloped, columns 9-10): its length along yaw, falling at pitch, as the
                        // scene's rotation_euler (0, pitch, yaw) reads in Mat3.ApplyEulerAngles.
                        f.rotation.ApplyEulerAngles(new Vec3(0f, _rot[k * 2 + 1], _rot[k * 2]));
                    }
                    f.rotation.s *= _rows[o + 3];   // the prefab's mesh is 1 m square: scale = size
                    f.rotation.f *= _rows[o + 4];
                    GameEntity e = GameEntity.Instantiate(Mission.Scene, PlanePrefab, f);
                    if (e == null)
                    {
                        Log.Info($"water streamer: prefab {PlanePrefab} not found; streamed water off");
                        _rows = null;
                        _planes = new List<GameEntity>();
                        return;
                    }
                    if (_flow != null && !float.IsNaN(_flow[k * 3])) RiverFlow.Apply(e, _flow[k * 3], _flow[k * 3 + 1], _flow[k * 3 + 2]);   // river_flow
                    else RiverFlow.ApplyStill(e);   // water_world_uv
                    if (StreamFade.Water) StreamFade.In(e);
                    _live[k] = e;
                    _visible++;
                    _spawned++;
                }
                else if (_live[k] != null && d > radius + RemoveMargin)
                {
                    StreamFade.Forget(_live[k]);
                    _live[k].Remove(0);
                    _live[k] = null;
                    _visible--;
                    _removed++;
                }
            }
            FrameGovernor.Spent(FrameGovernor.Slice.Water, clock.Elapsed.TotalMilliseconds);
        }

        private float[] _flow;   // per streamed plane: angle, speed, foam (NaN: still water)
        private float[] _rot;    // per streamed plane: yaw, pitch (rad; NaN: flat)

        private bool LoadStreamed()
        {
            string file = System.IO.Path.Combine(WorldData.Root, $"water_planes_{Mission.SceneName}.tsv");
            if (!System.IO.File.Exists(file)) return false;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var rows = new List<float>();
            var flow = new List<float>();
            var rot = new List<float>();
            bool anyFlow = false, anyRot = false;
            bool falls = BattleSettings.WaterFalls;
            int fallsSkipped = 0;
            foreach (string line in System.IO.File.ReadAllLines(file))
            {
                string[] t = line.Split('\t');
                if (t.Length < 5) continue;
                if (!falls && IsFallRow(t, inv)) { fallsSkipped++; continue; }
                for (int i = 0; i < 5; i++) rows.Add(float.Parse(t[i], inv));
                // Columns 6-8 (rivers.plane_flow): the river's angle, speed and foam where the plane flows (RiverFlow).
                bool f = t.Length >= 8;
                anyFlow |= f;
                for (int i = 5; i < 8; i++) flow.Add(f ? float.Parse(t[i], inv) : float.NaN);
                // Columns 9-10 (water_fill.write_tsv, --water-sloped): a tilted sheet's yaw and pitch.
                bool r = t.Length >= 10;
                anyRot |= r;
                rot.Add(r ? float.Parse(t[8], inv) : float.NaN);
                rot.Add(r ? float.Parse(t[9], inv) : float.NaN);
            }
            _rows = rows.ToArray();
            _flow = anyFlow ? flow.ToArray() : null;
            _rot = anyRot ? rot.ToArray() : null;
            int n = _rows.Length / 5;
            _live = new GameEntity[n];
            _reach = new float[n];
            for (int k = 0; k < n; k++) _reach[k] = 0.5f * (float)Math.Sqrt(_rows[k * 5 + 3] * _rows[k * 5 + 3] + _rows[k * 5 + 4] * _rows[k * 5 + 4]);
            Log.Info($"water streamer: {n} water planes streamed from {System.IO.Path.GetFileName(file)} (created within {(_radius > 0f ? _radius : 1500f):F0} m, removed beyond +{RemoveMargin:F0} m)" +
                     (falls ? "" : $"; water_falls=0: {fallsSkipped} fall sheets left out"));
            return n > 0;
        }

        /// <summary>A --water-falls sheet: column 11 "fall" (builds from 69), else (build 68) a tilted row whose horizontal
        /// run is one fill cell -- water_fill.falls writes length = cell / cos(pitch), 12.7 m on the whole map, while the
        /// --water-sloped sheets span a run of pools (38 m and more on build 68).</summary>
        private static bool IsFallRow(string[] t, System.Globalization.CultureInfo inv)
        {
            if (t.Length >= 11) return t[10].Trim() == "fall";
            if (t.Length < 10 || t[9] == "NaN") return false;
            if (!float.TryParse(t[3], System.Globalization.NumberStyles.Float, inv, out float len) ||
                !float.TryParse(t[9], System.Globalization.NumberStyles.Float, inv, out float pitch)) return false;
            return len * Math.Cos(pitch) < 20.0;
        }

        /// <summary>water_falls=0: the scene's cwe_falls group (water_fill.falls_xml: foam, sound and waterfall_a props)
        /// removed, children first.</summary>
        private void RemoveFallProps()
        {
            GameEntity root = Mission.Scene.FindEntityWithName("cwe_falls");
            if (root == null) return;
            var kids = new List<GameEntity>(root.GetChildren());
            foreach (GameEntity c in kids) c.Remove(0);
            root.Remove(0);
            Log.Info($"water streamer: water_falls=0: cwe_falls removed ({kids.Count} props)");
        }

        private void Collect()
        {
            _planes = new List<GameEntity>();
            _radius = BattleSettings.WaterDrawRadius;
            if (!BattleSettings.WaterFalls) RemoveFallProps();
            if (LoadStreamed()) return;
            _rows = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (string name in Groups)
            {
                GameEntity root = Mission.Scene.FindEntityWithName(name);
                if (root == null) continue;
                foreach (GameEntity c in root.GetChildren()) _planes.Add(c);
            }
            int n = _planes.Count;
            _at = new Vec2[n];
            _reach = new float[n];
            _shown = new bool[n];
            Agent me = Mission.MainAgent;
            Vec2 here = me != null ? me.Position.AsVec2 : Vec2.Invalid;
            for (int k = 0; k < n; k++)
            {
                MatrixFrame f = _planes[k].GetGlobalFrame();
                _at[k] = f.origin.AsVec2;
                // The native water_plane is 1 m square: its frame's axis lengths are the sizes.
                _reach[k] = 0.5f * (float)Math.Sqrt(f.rotation.s.LengthSquared + f.rotation.f.LengthSquared);
                _shown[k] = true;
            }
            _visible = n;
            // The plane mesh's size check (editor_plane_high is 1 m square: the world box equals the frame's scale;
            // the builds before 2026-10-19 wrote planes for a 2 m mesh, half their size), for a few planes.
            for (int k = 0; k < Math.Min(3, n); k++)
            {
                Vec3 lo = _planes[k].GlobalBoxMin, hi = _planes[k].GlobalBoxMax;
                MatrixFrame f = _planes[k].GetGlobalFrame();
                Log.Info($"water streamer: plane {k} at ({f.origin.x:F1},{f.origin.y:F1},{f.origin.z:F2}) frame scale {f.rotation.s.Length:F2} x {f.rotation.f.Length:F2}, " +
                         $"world box {hi.x - lo.x:F2} x {hi.y - lo.y:F2} x {hi.z - lo.z:F2} m");
            }
            if (n > 0 && _radius > 0f && here.IsValid)
            {
                for (int k = 0; k < n; k++)
                {
                    if ((_at[k] - here).Length - _reach[k] < _radius) continue;
                    _planes[k].SetVisibilityExcludeParents(false);
                    _shown[k] = false;
                    _visible--;
                }
            }
            Log.Info($"water streamer: {n} water planes in {string.Join("/", Groups)}; {_visible} shown within " +
                     $"{(_radius > 0f ? _radius.ToString("F0") + " m" : "any distance (water_draw_radius 0)")} ({clock.ElapsedMilliseconds} ms)");
        }
    }
}
