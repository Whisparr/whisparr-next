using System.IO;
using System.Text;
using FluentAssertions;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using ICSharpCode.SharpZipLib.Zip;
using NUnit.Framework;
using NzbDrone.Common;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ProviderTests.DiskProviderTests
{
    [TestFixture]
    public class ArchiveProviderFixture : TestBase<ArchiveService>
    {
        [Test]
        public void Should_extract_to_correct_folder()
        {
            var destinationFolder = new DirectoryInfo(GetTempFilePath());
            var testArchive = OsInfo.IsWindows ? "TestArchive.zip" : "TestArchive.tar.gz";

            Subject.Extract(GetTestPath("Files/" + testArchive), destinationFolder.FullName);

            destinationFolder.Exists.Should().BeTrue();
            destinationFolder.GetDirectories().Should().HaveCount(1);
            destinationFolder.GetDirectories("*", SearchOption.AllDirectories).Should().HaveCount(3);
            destinationFolder.GetFiles("*.*", SearchOption.AllDirectories).Should().HaveCount(6);
        }

        [Test]
        public void should_refuse_a_zip_entry_that_escapes_the_destination()
        {
            // Zip slip: an archive can name an entry ../../evil.txt and write anywhere the
            // process can reach. Nothing stopped that before.
            var destinationFolder = new DirectoryInfo(GetTempFilePath());
            var archivePath = Path.Combine(GetTempFilePath(), "traversal.zip");

            Directory.CreateDirectory(Path.GetDirectoryName(archivePath));

            using (var zipStream = new ZipOutputStream(File.Create(archivePath)))
            {
                zipStream.PutNextEntry(new ZipEntry("../../escaped.txt"));
                zipStream.Write(new byte[] { 1, 2, 3 }, 0, 3);
                zipStream.CloseEntry();
            }

            Assert.Throws<IOException>(() => Subject.Extract(archivePath, destinationFolder.FullName));

            var escaped = Path.GetFullPath(Path.Combine(destinationFolder.FullName, "../../escaped.txt"));
            File.Exists(escaped).Should().BeFalse();
        }

        [Test]
        public void should_refuse_a_zip_entry_that_escapes_via_a_case_variant_sibling()
        {
            // Case-variant sibling directories only exist on case-sensitive filesystems.
            if (OsInfo.IsWindows)
            {
                return;
            }

            var destinationFolder = new DirectoryInfo(Path.Combine(GetTempFilePath(), "update"));
            var archivePath = Path.Combine(GetTempFilePath(), "case-traversal.zip");

            Directory.CreateDirectory(destinationFolder.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(archivePath));

            using (var zipStream = new ZipOutputStream(File.Create(archivePath)))
            {
                zipStream.PutNextEntry(new ZipEntry("../UPDATE/escaped.txt"));
                zipStream.Write(new byte[] { 1, 2, 3 }, 0, 3);
                zipStream.CloseEntry();
            }

            Assert.Throws<IOException>(() => Subject.Extract(archivePath, destinationFolder.FullName));

            var escaped = Path.GetFullPath(Path.Combine(destinationFolder.FullName, "../UPDATE/escaped.txt"));
            File.Exists(escaped).Should().BeFalse();
        }

        [Test]
        public void should_refuse_a_zip_entry_that_is_a_unix_symbolic_link()
        {
            var destinationFolder = new DirectoryInfo(GetTempFilePath());
            var archivePath = Path.Combine(GetTempFilePath(), "symlink.zip");

            Directory.CreateDirectory(Path.GetDirectoryName(archivePath));

            using (var zipStream = new ZipOutputStream(File.Create(archivePath)))
            {
                var entry = new ZipEntry("link");
                entry.ExternalFileAttributes = (0xA000 | 0x01FF) << 16;
                zipStream.PutNextEntry(entry);
                zipStream.Write(Encoding.UTF8.GetBytes("/etc/passwd"), 0, 11);
                zipStream.CloseEntry();
            }

            Assert.Throws<IOException>(() => Subject.Extract(archivePath, destinationFolder.FullName));
            File.Exists(Path.Combine(destinationFolder.FullName, "link")).Should().BeFalse();
        }

        [Test]
        public void Should_extract_tgz_entries_with_nested_directories()
        {
            var destinationFolder = new DirectoryInfo(GetTempFilePath());
            var archivePath = Path.Combine(GetTempFilePath(), "nested.tar.gz");

            Directory.CreateDirectory(Path.GetDirectoryName(archivePath));

            var content = Encoding.UTF8.GetBytes("hello");

            using (var fileStream = File.Create(archivePath))
            using (var gzipStream = new GZipOutputStream(fileStream))
            using (var tarStream = new TarOutputStream(gzipStream, Encoding.UTF8))
            {
                var directoryEntry = TarEntry.CreateTarEntry("nested/");
                directoryEntry.TarHeader.TypeFlag = TarHeader.LF_DIR;
                tarStream.PutNextEntry(directoryEntry);
                tarStream.CloseEntry();

                var fileEntry = TarEntry.CreateTarEntry("nested/file.txt");
                fileEntry.Size = content.Length;
                tarStream.PutNextEntry(fileEntry);
                tarStream.Write(content, 0, content.Length);
                tarStream.CloseEntry();
            }

            Subject.Extract(archivePath, destinationFolder.FullName);

            var extractedFile = Path.Combine(destinationFolder.FullName, "nested", "file.txt");
            File.Exists(extractedFile).Should().BeTrue();
            File.ReadAllText(extractedFile).Should().Be("hello");
        }

        [TestCase(TarHeader.LF_SYMLINK)]
        [TestCase(TarHeader.LF_LINK)]
        public void should_refuse_a_tgz_entry_that_is_a_link(byte typeFlag)
        {
            var destinationFolder = new DirectoryInfo(GetTempFilePath());
            var archivePath = Path.Combine(GetTempFilePath(), $"link-{typeFlag}.tar.gz");

            Directory.CreateDirectory(Path.GetDirectoryName(archivePath));

            using (var fileStream = File.Create(archivePath))
            using (var gzipStream = new GZipOutputStream(fileStream))
            using (var tarStream = new TarOutputStream(gzipStream, Encoding.UTF8))
            {
                var entry = TarEntry.CreateTarEntry("link");
                entry.TarHeader.TypeFlag = typeFlag;
                entry.TarHeader.LinkName = "/etc/passwd";
                entry.Size = 0;
                tarStream.PutNextEntry(entry);
                tarStream.CloseEntry();
            }

            Assert.Throws<IOException>(() => Subject.Extract(archivePath, destinationFolder.FullName));
            File.Exists(Path.Combine(destinationFolder.FullName, "link")).Should().BeFalse();
        }

        [Test]
        public void should_refuse_a_tgz_entry_that_escapes_the_destination()
        {
            var destinationFolder = new DirectoryInfo(GetTempFilePath());
            var archivePath = Path.Combine(GetTempFilePath(), "traversal.tar.gz");

            Directory.CreateDirectory(Path.GetDirectoryName(archivePath));

            using (var fileStream = File.Create(archivePath))
            using (var gzipStream = new GZipOutputStream(fileStream))
            using (var tarStream = new TarOutputStream(gzipStream, Encoding.UTF8))
            {
                var entry = TarEntry.CreateTarEntry("../../escaped.txt");
                entry.Size = 3;
                tarStream.PutNextEntry(entry);
                tarStream.Write(new byte[] { 1, 2, 3 }, 0, 3);
                tarStream.CloseEntry();
            }

            Assert.Throws<IOException>(() => Subject.Extract(archivePath, destinationFolder.FullName));

            var escaped = Path.GetFullPath(Path.Combine(destinationFolder.FullName, "../../escaped.txt"));
            File.Exists(escaped).Should().BeFalse();
        }
    }
}
