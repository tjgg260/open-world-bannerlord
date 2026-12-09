using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The engine's per-frame entity tick, only near the camera (performance lane, 2026-10-19). The scene tick
    /// (0x1A00E0 -> parallel_for 0x370810 -> body 0x1A0A20 -> 0x32EAF0) recurses through every child of every root
    /// entity each frame: each child's components are ticked, then its skeleton, then its own children. The whole-map
    /// world has ~230k entities, and walking them was ~3.6 ms of the main thread in the countryside (SamplingProfiler,
    /// native_frame_profile_2026-10-19). The engine already has the skip: <see cref="EntityFlags.DontTickChildren"/>
    /// stops the recursion at that entity (0x32EC02; unless an ancestor's script asks for ticks, 0x27A640).
    ///
    /// Here every static root (4+ children, no skeleton of its own) whose box lies beyond
    /// <see cref="BattleSettings.TickGateRadius"/> of the camera gets the flag, and loses it again when the camera comes
    /// within the radius, so near flags, smoke, lights and gates keep moving. The roots: the world bake's groups (found
    /// by name at the start; the bake never removes them), the whole-map groups of plain meshes (<see cref="AlwaysGated"/>:
    /// water planes, road decals; flagged at any distance), and the settlement pieces NativeSettlementLoader streams in
    /// (<see cref="Track"/> when a piece is in, <see cref="Forget"/> before it is removed: a removed entity's flags must
    /// not be written). Roots that already had the flag are left alone, and every flag set here comes off when the
    /// mission ends. Measured (frameab "tick gate", Render copy): countryside 24.1 -> 20.6 ms a frame.
    /// </summary>
    public class TickGate : MissionBehavior
    {
        /// <summary>Whole-map groups of plain static meshes (no scripts, particles or lights): flagged at any distance.</summary>
        private static readonly string[] AlwaysGated = { "cwe_water", "cwe_rivers", "cwe_road_decals" };
        /// <summary>The baked groups found at the start (never removed by the world's systems).</summary>
        private static readonly string[] Families = { "cwe_set_", "cwe_setx_", "cwe_far_", "cwe_tile_" };
        /// <summary>A root whose box is wider than this spans the map: it can't be gated by distance (only if listed above).</summary>
        private const float MapWide = 4000f;
        private const double BudgetMs = 0.2;
        private const float IdleMove = 25f;
        private int _passLeft;
        private bool _forcePass = true;
        private Vec2 _passFrom;
        /// <summary>False: every flag set here comes off and the gate waits (the frameab "tick gate" group's A/B).</summary>
        public static bool Active = true;
        /// <summary>Tests (dn:flickocc "gated_exempt"): gated roots' trees exempt from occlusion culling, as tick_gate_no_occlusion.</summary>
        public static bool ExemptGatedNow;

        /// <summary>The roots not ticking their children now (tests).</summary>
        public static List<GameEntity> GatedRoots()
        {
            var l = new List<GameEntity>();
            if (_current?._roots != null) foreach (Root r in _current._roots) if (r.Gated) l.Add(r.E);
            return l;
        }
        private static TickGate _current;

        private sealed class Root
        {
            public GameEntity E;
            public Vec2 At;
            public float Reach;   // -1: always gated
            public int Kids;
            public bool Gated, Streamed;
        }

        private List<Root> _roots;
        private readonly Dictionary<GameEntity, Root> _byEntity = new Dictionary<GameEntity, Root>();
        private int _cursor, _gatedCount, _children, _gatedChildren, _streamed;
        private float _radius, _logIn = 30f;

        /// <summary>What the gate holds now, for the frameab log.</summary>
        public static string Report => _current?._roots == null ? "tick gate: not started"
            : $"{_current._gatedCount} of {_current._roots.Count} roots not ticking their children ({_current._gatedChildren:N0} of {_current._children:N0} direct children; " +
              $"{_current._streamed} streamed pieces), radius {_current._radius:F0} m";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>A streamed settlement piece is in the world (NativeSettlementLoader.LoadPiece): gated like the baked roots.</summary>
        public static void Track(GameEntity root)
        {
            TickGate g = _current;
            if (g?._roots == null || root == null || g._radius <= 0f || g._byEntity.ContainsKey(root)) return;
            try
            {
                int c = root.ChildCount;
                if (c < 4 || root.Skeleton != null || (root.EntityFlags & EntityFlags.DontTickChildren) != 0) return;
                Root r = Measure(root, c, false);
                if (r == null) return;
                r.Streamed = true;
                g.Add(r);
                g._streamed++;
                Vec2 cam = g.Mission.Scene.LastFinalRenderCameraPosition.AsVec2;
                if (Active && cam.IsValid && (r.At - cam).Length - r.Reach > g._radius) g.Set(r, true);
            }
            catch (Exception e) { Log.Info($"tick gate: track failed: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>A root is about to be removed (NativeSettlementLoader.RemoveTree): its flag comes off, it leaves the list.</summary>
        public static void Forget(GameEntity root)
        {
            TickGate g = _current;
            if (g?._roots == null || root == null || !g._byEntity.TryGetValue(root, out Root r)) return;
            if (r.Gated) g.Set(r, false);
            g._byEntity.Remove(root);
            int k = g._roots.IndexOf(r);
            int last = g._roots.Count - 1;
            g._roots[k] = g._roots[last];
            g._roots.RemoveAt(last);
            if (g._cursor > last) g._cursor = 0;
            g._children -= r.Kids;
            if (r.Streamed) g._streamed--;
        }

        public override void OnMissionTick(float dt)
        {
            if (Mission.Scene == null || FrameBudgetAb.Frozen) return;
            long perfStart = Perf.Start();
            try { Tick(dt); }
            catch (Exception e)
            {
                WorldHealth.Fail(nameof(TickGate), e);
                End();
                _roots = new List<Root>();
                _radius = 0f;
            }
            finally { Perf.Add(GetType().Name, perfStart); }
        }

        public override void OnBehaviorInitialize() => _current = this;

        /// <summary>The baked roots are collected once the scene is up, before the settlement loader's first piece.</summary>
        public override void AfterStart()
        {
            _current = this;
            try { Collect(); }
            catch (Exception e)
            {
                Log.Info($"tick gate: collect failed: {e.GetType().Name}: {e.Message}");
                Release();
                _roots = new List<Root>();
                _radius = 0f;
            }
        }

        protected override void OnEndMission() => End();

        public override void OnRemoveBehavior()
        {
            End();
            base.OnRemoveBehavior();
        }

        private void End()
        {
            Release();
            if (_current == this) _current = null;
        }

        private void Tick(float dt)
        {
            if (_roots == null) { _current = this; Collect(); }   // (AfterStart normally did it)
            if (_roots.Count == 0) return;
            if (!Active)
            {
                if (_gatedCount > 0) Release();
                _passLeft = 0;
                _forcePass = true;   // every root re-settled when the gate is back on
                return;
            }
            Vec2 cam = Mission.Scene.LastFinalRenderCameraPosition.AsVec2;
            if (!cam.IsValid || (cam.x == 0f && cam.y == 0f)) return;
            // A full pass settles every root for where the camera stood; the next starts once it has moved IdleMove
            // (streamed pieces are settled as they are tracked). Scanning round-robin every frame cost 0.2 ms standing still.
            if (_passLeft <= 0 && !_forcePass && (cam - _passFrom).Length < IdleMove) return;
            if (_passLeft <= 0) { _passLeft = _roots.Count; _passFrom = cam; _forcePass = false; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < _roots.Count && _passLeft > 0 && (n < 32 || clock.Elapsed.TotalMilliseconds < BudgetMs); n++)
            {
                _passLeft--;
                if (_cursor >= _roots.Count) _cursor = 0;
                Root r = _roots[_cursor++];
                bool want = r.Reach < 0f || (r.At - cam).Length - r.Reach > _radius;
                if (want != r.Gated) Set(r, want);
            }
            if ((_logIn -= dt) <= 0f)
            {
                _logIn = 120f;
                Log.Info("tick gate: " + Report);
            }
        }

        private void Set(Root r, bool gated)
        {
            if (gated) r.E.EntityFlags |= EntityFlags.DontTickChildren;
            else r.E.EntityFlags &= ~EntityFlags.DontTickChildren;
            // tick_gate_no_occlusion: a gated root's tree is never occlusion-culled while its children are not ticked
            // (the flicker suspect: the engine updates an entity's culling state as it ticks it; flickocc 2026-10-26 found
            // our 1,179 dont-tick-children entities against native's 0, and drops of ~3k objects at once while panning).
            if (BattleSettings.TickGateNoOcclusion || ExemptGatedNow) FlickerAb.FlagTree(r.E, gated);
            r.Gated = gated;
            _gatedCount += gated ? 1 : -1;
            _gatedChildren += gated ? r.Kids : -r.Kids;
        }

        private void Add(Root r)
        {
            _roots.Add(r);
            _byEntity[r.E] = r;
            _children += r.Kids;
        }

        /// <summary>The root's centre and half-diagonal (xy) from its world box; null if the box is unusable.</summary>
        private static Root Measure(GameEntity e, int kids, bool always)
        {
            Vec3 lo = e.GlobalBoxMin, hi = e.GlobalBoxMax;
            float reach = 0.5f * (float)Math.Sqrt((hi.x - lo.x) * (hi.x - lo.x) + (hi.y - lo.y) * (hi.y - lo.y));
            if (!always && !(reach >= 0f && reach <= MapWide * 0.5f)) return null;
            return new Root { E = e, At = new Vec2(0.5f * (lo.x + hi.x), 0.5f * (lo.y + hi.y)), Reach = always ? -1f : reach, Kids = kids };
        }

        private void Collect()
        {
            _roots = new List<Root>();
            _radius = BattleSettings.TickGateRadius;
            if (_radius <= 0f) { Log.Info("tick gate: off (tick_gate_radius 0)"); return; }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var all = new List<GameEntity>();
            Mission.Scene.GetEntities(ref all);
            int already = 0, wide = 0;
            var wideNames = new List<string>();
            foreach (GameEntity e in all)
            {
                if (e == null || e.Parent != null) continue;
                string name = e.Name ?? "";
                bool always = AlwaysGated.Contains(name);
                if (!always && !Families.Any(f => name.StartsWith(f, StringComparison.Ordinal))) continue;
                int c = e.ChildCount;
                if (c < 4 || e.Skeleton != null) continue;
                if ((e.EntityFlags & EntityFlags.DontTickChildren) != 0) { already++; continue; }
                Root r = Measure(e, c, always);
                if (r == null)
                {
                    wide++;
                    wideNames.Add($"{name} {c}");
                    continue;
                }
                Add(r);
                if (always) Set(r, true);
            }
            Log.Info($"tick gate: {_roots.Count} baked roots ({_children:N0} direct children) of {all.Count:N0} entities, gated beyond {_radius:F0} m; " +
                     $"always: {string.Join(", ", _roots.Where(r => r.Reach < 0f).Select(r => $"{r.E.Name} {r.Kids}"))}; " +
                     $"{already} had the flag already, {wide} span the map and stay ticking ({string.Join(", ", wideNames.Take(8))}) ({clock.ElapsedMilliseconds} ms); " +
                     "streamed settlement pieces join as they come in");
        }

        private void Release()
        {
            if (_roots == null) return;
            foreach (Root r in _roots)
            {
                if (!r.Gated) continue;
                try { r.E.EntityFlags &= ~EntityFlags.DontTickChildren; } catch (Exception) { }
                r.Gated = false;
            }
            _gatedCount = 0;
            _gatedChildren = 0;
        }
    }
}
