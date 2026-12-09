using HarmonyLib;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.Sieges
{
    /// <summary>
    /// siege_proximity_managed (coordinator-3, 12-05; 0.2's siege crash). The siege's mission objects (LadderQueueManager,
    /// SiegeLadder, StonePile, VolumeBox: the only singleplayer users of native's AgentProximityMap) search for agents near
    /// them through native's proximity map; in the open world that search read a null map at Native+0x543D2A ("read
    /// 0x98BE8": the search state's first field) on the main thread (run 20261205_153440, 11 s into the second assault) and
    /// on a worker's parallel tick (20261203_163017, 74 s into the first), from managed code through the FindNext thunk.
    /// Field battles never search it, which is why only the sieges crashed.
    ///
    /// Native's own AgentProximityMap has a second path, "LoopAllAgents" (BeginSearch, when the radius is over
    /// Mission.ProximityMapMaxSearchRadius): it walks Mission.Agents in managed code and never touches the native map. With
    /// the switch on, ProximityMapMaxSearchRadius answers 0 in the open-world mission, so every such search takes that path
    /// (StonePile's CanSearchRadius false takes its own attacker-team loop). Cost: one pass over the mission's agents per
    /// search (about 20 searches a tick in an assault: well under 1 ms at 2,000 agents). Called on worker threads too: the
    /// prefix reads one setting and a per-mission cached flag, no allocation.
    /// </summary>
    internal static class ProximityGuard
    {
        private sealed class Seen
        {
            public readonly Mission Mission;
            public readonly bool World;
            public Seen(Mission m, bool w) { Mission = m; World = w; }
        }

        private static volatile Seen _seen;   // one object a mission: read and replaced whole, so threads never mix two missions' answers

        public static int Answered;

        public static void Apply(Harmony h)
        {
            var target = AccessTools.Method(typeof(Mission), "ProximityMapMaxSearchRadius");
            if (target == null) { GameplayHost.PatchFailures.Add("Mission.ProximityMapMaxSearchRadius: not found"); return; }
            h.Patch(target, prefix: new HarmonyMethod(typeof(ProximityGuard), nameof(MaxRadiusPrefix)));
            GameplayHost.Patched.Add("Mission.ProximityMapMaxSearchRadius (prefix: siege_proximity_managed)");
        }

        private static bool MaxRadiusPrefix(Mission __instance, ref float __result)
        {
            if (!BattleSettings.SiegeProximityManaged || __instance == null) return true;
            Seen s = _seen;
            if (s == null || !ReferenceEquals(s.Mission, __instance))
            {
                s = new Seen(__instance, GameplayHost.IsOpenWorld(__instance));
                _seen = s;
            }
            if (!s.World) return true;
            __result = 0f;
            Answered++;
            return false;
        }
    }
}
