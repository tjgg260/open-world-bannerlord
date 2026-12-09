using System;
using System.Collections.Generic;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// A breaking formation's caches, worked out for the men who leave last instead of for every man who leaves
    /// (battle_settings formation_recache_once, default 0).
    ///
    /// Native's <c>Formation.OnUnitAddedOrRemoved</c> runs three passes over the whole formation for every man added or removed:
    /// the centre (average and median position, and the velocity), the movement speed, and the integrity data (two passes).
    /// <c>PostponeCostlyOperations</c> -- the batch <c>MissionAgentPanicHandler.OnPreMissionTick</c> opens round a frame's
    /// panicked men -- holds back only the form order and the query systems' expiry, not these. So k men leaving a formation
    /// of n cost k x n: run 20261110_112714 (2 x 1000, the rout of 798 men) had +75, +78, +31, +37 and +25 ms in the frames
    /// that took ~120 men each off formations of 795, 690, 523, 321 and 156.
    ///
    /// Nothing reads those caches between two removals of one batch (the callbacks inside the loop were read one by one: the
    /// order's join-or-leave, the casualty, morale and battle logics' flight callbacks, the detachment manager, the ship's
    /// removed-unit handler, our own morale spread), except our flee point, which reads the ENEMY formations' median
    /// (OpenWorldFlee.FleePosition: it asks <see cref="FreshMedian"/> first). And what the batch leaves behind is fixed by
    /// three of its calls only:
    ///   * the velocity by the first (the later ones find no time passed since it and leave the velocity alone);
    ///   * the integrity data the last call's speed pass reads by the second to last;
    ///   * the centre, the speed, the integrity data and the three timers by the last.
    /// So inside the panic handler's batch, for a formation the handler opened a batch on, the first call runs the centre
    /// pass alone, the second to last and the last run native's method whole, and the ones between run nothing but the
    /// unit-count event (the order bar listens to it). The count comes from the handler's own list before the loop: each
    /// panicked man once, under the formation he is in then. A call past the count runs native's method (always exact). A
    /// count too high is found at the formation's batch end, before the arrangement fills its gaps: native's method runs once
    /// there (the speed pass then reads an older integrity; counted as a safety flush, expected 0). With the safety flushes,
    /// the late flushes and the counts too high all at 0, every cache is what native's own run would have left.
    ///
    /// Not covered (native's method runs as it always did): mass transfers, splits, our own fill and reinforcement adds.
    /// </summary>
    public static class FormationRecache
    {
        private sealed class Tally { public int Left; public bool Seen, Dirty, CentreStale; }

        /// <summary>By reference: native's Formation.GetHashCode reads its team's index, and a prefix must not throw where native would not.</summary>
        private sealed class ByReference : IEqualityComparer<Formation>
        {
            public bool Equals(Formation a, Formation b) => ReferenceEquals(a, b);
            public int GetHashCode(Formation f) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(f);
        }

        /// <summary>All three patches are in.</summary>
        public static bool Active { get; private set; }
        public static string Status { get; private set; } = "not applied";

        /// <summary>The run's counts (main thread only): batches with a formation to count; calls from counted formations inside them;
        /// of those, native's method whole, the centre pass alone (a batch's first), nothing but the event.</summary>
        public static int Batches, Calls, Whole, CentreOnly, Skipped;
        /// <summary>Batch ends seen for counted formations; counts too high at them; native's method run there for a formation left
        /// stale (expected 0); the same from the tick's finalizer (expected 0); calls past the count; centre passes run for a reader.</summary>
        public static int BatchEnds, CountsTooHigh, SafetyFlushes, LateFlushes, CallsPastCount, CentreRefreshes;

        private static bool _inBatch, _flushing, _firstLogged;
        private static int _thread;
        private static readonly Dictionary<Formation, Tally> Tallies = new Dictionary<Formation, Tally>(new ByReference());
        private static readonly HashSet<Agent> Counted = new HashSet<Agent>();
        internal static readonly bool WorldStateTallies = WorldStatics.Register("FormationRecache.Tallies", Tallies);
        internal static readonly bool WorldStateCounted = WorldStatics.Register("FormationRecache.Counted", Counted);
        private static readonly Stack<Tally> Pool = new Stack<Tally>();
        private static Action<Formation> _centre;
        private static Func<Formation, bool> _postponed;
        private static AccessTools.FieldRef<Formation, Action<Formation>> _countChanged;
        private static AccessTools.FieldRef<MissionAgentPanicHandler, List<Agent>> _agents;
        private static AccessTools.FieldRef<MissionAgentPanicHandler, List<Formation>> _formations;

        /// <summary>GameplayHost.ApplyPatches; and AutoTest's first tick for a set:formation_recache_once=1 on the mode line
        /// (<see cref="ApplyLate"/>: the words are read after the module's load).</summary>
        public static void Apply(Harmony h)
        {
            if (h == null || !(BattleSettings.FormationRecacheOnce || BattleSettings.BattleEndRecache)) return;
            if (Active)
            {
                // In for battle_end_batch=2 alone, and formation_recache_once on from the mode line since: the panic tick's patch now.
                if (BattleSettings.FormationRecacheOnce && !TickPatched) PatchTick(h);
                return;
            }
            try
            {
                var tick = AccessTools.Method(typeof(MissionAgentPanicHandler), nameof(MissionAgentPanicHandler.OnPreMissionTick));
                var changed = AccessTools.Method(typeof(Formation), nameof(Formation.OnUnitAddedOrRemoved));
                var end = AccessTools.Method(typeof(Formation), nameof(Formation.OnBatchUnitRemovalEnd));
                var centre = AccessTools.Method(typeof(Formation), "CacheAverageAndMedianPositionAndVelocity");
                var postponed = AccessTools.PropertyGetter(typeof(Formation), "PostponeCostlyOperations");
                if (tick == null || changed == null || end == null || centre == null || postponed == null)
                {
                    Status = "not patched: " + (tick == null ? "MissionAgentPanicHandler.OnPreMissionTick" : changed == null ? "Formation.OnUnitAddedOrRemoved"
                        : end == null ? "Formation.OnBatchUnitRemovalEnd" : centre == null ? "Formation.CacheAverageAndMedianPositionAndVelocity"
                        : "Formation.PostponeCostlyOperations") + " not found";
                    GameplayHost.PatchFailures.Add("formation recache: " + Status);
                    Log.Info("formation recache: " + Status);
                    return;
                }
                _centre = AccessTools.MethodDelegate<Action<Formation>>(centre);
                _postponed = AccessTools.MethodDelegate<Func<Formation, bool>>(postponed);
                _countChanged = AccessTools.FieldRefAccess<Formation, Action<Formation>>("OnUnitCountChanged");
                _agents = AccessTools.FieldRefAccess<MissionAgentPanicHandler, List<Agent>>("_panickedAgents");
                _formations = AccessTools.FieldRefAccess<MissionAgentPanicHandler, List<Formation>>("_panickedFormations");
                _changedMethod = changed;
                _endMethod = end;
                _harmony = h;
                // battle_end_batch=3 alone: everything looked up now, nothing patched -- FieldTeamAI.End puts the two prefixes in at the
                // fight's end (EnsureEndPatches) and takes them out after it (DropEndPatches).
                if (BattleSettings.BattleEndRecacheLazy && !BattleSettings.FormationRecacheOnce)
                {
                    _lazy = true;
                    Status = "ready (battle_end_batch=3): the two prefixes go in at a player fight's end and come out after it";
                    Log.Info("formation recache: " + Status);
                    return;
                }
                // The order matters if one of them throws: nothing is skipped until the last is in, and by then the batch end and
                // the tick's finalizer are there to close what a skip leaves open. (One Patch call a target: the worker tripwire
                // takes the kind a call leaves empty.)
                h.Patch(end, prefix: new HarmonyMethod(typeof(FormationRecache), nameof(BatchEndPrefix)));
                GameplayHost.Patched.Add("Formation.OnBatchUnitRemovalEnd (formation recache)");
                // The panic handler's tick only for formation_recache_once: battle_end_batch=2's scope opens and closes itself
                // (OpenRemoval / CloseRemoval), so with it alone nothing of ours wraps a tick of the fight (G3 11-12, the
                // coordinator's whole-fight check: the less in the fight's frames, the better).
                if (BattleSettings.FormationRecacheOnce) PatchTick(h);
                h.Patch(changed, prefix: new HarmonyMethod(typeof(FormationRecache), nameof(RecachePrefix)));
                GameplayHost.Patched.Add("Formation.OnUnitAddedOrRemoved (formation recache)");
                Active = true;
                Status = "in: " + (BattleSettings.FormationRecacheOnce ? "a panic batch's formations" : "") +
                         (BattleSettings.FormationRecacheOnce && BattleSettings.BattleEndRecache ? " and " : "") +
                         (BattleSettings.BattleEndRecache ? "the fight's end's enemy formations (battle_end_batch=2)" : "") +
                         " recache for their first, second-to-last and last man";
                Log.Info("formation recache: " + Status);
            }
            catch (Exception e)
            {
                Status = "not patched: " + e.Message;
                GameplayHost.PatchFailures.Add("formation recache: " + e.Message);
                Log.Info("formation recache: " + Status);
            }
        }

        /// <summary>The switch from a test's mode line (set:formation_recache_once=1): the patches go in at the main menu, before any
        /// mission code has run.</summary>
        public static void ApplyLate() => Apply(GameplayHost.Harmony);

        /// <summary>The panic handler's tick is patched (formation_recache_once's count and close).</summary>
        public static bool TickPatched { get; private set; }

        /// <summary>Calls into the two prefixes since the mission's start (the mechanism hunt: how often native's formation code hits them).</summary>
        public static long ChangedCalls, BatchEndCalls;
        /// <summary>battle_end_batch=3: the last end's patch times, and whether its patches came out (FieldTeamAI.End's line gives them).</summary>
        public static double LastInMs, LastOutMs;
        public static bool LastOutOk = true;
        private static bool _lazy, _lazyIn;
        private static Harmony _harmony;
        private static System.Reflection.MethodBase _changedMethod, _endMethod;

        /// <summary>battle_end_batch=3: the two prefixes put in now (the fight's end). True if they are in (put in now, or in already).</summary>
        public static bool EnsureEndPatches(List<string> timed)
        {
            if (Active) return true;
            if (!_lazy || _harmony == null) return false;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                _harmony.Patch(_endMethod, prefix: new HarmonyMethod(typeof(FormationRecache), nameof(BatchEndPrefix)));
                _harmony.Patch(_changedMethod, prefix: new HarmonyMethod(typeof(FormationRecache), nameof(RecachePrefix)));
                Active = true;
                _lazyIn = true;
            }
            catch (Exception e)
            {
                Log.Info($"formation recache: the end's patches failed ({e.GetType().Name}: {e.Message}); native's removal kept");
                return false;
            }
            LastInMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            timed?.Add($"the end's patches in {LastInMs:F1} ms");
            return true;
        }

        /// <summary>battle_end_batch=3: the two prefixes taken out again after the fight's end.</summary>
        /// <summary>battle_end_patch_early: the drop the end scheduled, run at the next tick's start (OpenWorldBattles.OnMissionTick).</summary>
        public static bool DropPending;

        public static void ScheduleDrop()
        {
            if (_lazyIn) DropPending = true;
        }

        public static void DropPendingTick()
        {
            if (!DropPending) return;
            DropPending = false;
            DropEndPatches(null);
            Log.Info($"formation recache: the end's patches out {LastOutMs:F1} ms, the tick after the end{(LastOutOk ? "" : " -- FAILED (left in)")}");
        }

        /// <summary>The world closing: the end's patches out now, whatever was scheduled.</summary>
        public static void DropAtWorldEnd()
        {
            DropPending = false;
            if (!_lazyIn) return;
            DropEndPatches(null);
            Log.Info($"formation recache: the end's patches out at the world's end ({LastOutMs:F1} ms){(LastOutOk ? "" : " -- FAILED")}");
        }

        public static void DropEndPatches(List<string> timed)
        {
            if (!_lazyIn) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            LastOutOk = true;
            try
            {
                _harmony.Unpatch(_changedMethod, AccessTools.Method(typeof(FormationRecache), nameof(RecachePrefix)));
                _harmony.Unpatch(_endMethod, AccessTools.Method(typeof(FormationRecache), nameof(BatchEndPrefix)));
            }
            catch (Exception e)
            {
                // (Left in, they cost a flag read a call -- _inBatch is closed -- until the next end takes them out again.)
                LastOutOk = false;
                Log.Info($"formation recache: taking the end's patches out failed ({e.GetType().Name}: {e.Message})");
            }
            _lazyIn = !LastOutOk;
            Active = !LastOutOk;
            LastOutMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            timed?.Add($"the end's patches out {LastOutMs:F1} ms{(LastOutOk ? "" : " (FAILED)")}");
        }

        private static void PatchTick(Harmony h)
        {
            var tick = AccessTools.Method(typeof(MissionAgentPanicHandler), nameof(MissionAgentPanicHandler.OnPreMissionTick));
            h.Patch(tick, prefix: new HarmonyMethod(typeof(FormationRecache), nameof(BatchEnter)), finalizer: new HarmonyMethod(typeof(FormationRecache), nameof(BatchLeave)));
            GameplayHost.Patched.Add("MissionAgentPanicHandler.OnPreMissionTick (formation recache)");
            TickPatched = true;
        }

        /// <summary>Before the panic handler's tick: how many calls each of its formations will make. Each panicked man counts once
        /// (Agent.OnFleeing leaves his formation once: the second time it is null), under the formation he is in now, and only if
        /// the handler opens a batch on that formation (a man moved to another formation since he panicked leaves one with no batch:
        /// native runs its whole method there, form order and all).</summary>
        private static void BatchEnter(MissionAgentPanicHandler __instance)
        {
            try
            {
                if (_inBatch) BatchLeave();
                if (!BattleSettings.FormationRecacheOnce) return;   // (in for battle_end_batch=2 alone: the panic handler's batches stay native's)
                List<Agent> agents = _agents(__instance);
                List<Formation> formations = _formations(__instance);
                // (Two men or fewer: every call is a last or a second to last.)
                if (agents == null || formations == null || agents.Count <= 2 || formations.Count == 0) return;
                for (int i = 0; i < formations.Count; i++)
                {
                    Formation f = formations[i];
                    if (f == null || Tallies.ContainsKey(f)) continue;
                    Tally t = Pool.Count > 0 ? Pool.Pop() : new Tally();
                    t.Left = 0; t.Seen = false; t.Dirty = false; t.CentreStale = false;
                    Tallies[f] = t;
                }
                for (int i = 0; i < agents.Count; i++)
                {
                    Agent a = agents[i];
                    if (a == null || !Counted.Add(a)) continue;
                    Formation f = a.Formation;
                    if (f != null && Tallies.TryGetValue(f, out Tally t)) t.Left++;
                }
                Counted.Clear();
                _thread = Environment.CurrentManagedThreadId;
                _inBatch = true;
                Batches++;
                if (!_firstLogged)
                {
                    _firstLogged = true;
                    Log.Info($"formation recache: the first batch -- {agents.Count} panicked men, {Tallies.Count} formations counted");
                }
            }
            catch (Exception e)
            {
                // Nothing counted, nothing skipped: native's own run.
                _inBatch = false;
                Tallies.Clear();
                Counted.Clear();
                if (!_firstLogged) { _firstLogged = true; Log.Info("formation recache: the count threw, native's run kept -- " + e.Message); }
            }
        }

        /// <summary>Formation.OnUnitAddedOrRemoved. Outside the panic handler's tick: one flag read, then native's method.</summary>
        private static bool RecachePrefix(Formation __instance)
        {
            ChangedCalls++;
            if (!_inBatch) return true;
            if (_flushing || Environment.CurrentManagedThreadId != _thread) return true;
            if (!Tallies.TryGetValue(__instance, out Tally t)) return true;
            Calls++;
            int left = --t.Left;
            // The second to last, the last, and any call past the count (the arrangement's own, after its gaps are filled): native's
            // method. So is a call with the formation's batch not open (native would reapply the form order there).
            if (left <= 1 || !_postponed(__instance))
            {
                t.Seen = true; t.Dirty = false; t.CentreStale = false;
                Whole++;
                return true;
            }
            if (!t.Seen)
            {
                // The batch's first: the centre pass alone. It is the one that writes the velocity (the time since the last centre
                // pass is over zero only now), and it leaves the pass's own time stamp at this tick.
                t.Seen = true;
                _centre(__instance);
                t.CentreStale = false;
                CentreOnly++;
            }
            else
            {
                t.CentreStale = true;
                Skipped++;
            }
            t.Dirty = true;
            _countChanged(__instance)?.Invoke(__instance);   // native's last line: the order bar's troop count
            return false;
        }

        /// <summary>Formation.OnBatchUnitRemovalEnd, before the arrangement fills its gaps (the state native's last per-man pass saw).
        /// A formation the count left stale (fewer calls than counted) gets native's method once; every later call runs native's.</summary>
        private static void BatchEndPrefix(Formation __instance)
        {
            BatchEndCalls++;
            if (!_inBatch || Environment.CurrentManagedThreadId != _thread) return;
            if (!Tallies.TryGetValue(__instance, out Tally t)) return;
            BatchEnds++;
            if (t.Left > 0) CountsTooHigh++;
            else CallsPastCount += -t.Left;
            t.Left = 0;
            if (!t.Dirty) return;
            t.Dirty = false; t.CentreStale = false;
            SafetyFlushes++;
            _flushing = true;
            try { __instance.OnUnitAddedOrRemoved(); }
            finally { _flushing = false; }
        }

        /// <summary>The panic handler's tick is over, however it ended: no flag, no tally and no stale formation is left behind.</summary>
        private static void BatchLeave()
        {
            if (!_inBatch) return;
            _inBatch = false;
            foreach (KeyValuePair<Formation, Tally> kv in Tallies)
            {
                if (kv.Value.Dirty)
                {
                    LateFlushes++;
                    try { kv.Key.OnUnitAddedOrRemoved(); } catch (Exception) { }
                }
                Pool.Push(kv.Value);
            }
            Tallies.Clear();
        }

        /// <summary>battle_end_batch=2 (G3 11-12): the player fight's end (FieldTeamAI.End) takes every man out of an enemy formation,
        /// inside native's batch it opened first (Formation.OnBatchUnitRemovalStart). Counted as a panic batch is: each of the
        /// formation's men once (its CountOfUnits now, all of them leaving). The same rules then hold -- the first call the centre pass
        /// alone, the second to last and the last native's method whole, a call past the count native's, a count too high closed at the
        /// batch end -- and <see cref="CloseRemoval"/> (after the batch end) flushes and clears whatever is left. False: nothing
        /// opened (patches not in, another batch open, another thread, two men or fewer): native's run.</summary>
        public static bool OpenRemoval(Formation f, int men)
        {
            if (!Active || _inBatch || f == null || men <= 2) return false;
            try
            {
                Tally t = Pool.Count > 0 ? Pool.Pop() : new Tally();
                t.Left = men; t.Seen = false; t.Dirty = false; t.CentreStale = false;
                Tallies[f] = t;
                _thread = Environment.CurrentManagedThreadId;
                _inBatch = true;
                Batches++;
                return true;
            }
            catch (Exception)
            {
                _inBatch = false;
                Tallies.Clear();
                return false;
            }
        }

        /// <summary>After the formation's batch end: the scope <see cref="OpenRemoval"/> opened is closed (a stale formation flushed).</summary>
        public static void CloseRemoval() => BatchLeave();

        /// <summary>For a reader inside the batch (OpenWorldFlee.FleePosition reads the enemy formations' median): a formation whose
        /// centre pass was skipped since its last one gets it now -- the centre of the men it has, which is what native's pass at the
        /// last removal left. No time has passed since the batch's first pass, so the velocity is not touched. Outside a batch: one
        /// flag read.</summary>
        public static void FreshMedian(Formation f)
        {
            if (!_inBatch) return;
            if (f == null || Environment.CurrentManagedThreadId != _thread) return;
            if (!Tallies.TryGetValue(f, out Tally t) || !t.CentreStale) return;
            _centre(f);
            t.CentreStale = false;
            CentreRefreshes++;
        }

        /// <summary>One line for a test's report (the run's totals so far).</summary>
        public static string Report() =>
            $"formation_recache_once ({Status}): {Batches} batches, {Calls} calls from their formations -- native's method whole {Whole}, the centre pass alone {CentreOnly}, " +
            $"skipped {Skipped}; batch ends seen {BatchEnds}, counts too high {CountsTooHigh}, safety flushes {SafetyFlushes}, late flushes {LateFlushes}, " +
            $"calls past the count {CallsPastCount}, centre passes for a reader {CentreRefreshes}";
    }
}
