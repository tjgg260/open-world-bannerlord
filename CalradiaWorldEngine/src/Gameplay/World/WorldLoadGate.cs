using System;
using System.Diagnostics;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// battle_settings load_hold (0): the world's loading screen stays up until the world round the start is in -- every streamed unit within 1 km, the far
    /// shells settled, the grass round the camera built -- with <c>load_hold_cap_s</c> as the cap, and while it holds the streamers get
    /// <c>load_hold_budget_ms</c> a frame (Logic/LoadHoldRules has why). MissionScreen lets the loading screen go only when every view's IsReady() is true;
    /// this one answers false until then (the own-sky gate holds for the sky beside it).
    /// It also notes, on the frame the loading screen is seen gone, what was not yet in (for play:load_hold; with load_hold=0 too, in a test).
    /// Added to the world's views when load_hold=1 or in a test (GameplayHost); with load_hold=0 it is ready at once and holds nothing.
    /// </summary>
    public class WorldLoadGate : MissionView
    {
        /// <summary>FrameGovernor: the streamers' boosted budget this frame (0: none). Set only while this gate holds a screen that is up.</summary>
        public static double BoostMs { get; private set; }
        public static bool Boosting => BoostMs > 0;
        /// <summary>The ring this load waits for (load_hold_units_m; <see cref="LoadHoldRules.Radius"/> when 0).</summary>
        private float _ring = LoadHoldRules.Radius;
        /// <summary>True while the screen is held for a ring wider than <see cref="LoadHoldRules.Radius"/>: the loader's far pacing steps aside (D160).</summary>
        public static bool BoostingWide => BoostMs > 0 && BattleSettings.LoadHoldUnitsM > LoadHoldRules.Radius;
        /// <summary>Whether a gate is in this mission (RoadRouting: it builds its warm-start legs under the screen through the gate).</summary>
        public static bool Present { get; private set; }

        /// <summary>For play:load_hold: the release line, the seconds held, and what was not in when the screen was seen gone.</summary>
        public static string Released;
        public static double HeldSeconds = -1, DownAfterSpawnSeconds = -1;
        public static bool DownSeen, GrassInAtDown, ShellsInAtDown;
        public static int UnitsLeftAtDown = -1, UnitsWithinAtDown = -1;
        public static string AtDown;

        private readonly Stopwatch _since = new Stopwatch(), _mission = new Stopwatch();
        private bool _done, _seenUp;
        private int _held, _rebuilds0;
        private FarShells _shells;
        private FloraStream _flora;

        public override void AfterStart()
        {
            base.AfterStart();
            Released = null; AtDown = null;
            HeldSeconds = DownAfterSpawnSeconds = -1;
            DownSeen = GrassInAtDown = ShellsInAtDown = false;
            UnitsLeftAtDown = UnitsWithinAtDown = -1;
            _mission.Restart();
            Present = true;
            _rebuilds0 = FloraStream.Rebuilds;
            _shells = Mission.GetMissionBehavior<FarShells>();
            _flora = Mission.GetMissionBehavior<FloraStream>();
            _ring = LoadHoldRules.RingFor(BattleSettings.LoadHoldUnitsM);   // (load_hold_units_m, D160)
            BoostMs = BattleSettings.LoadHold ? LoadHoldRules.Budget(BattleSettings.LoadHoldBudgetMs) : 0;
            if (BattleSettings.LoadHold)
                Log.Info($"world load gate: the loading screen stays up until the world within {_ring:F0} m, the far shells and the grass are in " +
                         $"(at most {LoadHoldRules.Cap(BattleSettings.LoadHoldCapSeconds):F0} s; streaming {BoostMs:F0} ms a frame meanwhile)");
        }

        public override void OnMissionTick(float dt)
        {
            if (DownSeen) return;   // (after the screen went: nothing more each frame)
            bool up = true;
            try { up = TaleWorlds.Engine.LoadingWindow.IsLoadingWindowActive; } catch { }
            if (up)
            {
                _seenUp = true;
                try { Roads.RoadRouting.WarmStep(); } catch (Exception e) { Log.Info($"world load gate: road warm start {e.GetType().Name}: {e.Message}"); }   // ai_road_warmstart
                return;
            }
            if (!_seenUp && _mission.Elapsed.TotalSeconds < 5.0) return;   // (not yet shown for this mission)
            DownSeen = true;
            BoostMs = 0;
            Roads.RoadRouting.WarmScreenDown();
            LoadHoldState s = Read();
            UnitsLeftAtDown = s.UnitsLeft;
            UnitsWithinAtDown = s.UnitsWithin;
            ShellsInAtDown = s.ShellsSettled;
            GrassInAtDown = !s.GrassWanted || s.GrassBuilt;
            DownAfterSpawnSeconds = _mission.Elapsed.TotalSeconds;
            AtDown = $"{_mission.Elapsed.TotalSeconds:F1} s into the mission, still loading: {LoadHoldRules.Waiting(s)}";
            Log.Info($"world load gate: loading screen down {AtDown}");
            FarTreeGate.Disarm("the loading screen is down");
            // Test only (alloc_trace.txt in the module folder): the big native blocks alive now, by the stack that asked for them:
            // what the loaded world holds (the whole map's memory, 12-07). alloc_trace_screen_down.txt in the module folder.
            if (AllocTrace.Installed)
            {
                AllocTrace.Dump("screen_down");
                Log.Info("world load gate: alloc_trace_screen_down.txt written");
                // ... and what PhysX's scenes hold, and where their static actors are (the whole map's 5.5 GB of PhysX, 12-07)
                try
                {
                    TaleWorlds.MountAndBlade.Mission m = TaleWorlds.MountAndBlade.Mission.Current;
                    if (m != null)
                    {
                        if (Gameplay.Battle.PhysxChurn.Active)
                        {
                            if (LivingWorld.LoadChurnDrain != null)
                            {
                                using (var stopped = new System.Threading.ManualResetEvent(false)) { LivingWorld.LoadChurnDrain.Dispose(stopped); stopped.WaitOne(1000); }
                                LivingWorld.LoadChurnDrain = null;
                            }
                            Gameplay.Battle.PhysxChurn.Drain(m);
                            foreach (string line in Gameplay.Battle.PhysxChurn.Report()) Log.Info("world load gate: " + line);
                            Gameplay.Battle.PhysxChurn.Remove();
                        }
                        foreach (string line in Gameplay.Battle.PhysxStats.Report(m)) Log.Info("world load gate: " + line);
                        TaleWorlds.Library.Vec3 at = m.MainAgent != null ? m.MainAgent.Position : TaleWorlds.Library.Vec3.Zero;
                        foreach (string line in Gameplay.Battle.PhysxStats.Census(m, at)) Log.Info("world load gate: " + line);
                    }
                }
                catch (Exception e) { Log.Info("world load gate: physx census failed: " + e.Message); }
            }
        }

        public override bool IsReady()
        {
            if (_done || !BattleSettings.LoadHold) return true;
            if (!_since.IsRunning) _since.Start();
            _held++;
            LoadHoldState s = Read();
            if (!LoadHoldRules.Ready(s, out string why)) return false;
            _done = true;
            BoostMs = 0;
            HeldSeconds = _since.Elapsed.TotalSeconds;
            Released = why;
            Log.Info($"world load gate: loading screen let go after {_held} checks, {HeldSeconds:F1} s held ({_mission.Elapsed.TotalSeconds:F1} s into the mission) -- {why}");
            return true;
        }

        private LoadHoldState Read()
        {
            var s = new LoadHoldState { HeldSeconds = _since.Elapsed.TotalSeconds, CapSeconds = LoadHoldRules.Cap(BattleSettings.LoadHoldCapSeconds) };
            s.Ring = _ring;
            Agent me = Mission.MainAgent;
            Vec2 at = FrameGovernor.Anchor.IsValid ? FrameGovernor.Anchor : me != null ? me.Position.AsVec2 : Vec2.Invalid;
            s.PlayerIn = me != null && at.IsValid;
            NativeSettlementLoader loader = NativeSettlementLoader.CurrentLoader;
            if (loader != null && s.PlayerIn)
            {
                int left = loader.NotYetIn(at, _ring, out int within, out string first);
                s.LoaderUp = left >= 0;
                s.UnitsLeft = Math.Max(0, left);
                s.UnitsWithin = within;
                s.FirstLeft = first;
            }
            string waiting = null;
            s.ShellsSettled = _shells == null || _shells.Settled(out waiting);
            s.ShellsWaiting = waiting;
            s.GrassWanted = _flora != null && _flora.Streaming;
            s.GrassBuilt = s.GrassWanted && FloraStream.Rebuilds > _rebuilds0 && s.PlayerIn && (_flora.BuiltAround - at).Length <= LoadHoldRules.GrassNear;
            return s;
        }

        protected override void OnEndMission()
        {
            BoostMs = 0;
            Present = false;
            base.OnEndMission();
        }
    }
}
