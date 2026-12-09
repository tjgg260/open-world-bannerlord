namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// When a riderless mount leaves the open world (battle_settings rout_mounts_on_main; the R-125 crash, run 20261124_163320).
    /// <para>Native (decompiled 1.5.6): CommonAIComponent.OnTickParallel, every 0.5-0.6 s for an AI agent, asks Mission.CanAgentRout -- running
    /// away, retreating, or a wanderer wandering, with no rider; then Mission.CanAgentRout_AdditionalCondition, which is ours (Scouts.CanRout: not the
    /// player's horse, not a fallen scout's horse coming home, and out of sight) -- and, at its retreat point or outside the mission's boundaries or
    /// near one, calls Agent.StartFadingOut. That runs inside Mission.AgentTickMT, the parallel tick that walks Mission.AllAgents by index on the
    /// engine's workers (and on the main thread while it waits), and an unseen agent goes at once (SafeFade), out of the list the other jobs walk.</para>
    /// <para>With the switch, native is told no for every riderless mount, and Scouts' main tick asks the same questions here and fades the mount
    /// between ticks. Same answers as native, another time and thread. No game types: the xUnit project compiles it (LooseMountRuleTests).</para>
    /// </summary>
    public static class LooseMountRule
    {
        /// <summary>Native's fade-out timer: 0.5 s plus up to 0.1 s at random (CommonAIComponent's constructor). The main tick's sweep runs as often.</summary>
        public const float Period = 0.5f;

        /// <summary>Mission.CanAgentRout's own test for a mount with no rider, then Scouts': it may leave.</summary>
        public static bool MayLeave(bool runningAway, bool retreating, bool canWander, bool wandering, bool playersHorse, bool scoutsHorse, bool hidden) =>
            (runningAway || retreating || (canWander && wandering)) && !playersHorse && !scoutsHorse && hidden;

        /// <summary>CommonAIComponent's reach: the timer's period times the speed squared, plus twice the body's capsule radius (as native has it, a
        /// squared distance with a length added).</summary>
        public static float ReachSquared(float period, float speedSquared, float capsuleRadius) => period * speedSquared + 2f * capsuleRadius;

        /// <summary>Where native fades it: at its retreat point (both in the plane and on the ground), or outside the boundaries, or near the closest one.</summary>
        public static bool AtEdge(bool retreatValid, float retreatPlaneSquared, float retreatGroundSquared, bool insideBoundaries, float boundarySquared, float reachSquared) =>
            (retreatValid && retreatPlaneSquared < reachSquared && retreatGroundSquared < reachSquared) || !insideBoundaries || boundarySquared < reachSquared;

        /// <summary>Scouts.CanRout's answer to native for a mount with no rider: never while the main tick does it.</summary>
        public static bool NativeMay(bool onMainTick, bool mayLeave) => !onMainTick && mayLeave;
    }
}
