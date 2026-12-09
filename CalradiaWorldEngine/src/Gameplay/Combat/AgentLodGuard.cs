using System;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Combat
{
    /// <summary>
    /// When an agent's render LOD may be forced (MBAgentVisuals.SetAgentLodZeroOrMax), shared by BattleLod and the
    /// performance lane's open-world variant. Run 20261025_105655 crashed Agent_renderer (Native+0x59F640, a worker
    /// reading a bad render-record pointer) when coarse LOD was forced on men of a 132-man party spawning 283 m away:
    /// the visuals were still being set up. So an agent is touched only when:
    /// <list type="bullet">
    /// <item>he is active, with visuals, and was built at least <see cref="GraceSeconds"/> ago (OnAgentBuild; an agent
    /// first seen here counts as built now);</item>
    /// <item>he hasn't mounted or dismounted (OnAgentMount / OnAgentDismount), or had his visuals rebuilt
    /// (<see cref="MarkRebuilt"/>: equipment swaps, bone scales), within the grace;</item>
    /// <item>he isn't in a mount or dismount action now, and nor is his horse's rider or his rider's horse.</item>
    /// </list>
    /// </summary>
    public sealed class AgentLodGuard : MissionLogic
    {
        public const float GraceSeconds = 5f;
        private static AgentLodGuard _instance;
        private float[] _since = new float[0];   // per agent index: mission time of the last build / mount / rebuild; -1 none

        public static void OnMissionBehaviorInitialize(Mission mission)
        {
            MainThread.Mark();
            if (mission == null || mission.GetMissionBehavior<AgentLodGuard>() != null) return;
            mission.AddMissionBehavior(new AgentLodGuard());
        }

        // (Added in SubModule.OnMissionBehaviorInitialize, after the engine has called OnBehaviorInitialize: EarlyStart.)
        public override void EarlyStart()
        {
            base.EarlyStart();
            _instance = this;
        }

        public override void OnRemoveBehavior()
        {
            if (_instance == this) _instance = null;
            base.OnRemoveBehavior();
        }

        public override void OnAgentBuild(Agent agent, Banner banner) => Mark(agent);
        public override void OnAgentMount(Agent agent) { Mark(agent); Mark(agent?.MountAgent); }
        public override void OnAgentDismount(Agent agent) => Mark(agent);

        // (These two and OnAgentDismount come from worker threads too: they only write one float, and Mark grows the array
        // on the main thread only.)
        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow) => Clear(affectedAgent);
        public override void OnAgentDeleted(Agent affectedAgent) => Clear(affectedAgent);

        /// <summary>Our own code rebuilt this agent's visuals (UpdateSpawnEquipmentAndRefreshVisuals, a skeleton scale).</summary>
        public static void MarkRebuilt(Agent a) => _instance?.Mark(a);

        /// <summary>Whether this agent's LOD may be forced now.</summary>
        public static bool CanTouch(Agent a)
        {
            AgentLodGuard g = _instance;
            if (g == null || a == null || !a.IsActive() || a.AgentVisuals == null) return false;
            float now = g.Mission.CurrentTime;
            int i = a.Index;
            if (i < 0) return false;
            if (i >= g._since.Length || g._since[i] < 0f) { g.Mark(a); return false; }   // first seen: counts as just built
            if (now - g._since[i] < GraceSeconds) return false;
            if (Mounting(a) || Mounting(a.RiderAgent) || Mounting(a.MountAgent)) return false;
            return true;
        }

        /// <summary>Whether a native call that rebuilds an agent's stats or action set may be made now: active, with visuals,
        /// not fading out, built at least <paramref name="minAge"/> seconds ago, not mid-mount (combat_refresh_guard).</summary>
        public static bool Settled(Agent a, float minAge)
        {
            AgentLodGuard g = _instance;
            if (a == null || !a.IsActive() || a.AgentVisuals == null || a.IsFadingOut()) return false;
            if (g == null) return true;
            int i = a.Index;
            if (i < 0) return false;
            if (i >= g._since.Length || g._since[i] < 0f) { g.Mark(a); return false; }
            if (g.Mission.CurrentTime - g._since[i] < minAge) return false;
            return !(Mounting(a) || Mounting(a.MountAgent));
        }

        private static bool Mounting(Agent a)
        {
            if (a == null || !a.IsActive()) return false;
            Agent.ActionCodeType t = a.GetCurrentActionType(0);
            return t == Agent.ActionCodeType.Mount || t == Agent.ActionCodeType.Dismount;
        }

        private void Mark(Agent a)
        {
            if (a == null) return;
            int i = a.Index;
            if (i < 0) return;
            if (i >= _since.Length)
            {
                if (MainThread.IsWorker) return;   // (no allocation off the main thread)
                int old = _since.Length;
                Array.Resize(ref _since, Math.Max(i + 1, old * 2 + 64));
                for (int k = old; k < _since.Length; k++) _since[k] = -1f;
            }
            _since[i] = Mission.CurrentTime;
        }

        private void Clear(Agent a)
        {
            int i = a?.Index ?? -1;
            if (i >= 0 && i < _since.Length) _since[i] = -1f;
        }
    }
}
