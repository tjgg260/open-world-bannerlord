using System;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The rules of <see cref="ShadowScratchPatch"/>, apart from the native writes so they can be tested offline: the three
    /// instruction sites (canon RVAs, TaleWorlds.Native.dll stamp 0x6ac88eb2), their original bytes, and the bytes each
    /// gets for a scratch size.
    ///
    /// The engine's point-light shadow pass (canon 0x517d20; 1.5.7 0x518420) gives each worker one scratch block of
    /// 0x80000 bytes (512 KB), made once per owner at canon 0x518426 (<c>mov edx, 0x80000</c>). Per (light, cube face) the
    /// worker (canon 0x519040) gathers the unique ids found within the light's radius into a hash set bump-allocated
    /// from that block, checking the block's end at canon 0x519409 (a node) and 0x519488 (the bucket array) with
    /// <c>cmp eax, 0x80000</c>. Past the end the code leaves its pointer unset and memsets through it: every worker
    /// faults at once in VCRUNTIME140's memset (run 20261123_221253, crash_trail: 0xC0000005 at VCRUNTIME140.dll+0x1E579
    /// on 15 threads). A shadowed light with enough geometry inside its radius ends the game the first frame it is drawn
    /// (D056: rm89v4x / v5, 2,359+ scene prefab instances crash, 1,946 load).
    /// </summary>
    internal static class ShadowScratchRules
    {
        public const int VanillaBytes = 0x80000;
        public const int MinKb = 1024;
        public const int MaxKb = 16384;

        public enum Kind { AllocSize, LimitCompare }

        /// <summary>(canon rva, original bytes as hex, what it is). The immediate is the last four bytes of each.</summary>
        public static readonly (int Rva, string Bytes, Kind Kind)[] Sites =
        {
            (0x518426, "ba00000800", Kind.AllocSize),      // mov edx, 0x80000: each worker's block (made once)
            (0x519409, "3d00000800", Kind.LimitCompare),   // cmp eax, 0x80000: a hash node past the end?
            (0x519488, "3d00000800", Kind.LimitCompare),   // cmp eax, 0x80000: the bucket array past the end?
        };

        /// <summary>The scratch size in bytes for a setting in KB, or 0 when the patch stays off (0, or out of range).</summary>
        public static int BytesFor(int kb)
        {
            if (kb <= VanillaBytes >> 10 || kb < MinKb || kb > MaxKb) return 0;
            return kb << 10;
        }

        /// <summary>The site's bytes with its immediate set to <paramref name="bytes"/>; the opcode is kept. Throws when the
        /// original bytes are not an opcode followed by the vanilla 0x80000.</summary>
        public static byte[] Patched(string originalHex, int bytes)
        {
            byte[] b = Hex(originalHex);
            if (b.Length < 5 || BitConverter.ToInt32(b, b.Length - 4) != VanillaBytes)
                throw new ArgumentException("not a site holding 0x80000: " + originalHex);
            Array.Copy(BitConverter.GetBytes(bytes), 0, b, b.Length - 4, 4);
            return b;
        }

        public static byte[] Hex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(2 * i, 2), 16);
            return b;
        }
    }
}
