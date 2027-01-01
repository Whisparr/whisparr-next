using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.AlternativeTitles;
using NzbDrone.Core.MovieStats;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Movies;

namespace NzbDrone.Api.Test.v5.Movies
{
    [TestFixture]
    public class MovieControllerSearchFixture : TestBase<MovieController>
    {
        private static Movie CreateMovie(int id, string title)
        {
            return new Movie
            {
                Id = id,
                MovieMetadata = new MovieMetadata
                {
                    Title = title,
                    AlternativeTitles = new List<AlternativeTitle>(),
                    Images = new List<MediaCover>()
                }
            };
        }

        [Test]
        public void should_only_load_statistics_for_search_matches()
        {
            var movies = new List<Movie> { CreateMovie(7, "Example Title"), CreateMovie(9, "Example Title 2") };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.SearchMovies("example"))
                  .Returns(movies);
            Mocker.GetMock<IMovieStatisticsService>()
                  .Setup(s => s.MovieStatistics(It.IsAny<List<int>>()))
                  .Returns(new List<MovieStatistics>());

            var result = Subject.SearchMovies("example", 25);

            result.Select(m => m.Id).Should().Equal(7, 9);
            Mocker.GetMock<IMovieStatisticsService>()
                  .Verify(s => s.MovieStatistics(), Times.Never());
            Mocker.GetMock<IMovieStatisticsService>()
                  .Verify(s => s.MovieStatistics(It.Is<List<int>>(ids => ids.SequenceEqual(new[] { 7, 9 }))), Times.Once());
        }

        [Test]
        public void should_not_load_statistics_when_search_has_no_matches()
        {
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.SearchMovies("nothing"))
                  .Returns(new List<Movie>());

            Subject.SearchMovies("nothing", 25).Should().BeEmpty();

            Mocker.GetMock<IMovieStatisticsService>()
                  .Verify(s => s.MovieStatistics(), Times.Never());
            Mocker.GetMock<IMovieStatisticsService>()
                  .Verify(s => s.MovieStatistics(It.IsAny<List<int>>()), Times.Never());
        }
    }
}
