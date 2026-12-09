using System;
using System.Runtime;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// No blocking full collections while the open world runs (gc_low_latency): GCSettings.LatencyMode =
    /// SustainedLowLatency from the world's start to its end, then the mode it had. The freezes of 2026-10-25 (runs
    /// 20261025_105439 / 112112 at 1.5x, 120753 at 1x) each followed a blocking gen2 GC landing while native threads held
    /// the engine allocator's lock: the main thread waited in the CLR, the workers on the lock, nothing came back. With
    /// concurrent GC (the runtime's default, Bannerlord.exe has no config) full collections then run in the background.
    /// The managed heap is reported in the campaign's 10 s line so a run shows whether it grows.
    /// </summary>
    public sealed class GcLowLatency : MissionLogic
    {
        private GCLatencyMode _was;
        private bool _set;

        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            if (!BattleSettings.GcLowLatency || mission == null || mission.GetMissionBehavior<GcLowLatency>() != null) return;
            mission.AddMissionBehavior(new GcLowLatency());
        }

        public override void AfterStart()
        {
            if (Mission.SceneName == null || !Mission.SceneName.StartsWith("cwe_", StringComparison.Ordinal)) return;
            _was = GCSettings.LatencyMode;
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            _set = true;
            Log.Info($"gc: latency mode {_was} -> {GCSettings.LatencyMode} for the open world (concurrent GC {(_was != GCLatencyMode.Batch ? "on" : "off")}); managed heap {GC.GetTotalMemory(false) / 1048576} MB");
            // The runtime reads its high-memory threshold once, at start-up, from the process environment
            // (COMPlus_GCHighMemPercent, a hex number). With more than that share of physical memory in use it prefers
            // blocking, compacting full collections to background ones, low-latency mode or not: the 180-450 ms frames
            // of a ride on a full machine. The log names what this process was started with, so a run's row can be
            // read against it.
            string high = Environment.GetEnvironmentVariable("COMPlus_GCHighMemPercent");
            Log.Info("gc: high-memory threshold " + (string.IsNullOrEmpty(high)
                ? "at the runtime's default (90 % of physical memory in use)"
                : "set by COMPlus_GCHighMemPercent=" + high + " (hex)") + "; server GC " + GCSettings.IsServerGC);
        }

        protected override void OnEndMission()
        {
            if (_set)
            {
                GCSettings.LatencyMode = _was;
                _set = false;
                Log.Info($"gc: latency mode back to {_was}; managed heap {GC.GetTotalMemory(false) / 1048576} MB, gen2 collections {GC.CollectionCount(2)}");
            }
            base.OnEndMission();
        }
    }
}
