using System.IO;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.OrganizerTests
{
    [TestFixture]
    public class FileNameSampleServiceFixture : CoreTest<FileNameSampleService>
    {
        private NamingConfig _namingConfig;

        [SetUp]
        public void Setup()
        {
            _namingConfig = NamingConfig.Default;

            Mocker.SetConstant<IBuildFileNames>(Mocker.Resolve<FileNameBuilder>());
        }

        [TestCase("_studios-organized/{Studio Network}/foo/{Studio Title}/bar", "_studios-organized/Studio Network/foo/Studio Title/bar")]
        [TestCase("{Studio CleanNetwork}", "Studio Network")]
        [TestCase("{Studio CleanNetworkSlug}", "StudioNetwork")]
        public void should_render_network_tokens_in_scene_folder_sample(string format, string expected)
        {
            _namingConfig.SceneFolderFormat = format;

            Subject.GetSceneFolderSample(_namingConfig).Should().Be(expected.Replace('/', Path.DirectorySeparatorChar));
        }

        [Test]
        public void should_render_network_tokens_in_jav_folder_sample()
        {
            _namingConfig.JavFolderFormat = "{Studio Network}";

            Subject.GetJavFolderSample(_namingConfig).Should().Be("JAV Network");
        }

        [Test]
        public void should_render_network_tokens_in_movie_folder_sample()
        {
            _namingConfig.MovieFolderFormat = "{Studio Network}/{Studio CleanTitle}";

            Subject.GetMovieFolderSample(_namingConfig).Should().Be(Path.Combine("Studio Network", "Studio Title"));
        }
    }
}
