using System.Diagnostics;
using TaleWorlds.MountAndBlade.View.MissionViews;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// sky_own=5: keeps the mission's loading screen up until our sky shader's compiles have landed (battle_settings
    /// sky_own_gate, default 1). MissionScreen.OnFrameTick lets the loading screen go only once rendering has started, its
    /// 15-frame countdown is over and every mission view's IsReady() is true (v1.5.6, decompiled); the world's first mission
    /// ticks and rendered frames run behind it. The own sky goes on in the director's first frame after its skybox pre-warm;
    /// the pack's sky pixel shader then fails once (SkyCreateHook) and the engine compiles ours (~0.7 s), and the environment
    /// probe's pass (the same flags without depth flipping, not in the pack) compiles ours a second time when the probe
    /// draws the sky. This view answers false until both are in, so both fall in the load:
    ///   our material on and one compile of ours: one more probe refresh is asked for, then up to sky_own_gate_second_s
    ///   for the second compile; two compiles: ready. Off, failed or past sky_own_gate_s: ready, and the line says why.
    /// It can never hold the loading screen for good: sky_own_gate_s (30 s, at most 60) ends it whatever happened, and
    /// OwnSky's fail-safe (no compile of ours, a failed compile, a hook that cannot install) sets Failed well before that.
    /// Only added to the world's views when sky_own=5 and sky_own_gate=1 at the mission's start (GameplayHost).
    /// </summary>
    public class OwnSkyLoadGate : MissionView
    {
        private readonly Stopwatch _since = new Stopwatch();
        private bool _done, _refreshAsked;
        private double _firstAt = -1;
        private int _held;

        public override bool IsReady()
        {
            if (_done) return true;
            if (!_since.IsRunning) _since.Start();
            _held++;
            double t = _since.Elapsed.TotalSeconds;
            int ours = OwnSky.CompiledThisWorld;
            if (BattleSettings.SkyOwn != 5) return Release("sky_own is no longer 5");
            if (OwnSky.Failed) return Release("own sky failed");
            if (t > BattleSettings.SkyOwnGateSeconds) return Release($"timed out at {BattleSettings.SkyOwnGateSeconds:F0} s (our material on {OwnSky.On}, compiles {ours}, create hook armed {SkyCreateHook.Armed}, hits {SkyCreateHook.Hits})");
            if (!OwnSky.On) return false;
            if (ours == 0)
            {
                // A later world of a session whose earlier world compiled both passes: the engine may still hold them and
                // compile nothing (the sky is ours already); a compile that does come lands within ~2 s of the material
                // going on and takes the usual path below. (A first world waits on: OwnSky's fail-safe ends it.)
                if (OwnSky.CompiledThisSession >= 2 && OwnSky.OnForSeconds > BattleSettings.SkyOwnGateEarlierSeconds)
                    return Release($"compiled earlier in this session: no new compile within {BattleSettings.SkyOwnGateEarlierSeconds:F0} s of our material going on");
                return false;
            }
            if (ours >= 2) return Release(SkyShaderHook.CacheHits > 0 ? $"both passes in ({SkyShaderHook.CacheHits} from our module's cache, not compiled)" : "both passes compiled");
            if (!_refreshAsked)
            {
                // The main view's pass is in; the environment probe draws the sky in the second pass's permutation.
                _refreshAsked = true;
                _firstAt = t;
                AtmosphereDirector.Current?.ForceEnvmapRefresh();
            }
            if (t - _firstAt < BattleSettings.SkyOwnGateSecondSeconds) return false;
            return Release($"one compile only: no second within {BattleSettings.SkyOwnGateSecondSeconds:F0} s of the first");
        }

        private bool Release(string why)
        {
            _done = true;
            Log.Info($"own sky gate: loading screen let go after {_held} checks, {_since.Elapsed.TotalSeconds:F1} s held -- {why}; " +
                     $"our compiles this world {OwnSky.CompiledThisWorld}, create hook hits {SkyCreateHook.Hits}");
            return true;
        }
    }
}
