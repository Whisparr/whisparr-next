using System.IO;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.DiskScanServiceTests
{
    [TestFixture]
    public class FilterPathsFixture : CoreTest<DiskScanService>
    {
        private static readonly string Release = @"C:\Downloads\Studio.24.01.01.Release".AsOsAgnostic();

        [Test]
        public void should_keep_videos_in_a_nested_scenes_folder_of_a_release()
        {
            var paths = new[]
            {
                Path.Combine(Release, "Scenes", "Scene 1.mp4"),
                Path.Combine(Release, "Scenes", "Scene 2.mp4"),
            };

            Subject.FilterPaths(Release, paths).Should().BeEquivalentTo(paths);
        }

        [Test]
        public void should_keep_a_scene_suffixed_file()
        {
            var paths = new[] { Path.Combine(Release, "Release-scene.mp4") };

            Subject.FilterPaths(Release, paths).Should().BeEquivalentTo(paths);
        }

        [TestCase("Behind the Scenes")]
        [TestCase("Deleted Scenes")]
        [TestCase("Extras")]
        [TestCase("Trailers")]
        public void should_still_drop_extras_folders(string folder)
        {
            var paths = new[] { Path.Combine(Release, folder, "file.mp4") };

            Subject.FilterPaths(Release, paths).Should().BeEmpty();
        }
    }
}
