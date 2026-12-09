using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using CalradiaWorldEngine.Gameplay.Combat;

namespace CalradiaWorldEngine.Gameplay.Movement
{
    /// <summary>
    /// Faster, livelier movement on foot (battle_settings.txt; every switch off by default):
    /// <list type="bullet">
    /// <item><b>move_speed</b> (1.0): everyone's foot speed, as a multiplier on native's MaxSpeedMultiplier and
    /// CombatMaxSpeedMultiplier (the stat model's own values: athletics, armour weight). Everyone alike, so the AI keeps
    /// its footing against the player.</item>
    /// <item><b>move_accel</b> (1.0): a multiplier on TopSpeedReachDuration, native's time to top speed (and back down):
    /// under 1, quicker starts, stops and changes of direction.</item>
    /// <item><b>move_sprint</b>: the player sprints while Left Shift is held and he is moving forward (not with a bow,
    /// crossbow or throwing weapon in hand: Shift is native's zoom then), or, on a controller, the left stick clicked while
    /// it is pushed (native's camera toggle needs the stick at rest and a half-second hold: MissionScreen). The sprint is
    /// move_sprint_speed (1.3) times the run, less in heavy armour, none with a leg wound or a limp; it spends wind
    /// (combat_stamina's when on, else its own) and stops when the wind runs low.</item>
    /// <item><b>move_sprint_ai</b>: AI men sprint when fleeing, charging an enemy 8-45 m off, or closing on an archer or
    /// crossbowman 6-60 m off, by the same rules (wind, armour, wounds).</item>
    /// <item><b>move_anim_rate</b>: while sprinting, native's forward run plays faster by the sprint's factor (channel 0
    /// action speed), if the engine doesn't already match the clip to the speed (play:movement measures it).</item>
    /// <item><b>move_anims</b>: our own clips (tools/anim: a jog, a sprint, strafes, a turn in place) through derived
    /// action sets (CombatAnims.SetMove / SetSprint), once the editor import is done; until then nothing changes.</item>
    /// <item><b>move_transitions</b> (with move_anims): the player's starts, stops and changes of pace (native's movement
    /// sets have no slot for them), played on channel 0: setting off from a standstill, letting go at a run or a sprint,
    /// walk to jog and back as walk mode goes off and on, jog to sprint and back as the sprint starts and ends.</item>
    /// <item><b>move_lean</b> (with move_anims): men lean into turns at a run -- the lean sets switched in while the way
    /// they run turns faster than 50 degrees a second, out again under 25.</item>
    /// </list>
    /// The stats are a postfix on the mission's AgentStatCalculateModel.UpdateAgentStats (the runtime type), as the combat
    /// mechanics do; a man's stats are refreshed (UpdateAgentProperties) when his sprint starts or ends.
    /// </summary>
    public sealed class MovementFeel : MissionLogic
    {
        public static float SpeedFactor => Math.Max(0.5f, Math.Min(2f, BattleSettings.MoveSpeed));
        public static float AccelFactor => Math.Max(0.2f, Math.Min(3f, BattleSettings.MoveAccel));
        public static bool SprintOn => BattleSettings.MoveSprint;
        public static bool SprintAiOn => BattleSettings.MoveSprintAi;
        public static float SprintSpeed => Math.Max(1f, Math.Min(2f, BattleSettings.MoveSprintSpeed));
        public static bool AnimRateOn => BattleSettings.MoveAnimRate;
        public static bool AnimsOn => BattleSettings.MoveAnims;
        public static bool TransitionsOn => AnimsOn && BattleSettings.MoveTransitions;
        public static bool LeanOn => AnimsOn && BattleSettings.MoveLean;
        public const string RunStart = "act_cwe_run_start", RunStop = "act_cwe_run_stop", SprintStop = "act_cwe_sprint_stop",
                            WalkToJog = "act_cwe_walk_to_jog", JogToWalk = "act_cwe_jog_to_walk",
                            JogToSprint = "act_cwe_jog_to_sprint", SprintToJog = "act_cwe_sprint_to_jog";
        /// <summary>Turn rates (degrees a second, of the way he runs) that start and end a lean; the speed below which
        /// nobody leans.</summary>
        public const float LeanIn = 50f, LeanOut = 25f, LeanSpeed = 3f;
        public static bool AnyOn => Math.Abs(SpeedFactor - 1f) > 1e-3f || Math.Abs(AccelFactor - 1f) > 1e-3f || SprintOn || SprintAiOn || AnimsOn;

