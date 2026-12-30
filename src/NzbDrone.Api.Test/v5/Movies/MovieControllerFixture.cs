using System.Collections.Generic;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Movies;
using NzbDrone.Core.MovieStats;
using NzbDrone.Core.RootFolders;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Movies;
using Whisparr.Api.V5.Movies.Helpers;

namespace NzbDrone.Api.Test.v5.Movies
{
    [Parallelizable(ParallelScope.Self)]
    public class MovieControllerFixture : TestBase<MovieController>
    {
        [SetUp]
        public void SetUp()
        {
            Subject.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
            Mocker.GetMock<IMovieStatisticsService>()
                .Setup(s => s.MovieStatistics(It.IsAny<List<int>>()))
                .Returns(new List<MovieStatistics>());
            Mocker.GetMock<IMovieStatisticsService>()
                .Setup(s => s.MovieStatistics(It.IsAny<int>()))
                .Returns(new MovieStatistics());
            Mocker.GetMock<IRootFolderService>()
                .Setup(s => s.All())
                .Returns(new List<RootFolder>());
        }

        [Test]
        public void should_not_return_whole_library_when_no_lookup_parameter_is_given()
        {
            var result = Subject.AllMovie(null, null);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [Test]
        public void should_look_up_single_movie_by_tmdb_id()
        {
            var movie = new Movie { Id = 7, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByTmdbId(123)).Returns(movie);

            var result = Subject.AllMovie(123, null);

            result.Value.Should().ContainSingle().Which.Id.Should().Be(7);
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void should_not_query_non_positive_tmdb_id(int tmdbId)
        {
            var result = Subject.AllMovie(tmdbId, null);

            result.Value.Should().BeEmpty();
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTmdbId(It.IsAny<int>()), Times.Never());
        }

        [TestCase("tpdbid:abc-123", "abc-123")]
        [TestCase("TPDB:abc-123", "abc-123")]
        [TestCase("abc-123", "abc-123")]
        public void should_look_up_by_normalized_tpdb_id(string input, string expected)
        {
            var movie = new Movie { Id = 11, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByTpdbId(expected)).Returns(movie);

            var result = Subject.AllMovie(null, input);

            result.Value.Should().ContainSingle().Which.Id.Should().Be(11);
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [Test]
        public void should_fall_back_to_foreign_id_when_tpdb_id_is_not_found()
        {
            var movie = new Movie { Id = 12, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByForeignId("tpdbid:abc-123")).Returns(movie);

            var result = Subject.AllMovie(null, "tpdbid:abc-123");

            result.Value.Should().ContainSingle().Which.Id.Should().Be(12);
        }

        [Test]
        public void should_look_up_by_foreign_id()
        {
            var movie = new Movie { Id = 21, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByForeignId("tpdbid:abc-123")).Returns(movie);

            var result = Subject.AllMovie(null, null, "tpdbid:abc-123");

            result.Value.Should().ContainSingle().Which.Id.Should().Be(21);
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [TestCase("stashid:xyz-789", "xyz-789")]
        [TestCase("STASH:xyz-789", "xyz-789")]
        [TestCase("xyz-789", "xyz-789")]
        public void should_look_up_by_normalized_stash_id(string input, string expected)
        {
            var movie = new Movie { Id = 31, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByStashId(expected)).Returns(movie);

            var result = Subject.AllMovie(null, null, null, input);

            result.Value.Should().ContainSingle().Which.Id.Should().Be(31);
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [Test]
        public void should_fall_back_to_foreign_id_when_stash_id_is_not_found()
        {
            var movie = new Movie { Id = 32, MovieMetadata = new MovieMetadata { Title = "Test" } };
            Mocker.GetMock<IMovieService>().Setup(s => s.FindByForeignId("xyz-789")).Returns(movie);

            var result = Subject.AllMovie(null, null, null, "stashid:xyz-789");

            result.Value.Should().ContainSingle().Which.Id.Should().Be(32);
        }

        [Test]
        public void should_reject_combining_exact_id_with_cursor_paging()
        {
            var result = Subject.AllMovie(null, "abc-123", null, null, null, 10);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            Mocker.GetMock<IMovieService>().Verify(s => s.FindByTpdbId(It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IMovieService>().Verify(s => s.GetMoviesAfterId(It.IsAny<int>(), It.IsAny<int>()), Times.Never());
        }

        [TestCase(" ")]
        [TestCase("not-base64!")]
        [TestCase("bm9waXBl")]
        [TestCase("MTIzPQ==")]
        public void should_reject_malformed_cursor(string cursor)
        {
            var result = Subject.AllMovie(null, null, null, null, cursor);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            Mocker.GetMock<IMovieService>().Verify(s => s.GetMoviesAfterId(It.IsAny<int>(), It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void should_return_first_cursor_page_with_next_cursor_header()
        {
            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMoviesAfterId(0, 2))
                .Returns(new MovieKeysetPage
                {
                    Movies = new List<Movie> { CreateMovie(1), CreateMovie(2) },
                    NextCursorId = 2
                });

            var result = Subject.AllMovie(limit: 2);

            var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            var resources = ok.Value.Should().BeOfType<List<MovieResource>>().Subject;
            resources.Should().HaveCount(2);
            resources[0].Id.Should().Be(1);
            resources[1].Id.Should().Be(2);
            Subject.Response.Headers[MovieCursor.HeaderName].ToString().Should().Be(MovieCursor.Encode(2));
            Mocker.GetMock<IMovieService>().Verify(s => s.GetAllMovies(), Times.Never());
        }

        [Test]
        public void should_follow_cursor_and_omit_header_on_last_page()
        {
            var cursor = MovieCursor.Encode(2);
            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMoviesAfterId(2, 2))
                .Returns(new MovieKeysetPage { Movies = new List<Movie> { CreateMovie(3) } });

            var result = Subject.AllMovie(cursor: cursor, limit: 2);

            var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            ok.Value.Should().BeOfType<List<MovieResource>>().Subject.Should().ContainSingle().Which.Id.Should().Be(3);
            Subject.Response.Headers.ContainsKey(MovieCursor.HeaderName).Should().BeFalse();
        }

        [Test]
        public void should_not_emit_cursor_when_page_size_is_exact_multiple_of_limit()
        {
            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMoviesAfterId(0, 2))
                .Returns(new MovieKeysetPage { Movies = new List<Movie> { CreateMovie(1), CreateMovie(2) } });

            var result = Subject.AllMovie(limit: 2);

            var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            ok.Value.Should().BeOfType<List<MovieResource>>().Subject.Should().HaveCount(2);
            Subject.Response.Headers.ContainsKey(MovieCursor.HeaderName).Should().BeFalse();
        }

        [TestCase(0, 1)]
        [TestCase(-5, 1)]
        [TestCase(5000, 1000)]
        public void should_clamp_cursor_page_limit(int requested, int expectedLimit)
        {
            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMoviesAfterId(0, expectedLimit))
                .Returns(new MovieKeysetPage());

            var result = Subject.AllMovie(limit: requested);

            var ok = result.Result.Should().BeOfType<OkObjectResult>().Subject;
            ok.Value.Should().BeOfType<List<MovieResource>>().Subject.Should().BeEmpty();
            Mocker.GetMock<IMovieService>().Verify(s => s.GetMoviesAfterId(0, expectedLimit), Times.Once());
        }

        private static Movie CreateMovie(int id)
        {
            return new Movie { Id = id, MovieMetadata = new MovieMetadata { Title = $"Movie {id}", ForeignId = $"tpdbid:{id}" } };
        }
    }
}
