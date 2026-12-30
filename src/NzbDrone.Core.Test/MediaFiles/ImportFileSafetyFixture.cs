using System.IO;
using System.Text;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class ImportFileSafetyFixture : CoreTest
    {
        private void GivenFileContent(byte[] content)
        {
            var path = GetTempFilePath();
            File.WriteAllBytes(path, content);

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.OpenReadStream(It.IsAny<string>()))
                  .Returns(() => File.OpenRead(path));
        }

        [Test]
        public void should_reject_dangerous_extension_without_reading_content()
        {
            ImportFileSafety.Check(Mocker.Resolve<IDiskProvider>(), "Droned.1998.lnk")
                            .Should().NotBeNull();

            Mocker.GetMock<IDiskProvider>()
                  .Verify(s => s.OpenReadStream(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_reject_executable_signature_with_media_extension()
        {
            GivenFileContent(new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

            var rejection = ImportFileSafety.Check(Mocker.Resolve<IDiskProvider>(), "Droned.1998.mkv");

            rejection.Should().NotBeNull();
            rejection.Reason.Should().Be(ImportRejectionReason.DangerousFile);
            rejection.Message.Should().Contain("Windows PE executable");
        }

        [Test]
        public void should_reject_zip_signature_with_media_extension()
        {
            GivenFileContent(new byte[] { 0x50, 0x4B, 0x03, 0x04 });

            var rejection = ImportFileSafety.Check(Mocker.Resolve<IDiskProvider>(), "Droned.1998.mp4");

            rejection.Should().NotBeNull();
            rejection.Reason.Should().Be(ImportRejectionReason.DangerousFile);
            rejection.Message.Should().Contain("ZIP archive");
        }

        [Test]
        public void should_accept_regular_media_header()
        {
            GivenFileContent(Encoding.ASCII.GetBytes(new[] { '\x1A', 'E', '\xDF', 'A' }));

            ImportFileSafety.Check(Mocker.Resolve<IDiskProvider>(), "Droned.1998.mkv").Should().BeNull();
        }
    }
}
