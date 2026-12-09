using System;

namespace CalradiaWorldEngine.Gameplay.World
{
    /// <summary>The frame of a water field (CWWF v2 header, <see cref="WaterField"/>), with no game types (tools/tests): the engine and our
    /// code ask in scene metres, so the header's origin must be 0, 0. Used when a field is loaded and armed, never in a query.</summary>
    internal static class WaterFieldFrame
    {
        /// <summary>A window build's field carries its origin in map metres (its scene_map's cx0, cy0) while the engine and our code
        /// ask in scene metres, so every lookup misses (2026-11-22, all rm89 windows). When the header's origin is the scene's
        /// own, it becomes 0, 0 in the loaded block; true when it did. A full map's origin is 0 already.</summary>
        internal static unsafe bool ToScene(byte* d, float cx0, float cy0)
        {
            float ox = *(float*)(d + 28), oy = *(float*)(d + 32);
            if ((ox == 0f && oy == 0f) || ox != cx0 || oy != cy0) return false;
            *(float*)(d + 28) = 0f;
            *(float*)(d + 32) = 0f;
            return true;
        }

        /// <summary>Why a field is not in the frame the engine asks in (scene metres: origin 0, 0), or null. The test vectors cannot
        /// tell: they are in the file's own frame.</summary>
        internal static unsafe string Error(byte* d)
        {
            float ox = *(float*)(d + 28), oy = *(float*)(d + 32);
            return ox == 0f && oy == 0f ? null : $"origin ({ox:F0}, {oy:F0}), not the scene's 0, 0: every lookup the game makes would miss, so the world runs without a field (a window file of before 2026-11-22: run water_field.py on it again)";
        }

        /// <summary>The vectors of a field <see cref="ToScene"/> moved, moved with it (CWWV v1 bytes, in place).</summary>
        internal static void VectorsToScene(byte[] raw, float cx0, float cy0)
        {
            int n = BitConverter.ToInt32(raw, 8);
            for (int i = 0; i < n; i++)
            {
                int o = 12 + 16 * i;
                if (o + 8 > raw.Length) return;
                BitConverter.GetBytes(BitConverter.ToSingle(raw, o) - cx0).CopyTo(raw, o);
                BitConverter.GetBytes(BitConverter.ToSingle(raw, o + 4) - cy0).CopyTo(raw, o + 4);
            }
        }
    }
}
