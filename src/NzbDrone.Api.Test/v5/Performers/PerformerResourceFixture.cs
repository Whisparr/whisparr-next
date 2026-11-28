using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies.Performers;
using Whisparr.Api.V5.Performers;

namespace NzbDrone.Api.Test.v5.Performers
{
    [TestFixture]
    public class PerformerResourceFixture
    {
        [TestCase(false)]
        [TestCase(true)]
        public void should_round_trip_download_covers(bool downloadCovers)
        {
            var resource = GivenPerformer(downloadCovers).ToResource();

            resource.DownloadCovers.Should().Be(downloadCovers);
            resource.ToModel().DownloadCovers.Should().Be(downloadCovers);
        }

        [Test]
        public void should_leave_out_the_images_of_a_performer_without_downloads()
        {
            var model = GivenPerformer(false);

            model.ToResource().Images.Should().BeEmpty();
            model.Images.Should().HaveCount(1);
        }

        [Test]
        public void should_keep_the_images_of_a_performer_with_downloads()
        {
            GivenPerformer(true).ToResource().Images.Should().HaveCount(1);
        }

        private static Performer GivenPerformer(bool downloadCovers)
        {
            return new Performer
            {
                Id = 1,
                ForeignId = "performer-foreign-id",
                Name = "Some Performer",
                DownloadCovers = downloadCovers,
                Images = new List<MediaCover> { new(MediaCoverTypes.Headshot, "https://example.com/headshot.jpg") }
            };
        }
    }
}
