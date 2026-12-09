using System;
using Path = System.IO.Path;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// R-133 step 5 (the user 2026-11-29: "D": the baked water played back through our own river shader with foam in the
    /// water): the river's entry on the shared shader hooks (ShaderCompileHook / ShaderCreateFail, main e0bbacb4). Only with
    /// shader_hooks_shared=1: at 0 the sky's V1 hook holds the import slot alone (coordinator-3, 2026-11-29), and a second hook
    /// on that slot is the chain trap.
    /// - Compile: a run-time compile of water_surface.rs (the engine shader "water_surface" that draws wat_canal_clear_2: vc13 run
    ///   20261130_234355; NOT water.rs, the first design's miss) with water_river_shader_defines on (RiverShaderRules.Claims) gets
    ///   Shaders/cwe_river_water_surface.rs from this module under native's path (tools/water/make_river_shader.py: native's
    ///   pixel shader with P1-P4; the flow from the world-space texture WaterRibbons builds, RiverFlowTexture). The sea's
    ///   water_surface_macro.rs is S5's dry draw's (agreed 2026-11-30): never claimed here.
    /// - Pack: the shader pack holds the permutation, so no compile comes. The create target fails the pack's ribbon pixel
    ///   shader once (water_river_shader_pack, "size:checksum": RiverShaderRules.PackSums, water_surface.rs 25608:b31b92f2),
    ///   so the stage compiles from source: ours. Computed offline with the pack's recipe (tools/water/river_pack_proof.py:
    ///   the sky's pack shader byte for byte) and equal to vc13 run 2's probed create 0.45 s after the first ribbon mesh.
    ///   The engine creates a pixel shader at its first draw, i.e. when a ribbon is first in view, which may be minutes after
    ///   the first ribbon mesh (run 2's 17 s probe never saw it). So the target stays armed from the first mesh until its hit
    ///   or world close: a create of another size costs one compare.
    ///   water_river_shader_probe=1 arms a probe instead, which logs every pixel create for a while after the first mesh.
    /// - Fail-safe: no source, a refused hook (a wrapped device) or no compile: the ribbons keep native's shader, which reads
    ///   only the vertex alpha (now the foam): the D036 run (mouth-tail-failed, 11-22) showed vertex alpha on this material
    ///   has no visible effect.
    /// - Cache: the entry's own checksum list (river_shader_cache.txt) takes only its own .sacx files out at the next install.
    /// Switch water_river_shader (default 0; owner R-133, built 2026-11-29, offline only -- no run id).
    /// </summary>
    internal static class WaterRiverShader
    {
        private const string Name = "river";

        private static readonly ShaderCompileHook.Entry Entry = new ShaderCompileHook.Entry
        {
            Name = Name,
            Prefix = "river shader hook",
            Noun = "our river water",
            Match = (file, defines) => RiverShaderRules.Claims(file, defines, BattleSettings.WaterRiverShaderDefines),
            LogsUnclaimed = BattleSettings.WaterRiverShaderProbe,
            // (the engine's run-time cache serves an old native compile of water_surface.rs before any pack create or compile can
            // come -- vc14 proof run 20261201_015925, 38500p.sacx from 11-23: every cached water_surface.rs pixel shader goes, by
            // its input signature, at install and at world close; the engine then compiles from source: ours)
            AlsoForget = f =>
            {
                if (!f.EndsWith("p.sacx", StringComparison.OrdinalIgnoreCase)) return false;
                try { return RiverShaderRules.IsRiverCacheFile(System.IO.File.ReadAllBytes(f)); }
                catch (System.IO.IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            },
            ForgetFileText = "a cached water_surface.rs pixel shader (by its input signature)",
            ForgetCountText = "by water_surface.rs's signature",
        };

        private static readonly ShaderCreateFail.Target Target = new ShaderCreateFail.Target
        {
            Name = "river",
            Prefix = "river create hook",
            What = "the pack's water_surface.rs pixel shader (wat_canal_clear_2: the ribbons, and plain canals with the same bytes)",
            // (a plain canal, 0x2ec, and the ribbons, 0x22ec, are two permutations with ONE pack bytecode, and the canal's create may
            // come first: every create of it fails, up to MaxHits -- a canal's then compiles native's source, unclaimed -- and Tick
            // disarms once our own compile has come)
            MaxHits = 8,
            TimeoutMs = 20000,   // (the probe's; the pack list sets PackTimeoutMs at Arm)
            Signature = RiverShaderRules.PackSignature,
        };
        private const long ProbeTimeoutMs = 20000;
        /// <summary>The pack list stays armed until its hit or world close (the first draw of a ribbon comes when one is in view).</summary>
        private const long PackTimeoutMs = long.MaxValue;

        private static bool _armedOnce;

        /// <summary>The ribbons mean to use our shader: the switch on, and the shared hooks the session's route.</summary>
        public static bool Wanted => BattleSettings.WaterRiverShader && SkyShaderHook.Shared;
        public static bool Installed => ShaderCompileHook.IsRegistered(Name);
        public static int Redirects => Entry.Redirects;
        public static int Failures => Entry.Failures;
        public static string SourcePath => Path.Combine(ModulePaths.Own, "Shaders",
            BattleSettings.WaterRiverShaderDebug ? "cwe_river_water_surface_debug.rs" : "cwe_river_water_surface.rs");

        public static bool Install(out string why)
        {
            _armedOnce = false;
            if (!SkyShaderHook.Shared) { why = "shader_hooks_shared=0 (the sky's V1 hook holds the import slot alone)"; return false; }
            Entry.SourcePath = SourcePath;
            Entry.ChecksumList = Path.Combine(ModulePaths.Own, "river_shader_cache.txt");
            return ShaderCompileHook.Register(Entry, out why);
        }

        /// <summary>The flow texture's placement for this world, as compile-time constants prepended to our source (debug v5 run
        /// 20261201_083502: the mesh vector argument never reaches the water draw on the GPU; the shader's camera is our frame).
        /// Main thread, after Install and before the first ribbon is drawn (the compile comes at the first draw).</summary>
        public static void Place(float originX, float originY, float invExtent)
        {
            if (!Installed || Entry.Source == null) return;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string head = "#define CWE_FLOW_INV " + invExtent.ToString("R", ci) + "f\n#define CWE_FLOW_ORIGIN float2(" +
                          originX.ToString("R", ci) + "f, " + originY.ToString("R", ci) + "f)\n";
            byte[] h = System.Text.Encoding.ASCII.GetBytes(head), src = System.IO.File.ReadAllBytes(SourcePath), all = new byte[h.Length + src.Length];
            Buffer.BlockCopy(h, 0, all, 0, h.Length);
            Buffer.BlockCopy(src, 0, all, h.Length, src.Length);
            Entry.Source = all;
            Log.Info($"river shader hook: flow texture placed in our source: origin ({originX:F1}, {originY:F1}), 1/extent {invExtent:G6}");
        }

        /// <summary>At the first ribbon mesh: the pack's listed creates failed once, or the probe armed. Main thread.</summary>
        public static void ArmAtFirstMesh()
        {
            if (_armedOnce || !Installed) return;
            _armedOnce = true;
            string why;
            if (BattleSettings.WaterRiverShaderProbe)
            {
                Target.Probe = true;
                Target.TimeoutMs = ProbeTimeoutMs;
                Target.Sums = Array.Empty<(ShaderCreateFail.Stage, long, string)>();
            }
            else
            {
                Target.Probe = false;
                Target.TimeoutMs = PackTimeoutMs;
                Target.Sums = ShaderCreateFail.ParseSums(BattleSettings.WaterRiverShaderPack);
                if (Target.Sums.Length == 0)
                {
                    Log.Info("river create hook: no pack list (water_river_shader_pack empty): only a run-time compile reaches our shader");
                    return;
                }
            }
            if (!ShaderCreateFail.Arm(Target, out why)) Log.Info($"river create hook: not armed ({why}): native's shader if the pack holds it");
        }

        /// <summary>Per frame (WaterRibbons): the target's timeout, and the hook's lines written.</summary>
        public static void Tick()
        {
            if (Target.IsArmed) ShaderCreateFail.Tick(Target);
            if (Target.IsArmed && !Target.Probe && Entry.Redirects > 0) ShaderCreateFail.Disarm(Target, "our river shader compiled");
            while (ShaderCompileHook.Messages.TryDequeue(out string line)) Log.Info(line);
        }

        /// <summary>World close (no scene objects touched): the target disarmed, the entry unregistered (its counts logged).</summary>
        public static void Remove()
        {
            if (Target.IsArmed) ShaderCreateFail.Disarm(Target, "world close");
            if (Installed) ShaderCompileHook.Unregister(Name);
            _armedOnce = false;
        }
    }
}
