namespace CalradiaWorldEngine.Gameplay.Logic
{
    /// <summary>
    /// siege_fades_safe (0.2.1): how a man our sieges send off the field leaves it. Native's Agent.FadeOut(false, true) fades the
    /// rider slowly but removes his horse at once; while the rider fades, native's parallel cached-values tick
    /// (Agent.ParallelUpdateCachedAndFormationValuesForAIAgent, on a worker) reads MountAgent.WalkingSpeedLimitOfMountable through the
    /// dropped horse: EXCEPTION 0xC0000005 at Native+0x6E6D4D (MBAPI 133), run 20261203_172627, 12 ms after CampaignAssault.Finish
    /// faded the whole field. The same crash as HOTFIX row 33 (SafeFade), on the siege's own fade sites. Game-free (LeaveRuleTests).
    /// </summary>
    public static class LeaveRule
    {
        public enum How
        {
            /// <summary>Native's own FadeOut(false, true): a man on foot (nothing to drop), or the switch off (0.2 exactly).</summary>
            Native,
            /// <summary>Rider and horse removed at once, together (FadeOut(true, true)): unseen, or no tick to send the horse later.</summary>
            Together,
            /// <summary>The rider fades alone, his horse kept under him and sent once he has gone (SafeFade's level-1 path).</summary>
            KeepHorse,
        }

        /// <param name="switchOn">siege_fades_safe.</param>
        /// <param name="liveMount">The man rides a horse still in the mission.</param>
        /// <param name="unseen">Nobody sees him (PartyPresence.Hidden; true when there is no PartyPresence to ask).</param>
        /// <param name="horseTick">Something will send the kept horse after its rider (PartyPresence's tick runs SafeFade.Tick).</param>
        public static How Choose(bool switchOn, bool liveMount, bool unseen, bool horseTick)
        {
            if (!switchOn || !liveMount) return How.Native;
            if (unseen || !horseTick) return How.Together;
            return How.KeepHorse;
        }
    }
}
