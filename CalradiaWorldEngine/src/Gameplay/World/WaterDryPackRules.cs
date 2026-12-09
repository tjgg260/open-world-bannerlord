using System;
using System.Collections.Generic;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One Water Field V1 (S5 12-01; Relay: "a hard-coded hash list that changes per build will break the fix"): which pixel-shader
    /// creates are the sea's pack shaders, picked at run time by their DXBC input signature instead of a list of checksums, as pure
    /// rules (xUnit WaterDryPackRulesTests).
    /// The pair's off arm (vc13, 12-01) logged 1769 pixel creates; exactly three had the input signature
    /// "SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2,SV_IsFrontFace0", and those three are the sea's water_surface_macro
    /// permutations (6044, 44508 and 52912 B; the 11-13 list had three others, 42516, 1112 and 34724 B: same shaders, another build).
    /// Our own compile of water_surface_macro.rs has the same signature, so a create whose checksum ShaderCompileHook recorded as
    /// ours is never failed (the engine creates ours right after our compile, on the same thread, after the checksum is noted).
    /// Each pack checksum is failed once; the engine then compiles water_surface_macro.rs at run time, which the "water" entry
    /// claims. water_dry_pack_ps (a fixed list) still works alongside, as a fallback.
    /// </summary>
    public static class WaterDryPackRules
    {
        /// <summary>The sea's pack pixel shaders' input signature (water_dry_pack_sig's default).</summary>
        public const string SeaSignature = "SV_POSITION0,SV_ClipDistance0,COLOR1,COLOR2,SV_IsFrontFace0";

        /// <summary>A DXBC checksum as ShaderCreateFail writes it: 32 lower-case hex digits ("AB-CD-..." from BitConverter, as
        /// ShaderCompileHook's list has it, comes out the same).</summary>
        public static string Normal(string sum)
        {
            if (string.IsNullOrEmpty(sum)) return "";
            var c = new char[sum.Length];
            int n = 0;
            foreach (char ch in sum)
                if (Uri.IsHexDigit(ch)) c[n++] = char.ToLowerInvariant(ch);
            return new string(c, 0, n);
        }

        /// <summary>The signature setting: "" or "0" = off (the fixed list alone), "1" or "default" = <see cref="SeaSignature"/>,
        /// else the text itself (semantics with indices, comma-separated, spaces dropped).</summary>
        public static string Wanted(string setting)
        {
            string s = (setting ?? "").Replace(" ", "");
            if (s.Length == 0 || s == "0") return "";
            if (s == "1" || string.Equals(s, "default", StringComparison.OrdinalIgnoreCase)) return SeaSignature;
            return s;
        }

        /// <summary>Whether a pixel create is a sea pack shader to fail: its input signature is the wanted one (exactly, in order),
        /// its checksum is not ours, and it is not unreadable ("?" or an empty checksum).</summary>
        public static bool IsSeaPack(string signature, string sum, string wanted, ICollection<string> ours)
        {
            if (string.IsNullOrEmpty(wanted) || string.IsNullOrEmpty(signature) || signature == "?") return false;
            string k = Normal(sum);
            if (k.Length != 32) return false;
            if (!string.Equals(signature, wanted, StringComparison.Ordinal)) return false;
            return ours == null || !ours.Contains(k);
        }
    }
}
