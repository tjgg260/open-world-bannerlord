using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay
{
    /// <summary>
    /// Which of our patched methods run on engine worker threads (battle_settings worker_tripwire) -- the lead for the
    /// rare open-world freeze where a GC can't finish while native threads hold the engine allocator: managed patch code
    /// allocating on PhysX / scene-tick workers. Reports only; no patch's logic changes.
    /// <list type="bullet">
    /// <item>Every Harmony patch this module applies (all of them go through Harmony.Patch, under a calradiaworldengine.*
    /// id) gets one more patch method in the same patch -- folded into the call's own PatchProcessor, as the prefix, or
    /// the postfix or finalizer when the call brings a prefix, so no method is patched twice (only a call bringing all
    /// three is): a slot of its own (<see cref="T0"/> ... , WorkerTripwire.Slots.cs) that compares the thread's managed
    /// id with the main thread's and returns. No allocation, no lookup on the main thread: ~2 ns a call (measured
    /// offline, HarmonyCheck --tripwire).</item>
    /// <item>Off the main thread, once per method: its name, the thread and a short managed stack to the log (that one
    /// hit allocates); later hits only skip on the per-method flag.</item>
    /// <item>The main thread's id: taken at load (the engine's main thread loads the module) and again at world open;
    /// at world close, the list of worker-called patched methods (<see cref="WorldLog"/>).</item>
    /// </list>
    /// The static half (which patch targets native's multi-thread callbacks can reach) is tools/harmonycheck's.
    /// </summary>
    public static partial class WorkerTripwire
    {
        public const int Slots = 2048;
        private static int _main = -1;
        private static int _used;
        private static readonly bool[] Hit = new bool[Slots];
        private static readonly int[] HitThread = new int[Slots];
        private static readonly string[] Names = new string[Slots];
        private static readonly Dictionary<MethodBase, int> SlotOf = new Dictionary<MethodBase, int>();
        private static readonly List<int> Hits = new List<int>(Slots);   // (preallocated: a worker's first hit allocates only its log line)
        private static MethodInfo[] _prefixes;
        private static int _overflow;

        public static int Watched => _used;
        public static int WorkerCalled { get { lock (Hits) return Hits.Count; } }

        /// <summary>GameplayHost.ApplyPatches, first: from here on every patch of ours carries the tripwire.</summary>
        public static void Install(Harmony h)
        {
            if (!BattleSettings.WorkerTripwire || h == null || _prefixes != null) return;
            _main = Thread.CurrentThread.ManagedThreadId;
            _prefixes = new MethodInfo[Slots];
            for (int i = 0; i < Slots; i++) _prefixes[i] = typeof(WorkerTripwire).GetMethod("T" + i, BindingFlags.Static | BindingFlags.NonPublic);
            if (_prefixes.Any(m => m == null)) { _prefixes = null; Log.Info("worker tripwire: slots missing; off"); return; }
            h.Patch(AccessTools.Method(typeof(Harmony), nameof(Harmony.Patch)), prefix: new HarmonyMethod(typeof(WorkerTripwire), nameof(PatchPrefix)));
            Log.Info($"worker tripwire: on (main thread {_main}, {Slots} slots)");
        }

        /// <summary>Harmony.Patch for one of our ids, the first time a method is patched: the same patch with the
        /// tripwire's slot first among the prefixes (what Harmony.Patch itself does, one processor, one Patch()).</summary>
        private static bool PatchPrefix(Harmony __instance, MethodBase original, HarmonyMethod prefix, HarmonyMethod postfix, HarmonyMethod transpiler,
            HarmonyMethod finalizer, ref MethodInfo __result)
        {
            if (original == null || __instance?.Id == null || !__instance.Id.StartsWith("calradiaworldengine") || SlotOf.ContainsKey(original)) return true;
            if (_used >= Slots)
            {
                if (_overflow++ == 0) Log.Info($"worker tripwire: all {Slots} slots used; later patched methods are not watched");
                return true;
            }
            int k = _used++;
            SlotOf[original] = k;
            Names[k] = $"{original.DeclaringType?.FullName}.{original.Name}";
            // A processor holds one patch method of each kind: the slot goes in the kind this call leaves empty (any of
            // them sees the thread); a call that fills prefix, postfix and finalizer gets it as a second patch.
            var trip = new HarmonyMethod(_prefixes[k]) { priority = Priority.First };
            bool asPrefix = prefix == null, asPostfix = !asPrefix && postfix == null, asFinalizer = !asPrefix && !asPostfix && finalizer == null;
            PatchProcessor p = __instance.CreateProcessor(original);
            p.AddPrefix(asPrefix ? trip : prefix);
            p.AddPostfix(asPostfix ? trip : postfix);
            p.AddTranspiler(transpiler);
            p.AddFinalizer(asFinalizer ? trip : finalizer);
            __result = p.Patch();
            if (!asPrefix && !asPostfix && !asFinalizer) __result = __instance.CreateProcessor(original).AddPrefix(trip).Patch();
            return false;
        }

        /// <summary>A slot's method ran off the main thread.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Trip(int k)
        {
            if (Hit[k] || _main < 0) return;
            Hit[k] = true;
            Thread t = Thread.CurrentThread;
            HitThread[k] = t.ManagedThreadId;
            lock (Hits) Hits.Add(k);
            try
            {
                var sb = new StringBuilder();
                StackFrame[] frames = new StackTrace(2, false).GetFrames() ?? new StackFrame[0];
                int shown = 0;
                foreach (StackFrame f in frames)
                {
                    MethodBase m = f.GetMethod();
                    if (m == null) continue;
                    if (shown++ > 0) sb.Append(" < ");
                    sb.Append(m.DeclaringType?.Name).Append('.').Append(m.Name);
                    if (shown >= 8) break;
                }
                Log.Info($"worker tripwire: {Names[k]} called on thread {t.ManagedThreadId}{(t.Name != null ? " (" + t.Name + ")" : "")}" +
                         $"{(t.IsThreadPoolThread ? " [pool]" : "")} -- {sb}");
            }
            catch (Exception)
            {
            }
        }

        /// <summary>GameplayHost.OnApplicationTick: the game loop's thread is the main thread. The module loads on another
        /// (thread 3 at load, 38 from then on in a test run): when the main thread is not the one taken, it is taken now,
        /// and every slot whose first hit was this thread (a false one) is armed again.</summary>
        public static void MainThreadTick()
        {
            if (_prefixes == null) return;
            int id = Thread.CurrentThread.ManagedThreadId;
            if (id != _main) TakeMain(id);
        }

        private static void TakeMain(int id)
        {
            int was = _main, rearmed = 0;
            _main = id;
            lock (Hits)
            {
                for (int j = Hits.Count - 1; j >= 0; j--)
                {
                    int k = Hits[j];
                    if (HitThread[k] != id) continue;
                    Hits.RemoveAt(j);
                    Hit[k] = false;
                    rearmed++;
                }
            }
            Log.Info($"worker tripwire: main thread {id} (was {was}); {rearmed} slots hit only from it armed again");
        }

        /// <summary>World open / close: the main thread taken again, and the list.</summary>
        public class WorldLog : MissionLogic
        {
            public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

            public override void AfterStart()
            {
                if (_prefixes == null) return;
                int id = Thread.CurrentThread.ManagedThreadId;
                if (id != _main) TakeMain(id);
                Log.Info($"worker tripwire: world open, main thread {_main}; {_used} patched methods watched, {WorkerCalled} worker-called so far");
            }

            private bool _closed;

            protected override void OnEndMission() => Close();

            /// <summary>(A test's end cleans the game states: the mission's behaviours are removed, OnEndMission never comes --
            /// the perf lane's ride, 2026-10-25.)</summary>
            public override void OnRemoveBehavior()
            {
                Close();
                base.OnRemoveBehavior();
            }

            private void Close()
            {
                if (_closed) return;
                _closed = true;
                if (BattleSettings.WorkerMarshal) Log.Info("worker marshal: world close -- " + WorkerMarshal.Stats);
                if (_prefixes == null) return;
                List<int> hits;
                lock (Hits) hits = Hits.ToList();
                Log.Info($"worker tripwire: world close -- {hits.Count} of {_used} patched methods were called off the main thread" +
                         (hits.Count > 0 ? ": " + string.Join(", ", hits.Select(k => $"{Names[k]} (thread {HitThread[k]})")) : ""));
            }
        }
    }
}
