using System.Collections.Generic;
using System.Linq;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.Test.MovieTests.MovieServiceTests
{
    [TestFixture]
    public class FindMoviesByTitleSuffixFixture
    {
        // The RSS counterpart of FindFuzzyMovieByTitle: with no search criteria there is no movie to scope to, so the library is scanned for movies whose title is a whole-word suffix of the release title (whisparr/whisparr-next#181). The database query is a coarse necessary-condition filter (clean title ends with the release's last word); the rows it returns are validated in C# and only movies - not scenes or JAV - are kept.
        private const string ReleaseTitle = "NewSensations The Submission Of Emma Marx Evolved";

        private Mock<IMovieRepository> _movieRepositoryMock;
        private MovieService _movieService;

        [SetUp]
        public void Setup()
        {
            _movieRepositoryMock = new Mock<IMovieRepository>();

            // Constructor order: IMovieRepository, ICreditsService, IStudioService, IEventAggregator, IConfigService, IBuildMoviePaths, IAutoTaggingService, ICacheManager, IJavAvailability, Logger
            _movieService = new MovieService(
                _movieRepositoryMock.Object,
                null, // ICreditsService
                null, // IStudioService
                null, // IEventAggregator
                new Mock<IConfigService>().Object,
                null, // IBuildMoviePaths
                null, // IAutoTaggingService
                null, // ICacheManager
                null, // IJavAvailability
                NzbDroneLogger.GetLogger(typeof(MovieService)));
        }

        private static MovieTitleMatch TitleMatch(int id, string title, ItemType itemType)
        {
            return new MovieTitleMatch { Id = id, Title = title, ItemType = itemType };
        }

        private static Movie Movie(int id, string title)
        {
            return new Movie { Id = id, Title = title };
        }

        [Test]
        public void Should_return_the_movie_whose_title_is_a_whole_word_suffix_of_the_release()
        {
            _movieRepositoryMock.Setup(r => r.GetMovieTitlesEndingWith("evolved"))
                .Returns(new List<MovieTitleMatch> { TitleMatch(1, "The Submission of Emma Marx: Evolved", ItemType.Movie) });
            _movieRepositoryMock.Setup(r => r.GetExisting(It.IsAny<List<int>>()))
                .Returns(new List<Movie> { Movie(1, "The Submission of Emma Marx: Evolved") });

            var result = _movieService.FindMoviesByTitleSuffix(ReleaseTitle);

            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].Title, Is.EqualTo("The Submission of Emma Marx: Evolved"));

            _movieRepositoryMock.Verify(r => r.GetExisting(It.Is<List<int>>(ids => ids.SequenceEqual(new[] { 1 }))), Times.Once);
        }

        [Test]
        public void Should_narrow_the_database_query_to_the_last_word_of_the_release()
        {
            _movieRepositoryMock.Setup(r => r.GetMovieTitlesEndingWith(It.IsAny<string>()))
                .Returns(new List<MovieTitleMatch>());

            _movieService.FindMoviesByTitleSuffix("Studio Some Other Film Title");

            _movieRepositoryMock.Verify(r => r.GetMovieTitlesEndingWith("title"), Times.Once);
        }

        [Test]
        public void Should_exclude_scenes_and_jav_from_the_matches()
        {
            // The query has no item-type filter, so a scene or JAV row whose clean title happens to end the same way must be dropped before the full load.
            _movieRepositoryMock.Setup(r => r.GetMovieTitlesEndingWith("evolved"))
                .Returns(new List<MovieTitleMatch>
                {
                    TitleMatch(1, "The Submission of Emma Marx: Evolved", ItemType.Movie),
                    TitleMatch(2, "Some Scene: Evolved", ItemType.Scene),
                    TitleMatch(3, "Some Jav: Evolved", ItemType.Jav)
                });
            _movieRepositoryMock.Setup(r => r.GetExisting(It.IsAny<List<int>>()))
                .Returns(new List<Movie> { Movie(1, "The Submission of Emma Marx: Evolved") });

            var result = _movieService.FindMoviesByTitleSuffix(ReleaseTitle);

            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].Id, Is.EqualTo(1));

            _movieRepositoryMock.Verify(r => r.GetExisting(It.Is<List<int>>(ids => ids.SequenceEqual(new[] { 1 }))), Times.Once);
        }

        [Test]
        public void Should_reject_a_row_whose_title_is_only_similar_to_the_release_tail()
        {
            // "Unevolved" ends with "evolved" so the coarse LIKE lets the row through, but the release ends with the whole word "evolved", not "unevolved": the C# validation must drop it.
            _movieRepositoryMock.Setup(r => r.GetMovieTitlesEndingWith("evolved"))
                .Returns(new List<MovieTitleMatch> { TitleMatch(1, "Unevolved", ItemType.Movie) });
            _movieRepositoryMock.Setup(r => r.GetExisting(It.IsAny<List<int>>()))
                .Returns(new List<Movie>());

            var result = _movieService.FindMoviesByTitleSuffix(ReleaseTitle);

            Assert.That(result, Is.Empty);

            _movieRepositoryMock.Verify(r => r.GetExisting(It.Is<List<int>>(ids => ids.Count == 0)), Times.Once);
        }

        [Test]
        public void Should_return_empty_when_nothing_in_the_library_matches()
        {
            _movieRepositoryMock.Setup(r => r.GetMovieTitlesEndingWith(It.IsAny<string>()))
                .Returns(new List<MovieTitleMatch>());
            _movieRepositoryMock.Setup(r => r.GetExisting(It.IsAny<List<int>>()))
                .Returns(new List<Movie>());

            var result = _movieService.FindMoviesByTitleSuffix(ReleaseTitle);

            Assert.That(result, Is.Empty);
        }

        [Test]
        public void Should_return_empty_for_a_blank_title_without_querying()
        {
            var result = _movieService.FindMoviesByTitleSuffix("   ");

            Assert.That(result, Is.Empty);

            _movieRepositoryMock.Verify(r => r.GetMovieTitlesEndingWith(It.IsAny<string>()), Times.Never);
        }
    }
}
