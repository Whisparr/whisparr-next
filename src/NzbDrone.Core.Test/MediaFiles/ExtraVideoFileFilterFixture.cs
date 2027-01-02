using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class ExtraVideoFileFilterFixture
    {
        private static readonly string Folder = @"C:\Downloads\Movie (2020)".AsOsAgnostic();

        private static Movie MovieWithType(ItemType itemType = ItemType.Movie)
        {
            return new Movie { MovieMetadata = new MovieMetadata { ItemType = itemType } };
        }

        [TestCase("Movie (2020) - BTS.mp4")]
        [TestCase("Movie (2020)-BTS.mp4")]
        [TestCase("Movie (2020) - Behind The Scenes.mp4")]
        [TestCase("Movie (2020)-behind the scenes.mp4")]
        [TestCase("Movie (2020) - trailer.mp4")]
        [TestCase("Movie (2020)-trailer.mp4")]
        [TestCase("Movie (2020).trailer.mp4")]
        [TestCase("Movie (2020)_trailer.mp4")]
        [TestCase("Movie (2020) - sample.mp4")]
        [TestCase("Movie (2020)-sample.mp4")]
        [TestCase("Movie (2020).sample.mp4")]
        [TestCase("Movie (2020)_sample.mp4")]
        [TestCase("Movie (2020)-extra.mp4")]
        [TestCase("Movie (2020)-clip.mp4")]
        [TestCase("Movie (2020)-deletedscene.mp4")]
        public void should_drop_extra_next_to_a_feature(string extraFile)
        {
            var feature = Path.Combine(Folder, "Movie (2020).mp4");
            var extra = Path.Combine(Folder, extraFile);

            ExtraVideoFileFilter.Filter(new[] { feature, extra }, MovieWithType()).Should().Equal(feature);
            ExtraVideoFileFilter.IsExtra(extra).Should().BeTrue();
            ExtraVideoFileFilter.HasFeature(new[] { feature, extra }).Should().BeTrue();
        }

        [TestCase("Movie (2020) - BTS.mp4")]
        [TestCase("Movie (2020) - Behind The Scenes.mp4")]
        [TestCase("Movie (2020) - trailer.mp4")]
        [TestCase("Movie (2020).sample.mp4")]
        [TestCase("Movie (2020)-extra.mp4")]
        public void should_keep_a_lone_extra_named_file(string fileName)
        {
            var lone = Path.Combine(Folder, fileName);

            ExtraVideoFileFilter.Filter(new[] { lone }, MovieWithType()).Should().Equal(lone);
            ExtraVideoFileFilter.HasFeature(new[] { lone }).Should().BeFalse();
        }

        [TestCase(ItemType.Scene)]
        [TestCase(ItemType.Jav)]
        public void should_not_filter_scenes_or_jav(ItemType itemType)
        {
            var files = new[]
            {
                Path.Combine(Folder, "Studio - 2024-01-01 - Title - BTS.mp4"),
                Path.Combine(Folder, "Studio - 2024-01-01 - Title.mp4")
            };

            ExtraVideoFileFilter.Filter(files, MovieWithType(itemType)).Should().Equal(files);
        }

        [Test]
        public void should_keep_scene_suffixes_and_multipart_stacks()
        {
            var files = new[]
            {
                Path.Combine(Folder, "Movie-scene.mp4"),
                Path.Combine(Folder, "Movie (2020)cd1.mp4"),
                Path.Combine(Folder, "Movie (2020)cd2.mp4"),
                Path.Combine(Folder, "Movie (2020)part1.mp4"),
                Path.Combine(Folder, "Movie (2020)part2.mp4")
            };

            ExtraVideoFileFilter.Filter(files, MovieWithType()).Should().Equal(files);
        }

        [Test]
        public void should_handle_missing_inputs()
        {
            ExtraVideoFileFilter.IsMovie(null).Should().BeFalse();
            ExtraVideoFileFilter.IsMovie(new Movie { MovieMetadata = (MovieMetadata)null }).Should().BeFalse();
            ExtraVideoFileFilter.IsMovie(new Movie()).Should().BeTrue();
            ExtraVideoFileFilter.IsExtra(null).Should().BeFalse();
            ExtraVideoFileFilter.IsExtra("   ").Should().BeFalse();
            ExtraVideoFileFilter.HasFeature(null).Should().BeFalse();
            ExtraVideoFileFilter.Filter(null, MovieWithType()).Should().BeEmpty();
            ExtraVideoFileFilter.Filter(new List<string>(), null).Should().BeEmpty();
        }

        [Test]
        public void should_filter_each_folder_independently()
        {
            var otherFolder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Folder), "Other").AsOsAgnostic();
            var feature = Path.Combine(Folder, "Movie (2020).mp4");
            var extra = Path.Combine(Folder, "Movie (2020) - BTS.mp4");
            var loneExtraInOtherFolder = Path.Combine(otherFolder, "Other - BTS.mp4");

            ExtraVideoFileFilter.Filter(new[] { feature, extra, loneExtraInOtherFolder }, MovieWithType())
                                .Should().Equal(feature, loneExtraInOtherFolder);
        }
    }
}
