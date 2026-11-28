using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Studios;

namespace NzbDrone.Api.Test.v5.Studios
{
    [TestFixture]
    public class StudioEditorControllerFixture : TestBase<StudioEditorController>
    {
        private Studio _studio;

        [SetUp]
        public void Setup()
        {
            _studio = new Studio { Id = 1, ForeignId = "s", Title = "S", Monitored = true, MoviesMonitored = true, QualityProfileId = 1 };

            Mocker.GetMock<IStudioService>()
                  .Setup(s => s.GetStudios(It.IsAny<List<int>>()))
                  .Returns(new List<Studio> { _studio });
            Mocker.GetMock<IStudioService>()
                  .Setup(s => s.Update(It.IsAny<List<Studio>>()))
                  .Returns<List<Studio>>(s => s);
            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(true);
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.Exists(1)).Returns(true);
        }

        [Test]
        public void editor_sets_download_covers_when_provided()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, DownloadCovers = false });

            _studio.DownloadCovers.Should().BeFalse();
        }

        [Test]
        public void editor_leaves_download_covers_untouched_when_null()
        {
            _studio.DownloadCovers = false;

            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, Monitored = true });

            _studio.DownloadCovers.Should().BeFalse();
        }

        [Test]
        public void editor_hiding_unmonitors_the_studio()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, Visibility = StudioVisibility.Hidden });

            _studio.Visibility.Should().Be(StudioVisibility.Hidden);
            _studio.Monitored.Should().BeFalse();
            _studio.MoviesMonitored.Should().BeFalse();
        }

        [Test]
        public void editor_monitoring_shows_a_hidden_studio()
        {
            _studio.Visibility = StudioVisibility.Hidden;
            _studio.Monitored = false;
            _studio.MoviesMonitored = false;

            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, Monitored = true });

            _studio.Visibility.Should().Be(StudioVisibility.Visible);
        }
    }
}
