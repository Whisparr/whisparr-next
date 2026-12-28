using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Movies;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Movies;

namespace NzbDrone.Api.Test.v5.Movies
{
    [Parallelizable(ParallelScope.Self)]
    public class MovieControllerFixture : TestBase<MovieController>
    {
        [Test]
        public void should_not_return_whole_library_when_no_lookup_parameter_is_given()
        {
            var result = Subject.AllMovie(null, null, null);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [Test]
        public void should_look_up_single_movie_by_tmdb_id()
        {
            var movie = new Movie { Id = 7, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByTmdbId(123)).Returns(movie);

            var result = Subject.AllMovie(123, null, null);

            result.Value.Should().ContainSingle().Which.Id.Should().Be(7);
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }
    }
}
