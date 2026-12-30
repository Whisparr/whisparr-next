using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class FileExtensionsFixture
    {
        [TestCase("Droned.1998.1080p.mkv", ".mkv")]
        [TestCase("Droned.1998.1080p.MKV", ".mkv")]
        [TestCase("Droned.1998.1080p.mkv ", ".mkv")]
        [TestCase("Droned.1998.1080p.mkv.", ".mkv")]
        [TestCase("Droned.1998.1080p.mkv\u202Eexe", ".exe")]
        [TestCase("Droned.1998.1080p.mkv\u200E.exe", ".exe")]
        [TestCase("Droned.1998.1080p.mkv\u200B.exe", ".exe")]
        [TestCase("Droned.1998.1080p.mkv.exe", ".exe")]
        [TestCase("Droned.1998.tar.gz", ".tar.gz")]
        [TestCase("Droned.1998.TAR.GZ", ".tar.gz")]
        [TestCase("Droned.1998.zip", ".zip")]
        [TestCase("Droned.1998.r00", ".r00")]
        [TestCase("Droned", "")]
        public void should_calculate_effective_extension(string fileName, string expected)
        {
            FileExtensions.GetEffectiveExtension(fileName).Should().Be(expected);
        }

        [TestCase("Droned.1998.msi")]
        [TestCase("Droned.1998.lnk")]
        [TestCase("Droned.1998.js")]
        [TestCase("Droned.1998.hta")]
        [TestCase("Droned.1998.scr")]
        public void should_flag_dangerous_files(string fileName)
        {
            FileExtensions.IsDangerousFile(fileName).Should().BeTrue();
        }

        [TestCase("Droned.1998.zip")]
        [TestCase("Droned.1998.ZIP")]
        [TestCase("Droned.1998.7z")]
        [TestCase("Droned.1998.tar.gz")]
        [TestCase("Droned.1998.rar")]
        [TestCase("Droned.1998.url")]
        public void should_not_treat_archives_or_tracker_promo_files_as_dangerous(string fileName)
        {
            FileExtensions.IsDangerousFile(fileName).Should().BeFalse();
            FileExtensions.IsExecutableFile(fileName).Should().BeFalse();
        }

        [TestCase("Droned.1998.mkv.exe")]
        [TestCase("Droned.1998.mkv\u202Eexe")]
        public void should_flag_double_extension_executables(string fileName)
        {
            FileExtensions.IsExecutableFile(fileName).Should().BeTrue();
        }

        [TestCase("Droned.1998.bat")]
        [TestCase("Droned.1998.CMD")]
        [TestCase("Droned.1998.exe")]
        [TestCase("Droned.1998.sh")]
        [TestCase("Droned.1998.appimage")]
        public void should_flag_executable_files(string fileName)
        {
            FileExtensions.IsExecutableFile(fileName).Should().BeTrue();
        }

        [TestCase("Droned.1998.mkv")]
        [TestCase("Droned.1998.mp4")]
        [TestCase("Droned.1998.srt")]
        [TestCase("Droned.1998.nfo")]
        [TestCase("Droned.1998.par2")]
        [TestCase("Droned.1998.r00")]
        [TestCase("Droned.1998.rar")]
        public void should_allow_regular_and_usenet_files(string fileName)
        {
            FileExtensions.IsDangerousFile(fileName).Should().BeFalse();
            FileExtensions.IsExecutableFile(fileName).Should().BeFalse();
        }

        [TestCase("Droned.1998.zip")]
        [TestCase("Droned.1998.rar")]
        [TestCase("Droned.1998.r00")]
        [TestCase("Droned.1998.7z")]
        [TestCase("Droned.1998.tar.gz")]
        public void should_flag_archives(string fileName)
        {
            FileExtensions.IsArchiveFile(fileName).Should().BeTrue();
        }

        [TestCase("Droned.1998.mkv")]
        [TestCase("Droned.1998.srt")]
        public void should_not_flag_non_archives(string fileName)
        {
            FileExtensions.IsArchiveFile(fileName).Should().BeFalse();
        }
    }
}
