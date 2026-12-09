using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>
    /// One texel of the One Water Field's mask (WaterDryDraw's RGBA8 window, V1 / V2), with no game types: the offline tests
    /// (tools/tests) hold the encoding to the shader's decode (cwe_code / cwe_z / cwe_perched in WaterDryDraw's shader lines).
    /// R = wet 255 / DRY 0 (V1); G / B = the level code (<see cref="LevelCode"/>, high byte in G): the cell's own level on perched
    /// water (G, L, VISUAL), the sea's on the sea, 0 on DRY; A = 0 on the sea and DRY, 1 + 254 x the wave scale S on perched G
    /// water, 1 on L and VISUAL (no waves). A ribbon cell (palette flag 8, R-50's sloped rivers) is written as the sea: WaterRibbons
    /// draws its water -- unless `rivers` (water_global_height_rivers): then its own level, calm.
    /// </summary>
    internal static class WaterMaskCode
    {
        /// <summary>(z + 512) x 32 in 16 bits (1/32 m from -512 to 1536 m), at least 1 (0 = no water).</summary>
        internal static int LevelCode(float z) => Math.Max(1, Math.Min(65535, (int)Math.Round((z + 512.0) * 32.0)));

        /// <summary>The shader's cwe_z without the lift: the level a code stands for.</summary>
        internal static float LevelOf(int code) => code * (1.0f / 32.0f) - 512.0f;

        /// <summary>The shader's cwe_perched: A at least 1 and a code over 0.</summary>
        internal static bool Perched(byte a, int code) => a >= 1 && code > 0;

        /// <summary>Writes the texel for one field lookup (<paramref name="level"/>, <paramref name="cls"/>, wave scale
        /// <paramref name="s"/> 0..255, palette <paramref name="flags"/>) at <paramref name="o"/>; <paramref name="seaCode"/> is
        /// <see cref="LevelCode"/> of the sea. Returns whether it is perched water.</summary>
        internal static bool Write(byte[] px, int o, float level, int cls, int s, int flags, int seaCode, bool rivers = false)
        {
            if (cls == WaterFieldReader.Dry) { px[o] = 0; px[o + 1] = 0; px[o + 2] = 0; px[o + 3] = 0; return false; }
            bool perched = cls != WaterFieldReader.Sea && !float.IsNaN(level) && (rivers || (flags & WaterFieldReader.FlagRibbon) == 0);
            int code = perched ? LevelCode(level) : seaCode;
            px[o] = 255;
            px[o + 1] = (byte)(code >> 8);
            px[o + 2] = (byte)(code & 0xFF);
            bool river = perched && (flags & WaterFieldReader.FlagRibbon) != 0;      // (calm here; WaterMaskRivers eases it into the sea)
            px[o + 3] = perched ? (byte)(1 + (cls == WaterFieldReader.G && !river ? (s * 254 + 127) / 255 : 0)) : (byte)0;
            return perched;
        }
    }
}
