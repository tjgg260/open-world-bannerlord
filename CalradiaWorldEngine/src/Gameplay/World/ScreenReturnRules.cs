namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>screen_return_no_preload's rule (D120; ScreenReturnPreload), pure for the offline tests.</summary>
    public static class ScreenReturnRules
    {
        /// <summary>Skip native's whole-scene preload only with the switch on, in the open world still running, and only once the
        /// scene has rendered: a return from a screen, never the mission's first activation under the loading screen.</summary>
        public static bool SkipPreload(bool on, bool openWorld, bool missionEnded, bool renderedBefore) => on && openWorld && !missionEnded && renderedBefore;
    }
}
