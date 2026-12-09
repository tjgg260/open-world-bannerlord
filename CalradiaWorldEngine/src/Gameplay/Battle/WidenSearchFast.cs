using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// widen_search_fast (default 0, G3 11-12): native's search in a widening line's forward shift, with every answer the same.
    /// chfasttwod (charge_line_fast=2): the charge from the march column, 767 men widened 50+50 files: the search
    /// (GetUnitPositionForFillInFromNearby) 78.8 ms over 767 calls, the frame's largest native piece once the levers are in.
    /// <para>The search walks rings round each gap and asks a predicate of every slot it passes. The forward shift's predicate
    /// (ShiftUnitsForwardsForWideningFormation's local ShiftUnitForwardsPredicate) is "a man there, the slot available, and the slot not
    /// already filled in this shift", and the last part is <c>_filledInGapsWorkspace.Contains(new Vec2i(file, rank))</c>: a linear scan
    /// of every gap filled so far, run for each occupied slot the ring passes. (The backward shift's predicate keeps the same fact in a
    /// bool table.)</para>
    /// <para>1 = the predicate answered from a table of that same list: the list is read as it grows (it only grows within a shift,
    /// and the shift's workspace is cleared between shifts), each entry stamped into a per-slot table, and the slot looked up there.
    /// The predicate's answer is the list's own membership, so the search tries the same slots in the same order and returns the same
    /// slot: its tie-break order is native's untouched. Main thread only (native's predicate elsewhere).</para>
    /// <para>2 = the same with a read-only check: native's own Contains is also run on each call and compared with the table's answer
    /// (expected 0 differing); the list entries native would have compared are counted.</para>
    /// </summary>
    public static class WidenSearchFast
    {
        public static bool Active { get; private set; }
        public static string Status { get; private set; } = "not applied";
        /// <summary>The run's counts (main thread): predicate calls; those that reached the membership test; the list entries native's
        /// Contains would have compared (level 2); the answers that differed from native's (level 2); entries outside the grid.</summary>
        public static long Calls, MembershipTests, EntriesNativeWouldCompare;
        public static int Differed, OutOfGrid, Resets, Fallbacks, Faults;

        private static AccessTools.FieldRef<LineFormation, MBList2D<IFormationUnit>> _units2D;
        private static AccessTools.FieldRef<LineFormation, MBWorkspace<MBArrayList<Vec2i>>> _filled;
        // The table: _stamp[file + rank * files] == _gen when (file, rank) is in the list.
        private static MBArrayList<Vec2i> _list;
        private static int _seen, _files, _ranks, _gen;
        private static int[] _stamp = new int[0];

        /// <summary>GameplayHost.ApplyPatches; and AutoTest's first tick for a set:widen_search_fast=N on the mode line.</summary>
        public static void Apply(Harmony h)
        {
            if (Active || h == null || BattleSettings.WidenSearchFastLevel <= 0) return;
            try
            {
                Type lf = typeof(LineFormation);
                // 1.5.6: the local function is compiled into the nested '<>c' class as an INSTANCE method,
                // '<ShiftUnitsForwardsForWideningFormation>g__ShiftUnitForwardsPredicate|136_0'(LineFormation, int, int) (its delegate is
                // made with ldftn there), not a static of LineFormation itself: look in LineFormation and its nested types, either kind.
                // Harmony's __0..__2 are the parameters whatever the method's kind, so the prefix is the same.
                const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                MethodInfo predicate = new[] { lf }.Concat(lf.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                    .SelectMany(t => t.GetMethods(any))
                    .FirstOrDefault(m => m.Name.Contains("ShiftUnitForwardsPredicate") && !m.IsGenericMethodDefinition
                        && m.ReturnType == typeof(bool) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { lf, typeof(int), typeof(int) }));
                if (predicate == null || AccessTools.Field(lf, "_filledInGapsWorkspace") == null)
                {
                    Status = "not patched: " + (predicate == null ? "ShiftUnitsForwardsForWideningFormation's ShiftUnitForwardsPredicate" : "LineFormation._filledInGapsWorkspace") + " not found";
                    GameplayHost.PatchFailures.Add("widen search fast: " + Status);
                    Log.Info("widen search fast: " + Status);
                    return;
                }
                _units2D = AccessTools.FieldRefAccess<LineFormation, MBList2D<IFormationUnit>>("_units2D");
                _filled = AccessTools.FieldRefAccess<LineFormation, MBWorkspace<MBArrayList<Vec2i>>>("_filledInGapsWorkspace");
                h.Patch(predicate, prefix: new HarmonyMethod(typeof(WidenSearchFast), nameof(PredicatePrefix)));
                GameplayHost.Patched.Add($"LineFormation.{predicate.Name} (widen search fast)");
                Active = true;
                Status = $"in (level {BattleSettings.WidenSearchFastLevel}): the widening shift's search asks a table of its filled gaps, not the list" +
                         (BattleSettings.WidenSearchFastLevel >= 2 ? "; check: native's Contains run beside it on each call" : "");
                Log.Info("widen search fast: " + Status);
            }
            catch (Exception e)
            {
                Status = "not patched: " + e.Message;
                GameplayHost.PatchFailures.Add("widen search fast: " + e.Message);
                Log.Info("widen search fast: " + Status);
            }
        }

        public static void ApplyLate() => Apply(GameplayHost.Harmony);

        /// <summary>Native's <c>units2D[f, r] != null &amp;&amp; IsUnitPositionAvailable(f, r) &amp;&amp; !filled.Contains(new Vec2i(f, r))</c>,
        /// the last part from the table. Off the main thread: native's.</summary>
        private static bool PredicatePrefix(LineFormation __0, int __1, int __2, ref bool __result)
        {
            if (!MainThread.IsMain) return true;   // (not a thread id taken in Apply: see ChargeLineFast)
            // Release 0.1 (shipped on before its runs): anything of ours that could fault gives the call to native's predicate --
            // a slot outside the grid's shape (native reads it; our table's index would not hold it), or any exception here.
            try
            {
                LineFormation f = __0;
                MBList2D<IFormationUnit> grid = _units2D(f);
                if (grid == null || (uint)__1 >= (uint)grid.Count1 || (uint)__2 >= (uint)grid.Count2) { Fallbacks++; return true; }
                Calls++;
                if (grid[__1, __2] == null || !f.IsUnitPositionAvailable(__1, __2)) { __result = false; return false; }
                MBArrayList<Vec2i> list = _filled(f).GetWorkspace();
                if (list == null) return true;
                MembershipTests++;
                bool filled = InList(grid, list, __1, __2);
                if (BattleSettings.WidenSearchFastLevel >= 2)
                {
                    EntriesNativeWouldCompare += list.Count;
                    if (list.Contains(new Vec2i(__1, __2)) != filled) Differed++;
                }
                __result = !filled;
                return false;
            }
            catch (Exception e)
            {
                if (Faults++ < 3) Log.Info("widen search fast: fault, native's predicate answers instead: " + e.GetType().Name + ": " + e.Message);
                _list = null;   // (the table starts again at the next call)
                return true;
            }
        }

        /// <summary>The list's membership from the table, the table first brought up to the list (a new list, a shorter one -- the
        /// workspace cleared for a new shift -- or a new shape starts it again). The shape is the grid's (native's FileCount and
        /// RankCount are its Count1 and Count2; FileCount is not public).</summary>
        private static bool InList(MBList2D<IFormationUnit> grid, MBArrayList<Vec2i> list, int file, int rank)
        {
            int files = grid.Count1, ranks = grid.Count2;
            if (!ReferenceEquals(list, _list) || list.Count < _seen || files != _files || ranks != _ranks)
            {
                _list = list;
                _seen = 0;
                _files = files;
                _ranks = ranks;
                if (_stamp.Length < files * ranks) _stamp = new int[Math.Max(files * ranks, _stamp.Length * 2)];
                if (++_gen == int.MaxValue) { Array.Clear(_stamp, 0, _stamp.Length); _gen = 1; }
                Resets++;
            }
            for (; _seen < list.Count; _seen++)
            {
                Vec2i v = list[_seen];
                if (v.Item1 >= 0 && v.Item1 < files && v.Item2 >= 0 && v.Item2 < ranks) _stamp[v.Item1 + v.Item2 * files] = _gen;
                else OutOfGrid++;
            }
            return _stamp[file + rank * files] == _gen;
        }

        /// <summary>One line for a test's report (the run's totals so far).</summary>
        public static string Report() =>
            $"widen_search_fast={BattleSettings.WidenSearchFastLevel} ({Status}): {Calls} predicate calls, {MembershipTests} membership tests from the table " +
            $"({Resets} table starts, {OutOfGrid} entries outside the grid; to native's: {Fallbacks} slots outside the grid, {Faults} faults)" +
            (BattleSettings.WidenSearchFastLevel >= 2 ? $"; check: {Differed} answers differing from native's Contains; native's would have compared {EntriesNativeWouldCompare} list entries" : "");
    }
}
