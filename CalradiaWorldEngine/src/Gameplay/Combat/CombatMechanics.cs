using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.ComponentInterfaces;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// New combat mechanics in managed code with native animations (tools/design/COMBAT.md, the top three):
    /// <list type="bullet">
    /// <item><b>Stamina</b> (combat_stamina): swings, kicks, held blocks, blocks taken and sprinting in a fight spend it; it
    /// comes back when you ease off. Tired: slower swings, thrusts and handling, slower feet; spent: a blocked blow
    /// breaks your guard (the block crushes through). AI follows the same rules and turns cautious when tired.</item>
    /// <item><b>Injuries</b> (combat_injuries): a hard hit to the legs makes the man limp (slower, no sprint), to the arms
    /// spoils his swing and aim, to the head dazes him for a few seconds. Badly hurt men limp anyway.</item>
    /// <item><b>Morale shock</b> (combat_morale_shock): a blow from the side or behind, or a cavalry charge's impact, shakes
    /// the man hit and the men round him; a formation hit from behind again and again is flanked and shaken as a whole.
    /// Native morale (CommonAIComponent) recovers and panics as before.</item>
    /// </list>
    /// The effects are agent stats: a postfix on the mission's AgentStatCalculateModel.UpdateAgentStats (the runtime type:
    /// War Sails wraps native's) scales them from this state, and an agent is refreshed (UpdateAgentProperties) when its
    /// state crosses a step -- native refreshes stats only on spawn, mount and weapon changes. The guard break is a postfix
    /// on AgentApplyDamageModel.DecideCrushedThrough. Each agent's actions are sampled round-robin, every ~0.1 s.
    /// </summary>
    public sealed partial class CombatMechanics : MissionLogic
    {
        public static bool StaminaOn => BattleSettings.CombatStamina;
        public static bool InjuriesOn => BattleSettings.CombatInjuries;
        public static bool MoraleShockOn => BattleSettings.CombatMoraleShock;
        public static bool AnyOn => FarAIOn || StaminaOn || InjuriesOn || MoraleShockOn || DisarmsOn || ShovesOn || WallsOn || MercyOn || WaterOn || LastingWounds.On || FeintsOn || AmbushOn || DirectionsOn || FeintReadsOn || ChamberFeedbackOn || AmbushCoverOn;
        /// <summary>The limp cycle on hurt men (combat_anims with combat_injuries; CombatAnims.SetLimp).</summary>
        public static bool LimpAnimOn => InjuriesOn && BattleSettings.CombatNewAnims;

        public static CombatMechanics Instance => Mission.Current?.GetMissionBehavior<CombatMechanics>();

        /// <summary>Survival (WISHLIST_WORLD 7, MarchFatigue): the campaign's fatigue scales how fast the player's side gets
        /// its wind back. 1 = rested.</summary>
        public static Func<Agent, float> RegenMultiplier = _ => 1f;

        /// <summary>Wind spent per second on top of a man's own actions (Movement's sprint); null for none.</summary>
        public static Func<Agent, float> ExtraSpendPerSecond;

        public sealed class State
        {
            public float Stamina, Max = 100f, LastSpend = -10f, LastStep = -1f, InCombatUntil = -1f;
            public float Leg, Arm, DazedUntil = -1f, ShockCooldown = -1f;
            public float BracedUntil = -1f, Wade, AppliedWade;
            public bool Braced, WasInWater;
            public float HandsCheckAt = -1f, Born;
            public bool FeintAttached, DirectionAttached;
            public Agent.ActionStage LastStage = Agent.ActionStage.None;
            public bool WasKicking;
            public int Tier, AppliedTier = -1, Swings, Blocks, GuardBreaks;
            public bool Dazed, AppliedDazed;
            public float AppliedLeg, AppliedArm;
            public bool Far;                  // battle_ai_far: AI timers stretched (CombatFarAI)
            public bool PropsDone;            // combat_wound_props: looked at once (CombatWoundProps)
            public float Deck, AppliedDeck, DeckCheckAt = -1f, DeckSaidAt = -100f;   // combat_deck_footing (CombatDeck)
            public NavalDLC.Missions.AgentNavalComponent Naval;
            public bool NavalLooked;
            public float FarCheckAt = -1f;
        }

        private readonly Dictionary<Agent, State> _states = new Dictionary<Agent, State>();
        private readonly Queue<Agent> _refresh = new Queue<Agent>();
        private readonly HashSet<Agent> _queued = new HashSet<Agent>();
        private readonly Dictionary<Formation, (float Since, int Count, float ShakenAt)> _flankHits = new Dictionary<Formation, (float, int, float)>();
        private readonly Dictionary<Team, float> _ambushedUntil = new Dictionary<Team, float>();
        private readonly MBList<Agent> _near = new MBList<Agent>();
        private int _cursor;
        private float _t, _saidAt = -100f;

        // counters (play:combat, logs)
        public int Swings, Kicks, BlocksTaken, GuardBreaks, Exhaustions, LegWounds, ArmWounds, Dazes, RearHits, FlankHits, ChargeHits, FormationsShaken, Refreshes;
        public float StaminaSpent;

        public float Now => _t;
        public State StateOf(Agent a) => a != null && _states.TryGetValue(a, out State s) ? s : null;

        /// <summary>Whether a man has swung, kicked or been hit in the last 20 s (Survival.RunWind: a fight's run is stamina's).</summary>
        public bool InFight(Agent a) => a != null && _states.TryGetValue(a, out State s) && _t < s.InCombatUntil;

        // ---------------------------------------------------------------- registration and patches

        private static bool _patched;
        public static readonly List<string> Patched = new List<string>();

        /// <summary>SubModule.OnMissionBehaviorInitialize: every mission with men in it, when any switch is on.</summary>
        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            MainThread.Mark();
            if (!AnyOn || mission == null || mission.GetMissionBehavior<CombatMechanics>() != null) return;
            mission.AddMissionBehavior(new CombatMechanics());
        }

        public override void AfterStart()
        {
            base.AfterStart();
            CombatAnims.Forget();
            Patch();
            Tier2Start();
            Tier3Start();
            if (DirectionsOn) DirectionsStart();
            Log.Info($"combat: mechanics on -- stamina {StaminaOn}, injuries {InjuriesOn}, morale shock {MoraleShockOn} ({string.Join(", ", Patched)})");
        }

        private static void Patch()
        {
            if (_patched || GameplayHost.Harmony == null) return;
            _patched = true;
            Harmony h = GameplayHost.Harmony;
            LastingWounds.Patch(h);
            var bf = BindingFlags.Static | BindingFlags.NonPublic;
            try
            {
                AgentStatCalculateModel stats = MissionGameModels.Current?.AgentStatCalculateModel;
                MethodInfo m = stats?.GetType().GetMethod("UpdateAgentStats", new[] { typeof(Agent), typeof(AgentDrivenProperties) });
                if (m == null) throw new MissingMethodException("UpdateAgentStats");
                h.Patch(m, postfix: new HarmonyMethod(typeof(CombatMechanics).GetMethod(nameof(StatsPostfix), bf)));
                Patched.Add($"{m.DeclaringType?.Name}.UpdateAgentStats");
            }
            catch (Exception e) { Log.Info($"combat: FAILED to patch the stat model: {e.Message}"); }
            try
            {
                AgentApplyDamageModel damage = MissionGameModels.Current?.AgentApplyDamageModel;
                MethodInfo m = damage?.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(x => x.Name == "DecideCrushedThrough" && x.GetParameters().Length == 7);
                if (m == null) throw new MissingMethodException("DecideCrushedThrough");
                h.Patch(m, postfix: new HarmonyMethod(typeof(CombatMechanics).GetMethod(nameof(CrushedThroughPostfix), bf)));
                Patched.Add($"{m.DeclaringType?.Name}.DecideCrushedThrough");
                // The second tier: knock-backs, knock-downs, dismounts, rears, braced polearms.
                foreach ((string name, string post, int n) in new[] { ("DecideAgentKnockedBackByBlow", nameof(KnockedBackPostfix), 5), ("DecideAgentKnockedDownByBlow", nameof(KnockedDownPostfix), 5),
                         ("DecideAgentDismountedByBlow", nameof(DismountedPostfix), 5), ("DecideMountRearedByBlow", nameof(RearedPostfix), 5), ("CalculatePassiveAttackDamage", nameof(PassiveDamagePostfix), 3) })
                {
                    MethodInfo t = damage.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == n);
                    if (t == null) { Log.Info($"combat: no {name} to patch"); continue; }
                    h.Patch(t, postfix: new HarmonyMethod(typeof(CombatMechanics).GetMethod(post, bf)));
                    Patched.Add($"{t.DeclaringType?.Name}.{name}");
                }
            }
            catch (Exception e) { Log.Info($"combat: FAILED to patch the damage model: {e.Message}"); }
        }

        // ---------------------------------------------------------------- state

        private State Get(Agent a)
        {
            if (_states.TryGetValue(a, out State s)) return s;
            s = new State();
            int athletics = (a.Character as BasicCharacterObject)?.GetSkillValue(DefaultSkills.Athletics) ?? 0;
            s.Max = 100f + 0.25f * athletics;
            if (LastingWounds.On) s.Max *= WindMaxFactor(a);
            s.Stamina = s.Max;
            s.LastStep = _t;
            s.Born = _t;
            _states[a] = s;
            return s;
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            // The engine calls this from its worker threads too (Mission_OnAgentRemoved): queued for the main tick there.
            if (MainThread.IsWorker) { _deferred.Add(new Deferred { Kind = 0, Agent = affectedAgent, Affector = affectorAgent, State = agentState, Blow = blow }); return; }
            AgentRemovedMain(affectedAgent, affectorAgent, agentState, blow);
        }

        private void AgentRemovedMain(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            if (LastingWounds.On) WoundRemoved(affectedAgent, agentState, blow);
            if (DirectionsOn) DirectionsRemoved(affectedAgent);
            if (affectedAgent != null && _states.TryGetValue(affectedAgent, out State was) && was.Far) FarNow--;
            _states.Remove(affectedAgent);
            _queued.Remove(affectedAgent);
            int gone = affectedAgent?.Index ?? -1;
            byte[] spent = _spent;
            if (gone >= 0 && gone < spent.Length) spent[gone] = 0;   // (indices are reused)
            byte[] braced = _braced;
            if (gone >= 0 && gone < braced.Length) braced[gone] = 0;
            if (BattleSettings.LeakSweepAgents) _ambushHit.Remove(affectedAgent);
            CombatAnims.Drop(affectedAgent);
        }

        private void Queue(Agent a)
        {
            if (_queued.Add(a)) _refresh.Enqueue(a);
        }

        /// <summary>How tired: 0 fresh, 1 winded (under 50 %), 2 tired (under 25 %), 3 spent (under 5 %).</summary>
        private static int TierOf(State s)
        {
            float f = s.Stamina / s.Max;
            return f < 0.05f ? 3 : f < 0.25f ? 2 : f < 0.5f ? 1 : 0;
        }

        // ---------------------------------------------------------------- the tick

        /// <summary>Tests: called every frame (play:fighterai measures frame times).</summary>
        public static Action<float> FrameProbe;

        public override void OnMissionTick(float dt)
        {
            _t += dt;
            FrameProbe?.Invoke(dt);
            DrainWorkerWork();
            LogWorkerSeen();
            TickFarAI();
            DeafCaptains();
            try
            {
                var agents = Mission.Agents;
                int n = agents.Count;
                if (n > 0)
                {
                    int per = Math.Min(400, Math.Max(1, (int)Math.Ceiling(n * dt / 0.1f)));
                    for (int i = 0; i < per; i++)
                    {
                        if (_cursor >= n) _cursor = 0;
                        Agent a = agents[_cursor++];
                        if (a != Agent.Main && !BattleLod.SkipFar(a)) Step(a);   // (far men in a big battle: one round in three)
                    }
                }
                if (Agent.Main != null) Step(Agent.Main);   // the player every frame (the HUD, and no swing missed)
                Tier2Tick(dt);
                if (_playerGuardBroke)
                {
                    _playerGuardBroke = false;
                    Say(new TextObject("{=!}Your guard breaks -- you are too tired to hold it."));
                }
                TickRotation();
                if (DirectionsOn) TickDirections(dt);
                int deferred = 0;
                for (int k = 0; k < 25 && _refresh.Count > deferred; k++)
                {
                    Agent a = _refresh.Dequeue();
                    _queued.Remove(a);
                    // (combat_refresh_guard: no stat or action-set rebuild on a man fading out, just built or mid-mount;
                    // he waits for a later frame.)
                    if (BattleSettings.CombatRefreshGuard && a.IsActive() && !AgentLodGuard.Settled(a, 1f))
                    {
                        if (!a.IsFadingOut()) { Queue(a); deferred++; }
                        continue;
                    }
                    if (a.IsActive())
                    {
                        // (A man whose wielded slot reads out of range: the stats model indexes Equipment[] by it and threw, aborting
                        // this tick each second, run 20261106_182954.)
                        if (BattleSettings.WieldIndexGuard && WieldIndexGuard.Gone(a)) continue;   // (dead to native, active to us: run 20261106_194410)
                        if (BattleSettings.WieldIndexGuard && !WieldIndexGuard.WieldOk(a)) { WieldIndexGuard.Report(a, "a stat refresh skipped"); continue; }
                        a.UpdateAgentProperties();
                        Refreshes++;
                        // The limp cycle with the limp: a leg wound, or badly hurt (as the stats postfix slows him).
                        State ls = LimpAnimOn ? StateOf(a) : null;
                        // (Severe from a deep leg wound or very low health. The leg: until lasting wounds say which, a
                        // stable choice per man.)
                        if (ls != null && !a.HasMount)
                            CombatAnims.SetLimp(a, ls.Leg >= 0.3f || a.Health < a.HealthLimit * 0.3f, right: (a.Index & 1) == 1,
                                                severe: ls.Leg >= 0.6f || a.Health < a.HealthLimit * 0.15f);
                    }
                }
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: tick failed: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private int _failures;
        public int Failures => _failures;

        private void Step(Agent a)
        {
            if (a == null || !a.IsHuman || !a.IsActive()) return;
            State s = Get(a);
            EnsureRestat(a);
            float dt = Math.Min(1f, Math.Max(0f, _t - s.LastStep));
            s.LastStep = _t;
            if (WaterOn) StepWater(a, s);
            if (WallsOn && a.CanPerformBraceCached) IsBraced(a);
            if (FarAIOn || s.Far) StepFarAI(a, s);
            if (!s.PropsDone && WoundPropsOn) StepWoundProps(a, s);
            if (DeckOn) StepDeck(a, s); else s.Deck = 0f;   // keeps the braced snapshot fresh for the worker-thread postfix
            if (AmbushOn || AmbushCoverOn) StepAmbush(a);
            if (DirectionsOn) StepDirections(a, s);
            if (FeintsOn || FeintReadsOn)
            {
                Agent.ActionStage stage = a.GetCurrentActionStage(1);
                StepFeints(a, s, stage);
                if (FeintReadsOn && a == Agent.Main) StepPlayerFeintRead(a, s, stage);
                if (!StaminaOn) s.LastStage = stage;   // (StepStamina keeps it otherwise)
            }
            if (LastingWounds.On) StepWounded(a, s);
            if (StaminaOn) StepStamina(a, s, dt);
            if (InjuriesOn && s.Dazed && _t > s.DazedUntil)
            {
                s.Dazed = false;
                Queue(a);
            }
            int tier = StaminaOn ? TierOf(s) : 0;
            if (tier != s.Tier)
            {
                if (tier == 3 && s.Tier < 3)
                {
                    Exhaustions++;
                    if (a == Agent.Main) Say(new TextObject("{=!}You are spent -- ease off or your guard will break."));
                }
                s.Tier = tier;
            }
            if (s.Tier != s.AppliedTier || s.Dazed != s.AppliedDazed || Math.Abs(s.Leg - s.AppliedLeg) > 0.05f || Math.Abs(s.Arm - s.AppliedArm) > 0.05f || Math.Abs(s.Wade - s.AppliedWade) > 0.1f || Math.Abs(s.Deck - s.AppliedDeck) > 0.2f) Queue(a);
        }

        private void StepStamina(Agent a, State s, float dt)
        {
            Agent.ActionStage stage = a.GetCurrentActionStage(1);
            bool kicking = a.GetCurrentActionType(0) == Agent.ActionCodeType.Kick || a.GetCurrentActionType(1) == Agent.ActionCodeType.Kick;
            float spend = 0f;
            if (stage == Agent.ActionStage.AttackRelease && s.LastStage != Agent.ActionStage.AttackRelease)
            {
                // A swing or thrust: by the weapon's weight (a dagger ~4.5, a sword ~6, a two-hander ~9).
                float weight = a.WieldedWeapon.Item?.Weight ?? 1f;
                spend += 4f + 1.6f * weight;
                s.Swings++;
                Swings++;
                s.InCombatUntil = _t + 20f;
            }
            if (kicking && !s.WasKicking)
            {
                spend += 9f;
                Kicks++;
                s.InCombatUntil = _t + 20f;
            }
            s.WasKicking = kicking;
            s.LastStage = stage;
            bool defending = stage == Agent.ActionStage.Defend || stage == Agent.ActionStage.DefendParry;
            bool attacking = stage == Agent.ActionStage.AttackReady || stage == Agent.ActionStage.AttackQuickReady || stage == Agent.ActionStage.AttackRelease;
            bool fighting = _t < s.InCombatUntil || Mission.Mode == MissionMode.Battle;
            if (defending) spend += 1.2f * dt;   // holding a guard up costs a little: no turtling for ever
            float speed = a.HasMount ? 0f : a.MovementVelocity.Length;
            if (fighting && speed > 4.2f) spend += 4.5f * dt;   // running in a fight
            if (ExtraSpendPerSecond != null) spend += ExtraSpendPerSecond(a) * dt;   // sprinting (MovementFeel)
            if (spend > 0f)
            {
                Spend(a, s, spend * (1f + s.Wade) * (1f + 0.6f * s.Deck));   // wading, or a heaving deck, winds a man faster
                return;
            }
            if (attacking) return;
            // Back: faster standing still, slower in heavy armour or worn out on the march; a little between blows and
            // behind a guard (run 1: with nothing back between swings, an AI man who swings once a second was spent in
            // seconds).
            float regen = defending || _t - s.LastSpend < 1.2f ? 3f : speed < 0.5f ? 14f : 9f;
            float encumbrance = a.AgentDrivenProperties?.ArmorEncumbrance ?? 0f;
            regen *= Math.Max(0.5f, 1f - encumbrance * 0.012f) * Math.Max(0.1f, RegenMultiplier(a));
            if (LastingWounds.On) regen *= WindRegenFactor(a);
            regen *= 1f - 0.5f * s.Wade;
            regen *= 1f - 0.35f * s.Deck;
            s.Stamina = Math.Min(s.Max, s.Stamina + regen * dt);
            MarkSpent(a, s);
        }

        private void Spend(Agent a, State s, float amount)
        {
            s.Stamina = Math.Max(0f, s.Stamina - amount);
            MarkSpent(a, s);
            s.LastSpend = _t;
            StaminaSpent += amount;
        }

        // ---------------------------------------------------------------- hits

        /// <summary>A blocked blow: native reports it through Mission.OnAgentHitBlocked (an engine callback) as a hit with
        /// isBlocked and no damage -- not through OnMeleeHit (play:combat run 1 counted no blocks in a 181 s fight).</summary>
        public override void OnScoreHit(Agent affectedAgent, Agent affectorAgent, WeaponComponentData attackerWeapon, bool isBlocked, bool isSiegeEngineHit,
                                        in Blow blow, in AttackCollisionData collisionData, float damagedHp, float hitDistance, float shotDifficulty)
        {
            if (DirectionsOn && affectorAgent != null && !collisionData.IsMissile) DirectionsHit(affectorAgent, affectedAgent, isBlocked, collisionData);
            if (!isBlocked) return;
            OnBlocked(affectorAgent, affectedAgent, collisionData);
            if (DisarmsOn && affectedAgent != null) TryDisarm(affectorAgent, affectedAgent, collisionData);
        }

        private void OnBlocked(Agent attacker, Agent victim, AttackCollisionData collisionData)
        {
            if (!StaminaOn || victim == null || !victim.IsHuman || !victim.IsActive()) return;
            CombatCollisionResult r = collisionData.CollisionResult;
            // A blow stopped on the guard: the defender pays by its weight (a shield takes it best), the attacker a little.
            State s = Get(victim);
            float cost = 4f + Math.Min(18f, collisionData.BaseMagnitude * 0.12f);
            if (collisionData.AttackBlockedWithShield) cost *= 0.7f;
            if (r == CombatCollisionResult.Parried || r == CombatCollisionResult.ChamberBlocked) cost *= 0.6f;
            if (collisionData.IsMissile) cost *= 0.5f;   // an arrow on the shield
            if (IsBraced(victim)) cost *= 0.5f;   // a wall takes it together
            Spend(victim, s, cost);
            s.InCombatUntil = _t + 20f;
            s.Blocks++;
            BlocksTaken++;
            if (attacker != null && attacker.IsHuman && attacker.IsActive()) Get(attacker).InCombatUntil = _t + 20f;
        }

        /// <summary>The guard break: a spent defender's block crushes through (native: heavy overheads only).</summary>
        /// <summary>DecideCrushedThrough postfix. Native calls it from Mission.GetDefendCollisionResults, an engine callback
        /// marked callable from worker threads (MBCallback(null, true)) during the parallel agent tick. So with
        /// combat_refresh_guard it reads only the per-index "spent" bytes the main thread writes (no dictionary), counts
        /// with Interlocked, and leaves the player's message to the main thread.</summary>
        private static void CrushedThroughPostfix(Agent __1, ref bool __result)
        {
            if (__result || !StaminaOn || __1 == null) return;
            bool worker = OnWorker(PxCrushed);
            CombatMechanics m = worker ? _live : Instance;
            if (m == null) return;
            if (BattleSettings.CombatRefreshGuard || worker)
            {
                byte[] spent = m._spent;
                int i = __1.Index;
                if (i < 0 || i >= spent.Length || spent[i] == 0) return;
                __result = true;
                System.Threading.Interlocked.Increment(ref m.GuardBreaks);
                if (__1 == Agent.Main) m._playerGuardBroke = true;
                return;
            }
            State s = m.StateOf(__1);
            if (s == null || s.Stamina > s.Max * 0.05f) return;
            __result = true;
            s.GuardBreaks++;
            m.GuardBreaks++;
            if (__1 == Agent.Main) m.Say(new TextObject("{=!}Your guard breaks -- you are too tired to hold it."));
        }

        // Main-thread snapshot for the worker-thread postfix: 1 = his wind is under 5 % (by agent index).
        private volatile byte[] _spent = new byte[0];
        private volatile bool _playerGuardBroke;

        private void MarkSpent(Agent a, State s)
        {
            int i = a.Index;
            if (i < 0) return;
            byte[] spent = _spent;
            if (i >= spent.Length)
            {
                var grown = new byte[Math.Max(i + 1, spent.Length * 2 + 64)];
                Array.Copy(spent, grown, spent.Length);
                _spent = spent = grown;   // (a new array, swapped whole: a worker sees the old one or the new one)
            }
            spent[i] = (byte)(s.Stamina <= s.Max * 0.05f ? 1 : 0);
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            if (affectedAgent == null || !affectedAgent.IsHuman || !affectedAgent.IsActive() || blow.InflictedDamage <= 0) return;
            try
            {
                if (LastingWounds.On) WoundHit(affectedAgent, blow);
                if (InjuriesOn) Injure(affectedAgent, blow);
                // A blow with no one behind it (a fall, drowning, fire, a scripted kill: Mission.FallDamageCallback passes the
                // victim or nobody) is no attack to be shocked or to yield to (towns run 2026-10-20 18:48: Shock threw on a fall).
                bool attacked = affectorAgent != null && affectorAgent != affectedAgent && affectorAgent.RiderAgent != affectedAgent && !attackCollisionData.IsFallDamage;
                if (MoraleShockOn && attacked) Shock(affectedAgent, affectorAgent, blow, attackCollisionData);
                if (StaminaOn) Get(affectedAgent).InCombatUntil = _t + 20f;
                if (ShovesOn && attackCollisionData.IsAlternativeAttack)
                {
                    // A kick or a bash winds the man it lands on.
                    Shoves++;
                    if (StaminaOn) Spend(affectedAgent, Get(affectedAgent), 10f);
                }
                if (MercyOn && attacked && affectedAgent.IsActive()) MaybeYield(affectedAgent, affectorAgent);
            }
            catch (Exception e)
            {
                if (_failures++ < 5) Log.Info($"combat: a hit failed: {e.GetType().Name}: {e.Message} | {e.StackTrace}");
            }
        }

        // ---------------------------------------------------------------- injuries

        private void Injure(Agent a, in Blow blow)
        {
            float f = blow.InflictedDamage / Math.Max(1f, a.HealthLimit);
            if (f < 0.06f) return;
            State s = Get(a);
            switch (blow.VictimBodyPart)
            {
                case BoneBodyPartType.Legs:
                    float was = s.Leg;
                    s.Leg = Math.Min(1f, s.Leg + f * 1.6f);
                    LegWounds++;
                    if (a == Agent.Main && was < 0.3f && s.Leg >= 0.3f) Say(new TextObject("{=!}Your leg is hurt -- you limp."));
                    break;
                case BoneBodyPartType.ArmLeft:
                case BoneBodyPartType.ArmRight:
                case BoneBodyPartType.ShoulderLeft:
                case BoneBodyPartType.ShoulderRight:
                    float wasArm = s.Arm;
                    s.Arm = Math.Min(1f, s.Arm + f * 1.4f);
                    ArmWounds++;
                    if (a == Agent.Main && wasArm < 0.3f && s.Arm >= 0.3f) Say(new TextObject("{=!}Your arm is hurt -- your blows are slower."));
                    break;
                case BoneBodyPartType.Head:
                case BoneBodyPartType.Neck:
                    if (f < 0.12f) break;
                    s.Dazed = true;
                    s.DazedUntil = _t + 2f + 10f * f;
                    Dazes++;
                    if (a == Agent.Main) Say(new TextObject("{=!}The blow to your head leaves you dazed."));
                    break;
            }
            Queue(a);
        }

        // ---------------------------------------------------------------- morale shock

        /// <summary>A team caught unready (an ambush: the campaign's surprise attacks, the scouts' run-ins): its men lose
        /// heart at once, and for 30 s every shock hits them twice as hard.</summary>
        public void Ambush(Team team, float shock = 15f)
        {
            if (!MoraleShockOn || team == null) return;
            _ambushedUntil[team] = _t + 30f;
            foreach (Agent a in team.ActiveAgents.ToList()) if (a.IsHuman && a.IsAIControlled) a.ChangeMorale(-shock);
            Log.Info($"combat: team {team.TeamIndex} ambushed -- morale -{shock:F0}, shocks doubled for 30 s");
        }

        private void Shock(Agent victim, Agent affector, in Blow blow, in AttackCollisionData col)
        {
            if (affector == null || IsYielded(victim) || IsYielded(affector)) return;
            // A charging horse's blow is its rider's. A riderless horse, or any agent of Team.Invalid, has a team with no
            // mission behind it: native's IsEnemyOf dereferences it (MBTeam._mission, NullReferenceException on every
            // charge hit, run 20261025_125240). So only valid teams are asked.
            Agent attacker = affector.IsMount && affector.RiderAgent != null ? affector.RiderAgent : affector;
            if (attacker == null || !attacker.IsActive()) return;
            Team vt = victim.Team, at = attacker.Team;
            if (vt == null || at == null || !vt.IsValid || !at.IsValid) return;
            bool enemies;
            try { enemies = vt.IsEnemyOf(at); }
            catch (NullReferenceException) { return; }   // (a team the world added late: run 5 saw it throw)
            if (!enemies) return;
            State s = Get(victim);
            if (_t < s.ShockCooldown) return;
            Vec2 look = victim.LookDirection.AsVec2;
            if (look.LengthSquared < 1e-4f) return;
            look = look.Normalized();
            Vec2 from = col.IsMissile ? -blow.Direction.AsVec2 : attacker.Position.AsVec2 - victim.Position.AsVec2;
            if (from.LengthSquared < 1e-4f) return;
            from = from.Normalized();
            float dot = look.x * from.x + look.y * from.y;
            bool charge = !col.IsMissile && (col.IsHorseCharge || (attacker.MountAgent != null && attacker.MountAgent.MovementVelocity.Length > 5f));
            float shock = 0f;
            string what = null;
            if (charge) { shock = 9f; ChargeHits++; what = "charge"; }
            else if (dot < -0.5f) { shock = 7f; RearHits++; what = "rear"; }
            else if (dot < 0.2f) { shock = 3f; FlankHits++; what = "flank"; }
            if (shock <= 0f) return;
            if (_ambushedUntil.TryGetValue(victim.Team, out float until) && _t < until) shock *= 2f;
            if (IsBraced(victim)) shock *= 0.5f;   // a wall stands together
            s.ShockCooldown = _t + 1f;
            if (victim.IsAIControlled) victim.ChangeMorale(-shock);
            // The men round him see it.
            _near.Clear();
            Mission.GetNearbyAllyAgents(victim.Position.AsVec2, charge ? 8f : 5f, victim.Team, _near);
            int k = 0;
            foreach (Agent ally in _near)
            {
                if (ally == victim || !ally.IsHuman || !ally.IsAIControlled || !ally.IsActive()) continue;
                ally.ChangeMorale(-shock * 0.35f);
                if (++k >= 12) break;
            }
            // A formation hit from behind again and again is flanked.
            Formation fm = victim.Formation;
            if (fm != null && (what == "rear" || what == "charge"))
            {
                (float since, int count, float shakenAt) = _flankHits.TryGetValue(fm, out var v) ? v : (_t, 0, -100f);
                if (_t - since > 8f) { since = _t; count = 0; }
                count++;
                if (count >= 5 && _t - shakenAt > 20f)
                {
                    shakenAt = _t;
                    count = 0;
                    FormationsShaken++;
                    fm.ApplyActionOnEachUnit(u => { if (u.IsAIControlled) u.ChangeMorale(-6f); });
                    string side = victim.Team == Mission.PlayerTeam ? "Your" : "The enemy's";
                    Say(new TextObject($"{{=!}}{side} {fm.RepresentativeClass.ToString().ToLowerInvariant()} are being taken from behind!"), 10f);
                    Log.Info($"combat: formation {fm.FormationIndex} of team {victim.Team.TeamIndex} flanked -- shaken ({fm.CountOfUnits} men)");
                }
                _flankHits[fm] = (since, count, shakenAt);
            }
        }

        // ---------------------------------------------------------------- the stats

        /// <summary>UpdateAgentStats postfix: native's values, then ours on top.</summary>
        private static void StatsPostfix(Agent __0, AgentDrivenProperties __1)
        {
            if (__0 == null || __1 == null || !__0.IsHuman) return;
            if (OnWorker(PxStats))
            {
                // An ammo reload recomputes stats on a worker (Agent.OnWeaponAmmoReload): ours go back on at the main tick.
                _live?.RestatLater(__0);
                return;
            }
            if (LastingWounds.On) { LastingStats(__0, __1); if (!__0.IsPlayerControlled) DeafCaptainStats(__0, __1); }
            CombatMechanics m = Instance;
            State s = m?.StateOf(__0);
            if (s == null) return;
            FarStats(s, __1);
            try
            {
                float tired = !StaminaOn ? 1f : s.Tier == 3 ? 0.72f : s.Tier == 2 ? 0.85f : s.Tier == 1 ? 0.95f : 1f;
                float arm = InjuriesOn ? s.Arm : 0f;
                float leg = InjuriesOn ? s.Leg : 0f;
                bool dazed = InjuriesOn && s.Dazed;
                // Badly hurt (under 30 % health): a limp anyway.
                if (InjuriesOn && __0.Health < __0.HealthLimit * 0.3f) leg = Math.Max(leg, 0.25f);
                float wade = WaterOn ? s.Wade : 0f;
                float deck = DeckOn ? s.Deck : 0f;
                float hands = tired * (1f - 0.35f * arm) * (dazed ? 0.85f : 1f) * (1f - 0.12f * wade) * (1f - 0.05f * deck);
                float feet = (StaminaOn && s.Tier >= 2 ? 0.88f : 1f) * Math.Max(0.4f, 1f - 0.5f * leg) * (1f - 0.45f * wade) * (1f - 0.15f * deck);
                Scale(__1, DrivenProperty.SwingSpeedMultiplier, hands);
                Scale(__1, DrivenProperty.ThrustOrRangedReadySpeedMultiplier, hands);
                Scale(__1, DrivenProperty.HandlingMultiplier, hands);
                Scale(__1, DrivenProperty.BipedalRangedReadySpeedMultiplier, tired * (1f - 0.3f * arm));
                Scale(__1, DrivenProperty.ReloadSpeed, 1f - 0.3f * arm);
                Scale(__1, DrivenProperty.MaxSpeedMultiplier, feet);
                Scale(__1, DrivenProperty.CombatMaxSpeedMultiplier, feet);
                Scale(__1, DrivenProperty.WeaponInaccuracy, 1f + 1.5f * arm + (dazed ? 1f : 0f) + (StaminaOn && s.Tier == 3 ? 0.5f : 0f));
                if (!__0.IsPlayerControlled && StaminaOn && s.Tier >= 2)
                {
                    Scale(__1, DrivenProperty.AIAttackOnDecideChance, 0.5f);   // tired men wait for an opening
                }
                if (!__0.IsPlayerControlled && ShovesOn && __0.HasShieldCached)
                {
                    __1.SetStat(DrivenProperty.AiKick, __1.GetStat(DrivenProperty.AiKick) + 0.1f);   // shield men shove
                }
                s.AppliedTier = s.Tier;
                s.AppliedDazed = s.Dazed;
                s.AppliedLeg = s.Leg;
                s.AppliedArm = s.Arm;
                s.AppliedWade = s.Wade;
                s.AppliedDeck = s.Deck;
            }
            catch (Exception e)
            {
                if (m._failures++ < 5) Log.Info($"combat: stats failed: {e.Message}");
            }
        }

        private static void Scale(AgentDrivenProperties p, DrivenProperty what, float f)
        {
            if (Math.Abs(f - 1f) < 1e-4f) return;
            p.SetStat(what, p.GetStat(what) * f);
        }

        // ---------------------------------------------------------------- messages

        private void Say(TextObject t, float gap = 4f)
        {
            if (_t - _saidAt < gap) return;
            _saidAt = _t;
            InformationManager.DisplayMessage(new InformationMessage(t.ToString(), Color.FromUint(0xFFE8C070u)));
        }

        public string Report() =>
            $"swings {Swings}, kicks {Kicks}, blocks taken {BlocksTaken}, guard breaks {GuardBreaks}, spent {StaminaSpent:F0}, exhaustions {Exhaustions}; " +
            $"leg {LegWounds}, arm {ArmWounds}, dazes {Dazes}; rear {RearHits}, flank {FlankHits}, charge {ChargeHits}, formations shaken {FormationsShaken}; refreshes {Refreshes}, agents {_states.Count}";
    }
}
