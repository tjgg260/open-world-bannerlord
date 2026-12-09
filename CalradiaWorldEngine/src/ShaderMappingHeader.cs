using System;
using System.IO;
using System.Linq;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// The head of the engine's compiled-shader index (TerrainShaders\&lt;module&gt;\&lt;scene&gt;\D3D11\shader_mapping.bin): a uint32
    /// version (0x784 in 1.5.6 and 1.5.7), a uint32 length, then the game changeset it was compiled under in that many ASCII
    /// digits ("125270" = 1.5.6, "125802" = 1.5.7; read from both caches 2026-11-14). TerrainShaderCache drops a cache made
    /// under another build only when this reads cleanly. No game types here: the offline tests compile this file.
    /// </summary>
    internal static class ShaderMappingHeader
    {
        public const uint Version = 0x784;

        /// <summary>The changeset, or null with why in <paramref name="odd"/> when the head doesn't read exactly so (another
        /// version word, a length outside 5-9, a short file, a non-digit, or a changeset of 0).</summary>
        public static string Changeset(Stream s, out string odd)
        {
            odd = null;
            try
            {
                using (var r = new BinaryReader(s, System.Text.Encoding.ASCII, true))
                {
                    if (s.CanSeek && s.Length - s.Position < 8) { odd = $"{s.Length - s.Position} bytes"; return null; }
                    uint version = r.ReadUInt32();
                    if (version != Version) { odd = $"version 0x{version:X}, not 0x{Version:X}"; return null; }
                    uint n = r.ReadUInt32();
                    if (n < 5 || n > 9) { odd = $"length {n}"; return null; }
                    byte[] b = r.ReadBytes((int)n);
                    if (b.Length != n) { odd = "short file"; return null; }
                    if (b.Any(c => c < (byte)'0' || c > (byte)'9')) { odd = "not digits"; return null; }
                    string cs = System.Text.Encoding.ASCII.GetString(b);
                    if (long.Parse(cs) == 0) { odd = "changeset 0"; return null; }
                    return cs;
                }
            }
            catch (Exception e) { odd = e.GetType().Name; return null; }
        }

        /// <summary>The same for a file; a missing or unreadable file is odd too.</summary>
        public static string Changeset(string path, out string odd)
        {
            try
            {
                using (FileStream f = File.OpenRead(path)) return Changeset(f, out odd);
            }
            catch (Exception e) { odd = e.GetType().Name; return null; }
        }
    }
}
