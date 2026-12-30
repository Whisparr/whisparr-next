using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Specifications
{
    [TestFixture]
    public class ValidMediaFileSpecificationFixture : CoreTest<ValidMediaFileSpecification>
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
        public void should_accept_regular_media_file()
        {
            GivenFileContent(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 });

            Subject.IsSatisfiedBy(new LocalMovie { Path = "Droned.1998.mkv" }, null)
                   .Accepted.Should().BeTrue();
        }

        [Test]
        public void should_reject_pe_executable_disguised_as_media_file()
        {
            GivenFileContent(new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

            var decision = Subject.IsSatisfiedBy(new LocalMovie { Path = "Droned.1998.mkv" }, null);

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(ImportRejectionReason.DangerousFile);
            decision.Message.Should().Contain("Windows PE executable");
        }

        [Test]
        public void should_reject_dangerous_extension()
        {
            var decision = Subject.IsSatisfiedBy(new LocalMovie { Path = "Droned.1998.lnk" }, null);

            decision.Accepted.Should().BeFalse();
            decision.Reason.Should().Be(ImportRejectionReason.DangerousFile);
        }
    }
}
