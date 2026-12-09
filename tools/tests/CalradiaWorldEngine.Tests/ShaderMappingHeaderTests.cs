using System.IO;
using System.Linq;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>
    /// terrain_shader_pack's upgrade path (row 3, P2 run 20261114_210441): a terrain cache compiled under another game build is
    /// dropped so the shipped pack for this build seeds -- but only when the cache's head reads cleanly. A wrong read must never
    /// drop a player's good cache (the coordinator's rule), so every odd head answers null with a reason.
    /// </summary>
    public class ShaderMappingHeaderTests
    {
        // The first 14 bytes of the two real caches (MiniHyP, 2026-11-14): 0x784, length 6, then the changeset.
        private static readonly byte[] Cache156 = { 0x84, 0x07, 0, 0, 6, 0, 0, 0, (byte)'1', (byte)'2', (byte)'5', (byte)'2', (byte)'7', (byte)'0' };
        private static readonly byte[] Cache157 = { 0x84, 0x07, 0, 0, 6, 0, 0, 0, (byte)'1', (byte)'2', (byte)'5', (byte)'8', (byte)'0', (byte)'2' };

        private static string Read(byte[] bytes, out string odd) => ShaderMappingHeader.Changeset(new MemoryStream(bytes), out odd);

        private static byte[] With(byte[] head, params byte[] more) => head.Concat(more).ToArray();

        [Fact]
        public void RealCachesReadTheirChangesets()
        {
            Assert.Equal("125270", Read(With(Cache156, 0x1D, 0x9B, 0x28), out string odd1));
            Assert.Null(odd1);
            Assert.Equal("125802", Read(Cache157, out string odd2));
            Assert.Null(odd2);
        }

        [Fact]
        public void AnotherVersionWordIsOdd()
        {
            byte[] b = (byte[])Cache157.Clone();
            b[0] = 0x85;
            Assert.Null(Read(b, out string odd));
            Assert.Contains("version", odd);
        }

        [Theory]
        [InlineData(0u)]
        [InlineData(4u)]
        [InlineData(10u)]
        [InlineData(0xFFFFFFFFu)]
        public void LengthsOutsideFiveToNineAreOdd(uint n)
        {
            byte[] b = (byte[])Cache157.Clone();
            System.BitConverter.GetBytes(n).CopyTo(b, 4);
            Assert.Null(Read(b, out string odd));
            Assert.StartsWith("length", odd);
        }

        [Fact]
        public void ShortFilesAreOdd()
        {
            Assert.Null(Read(new byte[0], out string odd0));
            Assert.NotNull(odd0);
            Assert.Null(Read(Cache157.Take(7).ToArray(), out string odd7));
            Assert.NotNull(odd7);
            Assert.Null(Read(Cache157.Take(11).ToArray(), out string odd11));   // the digits cut short
            Assert.Equal("short file", odd11);
        }

        [Fact]
        public void NonDigitsAreOdd()
        {
            byte[] b = (byte[])Cache157.Clone();
            b[10] = (byte)'x';
            Assert.Null(Read(b, out string odd));
            Assert.Equal("not digits", odd);
        }

        [Fact]
        public void ChangesetZeroIsOdd()
        {
            byte[] b = { 0x84, 0x07, 0, 0, 6, 0, 0, 0, (byte)'0', (byte)'0', (byte)'0', (byte)'0', (byte)'0', (byte)'0' };
            Assert.Null(Read(b, out string odd));
            Assert.Equal("changeset 0", odd);
        }

        [Fact]
        public void MissingFileIsOdd()
        {
            Assert.Null(ShaderMappingHeader.Changeset(Path.Combine(Path.GetTempPath(), "cwe_no_such_dir_7f3c", "shader_mapping.bin"), out string odd));
            Assert.NotNull(odd);
        }

        [Fact]
        public void FileReadMatchesStreamRead()
        {
            string f = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(f, Cache156);
                Assert.Equal("125270", ShaderMappingHeader.Changeset(f, out string odd));
                Assert.Null(odd);
            }
            finally { File.Delete(f); }
        }
    }
}
