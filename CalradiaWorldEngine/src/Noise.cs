using System;

namespace CalradiaWorldEngine
{
    /// <summary>Deterministic value-noise fBm. Stand-in for the real Calradia heightfield until Phase 1.</summary>
    internal static class Noise
    {
        private static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        private static float Smooth(float t) => t * t * (3f - 2f * t);

        private static float Value(float x, float y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float tx = Smooth(x - xi), ty = Smooth(y - yi);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * ty;
        }

        /// <summary>Height in metres relative to the world base height.</summary>
        public static float Height(float x, float y)
        {
            float h = 0f, amp = 40f, freq = 1f / 600f;
            for (int i = 0; i < 6; i++)
            {
                h += (Value(x * freq, y * freq) - 0.5f) * amp;
                amp *= 0.45f;
                freq *= 2.1f;
            }
            return h;
        }
    }
}
