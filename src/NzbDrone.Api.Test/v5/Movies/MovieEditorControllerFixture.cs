using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Movies;

namespace NzbDrone.Api.Test.v5.Movies
{
    [TestFixture]
    public class MovieEditorControllerFixture : TestBase<MovieEditorController>
    {
        private Movie _covered;
        private Movie _uncovered;

        [SetUp]
        public void Setup()
        {
            _covered = GivenMovie(1, true);
            _uncovered = GivenMovie(2, false);

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovies(It.IsAny<List<int>>()))
                  .Returns(new List<Movie> { _covered, _uncovered });
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.UpdateMovie(It.IsAny<List<Movie>>(), It.IsAny<bool>()))
                  .Returns<List<Movie>, bool>((movies, _) => movies);
            Mocker.GetMock<IQualityProfileService>().Setup(s => s.Exists(1)).Returns(true);

            Mocker.SetConstant(new MovieEditorValidator(
                new RootFolderExistsValidator<Movie>(Mocker.Resolve<IRootFolderService>()),
                new QualityProfileExistsValidator<Movie>(Mocker.Resolve<IQualityProfileService>())));
        }

        [Test]
        public void bulk_edit_converges_covers_against_the_pre_edit_artwork_state()
        {
            Subject.SaveAll(new MovieEditorResource { MovieIds = new List<int> { 1, 2 }, DownloadCovers = false });

            // Captured before the edit flipped DownloadCovers, otherwise nothing would ever converge
            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.ConvergeMovieCovers(
                      It.Is<IReadOnlyDictionary<int, bool>>(d => d[1] && !d[2]),
                      It.Is<IEnumerable<Movie>>(m => !_covered.KeepsArtwork)),
                      Times.Once());
        }

        [Test]
        public void bulk_edit_hiding_drops_artwork()
        {
            Subject.SaveAll(new MovieEditorResource { MovieIds = new List<int> { 1, 2 }, Visibility = MovieVisibility.Hidden });

            Mocker.GetMock<IMapCoversToLocal>()
                  .Verify(v => v.ConvergeMovieCovers(
                      It.Is<IReadOnlyDictionary<int, bool>>(d => d[1]),
                      It.Is<IEnumerable<Movie>>(m => !_covered.KeepsArtwork && !_covered.Monitored)),
                      Times.Once());
        }

        private static Movie GivenMovie(int id, bool downloadCovers)
        {
            return new Movie
            {
                Id = id,
                Monitored = true,
                DownloadCovers = downloadCovers,
                QualityProfileId = 1,
                Tags = new HashSet<int>(),
                MovieMetadata = new MovieMetadata
                {
                    Title = "Movie " + id,
                    Images = new List<MediaCover>()
                }
            };
        }
    }
}