        public static MovementFeel Instance => Mission.Current?.GetMissionBehavior<MovementFeel>();

        /// <summary>Wind spent per second of sprint (of 100), and the share needed to start one / to keep one going.</summary>
        public const float SprintCost = 8f, StartWind = 0.3f, KeepWind = 0.1f;

        /// <summary>Tests: the sprint key held (null: the real keys).</summary>
        public static bool? ForceSprintKey;

        /// <summary>Tests (play:movement's speed ladder): an extra factor on the player's speed.</summary>
        public static float TestExtra = 1f;

        /// <summary>A sanity bound on the MaxSpeedMultiplier our factors make. The engine has no limit of its own: on an open
        /// line the player ran 6.09 m/s at 1.0, 7.13 at 1.2 and 8.59 at 1.5 (its forward speed is 6.2 m/s times the
        /// multiplier; play:movement, 2026-10-19 10:22). An earlier "dead stop" past ~1.1 was the player pinned against
        /// the town's walls by the test, not the engine.</summary>
        public const float EngineSpeedCap = 2.0f;

        private sealed class Runner
        {
            public bool Sprinting, Applied;
            public float Wind = 100f;           // own wind, when combat_stamina is off
            public float NextLook;
            public string Why = "";
            public float SprintTime;
            public int Lean;                    // -1 left, +1 right, 0 upright
            public float Heading = float.NaN, HeadingAt;
        }

        private readonly Dictionary<Agent, Runner> _men = new Dictionary<Agent, Runner>();
        private readonly Queue<Agent> _refresh = new Queue<Agent>();
        private readonly HashSet<Agent> _queued = new HashSet<Agent>();
        private readonly List<Agent> _scan = new List<Agent>();
        private int _cursor;
        private float _t;
        private int _failures;

        // counters (play:movement)
        public int SprintStarts, SprintStops, AiSprintStarts, Refreshes, RateSets, Starts, Stops, PaceChanges, Leans;
        private bool _wasPushing, _wasWalking, _wasSprinting;
        private float _speed;
        public readonly Dictionary<string, int> StartReasons = new Dictionary<string, int>();

        private static bool _patched;
        public static readonly List<string> Patched = new List<string>();

        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            if (!AnyOn || mission == null || mission.GetMissionBehavior<MovementFeel>() != null) return;
            mission.AddMissionBehavior(new MovementFeel());
        }

        public override void AfterStart()
        {
            base.AfterStart();
            Patch();
            CombatMechanics.ExtraSpendPerSecond = a => _men.TryGetValue(a, out Runner r) && r.Sprinting ? SprintCost : 0f;
            Log.Info($"movement: speed x{SpeedFactor:F2}, time to top speed x{AccelFactor:F2}, sprint {SprintOn} (x{SprintSpeed:F2}), AI sprint {SprintAiOn}, " +
                     $"anim rate {AnimRateOn}, our clips {AnimsOn} ({string.Join(", ", Patched)})");
        }

        protected override void OnEndMission()
        {
            CombatMechanics.ExtraSpendPerSecond = null;
            base.OnEndMission();
        }

