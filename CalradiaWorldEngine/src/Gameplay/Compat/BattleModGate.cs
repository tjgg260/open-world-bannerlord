using System;
using System.Collections.Generic;
using System.Reflection;
using CalradiaWorldEngine.Gameplay.Logic;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Compat
{
    /// <summary>
    /// Mod compatibility, workstream 5 (switch battle_mod_gate; rules BattleModGateRules; list tools/design/BATTLE_MODS.md).
    /// The open world is one mission, so a battle mod's mission behaviours (RBM's AI and stance logic, RTS Camera, battle shouts,
    /// reinforcement systems) tick in it all day. This gate lets such a behaviour run only while one of our battles is on:
    /// - Every ~2 s it looks at the mission's behaviours (mods add theirs at the mission's start, and some later) and, for a type
    ///   the list names (by type name, so a mod we never read can be added in battle_mod_gate_extra), patches the per-frame hooks
    ///   the type itself declares: OnMissionTick, OnPreDisplayMissionTick, OnMissionScreenTick (and the per-agent events for an
    ///   entry written "+events"). The patch is one prefix that returns false while the gate is closed.
    /// - The gate is open while any in-place fight is on (the registry of OpenWorldBattles, an assault or lord's hall fight, a
    ///   hideout raid, a sea fight, the arena's pocket and practice), and for LingerSeconds after, so a mod's end-of-fight tick runs.
    /// - A behaviour that is not named is never touched. Ours and the game's are protected.
    /// Cost: one static bool read per gated hook call; nothing when the gate is open. Off, nothing is patched.
    /// </summary>
    public class BattleModGate : MissionLogic
    {
        public static BattleModGate Instance => Mission.Current?.GetMissionBehavior<BattleModGate>();
        public static bool On => BattleSettings.BattleModGate;

        private const float ScanEvery = 2f, LingerSeconds = 4f;

        // Read by the patched hooks (main thread, but volatile: a worker could ask).
        private static volatile bool _tickOpen = true, _eventOpen = true;

        private static Harmony _harmony;
        private static readonly HashSet<MethodBase> Patched = new HashSet<MethodBase>();
        private static long _skipped;

        private readonly HashSet<Type> _seen = new HashSet<Type>();
        private readonly List<string> _gatedTypes = new List<string>();
        private List<BattleModGateRules.Entry> _list;
        private float _t, _nextScan;
        private int _lastCount = -1;
        private double _lastBattleAt = -1;
        private bool _inBattle;

        /// <summary>Counters and state (tests, logs).</summary>
        public static int TypesGated { get; private set; }
        public static int HooksPatched { get; private set; }
        public static int OpenedByBattle { get; private set; }
        public static long Skipped => _skipped;
        public static bool IsOpen => _tickOpen;
        public IReadOnlyList<string> GatedTypes => _gatedTypes;
        public static string LastLine { get; private set; } = "";

        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        // ---- the hooks' prefixes: return false (skip the original) while the gate is closed

        private static bool TickPrefix()
        {
            if (_tickOpen) return true;
            _skipped++;
            return false;
        }

        private static bool EventPrefix()
        {
            if (_eventOpen) return true;
            _skipped++;
            return false;
        }

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            _tickOpen = _eventOpen = true;
            _list = BattleModGateRules.Effective(BattleModGateRules.DefaultTypes, BattleSettings.BattleModGateExtra);
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            if (!On)
            {
                _tickOpen = _eventOpen = true;
                return;
            }
            try
            {
                bool battle = InBattleNow();
                if (battle && !_inBattle) OpenedByBattle++;
                _inBattle = battle;
                if (battle) _lastBattleAt = _t;
                bool open = BattleModGateRules.IsOpen(true, battle, _t, _lastBattleAt, LingerSeconds);
                _tickOpen = _eventOpen = open;
                int count = Mission?.MissionBehaviors?.Count ?? 0;
                if (_t >= _nextScan || count != _lastCount)
                {
                    _nextScan = _t + ScanEvery;
                    _lastCount = count;
                    Scan();
                }
            }
            catch (Exception e)
            {
                Log.Info($"battle mod gate: tick failed, gate left open: {e.GetType().Name}: {e.Message}");
                _tickOpen = _eventOpen = true;
            }
        }

        /// <summary>Any of our in-place fights is on.</summary>
        private bool InBattleNow()
        {
            try
            {
                OpenWorldBattles owb = Mission?.GetMissionBehavior<OpenWorldBattles>();
                if (owb != null && (owb.InPlayerFight || owb.ShownBattles > 0)) return true;
                if (Sieges.SiegeModule.FightRunning || Hideouts.HideoutRaid.Running || Arena.PocketTournament.Running) return true;
                if (Mission?.GetMissionBehavior<Naval.NavalFight>()?.Active == true) return true;
                if (Mission?.GetMissionBehavior<Arena.ArenaPractice>()?.Active == true) return true;
            }
            catch (Exception) { return true; }   // (not knowing, the mod runs)
            return false;
        }

        private void Scan()
        {
            var behaviours = Mission?.MissionBehaviors;
            if (behaviours == null) return;
            for (int i = 0; i < behaviours.Count; i++)
            {
                MissionBehavior b = behaviours[i];
                if (b == null) continue;
                Type t = b.GetType();
                if (!_seen.Add(t)) continue;
                int policy = BattleModGateRules.Policy(_list, t.FullName);
                if (policy > 0) GateType(t, policy);
            }
        }

        private void GateType(Type t, int policy)
        {
            if (_harmony == null) _harmony = new Harmony("cwe.battlemodgate");
            int hooks = 0;
            // The type and every base class of a mod's own, up to the game's: a hook declared in a mod's base class is
            // the hook this type runs.
            for (Type c = t; c != null && !BattleModGateRules.Protected(c.FullName) && c != typeof(object); c = c.BaseType)
            {
                if (c.IsGenericTypeDefinition || c.ContainsGenericParameters) continue;
                hooks += PatchHooks(c, BattleModGateRules.TickHooks, nameof(TickPrefix));
                if (policy >= 2) hooks += PatchHooks(c, BattleModGateRules.EventHooks, nameof(EventPrefix));
            }
            TypesGated++;
            _gatedTypes.Add(t.FullName);
            LastLine = $"{t.FullName}: {hooks} hooks gated{(policy >= 2 ? " (events too)" : "")}";
            Log.Info($"battle mod gate: {LastLine}");
        }

        private static int PatchHooks(Type c, string[] names, string prefix)
        {
            int n = 0;
            foreach (string name in names)
            {
                MethodInfo m;
                try { m = c.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly); }
                catch (AmbiguousMatchException) { continue; }
                if (m == null || m.IsAbstract || m.ReturnType != typeof(void) || m.ContainsGenericParameters) continue;
                if (!Patched.Add(m)) continue;
                try
                {
                    _harmony.Patch(m, prefix: new HarmonyMethod(typeof(BattleModGate).GetMethod(prefix, BindingFlags.Static | BindingFlags.NonPublic)));
                    HooksPatched++;
                    n++;
                }
                catch (Exception e)
                {
                    Log.Info($"battle mod gate: could not gate {c.FullName}.{name}: {e.GetType().Name}: {e.Message}");
                }
            }
            return n;
        }

        protected override void OnEndMission()
        {
            // (The patches stay: they read the flags, which stay open until the next world mission's gate says otherwise.)
            _tickOpen = _eventOpen = true;
            base.OnEndMission();
        }
    }
}
