using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Performers;

namespace NzbDrone.Api.Test.v5.Performers
{
    [TestFixture]
    public class PerformerEditorControllerFixture : TestBase<PerformerEditorController>
    {
        private Performer _performer;

        [SetUp]
        public void Setup()
        {
            _performer = new Performer { Id = 1, ForeignId = "p", Name = "P", QualityProfileId = 1 };

            Mocker.GetMock<IPerformerService>()
                  .Setup(s => s.GetPerformers(It.IsAny<List<int>>()))
                  .Returns(new List<Performer> { _performer });
            Mocker.GetMock<IPerformerService>()
                  .Setup(s => s.Update(It.IsAny<List<Performer>>()))
                  .Returns<List<Performer>>(p => p);
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.Exists(1)).Returns(true);
        }

        [Test]
        public void editor_sets_download_covers_when_provided()
        {
            Subject.SaveAll(new PerformerEditorResource { PerformerIds = new List<int> { 1 }, DownloadCovers = false });

            _performer.DownloadCovers.Should().BeFalse();
        }

        [Test]
        public void editor_leaves_download_covers_untouched_when_null()
        {
            _performer.DownloadCovers = false;

            Subject.SaveAll(new PerformerEditorResource { PerformerIds = new List<int> { 1 }, Monitored = true });

            _performer.DownloadCovers.Should().BeFalse();
        }

        [Test]
        public void editor_converges_covers_against_the_pre_edit_state()
        {
            Subject.SaveAll(new PerformerEditorResource { PerformerIds = new List<int> { 1 }, DownloadCovers = false });

            // The snapshot is taken before the edit flips DownloadCovers on the shared model
            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.ConvergePerformerCovers(
                              It.Is<IReadOnlyDictionary<int, bool>>(d => d.Count == 1 && d[1]),
                              It.Is<IEnumerable<Performer>>(p => p.Single().Id == 1 && !p.Single().KeepsArtwork)),
                          Times.Once());
        }
    }
}
