using System.IO;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class FileTypeInspectorFixture
    {
        private static string Inspect(byte[] header)
        {
            using var stream = new MemoryStream(header);

            return FileTypeInspector.DetectDangerousSignature(stream);
        }

        [TestCase(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, "Windows PE executable")]
        [TestCase(new byte[] { 0x7F, 0x45, 0x4C, 0x46, 0x02 }, "Linux ELF executable")]
        [TestCase(new byte[] { 0xFE, 0xED, 0xFA, 0xCE }, "Mach-O executable")]
        [TestCase(new byte[] { 0xCF, 0xFA, 0xED, 0xFE }, "Mach-O executable")]
        [TestCase(new byte[] { 0x23, 0x21, 0x2F, 0x62, 0x69, 0x6E, 0x2F, 0x73, 0x68 }, "script")]
        [TestCase(new byte[] { 0x4C, 0x00, 0x00, 0x00, 0x01, 0x14, 0x02, 0x00 }, "Windows shortcut")]
        [TestCase(new byte[] { 0x50, 0x4B, 0x03, 0x04 }, "ZIP archive")]
        [TestCase(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00 }, "RAR archive")]
        [TestCase(new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }, "7-Zip archive")]
        [TestCase(new byte[] { 0x1F, 0x8B, 0x08 }, "GZIP archive")]
        [TestCase(new byte[] { 0x42, 0x5A, 0x68, 0x39 }, "BZIP2 archive")]
        [TestCase(new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 }, "XZ archive")]
        public void should_detect_dangerous_signatures(byte[] header, string expected)
        {
            Inspect(header).Should().Be(expected);
        }

        [Test]
        public void should_detect_tar_signature()
        {
            var header = new byte[300];
            Encoding.ASCII.GetBytes("ustar").CopyTo(header, 257);

            Inspect(header).Should().Be("TAR archive");
        }

        [TestCase(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81, 0x01, 0x42, 0xF7, 0x81, 0x01, 0x42, 0xF2, 0x81, 0x04, 0x42, 0xF3, 0x81, 0x08, 0x42, 0x82, 0x84 })]
        [TestCase(new byte[] { 0x00, 0x00, 0x00, 0x20, 0x66, 0x74, 0x79, 0x70, 0x69, 0x73, 0x6F, 0x6D })]
        [TestCase(new byte[0])]
        [TestCase(new byte[] { 0x4D })]
        public void should_not_flag_media_or_short_headers(byte[] header)
        {
            Inspect(header).Should().BeNull();
        }
    }
}
