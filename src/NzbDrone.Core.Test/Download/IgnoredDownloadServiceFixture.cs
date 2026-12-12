using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Download
{
    [TestFixture]
    public class IgnoredDownloadServiceFixture : CoreTest<IgnoredDownloadService>
    {
        [Test]
        public void should_not_ignore_download_that_could_not_be_parsed()
        {
            Subject.IgnoreDownload(GivenTrackedDownload(null)).Should().BeFalse();

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<DownloadIgnoredEvent>()), Times.Never());

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_not_ignore_download_for_unknown_movie()
        {
            Subject.IgnoreDownload(GivenTrackedDownload(new RemoteMovie())).Should().BeFalse();

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_publish_ignored_event_for_known_movie()
        {
            var remoteMovie = new RemoteMovie
            {
                Movie = new Movie { Id = 5 },
                ParsedMovieInfo = new ParsedMovieInfo { Quality = new QualityModel(Quality.HDTV720p) }
            };

            Subject.IgnoreDownload(GivenTrackedDownload(remoteMovie)).Should().BeTrue();

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.Is<DownloadIgnoredEvent>(e => e.MovieId == 5)), Times.Once());
        }

        private static TrackedDownload GivenTrackedDownload(RemoteMovie remoteMovie)
        {
            return new TrackedDownload
            {
                RemoteMovie = remoteMovie,
                DownloadItem = new DownloadClientItem { Title = "Unparseable.Release", DownloadId = "id" }
            };
        }
    }
}
