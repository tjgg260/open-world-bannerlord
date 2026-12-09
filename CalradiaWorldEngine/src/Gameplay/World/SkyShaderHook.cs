using System.Collections.Concurrent;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// The own sky's compile hook (sky_own=5), one of two routes chosen once a session by shader_hooks_shared:
    /// 0 (default) = <see cref="SkyShaderHookV1"/>, today's code unchanged (its own patch of TaleWorlds.Native.dll's
    /// D3DCompileFromFile import slot); 1 = <see cref="SkyShaderHookShared"/>, the sky as one entry of
    /// <see cref="ShaderCompileHook"/>, the shared hook other entries (R-133's river shader) chain on. An entry other than the
    /// sky registers only with shader_hooks_shared=1: the V1 hook takes the slot on its own and puts back what it saved.
    /// </summary>
    internal static class SkyShaderHook
    {
        /// <summary>Read once: a route never changes while a hook of it may hold the slot.</summary>
        internal static readonly bool Shared = BattleSettings.ShaderHooksShared;

        public static int Compiles => Shared ? SkyShaderHookShared.Compiles : SkyShaderHookV1.Compiles;
        public static int Redirects => Shared ? SkyShaderHookShared.Redirects : SkyShaderHookV1.Redirects;
        public static int Failures => Shared ? SkyShaderHookShared.Failures : SkyShaderHookV1.Failures;
        /// <summary>sky_own_shader_cache hits (V1 only: the shared route has no own shader cache yet, so 0 under shader_hooks_shared=1).</summary>
        public static int CacheHits => Shared ? 0 : SkyShaderHookV1.CacheHits;
        public static bool Installed => Shared ? SkyShaderHookShared.Installed : SkyShaderHookV1.Installed;
        public static ConcurrentQueue<string> Messages => Shared ? SkyShaderHookShared.Messages : SkyShaderHookV1.Messages;
        public static string SourcePath => Shared ? SkyShaderHookShared.SourcePath : SkyShaderHookV1.SourcePath;

        public static void Note(string line)
        {
            if (Shared) SkyShaderHookShared.Note(line); else SkyShaderHookV1.Note(line);
        }

        public static bool Install(out string why) => Shared ? SkyShaderHookShared.Install(out why) : SkyShaderHookV1.Install(out why);

        public static void ForgetCachedAtClose()
        {
            if (Shared) SkyShaderHookShared.ForgetCachedAtClose(); else SkyShaderHookV1.ForgetCachedAtClose();
        }

        public static void Remove()
        {
            if (Shared) SkyShaderHookShared.Remove(); else SkyShaderHookV1.Remove();
        }
    }
}
