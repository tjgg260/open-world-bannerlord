namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// Route A with the vanilla shader pack present (OWN_SKY.md, 2026-11-12): the own sky's target in the shared
    /// <see cref="ShaderCreateFail"/>. The pack holds the skybox permutation our sky material asks for (use_cubemap +
    /// use_360_panaroma), so the engine never compiles it and <see cref="SkyShaderHook"/> never runs. While sky_own=5 first
    /// applies its material, the ONE creation whose bytecode is the pack's skybox use_cubemap + use_360_panaroma pixel shader
    /// (its size, DXBC checksum and input signature: sky_own_pack_ps, sky_own_pack_ps_sig) is failed, and the sky's target
    /// disarms at once; the engine logs "CreatePixelShader failed for cached bytecode, will fallback to runtime compile" and
    /// compiles skybox.rs at run time -- the compile SkyShaderHook turns into ours. Also disarmed at sky_own_arm_ms, at world
    /// close and on any exception. The vertex shader stays native's: cwe_sky.rs uses native's vs_skybox.
    /// The coordinator's go, 2026-11-12: armed as briefly as possible, exactly one failure, logged arm / hit / restore.
    /// Only the first own-sky world on a given run-time cache takes the hit: the engine then lists our permutations in
    /// CoreShaders\D3D11\shader_mapping.bin and from the next world on looks there first (the .sacx is gone, so it compiles
    /// straight away). SkyShaderHook disarms this target (only) at that main-pass compile, before any create.
    /// The device slot itself is the shared registry's (the water field's sea is the other target); the log lines are as
    /// before the shared hook when the sky is the only target armed.
    /// </summary>
    internal static class SkyCreateHookShared
    {
        private static readonly ShaderCreateFail.Target Target = new ShaderCreateFail.Target
        {
            Name = "sky",
            Prefix = "sky create hook",
            What = "the pack's skybox pixel shader",
            DisarmAtFirstHit = true,   // (sky_own_pack_ps: one sum per game build; a build creates only its own, as main)
        };

        public static int Arms => Target.Arms;
        public static int Hits => Target.Hits;
        public static int Restores => Target.Restores;
        public static bool Armed => Target.IsArmed;

        public static void ResetCounts() => Target.ResetCounts();

        /// <summary>Arms the sky's target until the pack's skybox pixel shader is created once (then failed and the target
        /// disarmed) or <see cref="Disarm"/>. False and why when anything does not check out.</summary>
        public static bool Arm(out string why)
        {
            if (BattleSettings.SkyOwnFailsafeTest == 2) { why = "test: sky_own_failsafe_test=2 (the create hook not armed)"; return false; }
            Target.Sums = ShaderCreateFail.ParseSums(BattleSettings.SkyOwnPackPs);
            if (Target.Sums.Length == 0) { why = "no target (sky_own_pack_ps empty)"; return false; }
            Target.Signature = BattleSettings.SkyOwnPackPsSig;
            Target.TimeoutMs = BattleSettings.SkyOwnArmMs;
            return ShaderCreateFail.Arm(Target, out why);
        }

        /// <summary>The sky's target disarmed (idempotent): after the hit, at a timeout, at world close, on an exception.</summary>
        public static void Disarm(string why) => ShaderCreateFail.Disarm(Target, why);

        /// <summary>Per frame from OwnSky: disarms when nothing matched within sky_own_arm_ms.</summary>
        public static void Tick() => ShaderCreateFail.Tick(Target);
    }
}
