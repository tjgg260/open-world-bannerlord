using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The open world's failure policy (PLAN_LOOKS_FIDELITY_KCD2 section 8 finding 5). An optional world system that
    /// throws reports it here once (<see cref="Fail"/>): the exception and its stack go to the log once, the system turns
    /// itself off for the rest of the mission, and the player sees one line saying so. The settlement loader fails per
    /// settlement (<see cref="FailSettlement"/>): that settlement stops streaming, every other keeps going. At world open
    /// (once the first settlement is in, or 30 s after the start) one health line is shown: what is running, what stopped.
    /// A test fails on any of these (AutoTest reads <see cref="Failures"/>).
    /// </summary>
    public class WorldHealth : MissionBehavior
    {
        private static readonly List<string> Stopped = new List<string>();
        private static readonly HashSet<string> StoppedSystems = new HashSet<string>();
        private static readonly HashSet<string> FailedSettlements = new HashSet<string>();
        private static bool _shown;
        private float _t;

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>Every failure so far ("system: exception"), for tests.</summary>
        public static IReadOnlyList<string> Failures => Stopped;

        /// <summary>(Reset here: OnBehaviorInitialize is not called for a behaviour added at mission set-up.)</summary>
        public WorldHealth()
        {
            Stopped.Clear();
            StoppedSystems.Clear();
            FailedSettlements.Clear();
            _shown = false;
        }

        /// <summary>An optional system threw: logged once with its stack, shown once; the caller turns itself off.</summary>
        public static void Fail(string system, Exception e)
        {
            StoppedSystems.Add(system);
            string line = $"{system}: {e.GetType().Name}: {e.Message}";
            Stopped.Add(line);
            Log.Info($"world health: {system} stopped for this session after an error -- {e}");
            Say($"World: {system} stopped after an error (details in cwe_log.txt).", Colors.Red);
        }

        /// <summary>The settlement loader threw while working on one settlement: that settlement stops streaming (true the
        /// first time, for the caller to log its own state); the others keep going.</summary>
        public static bool FailSettlement(string id, Exception e)
        {
            if (!FailedSettlements.Add(id)) return false;
            Stopped.Add($"settlement {id}: {e.GetType().Name}: {e.Message}");
            Log.Info($"world health: settlement {id} stopped streaming after an error -- {e}");
            Say($"World: {id} could not be loaded (details in cwe_log.txt); the rest of the world goes on.", Colors.Red);
            return true;
        }

        public static bool SettlementFailed(string id) => FailedSettlements.Contains(id);

        public override void OnMissionTick(float dt)
        {
            if (_shown) return;
            _t += dt;
            if (_t < 30f && NativeSettlementLoader.SettlementsIn == 0) return;
            _shown = true;
            // The world's own systems in this mission (our behaviours), less those that stopped.
            var running = Mission.MissionBehaviors.Select(b => b.GetType()).Where(t => t.Namespace != null && t.Namespace.StartsWith("CalradiaWorldEngine") && !t.Name.StartsWith("AutoTest"))
                .Select(t => t.Name).Distinct().Where(n => !StoppedSystems.Contains(n)).OrderBy(n => n).ToList();
            string line = Stopped.Count == 0
                ? $"World ready: {running.Count} world systems running, nothing stopped."
                : $"World open with problems: {Stopped.Count} stopped ({string.Join("; ", Stopped.Take(3))}{(Stopped.Count > 3 ? "; ..." : "")}) -- see cwe_log.txt.";
            Log.Info($"world health: {line} Running: {string.Join(", ", running)}");
            Say(line, Stopped.Count == 0 ? Colors.Green : Colors.Red);
        }

        private static void Say(string line, Color c)
        {
            try { InformationManager.DisplayMessage(new InformationMessage(line, c)); } catch (Exception) { }
        }
    }
}
