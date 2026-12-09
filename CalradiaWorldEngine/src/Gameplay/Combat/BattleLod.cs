using System;
using CalradiaWorldEngine.Gameplay.Logic;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// Cheaper distant soldiers in big battles (switch battle_lod; the user's "10,000 person battles", everyone on the
    /// field fighting: no reserves, no caves). Once the mission holds more than battle_lod_min_agents agents:
    /// <list type="bullet">
    /// <item>a soldier (or horse) farther than battle_lod_far metres from the camera is drawn at his coarsest mesh LOD
    /// (native MBAgentVisuals.SetAgentLodZeroOrMax(false): the engine's own per-agent LOD override, battle_deadlock_notes
    /// "lever B": fewer vertices to skin and draw on the render thread); within battle_lod_near he is set back to full
    /// detail. Only agents this class made coarse are ever touched;</item>
    /// <item>our own per-agent combat sampling (CombatMechanics: stamina, wounds, shocks) visits a far soldier on one
    /// round in three -- its sums run on the time since his last visit, so nothing is lost, only coarser in time.</item>
    /// </list>
    /// Native's AI, physics and animation run for everyone as before: each soldier still fights.
    /// </summary>
    public sealed class BattleLod : MissionLogic
    {
        public static bool On => BattleSettings.BattleLod;
        // (Every frame now, a few changes a frame: BattleLodRules says why -- each change rebuilds a live render record.)
        private static BattleLod _instance;
        private byte[] _state = new byte[0];   // per agent index: 0 untouched, 1 coarse (far), 2 set back to full
        private byte[] _skip = new byte[0];    // CombatMechanics' round counter for far men
        private int _cursor;

        /// <summary>Counters (log, tests).</summary>
        public int Coarse, Restored, Active;

        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            if (!On || mission == null || mission.GetMissionBehavior<BattleLod>() != null) return;
            mission.AddMissionBehavior(new BattleLod());
        }

        public override void AfterStart()
        {
            base.AfterStart();
            _instance = this;
        }

        protected override void OnEndMission()
        {
            if (_instance == this) _instance = null;
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            if (_instance == this) _instance = null;
            base.OnRemoveBehavior();
        }

        /// <summary>Whether CombatMechanics may leave this man for this round (far, and two rounds in three).</summary>
        public static bool SkipFar(Agent a)
        {
            BattleLod l = _instance;
            if (l == null || a == null || l.Active == 0) return false;
            int i = a.Index;
            if (i < 0 || i >= l._state.Length || l._state[i] != 1) return false;
            l._skip[i] = (byte)((l._skip[i] + 1) % 3);
            return l._skip[i] != 0;
        }

        public override void OnMissionTick(float dt)
        {
            try
            {
                var agents = Mission.Agents;
                int n = agents.Count;
                // (The open world, battle_lod_world_min_agents: its walking parties, townsfolk and caravans far from the
                // camera are drawn coarse too -- with a few hundred agents in a town's ring the mission never reached the
                // battle threshold.)
                int min = Mission.SceneName != null && Mission.SceneName.StartsWith("cwe_", StringComparison.Ordinal)
                    ? BattleSettings.BattleLodWorldMinAgents : BattleSettings.BattleLodMinAgents;
                bool big = n >= min;
                if (!big && Coarse == Restored) { Active = 0; return; }
                if (n == 0 || !CameraAt(out Vec3 cam)) return;
                Active = big ? 1 : 0;
                float far = BattleSettings.BattleLodFar, near = BattleLodRules.Near(far, BattleSettings.BattleLodNear);
                float far2 = far * far, near2 = near * near;
                int visits = Math.Min(n, BattleLodRules.VisitsPerFrame), sets = 0;
                for (int k = 0; k < visits && sets < BattleLodRules.MaxSetsPerFrame; k++)
                {
                    if (_cursor >= n) _cursor = 0;
                    Agent a = agents[_cursor++];
                    if (a == null || !a.IsActive() || a == Agent.Main) continue;
                    int i = a.Index;
                    if (i < 0) continue;
                    if (i >= _state.Length) Grow(i + 1);
                    var change = BattleLodRules.Decide(_state[i], (a.Position - cam).LengthSquared, far2, near2, big);
                    if (change == BattleLodRules.Change.None) continue;
                    // (Never on an agent still being set up, mounting, rebuilt or fading: AgentLodGuard; run 20261025_105655.
                    // Never without a skeleton: native's call reads it unchecked.)
                    MBAgentVisuals v = a.AgentVisuals;
                    if (!BattleLodRules.MayChange(sets, AgentLodGuard.CanTouch(a) && !a.IsFadingOut(), v != null && v.GetSkeleton() != null)) continue;
                    sets++;
                    bool coarse = change == BattleLodRules.Change.ToCoarse;
                    if (!Set(v, coarse)) continue;
                    if (coarse) { _state[i] = BattleLodRules.Coarse; Coarse++; }
                    else { _state[i] = BattleLodRules.Restored; Restored++; }
                }
            }
            catch (Exception e)
            {
                if (!_failed) Log.Info($"battle lod: tick failed: {e.GetType().Name}: {e.Message}");
                _failed = true;
            }
        }

        private bool _failed;

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            // Agent indices are reused: a new man must not inherit a dead one's LOD state.
            int i = affectedAgent?.Index ?? -1;
            if (i >= 0 && i < _state.Length) { _state[i] = 0; _skip[i] = 0; }
        }

        private void Grow(int size)
        {
            int to = Math.Max(size, _state.Length * 2 + 64);
            Array.Resize(ref _state, to);
            Array.Resize(ref _skip, to);
        }

        private static bool Set(MBAgentVisuals v, bool coarse)
        {
            try
            {
                v.SetAgentLodZeroOrMax(!coarse);
                return true;
            }
            catch (Exception) { return false; }
        }

        internal static bool CameraAt(out Vec3 at)
        {
            if (ScreenManager.TopScreen is MissionScreen ms && ms.CombatCamera != null)
            {
                at = ms.CombatCamera.Position;
                return true;
            }
            at = Agent.Main?.Position ?? Vec3.Invalid;
            return Agent.Main != null;
        }
    }
}
