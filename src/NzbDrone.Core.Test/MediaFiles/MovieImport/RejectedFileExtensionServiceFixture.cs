using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport
{
    [TestFixture]
    public class RejectedFileExtensionServiceFixture : CoreTest<RejectedFileExtensionService>
    {
        [Test]
        public void should_not_return_rejection_for_media_files()
        {
            Subject.GetRejection(new[] { @"C:\Test\Droned.1998.mkv", @"C:\Test\Droned.1998.srt" }).Should().BeNull();
        }

        [Test]
        public void should_not_return_rejection_for_files_without_an_extension()
        {
            Subject.GetRejection(new[] { @"C:\Test\Droned.1998" }).Should().BeNull();
        }

        [Test]
        public void should_return_rejection_for_dangerous_file()
        {
            var rejection = Subject.GetRejection(new[] { @"C:\Test\Droned.1998.mkv", @"C:\Test\Droned.1998.lnk" });

            rejection.Should().NotBeNull();
            rejection.Reason.Should().Be(ImportRejectionReason.DangerousFile);
            rejection.Message.Should().Contain(".lnk");
        }

        [Test]
        public void should_return_rejection_for_executable_file()
        {
            var rejection = Subject.GetRejection(new[] { "Droned.1998/Droned.1998.bat" });

            rejection.Should().NotBeNull();
            rejection.Reason.Should().Be(ImportRejectionReason.ExecutableFile);
            rejection.Message.Should().Contain(".bat");
        }

        [TestCase("Droned.1998.msi", ImportRejectionReason.DangerousFile)]
        [TestCase("Droned.1998.mkv\u202Eexe", ImportRejectionReason.ExecutableFile)]
        [TestCase("Droned.1998.mkv.exe", ImportRejectionReason.ExecutableFile)]
        public void should_return_rejection_for_malicious_extension(string fileName, ImportRejectionReason expectedReason)
        {
            var rejection = Subject.GetRejection(new[] { "Droned.1998", fileName });

            rejection.Should().NotBeNull();
            rejection.Reason.Should().Be(expectedReason);
        }

        [TestCase("Droned.1998.zip")]
        [TestCase("Droned.1998.7z")]
        [TestCase("Droned.1998.tar.gz")]
        [TestCase("Droned.1998.url")]
        public void should_leave_archives_and_tracker_promo_files_to_the_archive_check(string fileName)
        {
            Subject.GetRejection(new[] { "Droned.1998", fileName }).Should().BeNull();
        }

        [Test]
        public void should_not_return_rejection_for_usenet_rar_parts()
        {
            Subject.GetRejection(new[] { "Droned.1998.r00", "Droned.1998.par2", "Droned.1998.nfo" }).Should().BeNull();
        }
    }
}
