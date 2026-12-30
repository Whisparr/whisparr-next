using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.AlternativeTitles;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Studios;

namespace NzbDrone.Api.Test.v5.Studios
{
    [TestFixture]
    public class StudioNetworkControllerFixture : TestBase<StudioController>
    {
        [Test]
        public void should_return_distinct_networks_with_studio_counts()
        {
            Mocker.GetMock<IStudioService>()
                  .Setup(s => s.GetNetworks())
                  .Returns(new List<StudioNetwork>
                           {
                               new StudioNetwork { Name = "Adult Time Originals", StudioCount = 2 },
                               new StudioNetwork { Name = "Vixen Media Group", StudioCount = 1 }
                           });

            var networks = Subject.GetNetworks();

            networks.Should().BeEquivalentTo(new[]
            {
                new StudioNetworkResource { Name = "Adult Time Originals", StudioCount = 2 },
                new StudioNetworkResource { Name = "Vixen Media Group", StudioCount = 1 }
            });
        }

        [Test]
        public void should_return_paged_works_for_network()
        {
            var work = new Movie
            {
                Id = 7,
                MovieMetadata = new MovieMetadata
                {
                    Title = "Example Scene",
                    ItemType = ItemType.Scene,
                    AlternativeTitles = new List<AlternativeTitle>(),
                    Images = new List<MediaCover>()
                }
            };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetPagedByNetwork("Adult Time Originals", ItemType.Scene, 2, 10))
                  .Returns((new List<Movie> { work }, 25));

            var result = Subject.GetNetworkWorks("Adult Time Originals", ItemType.Scene, 2, 10);

            result.Page.Should().Be(2);
            result.PageSize.Should().Be(10);
            result.TotalRecords.Should().Be(25);
            result.Records.Should().ContainSingle(r => r.Id == 7 && r.Title == "Example Scene");
        }
    }
}
