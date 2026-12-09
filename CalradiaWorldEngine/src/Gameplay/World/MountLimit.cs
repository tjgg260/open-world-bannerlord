using System.Collections.Generic;
using System.Linq;
using TaleWorlds.MountAndBlade;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One place that sets a horse's speed limit for every reason at once (integration review, 2026-10-17): the road's
    /// off-road cap (Roads.RoadMountCap, a multiplier) and a blown horse (Survival.HorseWind, a canter in m/s) both
    /// held the player's horse with Agent.SetMaximumSpeedLimit and both let it go with -1 -- each lifting the other's.
    /// Each feature now sets or clears its own reason; the engine gets the lowest speed in m/s, times the product of the
    /// multipliers (or the multipliers alone), or no limit when none is left.
    /// </summary>
    public static class MountLimit
    {
        private sealed class Limits
        {
            public readonly Dictionary<string, float> Absolute = new Dictionary<string, float>();
            public readonly Dictionary<string, float> Multiplier = new Dictionary<string, float>();
        }

        private static readonly Dictionary<Agent, Limits> ByAgent = new Dictionary<Agent, Limits>();
        internal static readonly bool WorldStateByAgent = WorldStatics.Register("MountLimit.ByAgent", ByAgent);

        /// <summary>Holds the agent to <paramref name="value"/> for this reason: m/s, or a share of its speed.</summary>
        public static void Set(Agent a, string reason, float value, bool multiplier)
        {
            if (a == null) return;
            if (!ByAgent.TryGetValue(a, out Limits l)) ByAgent[a] = l = new Limits();
            (multiplier ? l.Multiplier : l.Absolute)[reason] = value;
            (multiplier ? l.Absolute : l.Multiplier).Remove(reason);
            Apply(a, l);
        }

        public static void Clear(Agent a, string reason)
        {
            if (a == null || !ByAgent.TryGetValue(a, out Limits l)) return;
            if (!l.Absolute.Remove(reason) & !l.Multiplier.Remove(reason)) return;
            Apply(a, l);
            if (l.Absolute.Count == 0 && l.Multiplier.Count == 0) ByAgent.Remove(a);
        }

        public static bool Has(Agent a, string reason) =>
            a != null && ByAgent.TryGetValue(a, out Limits l) && (l.Absolute.ContainsKey(reason) || l.Multiplier.ContainsKey(reason));

        private static void Apply(Agent a, Limits l)
        {
            foreach (Agent gone in ByAgent.Keys.Where(x => !x.IsActive()).ToList()) ByAgent.Remove(gone);
            if (!a.IsActive()) return;
            float mult = 1f;
            foreach (float m in l.Multiplier.Values) mult *= m;
            if (l.Absolute.Count > 0) a.SetMaximumSpeedLimit(l.Absolute.Values.Min() * mult, false);
            else if (l.Multiplier.Count > 0) a.SetMaximumSpeedLimit(mult, true);
            else a.SetMaximumSpeedLimit(-1f, false);
        }
    }
}
