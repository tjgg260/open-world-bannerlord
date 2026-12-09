using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using CalradiaWorldEngine.Gameplay.Context;
using HarmonyLib;
using SandBox;
using SandBox.Conversation.MissionLogics;
using SandBox.Missions.MissionLogics;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.Battle
{
    /// <summary>
    /// Big-battle A/B for what Phase 0 added to the world (battle_settings.txt <c>battle_view_gate</c>):
    /// <list type="bullet">
    /// <item>the campaign mission views (<see cref="GameplayHost.CampaignWorldViews"/>, minus the escape menu and options):
    /// ticks skipped and their layers suspended (MissionView.SuspendView, as photo mode does);</item>
    /// <item>CampaignMissionComponent's and MissionConversationLogic's mission ticks;</item>
    /// <item>CampaignAgentComponent.OnTick, which CampaignMissionComponent adds to every agent, battle soldiers included
    /// (it ticks on the engine's agent thread);</item>
    /// <item>the per-hit score (PartyGroupAgentOrigin.OnScoreHit -> CombatXpModel) of OpenWorldBattles.</item>
    /// </list>
    /// Modes: 0 = off (nothing patched); 1 = gated during the player's in-place battle; 2 = A/B in one run, alternating
    /// open and gated every <c>battle_view_gate_period</c> seconds of the battle; 3 = timed only, never gated.
    /// Modes 1-3 also time every one of them, so the world's "world systems" line shows view.* and logic.*, and
    /// a "view gate" line every period gives frame ms, fighters and those times for the phase.
    /// <para>Static review (2026-10-14): none of these views loops over all agents each frame (contours: only the
    /// selected formations, on focus; the HUD: the main agent; the equipment views: the main agent;
    /// MissionSingleplayerViewHandler: agents only after the inventory closes). CampaignMissionComponent ticks the
    /// campaign's MissionTick event; MissionConversationLogic returns at once with no conversation. Per agent there is
    /// CampaignAgentComponent.OnTick (an AI check, no navigator in battle). Per hit there is OnScoreHit.</para>
    /// </summary>
    public class BattleViewGate : MissionLogic
    {
        public static int Mode => BattleSettings.BattleViewGate;
        public static bool Gated { get; private set; }

        private static bool _patched;
        private static readonly HashSet<MethodBase> PatchedMethods = new HashSet<MethodBase>();
        private static readonly Dictionary<Type, string> Names = new Dictionary<Type, string>();
        private static readonly Dictionary<string, long> PhaseTicks = new Dictionary<string, long>();
        private static long _componentTicks, _componentCalls, _hitTicks, _hitCalls;

        /// <summary>The view types GameplayHost added to this world's mission screen (GameplayHost.NewViews).</summary>
        internal static readonly HashSet<Type> AddedViewTypes = new HashSet<Type>();

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastFrame, _fightSeconds, _phaseStart;
        private readonly List<float> _frameMs = new List<float>();
        private readonly List<MissionView> _suspended = new List<MissionView>();
        private bool _phaseGated;
        private int _phase;

        public override void AfterStart()
        {
            if (Mode == 0) return;
            try
            {
                PatchViews();
            }
            catch (Exception e)
            {
                Log.Info($"view gate: patching failed: {e.GetType().Name}: {e.Message}");
            }
            Log.Info($"view gate: mode {Mode} ({(Mode == 1 ? "gated in the player's battles" : Mode == 2 ? $"A/B every {BattleSettings.BattleViewGatePeriod} s of a battle" : "timed only")}); " +
                     $"{PatchedMethods.Count} methods timed: {string.Join(", ", PatchedMethods.Select(m => m.DeclaringType?.Name + "." + m.Name))}");
        }

        public override void OnMissionTick(float dt)
        {
            if (Mode == 0) return;
            double now = _clock.Elapsed.TotalSeconds;
            float frameMs = _lastFrame > 0 ? (float)((now - _lastFrame) * 1000.0) : 0f;
            _lastFrame = now;
            bool fight = OpenWorldCampaignContext.InPlayerFight;
            if (!fight)
            {
                if (_fightSeconds > 0) Report(now, "battle over");
                _fightSeconds = 0;
                _phase = 0;
                SetGated(false);
                return;
            }
            if (_fightSeconds == 0) { _phaseStart = now; ResetPhase(); }
            _fightSeconds += dt;
            if (frameMs > 0f) _frameMs.Add(frameMs);
            bool want = Mode == 1 || (Mode == 2 && ((int)(_fightSeconds / Math.Max(5, BattleSettings.BattleViewGatePeriod))) % 2 == 1);
            if (want != _phaseGated || now - _phaseStart >= Math.Max(5, BattleSettings.BattleViewGatePeriod))
            {
                Report(now, want != _phaseGated ? "phase change" : "period");
                _phaseStart = now;
                ResetPhase();
            }
            _phaseGated = want;
            SetGated(want);
        }

        protected override void OnEndMission()
        {
            SetGated(false);
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            SetGated(false);
            base.OnRemoveBehavior();
        }

        private void SetGated(bool gated)
        {
            if (gated == Gated) return;
            Gated = gated;
            if (gated)
            {
                foreach (MissionBehavior b in Mission.MissionBehaviors)
                {
                    if (b is MissionView v && IsGatedView(v.GetType()))
                    {
                        try { v.SuspendView(); _suspended.Add(v); }
                        catch (Exception e) { Log.Info($"view gate: suspending {v.GetType().Name} failed: {e.Message}"); }
                    }
                }
            }
            else
            {
                foreach (MissionView v in _suspended)
                {
                    try { v.ResumeView(); }
                    catch (Exception e) { Log.Info($"view gate: resuming {v.GetType().Name} failed: {e.Message}"); }
                }
                _suspended.Clear();
            }
            Log.Info($"view gate: {(gated ? $"GATED -- {_suspended.Count} views suspended, campaign logic ticks, agent components and score hits skipped" : "open")}");
        }

        private void ResetPhase()
        {
            _frameMs.Clear();
            PhaseTicks.Clear();
            Interlocked.Exchange(ref _componentTicks, 0);
            Interlocked.Exchange(ref _componentCalls, 0);
            Interlocked.Exchange(ref _hitTicks, 0);
            Interlocked.Exchange(ref _hitCalls, 0);
        }

        private void Report(double now, string why)
        {
            int frames = _frameMs.Count;
            if (frames == 0) return;
            List<float> sorted = _frameMs.OrderBy(x => x).ToList();
            double ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency / frames;
            int fighting = Mission.Agents.Count(a => a.IsHuman && a.IsActive());
            string top = string.Join(", ", PhaseTicks.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} {ms(kv.Value):F3}"));
            Log.Info($"view gate: phase {_phase} {(_phaseGated ? "GATED" : "open")} ({why}), {now - _phaseStart:F0} s: {frames} frames, avg {sorted.Average():F1} ms, " +
                     $"p50 {sorted[frames / 2]:F1}, p95 {sorted[Math.Min(frames - 1, frames * 95 / 100)]:F1}; {fighting} humans standing; per frame: " +
                     $"views+logics {ms(PhaseTicks.Values.Sum()):F3} ms ({top}); agent components {ms(Interlocked.Read(ref _componentTicks)):F3} ms " +
                     $"({Interlocked.Read(ref _componentCalls) / frames} calls, engine thread); score hits {ms(Interlocked.Read(ref _hitTicks)):F3} ms ({Interlocked.Read(ref _hitCalls)} hits)");
            _phase++;
        }

        // ------------------------------------------------------------------ patches

        private static bool IsGatedView(Type t) =>
            AddedViewTypes.Contains(t) && !t.Name.Contains("EscapeMenu") && !t.Name.Contains("Options");

        private static void PatchViews()
        {
            Harmony h = GameplayHost.Harmony;
            if (h == null) return;
            var gate = new HarmonyMethod(typeof(BattleViewGate).GetMethod(nameof(GatePrefix), BindingFlags.Static | BindingFlags.NonPublic));
            var done = new HarmonyMethod(typeof(BattleViewGate).GetMethod(nameof(TimePostfix), BindingFlags.Static | BindingFlags.NonPublic));
            // Views: each type's own OnMissionScreenTick override, gated and timed.
            foreach (Type t in AddedViewTypes.Where(IsGatedView))
            {
                MethodInfo m = Override(t, "OnMissionScreenTick");
                if (m != null && PatchedMethods.Add(m)) h.Patch(m, prefix: gate, postfix: done);
            }
            // Campaign logics in the world: gated and timed.
            foreach (Type t in new[] { typeof(CampaignMissionComponent), typeof(MissionConversationLogic) })
            {
                MethodInfo m = Override(t, "OnMissionTick");
                if (m != null && PatchedMethods.Add(m)) h.Patch(m, prefix: gate, postfix: done);
            }
            if (_patched) return;
            _patched = true;
            // CampaignAgentComponent.OnTick: every agent, on the engine's agent thread.
            MethodInfo tick = AccessTools.Method(typeof(CampaignAgentComponent), "OnTick");
            if (tick != null && PatchedMethods.Add(tick))
            {
                h.Patch(tick, prefix: new HarmonyMethod(typeof(BattleViewGate).GetMethod(nameof(ComponentPrefix), BindingFlags.Static | BindingFlags.NonPublic)),
                              postfix: new HarmonyMethod(typeof(BattleViewGate).GetMethod(nameof(ComponentPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
            }
        }

        /// <summary>The method as overridden on t or the nearest base below MissionBehavior/MissionView.</summary>
        private static MethodInfo Override(Type t, string name)
        {
            for (Type c = t; c != null && c != typeof(MissionView) && c != typeof(MissionLogic) && c != typeof(MissionBehavior); c = c.BaseType)
            {
                MethodInfo m = c.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (m != null) return m;
            }
            return null;
        }

        private static bool GatePrefix(out long __state)
        {
            __state = Gated ? 0 : Stopwatch.GetTimestamp();
            return !Gated;
        }

        private static void TimePostfix(object __instance, long __state)
        {
            if (__state == 0) return;
            long d = Stopwatch.GetTimestamp() - __state;
            Type t = __instance.GetType();
            if (!Names.TryGetValue(t, out string name))
            {
                name = (__instance is MissionView ? "view." : "logic.") + t.Name;
                Names[t] = name;
            }
            PhaseTicks.TryGetValue(name, out long sum);
            PhaseTicks[name] = sum + d;
            Perf.Add(name, Stopwatch.GetTimestamp() - d);
        }

        private static bool ComponentPrefix(out long __state)
        {
            __state = Gated ? 0 : Stopwatch.GetTimestamp();
            return !Gated;
        }

        private static void ComponentPostfix(long __state)
        {
            if (__state == 0) return;
            Interlocked.Add(ref _componentTicks, Stopwatch.GetTimestamp() - __state);
            Interlocked.Increment(ref _componentCalls);
        }

        /// <summary>OpenWorldBattles.OnAgentHit around its OnScoreHit: false = skip it (gated).</summary>
        internal static bool ScoreHitAllowed => !Gated;

        internal static void ScoreHitTimed(long start)
        {
            Interlocked.Add(ref _hitTicks, Stopwatch.GetTimestamp() - start);
            Interlocked.Increment(ref _hitCalls);
        }
    }
}
