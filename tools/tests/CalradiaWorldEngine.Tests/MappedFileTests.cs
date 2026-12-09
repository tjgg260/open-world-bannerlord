using System;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace CalradiaWorldEngine.Tests
{
    /// <summary>MappedFile (flora_masks_mapped): the mapped bytes are the file's, bit for bit, as the private copy's were; the file is let go on Dispose.</summary>
    public class MappedFileTests
    {
        private static string Temp(byte[] bytes)
        {
            string path = Path.Combine(Path.GetTempPath(), "cwe_mapped_" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        [Fact]
        public void The_mapped_bytes_are_the_files()
        {
            var bytes = new byte[3 * 1024 * 1024 + 17];   // (not a whole number of pages)
            new Random(1207).NextBytes(bytes);
            string path = Temp(bytes);
            try
            {
                using (var m = new MappedFile(path))
                {
                    Assert.Equal(bytes.Length, m.Size);
                    Assert.NotEqual(IntPtr.Zero, m.Base);
                    var got = new byte[bytes.Length];
                    Marshal.Copy(m.Base, got, 0, got.Length);
                    Assert.Equal(bytes, got);
                    // the readers go by offset from the base, as the masks' table does
                    Assert.Equal(BitConverter.ToInt64(bytes, 4096 + 4), Marshal.ReadInt64(m.Base + 4096 + 4));
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void The_file_can_be_read_by_others_while_mapped_and_deleted_after()
        {
            string path = Temp(new byte[] { 1, 2, 3, 4 });
            var m = new MappedFile(path);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(path));
            Assert.Equal(3, Marshal.ReadByte(m.Base + 2));
            m.Dispose();
            m.Dispose();   // twice is fine
            File.Delete(path);
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void A_missing_or_empty_file_throws_and_holds_nothing()
        {
            Assert.ThrowsAny<IOException>(() => new MappedFile(Path.Combine(Path.GetTempPath(), "cwe_no_such_file_" + Guid.NewGuid().ToString("N"))));
            string path = Temp(new byte[0]);
            Assert.ThrowsAny<IOException>(() => new MappedFile(path));
            File.Delete(path);
            Assert.False(File.Exists(path));
        }
    }
}
