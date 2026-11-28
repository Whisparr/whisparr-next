using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Localization;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Studios;

namespace NzbDrone.Api.Test.v5.Studios
{
    [TestFixture]
    public class StudioEditorControllerFixture : TestBase<StudioEditorController>
    {
        private Studio _covered;
        private Studio _uncovered;

        [SetUp]
        public void Setup()
        {
            _covered = GivenStudio(1, true);
            _uncovered = GivenStudio(2, false);

            Mocker.GetMock<IStudioService>()
                  .Setup(s => s.GetStudios(It.IsAny<List<int>>()))
                  .Returns(new List<Studio> { _covered, _uncovered });
            Mocker.GetMock<IStudioService>()
                  .Setup(s => s.Update(It.IsAny<List<Studio>>()))
                  .Returns<List<Studio>>(s => s);
            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(true);
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.Exists(1)).Returns(true);
            Mocker.GetMock<ILocalizationService>().Setup(s => s.GetLocalizedString(It.IsAny<string>())).Returns(string.Empty);

            Mocker.SetConstant(new StudioEditorValidator(
                new RootFolderExistsValidator<Studio>(Mocker.Resolve<IRootFolderService>()),
                new QualityProfileExistsValidator<Studio>(Mocker.Resolve<IQualityProfileService>()),
                Mocker.Resolve<IJavAvailability>(),
                Mocker.Resolve<ILocalizationService>()));
        }

        [Test]
        public void editor_sets_download_covers_when_provided()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, DownloadCovers = false });

            _covered.DownloadCovers.Should().BeFalse();
        }

        [Test]
        public void editor_leaves_download_covers_untouched_when_null()
        {
            _covered.DownloadCovers = false;

            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, Monitored = true });

            _covered.DownloadCovers.Should().BeFalse();
        }

        [Test]
        public void editor_hiding_unmonitors_the_studio()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, Visibility = StudioVisibility.Hidden });

            _covered.Visibility.Should().Be(StudioVisibility.Hidden);
            _covered.Monitored.Should().BeFalse();
            _covered.MoviesMonitored.Should().BeFalse();
        }

        [Test]
        public void editor_monitoring_shows_a_hidden_studio()
        {
            _covered.Visibility = StudioVisibility.Hidden;
            _covered.Monitored = false;
            _covered.MoviesMonitored = false;

            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1 }, Monitored = true });

            _covered.Visibility.Should().Be(StudioVisibility.Visible);
        }

        [Test]
        public void bulk_edit_without_cover_changes_purges_nothing()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1, 2 }, Monitored = true });

            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.DeleteStudioCovers(It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void bulk_edit_disabling_covers_purges_only_changed_studios()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1, 2 }, DownloadCovers = false });

            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.DeleteStudioCovers(1), Times.Once());
            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.DeleteStudioCovers(It.IsAny<int>()), Times.Once());
        }

        [Test]
        public void bulk_edit_hiding_studios_purges_only_changed_studios()
        {
            Subject.SaveAll(new StudioEditorResource { StudioIds = new List<int> { 1, 2 }, Visibility = StudioVisibility.Hidden });

            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.DeleteStudioCovers(1), Times.Once());
            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.DeleteStudioCovers(It.IsAny<int>()), Times.Once());
        }

        private static Studio GivenStudio(int id, bool downloadCovers)
        {
            return new Studio
            {
                Id = id,
                ForeignId = "studio-" + id,
                Title = "Studio " + id,
                Monitored = true,
                MoviesMonitored = true,
                DownloadCovers = downloadCovers,
                Visibility = StudioVisibility.Visible,
                QualityProfileId = 1,
                Tags = new HashSet<int>()
            };
        }
    }
}
