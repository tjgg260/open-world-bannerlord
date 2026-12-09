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
    /// frame_change_fast (default 0, G3 11-12): native's LineFormation.OnFormationFrameChanged with the same result for less work -- the
    /// line's re-fit after a widening by an odd number of files, a deforming width change, a narrowing, or a moved order position.
    /// chfasttwod (charge_line_fast=2, the charge's odd path): OnFormationFrameChanged 79 ms on ~750 men, of it the ground look-up
    /// 49 ms over 60 calls (FillInTheGapsOfFile's trailing loop drops the empty rear ranks one at a time, each with its own look-up),
    /// the unit list rebuilt after every one of ~1,600 relocations (Reconstruct 24 ms).
    /// <para>1 = the same two levers as charge_line_fast, here, each leaving the line as native's does (the same slots, the same men in
    /// them, the same availability and position arrays):</para>
    /// <list type="bullet">
    /// <item>the unit list rebuilt late: PostponeReconstructUnitsFromUnits2D from the call's start (after its first look-up) through
    /// the relocations of ShiftUnitsBackwardsForNewUnavailableUnitPositions and FillInTheGapsOfFile, flushed (one rebuild) at the first
    /// TryReaddingUnpositionedUnits on the line -- it removes and adds units and then calls Formation.OnUnitAddedOrRemoved, which reads
    /// the list -- and again round FillInTheGapsOfMiddleRanks (flushed when it returns); the readding itself and the
    /// OnUnitAddedOrRemoved after it run native's way on a fresh list;</item>
    /// <item>FillInTheGapsOfFile's trailing <c>while (RankCount &gt; 1 &amp;&amp; IsRankEmpty(RankCount - 1)) Shorten();</c> as one
    /// ShortenFormation(f, 0, k) for its k trailing empty ranks, only inside the call before its readding (IsRankEmpty reads the 2D grid
    /// alone, so k is the loop's count; the rows kept are the same; one ground look-up on the final shape). Every other Shorten --
    /// FillInTheGapsOfMiddleRanks' mid-loop one among them -- stays native's.</item>
    /// </list>
    /// Not for a formation holding the player's own unit (Formation.TryRelocatePlayerUnit reads the list on each shape change), nor off
    /// the main thread, nor on a line already postponed when the call starts (native's own narrowing shift, a nested call): native's
    /// method there. A nested call on the same line meets a flushed list (the flush comes before any readding).
    /// <para>2 = the levers with read-only checks, as charge_line_fast=2: (i) every read of the line's unit list while its rebuild is
    /// postponed is counted (GetAllUnits, both overloads; UnitCount; PositionedUnitCount; GetUnitCountWithOverride; GetPlayerUnit;
    /// GetLastUnit; the main thread's and any other's apart) -- expected 0; (ii) after each one-shot shorten native's own
    /// BatchUnitPositions runs into SCRATCH copies of the availability and position arrays on the same final shape, compared slot by
    /// slot with the live ones -- expected 0 differing; the live arrays are never written; (iii) the rebuilds skipped are counted, and a
    /// frame change of 100 men or more that saved work logs a man -> slot hash (informational).</para>
    /// </summary>
    public static class FrameChangeFast
    {
        public static bool Active { get; private set; }
        public static string Status { get; private set; } = "not applied";
        /// <summary>The run's counts (main thread): frame changes with the levers; native's for a player's formation; native's for a line
        /// already postponed at the call; the flushes (one rebuild each); the middle-ranks phases postponed; the one-shot trailing shortens,
        /// the ranks they dropped and the look-ups they saved.</summary>
        public static int Calls, Gated, Nested, Flushes, Middles, Shortens, RanksDropped, LookupsSaved;
        /// <summary>Level 2's checks: rebuilds skipped while postponed; unit-list reads while postponed (main / other threads); the
        /// fixed-point checks run, the slots that differed, the checks native's call declined, the checks that threw.</summary>
        public static int RebuildsSkipped, StaleReads, OtherThreadReads, FixedPointChecks, FixedPointDiffSlots, FixedPointDeclined, FixedPointFailed;
        /// <summary>Level 2, each main-thread read while postponed, against the list native's would hold at that moment (the grid in
        /// ReconstructUnitsFromUnits2D's order, then the unpositioned): the same list; the same men in another order; other men.</summary>
        public static int ReadsSameList, ReadsSameSet, ReadsOtherSet;

        // The line whose rebuild we postpone now (any thread may read its list meanwhile: counted).
        private static volatile LineFormation _framing;
        // Per thread: the line whose trailing shortens go in one (from the call's start to its first readding), and the line whose
        // middle-ranks phase is ours (set at the start, taken by the wrapper).
        [ThreadStatic] private static LineFormation _shortenFor;
        [ThreadStatic] private static LineFormation _middleFor;
        private static bool _middleWrapped, _fileWrapped;
        private static int _logged;
        private static int _readsAtCall, _otherAtCall, _diffAtCall, _skippedAtCall, _shortensAtCall, _savedAtCall, _sameListAtCall, _sameSetAtCall, _otherSetAtCall;
        private static Action<LineFormation> _shorten, _reconstruct;
        private static Action<LineFormation, int, int> _shortenFormation;
        private static Action<LineFormation, List<IFormationUnit>> _middleRanks;
        private static Func<LineFormation, int, bool> _isRankEmpty;
        private static AccessTools.FieldRef<LineFormation, IFormation> _owner;
        private static AccessTools.FieldRef<LineFormation, MBList2D<IFormationUnit>> _units2D;
        private static AccessTools.FieldRef<LineFormation, MBList2D<int>> _avail;
        private static AccessTools.FieldRef<LineFormation, MBList2D<WorldPosition>> _positions;
        private static FieldInfo _orderedIndices, _orderedLocals;
        private static MethodInfo _batchUnitPositions;
        private static MBList2D<int> _scratchAvail;
        private static MBList2D<WorldPosition> _scratchPositions;
        private static AccessTools.FieldRef<LineFormation, MBList<IFormationUnit>> _allUnits, _unpositioned;
        private static readonly List<IFormationUnit> _fresh = new List<IFormationUnit>();
        private static readonly HashSet<IFormationUnit> _freshSet = new HashSet<IFormationUnit>();
        private static readonly Dictionary<string, int> _readsBy = new Dictionary<string, int>();
        private static int _readLines;

        /// <summary>GameplayHost.ApplyPatches; and AutoTest's first tick for a set:frame_change_fast=N on the mode line (both on the main
        /// thread, before any fight).</summary>
        public static void Apply(Harmony h)
        {
            if (Active || h == null || BattleSettings.FrameChangeFastLevel <= 0) return;
            try
            {
                Type lf = typeof(LineFormation);
                MethodInfo frame = AccessTools.Method(lf, "OnFormationFrameChanged", new[] { typeof(bool) });
                MethodInfo readd = AccessTools.Method(lf, "TryReaddingUnpositionedUnits", Type.EmptyTypes);
                MethodInfo file = AccessTools.Method(lf, "FillInTheGapsOfFile", new[] { lf, typeof(int), typeof(int), typeof(bool) });
                MethodInfo middle = AccessTools.Method(lf, "FillInTheGapsOfMiddleRanks", new[] { lf, typeof(List<IFormationUnit>) });
                MethodInfo shorten = AccessTools.Method(lf, "Shorten", Type.EmptyTypes);
                MethodInfo shortenFormation = AccessTools.Method(lf, "ShortenFormation", new[] { lf, typeof(int), typeof(int) });
                MethodInfo reconstruct = AccessTools.Method(lf, "ReconstructUnitsFromUnits2D", Type.EmptyTypes);
                MethodInfo isRankEmpty = AccessTools.Method(lf, "IsRankEmpty", new[] { typeof(int) });
                string missing = frame == null ? "OnFormationFrameChanged" : readd == null ? "TryReaddingUnpositionedUnits" : file == null ? "FillInTheGapsOfFile"
                    : middle == null ? "FillInTheGapsOfMiddleRanks" : shorten == null ? "Shorten" : shortenFormation == null ? "ShortenFormation"
                    : reconstruct == null ? "ReconstructUnitsFromUnits2D" : isRankEmpty == null ? "IsRankEmpty" : null;
                if (missing != null)
                {
                    Status = $"not patched: LineFormation.{missing} not found";
                    GameplayHost.PatchFailures.Add("frame change fast: " + Status);
                    Log.Info("frame change fast: " + Status);
                    return;
                }
                _shorten = AccessTools.MethodDelegate<Action<LineFormation>>(shorten);
                _reconstruct = AccessTools.MethodDelegate<Action<LineFormation>>(reconstruct);
                _shortenFormation = AccessTools.MethodDelegate<Action<LineFormation, int, int>>(shortenFormation);
                _middleRanks = AccessTools.MethodDelegate<Action<LineFormation, List<IFormationUnit>>>(middle);
                _isRankEmpty = AccessTools.MethodDelegate<Func<LineFormation, int, bool>>(isRankEmpty);
                _owner = AccessTools.FieldRefAccess<LineFormation, IFormation>("owner");
                _units2D = AccessTools.FieldRefAccess<LineFormation, MBList2D<IFormationUnit>>("_units2D");
                _avail = AccessTools.FieldRefAccess<LineFormation, MBList2D<int>>("UnitPositionAvailabilities");
                _positions = AccessTools.FieldRefAccess<LineFormation, MBList2D<WorldPosition>>("_globalPositions");
                _allUnits = AccessTools.FieldRefAccess<LineFormation, MBList<IFormationUnit>>("_allUnits");
                _unpositioned = AccessTools.FieldRefAccess<LineFormation, MBList<IFormationUnit>>("_unpositionedUnits");
                _orderedIndices = AccessTools.Field(lf, "_cachedOrderedUnitPositionIndices");
                _orderedLocals = AccessTools.Field(lf, "_cachedOrderedLocalPositions");
                _batchUnitPositions = typeof(IFormation).GetMethods().FirstOrDefault(m => m.Name == "BatchUnitPositions" && m.GetParameters().Length == 6);
                // The inner ones first (each does nothing until the frame change's prefix has set its line), then the frame change.
                h.Patch(readd, prefix: new HarmonyMethod(typeof(FrameChangeFast), nameof(ReaddPrefix)));
                GameplayHost.Patched.Add("LineFormation.TryReaddingUnpositionedUnits (frame change fast)");
                h.Patch(file, transpiler: new HarmonyMethod(typeof(FrameChangeFast), nameof(FileTranspiler)));
                GameplayHost.Patched.Add("LineFormation.FillInTheGapsOfFile (frame change fast)");
                h.Patch(frame, prefix: new HarmonyMethod(typeof(FrameChangeFast), nameof(FramePrefix)), postfix: new HarmonyMethod(typeof(FrameChangeFast), nameof(FramePostfix)),
                        transpiler: new HarmonyMethod(typeof(FrameChangeFast), nameof(FrameTranspiler)), finalizer: new HarmonyMethod(typeof(FrameChangeFast), nameof(FrameFinalizer)));
                GameplayHost.Patched.Add("LineFormation.OnFormationFrameChanged (frame change fast)");
                string checks = "";
                if (BattleSettings.FrameChangeFastLevel >= 2)
                {
                    // (i): the unit list's readers (each read of _allUnits goes through one of these), counted only for the postponed line.
                    var reader = new HarmonyMethod(typeof(FrameChangeFast), nameof(ReaderPrefix));
                    int readers = 0;
                    var readerMethods = new List<MethodInfo>
                    {
                        AccessTools.Method(lf, "GetAllUnits", Type.EmptyTypes),
                        AccessTools.PropertyGetter(lf, "UnitCount"),
                        AccessTools.PropertyGetter(lf, "PositionedUnitCount"),
                        AccessTools.Method(lf, "GetUnitCountWithOverride", Type.EmptyTypes),
                        AccessTools.Method(lf, "GetPlayerUnit", Type.EmptyTypes),
                        AccessTools.Method(lf, "GetLastUnit", Type.EmptyTypes),
                    };
                    readerMethods.AddRange(AccessTools.GetDeclaredMethods(lf).Where(m => m.Name == "GetAllUnits" && m.GetParameters().Length == 1));
                    foreach (MethodInfo m in readerMethods)
                    {
                        if (m == null) continue;
                        h.Patch(m, prefix: reader);
                        readers++;
                    }
                    h.Patch(reconstruct, prefix: new HarmonyMethod(typeof(FrameChangeFast), nameof(ReconstructPrefix)));
                    checks = $"; checks: {readers} unit-list readers counted, the rebuilds skipped counted, the fixed point via " +
                             (_batchUnitPositions != null && _orderedIndices != null && _orderedLocals != null ? "IFormation.BatchUnitPositions into scratch copies" : "NOTHING (BatchUnitPositions or the ordered lists not found)");
                }
                Active = true;
                Status = $"in (level {BattleSettings.FrameChangeFastLevel}): a line's frame change rebuilds its unit list at its readding and after its middle ranks, " +
                         $"and drops its trailing empty ranks in one{(_middleWrapped ? "" : " (the middle-ranks phase NOT wrapped: native's)")}" +
                         $"{(_fileWrapped ? "" : " (the file's trailing shorten NOT wrapped: native's)")}{checks}";
                Log.Info("frame change fast: " + Status);
            }
            catch (Exception e)
            {
                Status = "not patched: " + e.Message;
                GameplayHost.PatchFailures.Add("frame change fast: " + e.Message);
                Log.Info("frame change fast: " + Status);
            }
        }

        public static void ApplyLate() => Apply(GameplayHost.Harmony);

        /// <summary>OnFormationFrameChanged's one call to FillInTheGapsOfMiddleRanks becomes <see cref="Middle"/>; nothing else changes.
        /// Any other count: the body left as it is (that phase native's).</summary>
        private static IEnumerable<CodeInstruction> FrameTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo middle = AccessTools.Method(typeof(LineFormation), "FillInTheGapsOfMiddleRanks", new[] { typeof(LineFormation), typeof(List<IFormationUnit>) });
            MethodInfo ours = AccessTools.Method(typeof(FrameChangeFast), nameof(Middle));
            List<CodeInstruction> list = instructions.ToList();
            int found = list.Count(ci => (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && m == middle);
            _middleWrapped = found == 1;
            if (!_middleWrapped)
            {
                Log.Info($"frame change fast: OnFormationFrameChanged has {found} FillInTheGapsOfMiddleRanks calls (1 expected); left native's");
                return list;
            }
            foreach (CodeInstruction ci in list)
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && m == middle)
                {
                    ci.opcode = OpCodes.Call;
                    ci.operand = ours;
                }
            return list;
        }

        /// <summary>FillInTheGapsOfFile's one call to Shorten (its trailing loop) becomes <see cref="FileShorten"/>; nothing else changes.</summary>
        private static IEnumerable<CodeInstruction> FileTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo shorten = AccessTools.Method(typeof(LineFormation), "Shorten", Type.EmptyTypes);
            MethodInfo ours = AccessTools.Method(typeof(FrameChangeFast), nameof(FileShorten));
            List<CodeInstruction> list = instructions.ToList();
            int found = list.Count(ci => (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && m == shorten);
            _fileWrapped = found == 1;
            if (!_fileWrapped)
            {
                Log.Info($"frame change fast: FillInTheGapsOfFile has {found} Shorten calls (1 expected); left native's");
                return list;
            }
            foreach (CodeInstruction ci in list)
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt) && ci.operand is MethodInfo m && m == shorten)
                {
                    ci.opcode = OpCodes.Call;
                    ci.operand = ours;
                }
            return list;
        }

        private static void FramePrefix(LineFormation __instance, out bool __state)
        {
            __state = false;
            if (BattleSettings.FrameChangeFastLevel <= 0 || !MainThread.IsMain) return;   // (not a thread id taken in Apply: see ChargeLineFast)
            if (!(_owner(__instance) is Formation owner) || owner.HasPlayerControlledTroop || owner.IsPlayerTroopInFormation) { Gated++; return; }
            if (__instance.PostponeReconstructUnitsFromUnits2D || _framing != null) { Nested++; return; }
            Calls++;
            _readsAtCall = StaleReads; _otherAtCall = OtherThreadReads; _diffAtCall = FixedPointDiffSlots;
            _skippedAtCall = RebuildsSkipped; _shortensAtCall = Shortens; _savedAtCall = LookupsSaved;
            _sameListAtCall = ReadsSameList; _sameSetAtCall = ReadsSameSet; _otherSetAtCall = ReadsOtherSet;
            // The call's first look-up (BatchUnitPositionAvailabilities) moves no unit: postponing from here is the same as after it.
            __instance.PostponeReconstructUnitsFromUnits2D = true;
            _framing = __instance;
            _shortenFor = __instance;
            _middleFor = __instance;
            __state = true;
        }

        /// <summary>One rebuild for the line we postponed (whatever set the flag since: a native narrowing shift clears it itself).</summary>
        private static void Flush(LineFormation f)
        {
            if (!ReferenceEquals(_framing, f)) return;
            _framing = null;
            f.PostponeReconstructUnitsFromUnits2D = false;
            _reconstruct(f);
            Flushes++;
        }

        /// <summary>Any readding on the postponed line (OnFormationFrameChanged's own, or one a nested widening makes): the list rebuilt
        /// first, since the readding's RemoveUnit / AddUnit / OnUnitAddedOrRemoved read it; the trailing shortens native's from here.</summary>
        private static void ReaddPrefix(LineFormation __instance)
        {
            if (ReferenceEquals(_shortenFor, __instance)) _shortenFor = null;
            if (ReferenceEquals(_framing, __instance)) Flush(__instance);
        }

        /// <summary>OnFormationFrameChanged's middle-ranks phase: postponed again (the readding and OnUnitAddedOrRemoved before it ran on a
        /// fresh list), flushed when it returns. Not ours (a nested call took it, or the line is postponed by someone else): native's.</summary>
        public static void Middle(LineFormation f, List<IFormationUnit> relocatedUnits)
        {
            if (!ReferenceEquals(_middleFor, f) || f.PostponeReconstructUnitsFromUnits2D || _framing != null)
            {
                if (ReferenceEquals(_middleFor, f)) _middleFor = null;
                _middleRanks(f, relocatedUnits);
                return;
            }
            _middleFor = null;
            f.PostponeReconstructUnitsFromUnits2D = true;
            _framing = f;
            Middles++;
            try { _middleRanks(f, relocatedUnits); }
            finally { Flush(f); }
        }

        /// <summary>FillInTheGapsOfFile's trailing loop: inside our frame change (before its readding) all the trailing empty ranks in one
        /// ShortenFormation call (the loop's own test then ends it); else native's Shorten. Level 2: then (ii), read-only.</summary>
        public static void FileShorten(LineFormation f)
        {
            if (!ReferenceEquals(_shortenFor, f)) { _shorten(f); return; }
            int ranks = f.RankCount, k = 1;
            while (ranks - k > 1 && _isRankEmpty(f, ranks - 1 - k)) k++;
            _shortenFormation(f, 0, k);
            Shortens++;
            RanksDropped += k;
            LookupsSaved += k - 1;
            if (BattleSettings.FrameChangeFastLevel >= 2) FixedPointCheck(f);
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
                if (FixedPointFailed++ < 3) Log.Info($"frame change fast: the fixed-point check threw {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
            }
        }

        /// <summary>(i): a read of the unit list of the line whose rebuild is postponed now. On the main thread it is also compared with
        /// the list native's would hold at that moment, built into a scratch list (the live one is never written); the first 8 log their
        /// reader and caller.</summary>
        private static void ReaderPrefix(LineFormation __instance, MethodBase __originalMethod)
        {
            if (!ReferenceEquals(__instance, _framing)) return;
            if (!MainThread.IsMain) { Interlocked.Increment(ref OtherThreadReads); return; }
            StaleReads++;
            try
            {
                string name = __originalMethod?.Name ?? "?";
                _readsBy[name] = (_readsBy.TryGetValue(name, out int c) ? c : 0) + 1;
                MBList2D<IFormationUnit> u = _units2D(__instance);
                _fresh.Clear();
                for (int i = 0; i < u.Count1; i++)
                    for (int j = 0; j < u.Count2; j++)
                        if (u[i, j] != null) _fresh.Add(u[i, j]);
                MBList<IFormationUnit> unpositioned = _unpositioned(__instance);
                for (int k = 0; k < unpositioned.Count; k++) _fresh.Add(unpositioned[k]);
                MBList<IFormationUnit> live = _allUnits(__instance);
                bool sameList = live != null && live.Count == _fresh.Count;
                for (int k = 0; sameList && k < _fresh.Count; k++) sameList = ReferenceEquals(live[k], _fresh[k]);
                string kind;
                if (sameList) { ReadsSameList++; kind = "the same list"; }
                else
                {
                    _freshSet.Clear();
                    foreach (IFormationUnit x in _fresh) _freshSet.Add(x);
                    bool sameSet = live != null && live.Count == _fresh.Count;
                    for (int k = 0; sameSet && k < live.Count; k++) sameSet = _freshSet.Contains(live[k]);
                    if (sameSet) { ReadsSameSet++; kind = "the same men in another order"; }
                    else { ReadsOtherSet++; kind = $"other men ({live?.Count ?? -1} listed, {_fresh.Count} native's)"; }
                }
                if (_readLines < 8)
                {
                    _readLines++;
                    var frames = new System.Diagnostics.StackTrace(1, false).GetFrames() ?? new System.Diagnostics.StackFrame[0];
                    string from = string.Join(" < ", frames.Take(9).Select(fr => fr.GetMethod()).Where(m => m != null).Select(m => (m.DeclaringType?.Name ?? "") + "." + m.Name));
                    Log.Info($"frame change fast: a read of the postponed list ({name}) saw {kind}; from {from}");
                }
            }
            catch (Exception) { }
        }

        /// <summary>(iii): a rebuild skipped on the line we postponed.</summary>
        private static void ReconstructPrefix(LineFormation __instance)
        {
            if (ReferenceEquals(__instance, _framing) && __instance.PostponeReconstructUnitsFromUnits2D && MainThread.IsMain) RebuildsSkipped++;
        }

        /// <summary>(iii) for a frame change of 100 men or more that saved work (level 2; the first 60 such calls).</summary>
        private static void FramePostfix(LineFormation __instance, bool __state)
        {
            if (!__state || BattleSettings.FrameChangeFastLevel < 2 || _logged >= 60) return;
            int skipped = RebuildsSkipped - _skippedAtCall, saved = LookupsSaved - _savedAtCall;
            if (skipped < 20 && saved == 0) return;
            try
            {
                MBList2D<IFormationUnit> u = _units2D(__instance);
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
                _logged++;
                Log.Info($"frame change fast: a line of {men} men re-fitted to {u.Count1} x {u.Count2}; man -> slot hash 0x{hash:X8}; this call: rebuilds skipped {skipped}, " +
                         $"trailing shortens in one {Shortens - _shortensAtCall} (look-ups saved {saved}); unit-list reads while postponed {StaleReads - _readsAtCall} " +
                         $"(other threads {OtherThreadReads - _otherAtCall}; main: {ReadsSameList - _sameListAtCall} the same list, {ReadsSameSet - _sameSetAtCall} the same men in another order, " +
                         $"{ReadsOtherSet - _otherSetAtCall} other men), fixed-point slots differing {FixedPointDiffSlots - _diffAtCall}");
            }
            catch (Exception) { }
        }

        private static Exception FrameFinalizer(Exception __exception, LineFormation __instance, bool __state)
        {
            if (__state)
            {
                if (ReferenceEquals(_shortenFor, __instance)) _shortenFor = null;
                if (ReferenceEquals(_middleFor, __instance)) _middleFor = null;
                if (ReferenceEquals(_framing, __instance)) Flush(__instance);
            }
            return __exception;
        }

        /// <summary>One line for a test's report (the run's totals so far).</summary>
        public static string Report() =>
            $"frame_change_fast={BattleSettings.FrameChangeFastLevel} ({Status}): {Calls} frame changes ({Gated} native: the player's formation; {Nested} native: already postponed), " +
            $"{Flushes} flushes, {Middles} middle-ranks phases postponed, {Shortens} trailing shortens in one ({RanksDropped} ranks, {LookupsSaved} look-ups saved)" +
            (BattleSettings.FrameChangeFastLevel >= 2 ? $"; checks: rebuilds skipped {RebuildsSkipped}; unit-list reads while postponed {StaleReads} (other threads {OtherThreadReads}); " +
                                                        $"(main: {ReadsSameList} saw the same list, {ReadsSameSet} the same men in another order, {ReadsOtherSet} other men" +
                                                        (_readsBy.Count > 0 ? "; by " + string.Join(", ", _readsBy.Select(kv => $"{kv.Key} {kv.Value}")) : "") + "); " +
                                                        $"fixed point {FixedPointChecks} checked, {FixedPointDiffSlots} slots differing, {FixedPointDeclined} declined by native, {FixedPointFailed} failed" : "");
    }
}
