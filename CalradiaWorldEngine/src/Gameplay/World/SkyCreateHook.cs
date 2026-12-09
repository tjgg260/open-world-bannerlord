namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The own sky's create-fail hook (sky_own=5 with the vanilla pack), one of two routes chosen once a session by
    /// shader_hooks_shared (<see cref="SkyShaderHook.Shared"/>): 0 (default) = <see cref="SkyCreateHookV1"/>, today's code
    /// unchanged; 1 = <see cref="SkyCreateHookShared"/>, the sky as one target of <see cref="ShaderCreateFail"/>.
    /// </summary>
    internal static class SkyCreateHook
    {
        private static bool Shared => SkyShaderHook.Shared;

        public static int Arms => Shared ? SkyCreateHookShared.Arms : SkyCreateHookV1.Arms;
        public static int Hits => Shared ? SkyCreateHookShared.Hits : SkyCreateHookV1.Hits;
        public static int Restores => Shared ? SkyCreateHookShared.Restores : SkyCreateHookV1.Restores;
        public static bool Armed => Shared ? SkyCreateHookShared.Armed : SkyCreateHookV1.Armed;

        public static void ResetCounts()
        {
            if (Shared) SkyCreateHookShared.ResetCounts(); else SkyCreateHookV1.ResetCounts();
        }

        public static bool Arm(out string why) => Shared ? SkyCreateHookShared.Arm(out why) : SkyCreateHookV1.Arm(out why);

        public static void Disarm(string why)
        {
            if (Shared) SkyCreateHookShared.Disarm(why); else SkyCreateHookV1.Disarm(why);
        }

        public static void Tick()
        {
            if (Shared) SkyCreateHookShared.Tick(); else SkyCreateHookV1.Tick();
        }
    }
}
