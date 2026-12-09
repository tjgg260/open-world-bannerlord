using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// charge_line_fast (default 0, G3 11-12): native's LineFormation.WidenFormation with the same result for less work. chargediag2
    /// (20261112_033926): the charge's SetArrangementOrder(Line) on 744 men from the march column = 130 ms, WidenFormation 116 of it:
    /// the men shifted forward 67 ms (a search per gap 52, the unit list rebuilt after every one of 744 moves 14) and every slot's
    /// ground look-up 45 ms, run 60 times -- once for each empty rear rank its last loop drops one at a time.
    /// <para>1 = two levers inside WidenFormation, each leaving the line as native's does (the same slots, the same men in them, the
    /// same availability and position arrays):</para>
    /// <list type="bullet">
    /// <item>the unit list rebuilt once after ShiftUnitsForwardsForWideningFormation (PostponeReconstructUnitsFromUnits2D round it, as
    /// native's own ShiftUnitsBackwardsForNarrowingFormation does): the shift's search reads the 2D grid only, never the list;</item>
    /// <item>WidenFormation's trailing <c>while (RankCount &gt; 1 &amp;&amp; IsRankEmpty(RankCount - 1)) Shorten();</c> as one
    /// ShortenFormation(this, 0, k) for its k trailing empty ranks (a transpiler on WidenFormation alone: the other Shorten calls,
    /// FillInTheGaps' mid-loop one among them, stay native's): the same rows are kept and one ground look-up runs on the final grid.</item>
    /// </list>
    /// Not for a formation holding the player's own unit (Formation.TryRelocatePlayerUnit reads the unit list on each shape change), nor
    /// off the main thread: native's method there. The search itself (52 ms) is left as it is.
    /// <para>2 = the levers with read-only checks (the coordinator's rule after a restore-based verify crashed the load twice --
    /// it rewrote live formation arrays that native workers read): (i) every read of a line's unit list while its shift runs postponed
    /// is counted (LineFormation.GetAllUnits / UnitCount / GetPlayerUnit; the main thread's and any other's apart) -- expected 0, so
    /// nothing saw the list the levers rebuild late; (ii) after the one-shot shorten, native's own BatchUnitPositions is called into
    /// SCRATCH copies of the availability and position arrays on the same final shape and the copies are compared slot by slot with
    /// the live arrays -- expected 0 differing slots, so the one look-up is the fixed point native's last of its k look-ups reached; the
    /// live arrays are never written; (iii) each widening of 100 men or more logs a man -> slot hash (informational: two runs' lines
    /// differ in men and ground, so it proves nothing across runs).</para>
    /// </summary>
    public static class ChargeLineFast
    {
        public static bool Active { get; private set; }
        public static string Status { get; private set; } = "not applied";
        /// <summary>The run's counts (main thread): WidenFormation calls with the switch on; native's for a player's formation; the
        /// trailing shortens done in one; the ranks they dropped; the shifts with one rebuild.</summary>
        public static int Calls, Gated, Shortens, RanksDropped, Rebuilds;
        /// <summary>Level 2's checks: unit-list reads during a postponed shift (main / other threads); the fixed-point checks run, the slots
        /// that differed in them, the checks native's call declined (it returned false), the checks that threw.</summary>
        public static int StaleReads, OtherThreadReads, FixedPointChecks, FixedPointDiffSlots, FixedPointDeclined, FixedPointFailed;

        // Per thread: a worker's own widening (team AI ticks there) never sees the main thread's flags; the prefix sends it native's way.
        [ThreadStatic] private static bool _lever;
        // The line whose shift runs postponed now (any thread may read its list meanwhile: counted).
        private static volatile LineFormation _shifting;
        private static int _readsAtWiden, _otherAtWiden, _diffAtWiden;
        private static Action<LineFormation> _shorten, _reconstruct;
        private static Action<LineFormation, int, int> _shortenFormation;
        private static Func<LineFormation, int, bool> _isRankEmpty;
        private static AccessTools.FieldRef<LineFormation, IFormation> _owner;
        private static AccessTools.FieldRef<LineFormation, MBList2D<IFormationUnit>> _units2D;
        private static AccessTools.FieldRef<LineFormation, MBList2D<int>> _avail;
        private static AccessTools.FieldRef<LineFormation, MBList2D<WorldPosition>> _positions;
        private static FieldInfo _orderedIndices, _orderedLocals;
        private static MethodInfo _batchUnitPositions;
        // (ii)'s scratch arrays: kept here, so nothing collects them while native's call has them.
        private static MBList2D<int> _scratchAvail;
        private static MBList2D<WorldPosition> _scratchPositions;

        /// <summary>GameplayHost.ApplyPatches; and AutoTest's first tick for a set:charge_line_fast=N on the mode line (both at the main menu,
        /// with no world and no workers up).</summary>
        public static void Apply(Harmony h)
        {
            if (Active || h == null || BattleSettings.ChargeLineFastLevel <= 0) return;
            try
            {
                Type lf = typeof(LineFormation);
                MethodInfo widen = AccessTools.Method(lf, "WidenFormation", new[] { lf, typeof(int), typeof(int) });
                MethodInfo shift = AccessTools.Method(lf, "ShiftUnitsForwardsForWideningFormation", new[] { lf });
                MethodInfo shorten = AccessTools.Method(lf, "Shorten", Type.EmptyTypes);
                MethodInfo shortenFormation = AccessTools.Method(lf, "ShortenFormation", new[] { lf, typeof(int), typeof(int) });
                MethodInfo reconstruct = AccessTools.Method(lf, "ReconstructUnitsFromUnits2D", Type.EmptyTypes);
                MethodInfo isRankEmpty = AccessTools.Method(lf, "IsRankEmpty", new[] { typeof(int) });
                string missing = widen == null ? "WidenFormation" : shift == null ? "ShiftUnitsForwardsForWideningFormation" : shorten == null ? "Shorten"
                    : shortenFormation == null ? "ShortenFormation" : reconstruct == null ? "ReconstructUnitsFromUnits2D" : isRankEmpty == null ? "IsRankEmpty" : null;
                if (missing != null)
                {
                    Status = $"not patched: LineFormation.{missing} not found";
                    GameplayHost.PatchFailures.Add("charge line fast: " + Status);
                    Log.Info("charge line fast: " + Status);
                    return;
                }
                _shorten = AccessTools.MethodDelegate<Action<LineFormation>>(shorten);
                _reconstruct = AccessTools.MethodDelegate<Action<LineFormation>>(reconstruct);
                _shortenFormation = AccessTools.MethodDelegate<Action<LineFormation, int, int>>(shortenFormation);
                _isRankEmpty = AccessTools.MethodDelegate<Func<LineFormation, int, bool>>(isRankEmpty);
                _owner = AccessTools.FieldRefAccess<LineFormation, IFormation>("owner");
                _units2D = AccessTools.FieldRefAccess<LineFormation, MBList2D<IFormationUnit>>("_units2D");
                _avail = AccessTools.FieldRefAccess<LineFormation, MBList2D<int>>("UnitPositionAvailabilities");
                _positions = AccessTools.FieldRefAccess<LineFormation, MBList2D<WorldPosition>>("_globalPositions");
                _orderedIndices = AccessTools.Field(lf, "_cachedOrderedUnitPositionIndices");
                _orderedLocals = AccessTools.Field(lf, "_cachedOrderedLocalPositions");
                _batchUnitPositions = typeof(IFormation).GetMethods().FirstOrDefault(m => m.Name == "BatchUnitPositions" && m.GetParameters().Length == 6);
                // The shift first (it does nothing without _lever), then the widening's own prefix, postfix and its Shorten call.
                h.Patch(shift, prefix: new HarmonyMethod(typeof(ChargeLineFast), nameof(ShiftPrefix)), finalizer: new HarmonyMethod(typeof(ChargeLineFast), nameof(ShiftFinalizer)));
                GameplayHost.Patched.Add("LineFormation.ShiftUnitsForwardsForWideningFormation (charge line fast)");
                h.Patch(widen, prefix: new HarmonyMethod(typeof(ChargeLineFast), nameof(WidenPrefix)), postfix: new HarmonyMethod(typeof(ChargeLineFast), nameof(WidenPostfix)),
                        transpiler: new HarmonyMethod(typeof(ChargeLineFast), nameof(WidenTranspiler)), finalizer: new HarmonyMethod(typeof(ChargeLineFast), nameof(WidenFinalizer)));
                GameplayHost.Patched.Add("LineFormation.WidenFormation (charge line fast)");
                string checks = "";
                if (BattleSettings.ChargeLineFastLevel >= 2)
                {
                    // (i): the unit list's readers, counted only for the line whose shift is postponed.
                    var reader = new HarmonyMethod(typeof(ChargeLineFast), nameof(ReaderPrefix));
                    int readers = 0;
                    foreach (MethodInfo m in new[] { AccessTools.Method(lf, "GetAllUnits", Type.EmptyTypes), AccessTools.PropertyGetter(lf, "UnitCount"),
                                                     AccessTools.Method(lf, "GetPlayerUnit", Type.EmptyTypes) })
                    {
                        if (m == null) continue;
                        h.Patch(m, prefix: reader);
                        readers++;
                    }
                    checks = $"; checks: {readers} unit-list readers counted, the fixed point via {(_batchUnitPositions != null && _orderedIndices != null && _orderedLocals != null ? "IFormation.BatchUnitPositions into scratch copies" : "NOTHING (BatchUnitPositions or the ordered lists not found)")}";
                }
                Active = true;
                Status = $"in (level {BattleSettings.ChargeLineFastLevel}): a widening line rebuilds its unit list once after its shift and drops its trailing empty ranks in one{checks}";
                Log.Info("charge line fast: " + Status);
            }
            catch (Exception e)
            {
                Status = "not patched: " + e.Message;
                GameplayHost.PatchFailures.Add("charge line fast: " + e.Message);
                Log.Info("charge line fast: " + Status);
            }
        }

        public static void ApplyLate() => Apply(GameplayHost.Harmony);

        /// <summary>WidenFormation's own call to Shorten() becomes a call to <see cref="ShortenTrailing"/>; nothing else changes.</summary>
        private static IEnumerable<CodeInstruction> WidenTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo shorten = AccessTools.Method(typeof(LineFormation), "Shorten", Type.EmptyTypes);
            MethodInfo ours = AccessTools.Method(typeof(ChargeLineFast), nameof(ShortenTrailing));
            int replaced = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && m == shorten)
                {
                    replaced++;
                    yield return new CodeInstruction(OpCodes.Call, ours) { labels = ci.labels, blocks = ci.blocks };
                    continue;
                }
                yield return ci;
            }
            if (replaced != 1) Log.Info($"charge line fast: WidenFormation had {replaced} Shorten calls (1 expected); the others, if any, are ours too");
        }

        /// <summary>WidenFormation's trailing loop: with the levers on, all its trailing empty ranks in one ShortenFormation call (the
        /// loop's own test then ends it); else native's Shorten. Level 2: then (ii), read-only.</summary>
        public static void ShortenTrailing(LineFormation f)
        {
            if (!_lever) { _shorten(f); return; }
            int ranks = f.RankCount, k = 1;
            while (ranks - k > 1 && _isRankEmpty(f, ranks - 1 - k)) k++;
            _shortenFormation(f, 0, k);
            Shortens++;
            RanksDropped += k;
            if (BattleSettings.ChargeLineFastLevel >= 2) FixedPointCheck(f);
        }

        /// <summary>(ii): native's own BatchUnitPositions on the line's final shape, into scratch copies (never the live arrays), compared
        /// slot by slot with what the one-shot shorten's look-up left in the live arrays.</summary>
        private static void FixedPointCheck(LineFormation f)
        {
            if (_batchUnitPositions == null || _orderedIndices == null || _orderedLocals == null) return;
            try
            {
                MBList2D<int> live = _avail(f);
                MBList2D<WorldPosition> livePos = _positions(f);
                int files = live.Count1, ranks = live.Count2;
                if (_scratchAvail == null) { _scratchAvail = new MBList2D<int>(files, ranks); _scratchPositions = new MBList2D<WorldPosition>(files, ranks); }
                _scratchAvail.ResetWithNewCount(files, ranks);
                _scratchPositions.ResetWithNewCount(files, ranks);
                for (int i = 0; i < files; i++)
                    for (int j = 0; j < ranks; j++)
                    {
                        _scratchAvail[i, j] = live[i, j];
                        if (i < livePos.Count1 && j < livePos.Count2) _scratchPositions[i, j] = livePos[i, j];
                    }
                object ok = _batchUnitPositions.Invoke(_owner(f), new object[] { _orderedIndices.GetValue(f), _orderedLocals.GetValue(f), _scratchAvail, _scratchPositions, files, ranks });
                if (!(ok is bool b) || !b) { FixedPointDeclined++; return; }
                FixedPointChecks++;
                int d = 0;
                for (int i = 0; i < files; i++)
                    for (int j = 0; j < ranks; j++)
                    {
                        if (_scratchAvail[i, j] != live[i, j]) { d++; continue; }
                        if (i >= livePos.Count1 || j >= livePos.Count2) continue;
                        if ((_scratchPositions[i, j].AsVec2 - livePos[i, j].AsVec2).LengthSquared > 1e-6f || _scratchPositions[i, j].GetNavMesh() != livePos[i, j].GetNavMesh()) d++;
                    }
                FixedPointDiffSlots += d;
            }
            catch (Exception e)
            {
                if (FixedPointFailed++ < 3) Log.Info($"charge line fast: the fixed-point check threw {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
            }
        }

        private static void ShiftPrefix(LineFormation formation, out bool __state)
        {
            __state = false;
            if (!_lever || formation.PostponeReconstructUnitsFromUnits2D) return;
            formation.PostponeReconstructUnitsFromUnits2D = true;
            _shifting = formation;
            __state = true;
        }

        private static Exception ShiftFinalizer(Exception __exception, LineFormation formation, bool __state)
        {
            if (__state)
            {
                _shifting = null;
                formation.PostponeReconstructUnitsFromUnits2D = false;
                _reconstruct(formation);
                Rebuilds++;
            }
            return __exception;
        }

        /// <summary>(i): a read of the unit list of the line whose shift runs postponed.</summary>
        private static void ReaderPrefix(LineFormation __instance)
        {
            if (!ReferenceEquals(__instance, _shifting)) return;
            if (MainThread.IsMain) StaleReads++;
            else Interlocked.Increment(ref OtherThreadReads);
        }

        private static bool WidenPrefix(LineFormation formation)
        {
            _lever = false;
            int level = BattleSettings.ChargeLineFastLevel;
            // (MainThread.IsMain, not a thread id taken in Apply: from the profile Apply runs at the module's load, on thread 3,
            // and the game loop is on another -- so until 11-12 the shipped level 1 sent every widening native's way.)
            if (level <= 0 || !MainThread.IsMain) return true;
            if (!(_owner(formation) is Formation owner) || owner.HasPlayerControlledTroop || owner.IsPlayerTroopInFormation) { Gated++; return true; }
            Calls++;
            _lever = true;
            _readsAtWiden = StaleReads; _otherAtWiden = OtherThreadReads; _diffAtWiden = FixedPointDiffSlots;
            return true;
        }

        /// <summary>(iii) and the call's own counts, for a widening of 100 men or more (level 2, the levers' calls).</summary>
        private static void WidenPostfix(LineFormation formation, int fileCountFromLeftFlank, int fileCountFromRightFlank)
        {
            if (!_lever || BattleSettings.ChargeLineFastLevel < 2) return;
            try
            {
                MBList2D<IFormationUnit> u = _units2D(formation);
                int men = 0;
                uint hash = 2166136261u;
                for (int i = 0; i < u.Count1; i++)
                    for (int j = 0; j < u.Count2; j++)
                    {
                        IFormationUnit x = u[i, j];
                        if (x == null) continue;
                        men++;
                        int id = x is Agent a ? a.Index : x.GetHashCode();
                        hash = (hash ^ (uint)id) * 16777619u;
                        hash = (hash ^ (uint)i) * 16777619u;
                        hash = (hash ^ (uint)j) * 16777619u;
                    }
                if (men < 100) return;
                Log.Info($"charge line fast: a line of {men} men widened by {fileCountFromLeftFlank}+{fileCountFromRightFlank} files to {u.Count1} x {u.Count2}; man -> slot hash 0x{hash:X8}; " +
                         $"this widening: unit-list reads while postponed {StaleReads - _readsAtWiden} (other threads {OtherThreadReads - _otherAtWiden}), fixed-point slots differing {FixedPointDiffSlots - _diffAtWiden}");
            }
            catch (Exception) { }
        }

        private static Exception WidenFinalizer(Exception __exception)
        {
            _lever = false;
            return __exception;
        }

        /// <summary>One line for a test's report (the run's totals so far).</summary>
        public static string Report() =>
            $"charge_line_fast={BattleSettings.ChargeLineFastLevel} ({Status}): {Calls} widenings ({Gated} native: the player's formation), " +
            $"{Shortens} trailing shortens in one ({RanksDropped} ranks), {Rebuilds} shifts with one rebuild" +
            (BattleSettings.ChargeLineFastLevel >= 2 ? $"; checks: unit-list reads while postponed {StaleReads} (other threads {OtherThreadReads}); fixed point {FixedPointChecks} checked, " +
                                                       $"{FixedPointDiffSlots} slots differing, {FixedPointDeclined} declined by native, {FixedPointFailed} failed" : "");
    }
}