        private static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            _patched = true;
            try
            {
                AgentStatCalculateModel stats = MissionGameModels.Current?.AgentStatCalculateModel;
                MethodInfo m = stats?.GetType().GetMethod("UpdateAgentStats", new[] { typeof(Agent), typeof(AgentDrivenProperties) });
                if (m == null) throw new MissingMethodException("UpdateAgentStats");
                GameplayHost.Harmony.Patch(m, postfix: new HarmonyMethod(typeof(MovementFeel).GetMethod(nameof(StatsPostfix), BindingFlags.Static | BindingFlags.NonPublic)));
                Patched.Add($"{m.DeclaringType?.Name}.UpdateAgentStats");
            }
            catch (Exception e) { Log.Info($"movement: FAILED to patch the stat model: {e.Message}"); }
        }

        /// <summary>UpdateAgentStats postfix: native's (and the combat mechanics') values, then the speed, the acceleration
        /// and the sprint on top.</summary>
        private static void StatsPostfix(Agent __0, AgentDrivenProperties __1)
        {
            if (__0 == null || __1 == null || !__0.IsHuman) return;
            MovementFeel m = Instance;
            float f = SpeedFactor;
            if (__0 == Agent.Main) f *= TestExtra;
            if (m != null && m._men.TryGetValue(__0, out Runner r))
            {
                if (r.Sprinting) f *= SprintFactorOf(__0);
                r.Applied = r.Sprinting;
            }
            Scale(__1, DrivenProperty.MaxSpeedMultiplier, f);
            Scale(__1, DrivenProperty.CombatMaxSpeedMultiplier, f);
            // (never past the engine's limit, which only our factors could cross; a test's extra factor may, to measure it)
            if (!(__0 == Agent.Main && TestExtra != 1f))
            {
                if (__1.MaxSpeedMultiplier > EngineSpeedCap && f > 1f) __1.MaxSpeedMultiplier = Math.Max(__1.MaxSpeedMultiplier / f, EngineSpeedCap);
                if (__1.CombatMaxSpeedMultiplier > EngineSpeedCap && f > 1f) __1.CombatMaxSpeedMultiplier = Math.Max(__1.CombatMaxSpeedMultiplier / f, EngineSpeedCap);
            }
            Scale(__1, DrivenProperty.TopSpeedReachDuration, AccelFactor);
        }

        private static void Scale(AgentDrivenProperties p, DrivenProperty what, float f)
        {
            if (Math.Abs(f - 1f) < 1e-4f) return;
            p.SetStat(what, p.GetStat(what) * f);
        }

        /// <summary>The sprint's speed factor for a man: the full move_sprint_speed in light kit, a third of the gain in the
        /// heaviest armour, less again with a light leg wound.</summary>
        public static float SprintFactorOf(Agent a)
        {
            float gain = SprintSpeed - 1f;
            float armour = a.AgentDrivenProperties?.ArmorEncumbrance ?? 0f;
            gain *= Math.Max(0.33f, 1f - armour / 45f);
            CombatMechanics.State s = CombatMechanics.Instance?.StateOf(a);
            if (s != null && CombatMechanics.InjuriesOn) gain *= Math.Max(0f, 1f - s.Leg * 2f);
            return 1f + gain;
        }

        public bool IsSprinting(Agent a) => a != null && _men.TryGetValue(a, out Runner r) && r.Sprinting;
        public string WhySprinting(Agent a) => a != null && _men.TryGetValue(a, out Runner r) && r.Sprinting ? r.Why : "";

        /// <summary>A man's wind as a share (0..1): combat_stamina's when it is on, else this logic's own.</summary>
        public float WindOf(Agent a)
        {
            CombatMechanics.State s = CombatMechanics.StaminaOn ? CombatMechanics.Instance?.StateOf(a) : null;
            if (s != null) return s.Stamina / s.Max;
            return _men.TryGetValue(a, out Runner r) ? r.Wind / 100f : 1f;
        }

        /// <summary>Whether a man may sprint at all: on foot, not limping or leg-wounded, not dazed.</summary>
        private static bool CanSprint(Agent a)
        {
            if (a == null || !a.IsActive() || !a.IsHuman || a.HasMount || a.IsUsingGameObject) return false;
            if (a.CrouchMode || a.WalkMode) return false;
            CombatMechanics.State s = CombatMechanics.Instance?.StateOf(a);
            if (s != null && CombatMechanics.InjuriesOn && (s.Leg >= 0.3f || s.Dazed)) return false;
            if (a.Health < a.HealthLimit * 0.3f || CombatAnims.IsLimping(a)) return false;
            return true;
        }

        private Runner Get(Agent a)
        {
            if (!_men.TryGetValue(a, out Runner r)) _men[a] = r = new Runner();
            return r;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _men.Remove(affectedAgent);
            _queued.Remove(affectedAgent);
        }

        public override void OnAgentBuild(Agent agent, Banner banner)
        {
            if (AnimsOn && agent != null && agent.IsHuman) CombatAnims.SetMove(agent, true);
        }

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            try
            {
                Agent me = Agent.Main;
                if (SprintOn && me != null && me.IsActive()) TickPlayer(me, dt);
                if (TransitionsOn && me != null && me.IsActive()) TickTransitions(me);
                if (LeanOn && me != null && me.IsActive()) Lean(me, Get(me));
                if (SprintAiOn || LeanOn) TickAi(dt);
                TickWind(dt);
                for (int k = 0; k < 25 && _refresh.Count > 0; k++)
                {
                    Agent a = _refresh.Dequeue();
                    _queued.Remove(a);
                    if (a.IsActive())
                    {
                        a.UpdateAgentProperties();
                        Refreshes++;
                    }
                }
                if (AnimRateOn) TickRates();
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"movement: tick failed: {e}");
            }
        }

        private void TickPlayer(Agent me, float dt)
        {
            Runner r = Get(me);
            bool ranged = me.WieldedWeapon.CurrentUsageItem?.IsRangedWeapon == true;
            bool key = ForceSprintKey ?? ((Input.IsKeyDown(InputKey.LeftShift) && !ranged) ||
                                          (Input.IsKeyDown(InputKey.ControllerLThumb) && me.MovementInputVector.LengthSquared > 0.25f));
            bool forward = me.MovementInputVector.y > 0.5f;
            float wind = WindOf(me);
            bool want = key && forward && CanSprint(me) && wind > (r.Sprinting ? KeepWind : StartWind);
            Switch(me, r, want, "player");
        }

        /// <summary>move_transitions: the player's starts, stops and changes of pace (not in a fight's actions, not
        /// mounted, not using anything).</summary>
        private void TickTransitions(Agent me)
        {
            float speed = me.MovementVelocity.Length;
            bool pushing = me.MovementInputVector.y > 0.5f;
            bool walking = me.WalkMode;
            bool sprinting = IsSprinting(me);
            bool free = !me.HasMount && me.GetCurrentActionStage(1) == Agent.ActionStage.None && !me.IsUsingGameObject;
            if (free)
            {
                if (pushing && !_wasPushing && speed < 0.5f && CombatAnims.Play(me, RunStart)) Starts++;
                else if (!pushing && _wasPushing && _speed > 3f && CombatAnims.Play(me, _wasSprinting ? SprintStop : RunStop)) Stops++;
                else if (pushing && sprinting && !_wasSprinting && CombatAnims.Play(me, JogToSprint)) PaceChanges++;
                else if (pushing && !sprinting && _wasSprinting && speed > 3f && CombatAnims.Play(me, SprintToJog)) PaceChanges++;
                else if (pushing && !walking && _wasWalking && speed > 0.8f && CombatAnims.Play(me, WalkToJog)) PaceChanges++;
                else if (pushing && walking && !_wasWalking && speed > 3f && CombatAnims.Play(me, JogToWalk)) PaceChanges++;
            }
            _wasPushing = pushing;
            _wasWalking = walking;
            _wasSprinting = sprinting;
            _speed = speed;
        }

        /// <summary>move_lean: the turn rate of the way a man runs (his velocity's heading against the last one looked
        /// at), with hysteresis; his lean set on or off as it crosses LeanIn / LeanOut. True if his set changed.</summary>
        private bool Lean(Agent a, Runner r)
        {
            Vec2 v = a.MovementVelocity;
            float now = _t;
            if (a.HasMount || v.Length < LeanSpeed)
            {
                r.Heading = float.NaN;
                return SetLean(a, r, 0);
            }
            float heading = (float)(Math.Atan2(v.y, v.x) * 180.0 / Math.PI);
            if (float.IsNaN(r.Heading) || now - r.HeadingAt > 1f) { r.Heading = heading; r.HeadingAt = now; return false; }
            float dt = Math.Max(1e-3f, now - r.HeadingAt);
            float turn = heading - r.Heading;
            while (turn > 180f) turn -= 360f;
            while (turn < -180f) turn += 360f;
            float rate = turn / dt;   // + = counter-clockwise seen from above: to his left
            r.Heading = heading;
            r.HeadingAt = now;
            int want = r.Lean;
            if (Math.Abs(rate) > LeanIn) want = rate > 0 ? -1 : 1;
            else if (Math.Abs(rate) < LeanOut) want = 0;
            return SetLean(a, r, want);
        }

        private bool SetLean(Agent a, Runner r, int side)
        {
            if (side == r.Lean) return false;
            r.Lean = side;
            if (side != 0) Leans++;
            CombatAnims.SetLean(a, side);
            return true;
        }

        /// <summary>The AI's sprints: each man looked at every ~0.3 s, a share of them per tick.</summary>
        private void TickAi(float dt)
        {
            if (_scan.Count == 0 || _cursor >= _scan.Count)
            {
                _scan.Clear();
                foreach (Agent a in Mission.Agents) if (a.IsHuman && a.IsAIControlled && a.IsActive()) _scan.Add(a);
                _cursor = 0;
            }
            int n = Math.Max(1, (int)Math.Ceiling(_scan.Count * dt / 0.3f));
            int leanChanges = 0;
            for (int i = 0; i < n && _cursor < _scan.Count; i++, _cursor++)
            {
                Agent a = _scan[_cursor];
                if (!a.IsActive()) continue;
                Runner r = Get(a);
                if (SprintAiOn)
                {
                    string why = AiWants(a, r);
                    Switch(a, r, why != null, why ?? "");
                }
                // (Leans for the AI from ~0.3 s samples, 10 set changes a tick at most: an action set swap is not free.)
                if (LeanOn && leanChanges < 10 && Lean(a, r)) leanChanges++;
            }
        }

        /// <summary>Why an AI man would sprint now, or null.</summary>
        private string AiWants(Agent a, Runner r)
        {
            if (!CanSprint(a) || WindOf(a) <= (r.Sprinting ? KeepWind : StartWind)) return null;
            if (a.IsRunningAway) return "fleeing";
            Agent target = a.GetTargetAgent() ?? a.ImmediateEnemy;   // (the target is unset until he engages)
            if (target == null || !target.IsActive()) return null;
            float d = a.Position.Distance(target.Position);
            // (carrying a bow or crossbow, not only wielding one: archers switch to melee up close and are still worth rushing)
            if ((target.WieldedWeapon.CurrentUsageItem?.IsRangedWeapon == true || target.HasRangedWeapon()) && d > 6f && d < 60f) return "closing on a shooter";
            Formation f = a.Formation;
            OrderType order = f != null ? f.GetReadonlyMovementOrderReference().OrderType : OrderType.None;
            bool charging = order == OrderType.Charge || order == OrderType.ChargeWithTarget;
            if (charging && d > 8f && d < 45f) return "charging";
            return null;
        }

        private void Switch(Agent a, Runner r, bool want, string why)
        {
            if (want == r.Sprinting) return;
            r.Sprinting = want;
            r.Why = why;
            if (want)
            {
                SprintStarts++;
                if (!a.IsPlayerControlled) AiSprintStarts++;
                StartReasons.TryGetValue(why, out int c);
                StartReasons[why] = c + 1;
            }
            else
            {
                SprintStops++;
                if (AnimRateOn && a.IsActive()) a.SetCurrentActionSpeed(0, 1f);
            }
            if (AnimsOn) CombatAnims.SetSprint(a, want);
            if (_queued.Add(a)) _refresh.Enqueue(a);
        }

        /// <summary>Own wind (combat_stamina off): sprinting spends it, anything else brings it back.</summary>
        private void TickWind(float dt)
        {
            bool own = !CombatMechanics.StaminaOn || CombatMechanics.Instance == null;
            foreach (KeyValuePair<Agent, Runner> kv in _men)
            {
                Runner r = kv.Value;
                if (r.Sprinting)
                {
                    r.SprintTime += dt;
                    if (own) r.Wind = Math.Max(0f, r.Wind - SprintCost * dt);
                }
                else if (own) r.Wind = Math.Min(100f, r.Wind + 5f * dt);
            }
        }

        /// <summary>move_anim_rate: a sprinter's forward run played faster by his sprint factor.</summary>
        private void TickRates()
        {
            foreach (KeyValuePair<Agent, Runner> kv in _men)
            {
                if (!kv.Value.Sprinting || !kv.Key.IsActive()) continue;
                Agent a = kv.Key;
                string act = a.GetCurrentAction(0).GetName();
                if (act == null || !act.StartsWith("act_run_forward")) continue;
                a.SetCurrentActionSpeed(0, SprintFactorOf(a));
                RateSets++;
            }
        }

        public string Report() =>
            $"sprints {SprintStarts} started ({AiSprintStarts} AI; {string.Join(", ", StartReasons.Select(kv => $"{kv.Key} {kv.Value}"))}), {SprintStops} ended; " +
            $"{Refreshes} stat refreshes; {RateSets} run-rate sets; {Starts} start, {Stops} stop and {PaceChanges} change-of-pace clips played; {Leans} leans";
    }
}
