using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// R-133 step 5: which run-time compile is our river shader's, as pure rules (xUnit RiverShaderRulesTests).
    /// The ribbons' material is wat_canal_clear_2 with use_flowmap. Its engine shader is "water_surface" (vc13 proof run
    /// 20261130_234355 logged it: Material.GetShader().Name), whose source is water_surface.rs -- NOT water.rs, the first
    /// design's premise, which three runs could never reach. The claim is the file water_surface.rs (that name exactly) with
    /// every define in water_river_shader_defines on -- empty by default: vc14 proof run 20261201_003055 saw
    /// the engine compile water_surface.rs only with USE_FLOWMAP=0, so every compile of that file is ours, and our shader keeps
    /// native's look wherever the flow texture has no water (no slot-14 texture or no placement on a canal mesh). The sea's water_surface_macro.rs is S5's dry draw's (agreed 2026-11-30): never claimed here.
    /// </summary>
    public static class RiverShaderRules
    {
        public const string EntryFile = "water_surface.rs";

        /// <summary>The engine shader our ribbons' material must have; WaterRibbons checks it at the first material and installs
        /// nothing when it differs (the first design's miss, caught at load instead of after a run).</summary>
        public const string RibbonShader = "water_surface";

        /// <summary>The ribbons' material shader flags with use_flowmap (wat_canal_clear_2 0x2ec + 0x2000), and their names in
        /// core.tpac's flag list for water_surface (bit order): the defines a run-time compile of the ribbons carries.</summary>
        public const ulong RibbonFlags = 0x22ec;
        public static readonly string[] WaterSurfaceFlags =
        {
            "use_tesselation", "global_water_reflection", "dynamic_water_reflections", "use_caustics", "projected_grid", "displacement",
            "do_not_use_alpha", "use_foam", "refraction", "use_depth", "depth_only_internal", "envmap_rendering_internal", "low_quality",
            "use_flowmap",
        };

        /// <summary>The flag names a water_surface material's shader-flag bits stand for.</summary>
        public static List<string> FlagNames(ulong flags)
        {
            var l = new List<string>();
            for (int i = 0; i < WaterSurfaceFlags.Length; i++) if ((flags >> i & 1UL) != 0) l.Add(WaterSurfaceFlags[i]);
            return l;
        }

        /// <summary>The pack's pixel shader of the ribbons' permutation, "size:checksum" (DXBC header bytes 4-20): water_surface.rs
        /// with the ribbons' flags is the same bytecode with or without use_flowmap, either declaration, flipped or not
        /// (water_surface.rs reads none of them). Bannerlord 1.5.7 (Native 6af2ff4c). Computed offline with the pack's recipe
        /// (tools/water/river_pack_proof.py, which first reproduces the sky's pack shader byte for byte) and equal to the create
        /// vc13 run 2's probe saw 0.45 s after the first ribbon mesh (21:44:20.024).</summary>
        public const string PackSums = "25608:b31b92f2a575522f53fd4180d2ead865";

        /// <summary>water_surface.rs's pixel input signature as ShaderCreateFail.InputSignature prints it. The sea's
        /// water_surface_macro.rs has SV_IsFrontFace0 too, so a sea create never passes this guard.</summary>
        public const string PackSignature = "SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2";

        /// <summary>A cached run-time pixel shader (CoreShaders\D3D11\*p.sacx) that is water_surface.rs's: its DXBC input signature
        /// is exactly <see cref="PackSignature"/> (the sea's water_surface_macro.rs has SV_IsFrontFace0 too, so S5's files never
        /// match). vc14 proof run 20261201_015925: a native compile from 11-23 (38500p.sacx, 33436 B) was served from the cache,
        /// so neither the pack create our target fails nor a compile ever came. The river entry takes these out (AlsoForget).</summary>
        public static bool IsRiverCacheFile(byte[] b) => b != null && InputSignature(b) == PackSignature;

        /// <summary>The DXBC container's ISGN semantics with indices ("SV_POSITION0,..."), or null.</summary>
        public static string InputSignature(byte[] b)
        {
            try
            {
                if (b == null || b.Length < 36 || b[0] != 'D' || b[1] != 'X' || b[2] != 'B' || b[3] != 'C') return null;
                int nch = BitConverter.ToInt32(b, 28);
                if (nch <= 0 || nch > 64 || 32 + nch * 4 > b.Length) return null;
                for (int c = 0; c < nch; c++)
                {
                    int o = BitConverter.ToInt32(b, 32 + c * 4);
                    if (o < 0 || o + 16 > b.Length) return null;
                    if (b[o] != 'I' || b[o + 1] != 'S' || b[o + 2] != 'G' || b[o + 3] != 'N') continue;
                    int body = o + 8, count = BitConverter.ToInt32(b, body);
                    if (count < 0 || count > 64 || body + 8 + count * 24 > b.Length) return null;
                    var names = new string[count];
                    for (int k = 0; k < count; k++)
                    {
                        int no = BitConverter.ToInt32(b, body + 8 + k * 24), idx = BitConverter.ToInt32(b, body + 8 + k * 24 + 4);
                        int s = body + no, e = s;
                        if (s < 0 || s >= b.Length) return null;
                        while (e < b.Length && b[e] != 0) e++;
                        names[k] = System.Text.Encoding.ASCII.GetString(b, s, e - s) + idx;
                    }
                    return string.Join(",", names);
                }
            }
            catch (ArgumentException) { }
            return null;
        }

        /// <summary>The engine's define test (ShaderCompileHook.On): present, not "0", not empty.</summary>
        public static bool On(IReadOnlyDictionary<string, string> defines, string name) =>
            defines != null && defines.TryGetValue(name, out string v) && v != "0" && v != "";

        /// <summary>file: the path the engine compiles ("../../Shaders/Sources/water.rs"); required: comma-separated defines.</summary>
        public static bool Claims(string file, IReadOnlyDictionary<string, string> defines, string required)
        {
            if (string.IsNullOrEmpty(file)) return false;
            int cut = Math.Max(file.LastIndexOf('/'), file.LastIndexOf('\\'));
            string name = cut >= 0 ? file.Substring(cut + 1) : file;
            if (!string.Equals(name, EntryFile, StringComparison.OrdinalIgnoreCase)) return false;
            foreach (string d in (required ?? "").Split(','))
            {
                string k = d.Trim().ToUpperInvariant();
                if (k.Length > 0 && !On(defines, k)) return false;
            }
            return true;
        }

        /// <summary>The shader's CWE_BAKED test on an 8-bit colour (0xAARRGGBB): the four channels' distance from white over
        /// 0.004 (about 1 of 255).</summary>
        public static bool IsBaked(uint c)
        {
            float d = 0f;
            for (int s = 0; s < 32; s += 8) d += 1f - ((c >> s) & 255) / 255f;
            return d > 0.004f;
        }
    }
}
