using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ParserTests.ParsingServiceTests
{
    [TestFixture]
    public class StudioPrefixTitleSuffixFixture : TestBase<ParsingService>
    {
        // Regression: whisparr/whisparr-next#181. A release that leads with the studio name parses to a title the library does not carry and to no year, so it never reached the year-gated fuzzy pass and was rejected as Unknown Movie. The movie's full title survives at the END of the release title, so the fallback matches on that structure: against the searched movie from an interactive search, across the library from RSS.
        private const string StudioPrefixedTitle = "NewSensations The Submission Of Emma Marx Evolved";
        private const string MovieTitle = "The Submission of Emma Marx: Evolved";

        private Movie _movie;
        private ParsedMovieInfo _studioPrefixedRelease;

        [SetUp]
        public void Setup()
        {
            _movie = Builder<Movie>.CreateNew()
                                   .With(m => m.Id = 1)
                                   .With(m => m.Title = MovieTitle)
                                   .With(m => m.MovieMetadata.Value.CleanTitle = "thesubmissionemmamarxevolved")
                                   .With(m => m.MovieMetadata.Value.ItemType = ItemType.Movie)
                                   .Build();

            _studioPrefixedRelease = new ParsedMovieInfo
            {
                MovieTitles = new List<string> { StudioPrefixedTitle },
                Languages = new List<Language> { Language.English },
                Year = 0
            };
        }

        [Test]
        public void should_match_studio_prefixed_release_to_the_movie_searched_for()
        {
            GivenInteractiveMatch(_movie);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, new MovieSearchCriteria { Movie = _movie });

            result.Movie.Should().Be(_movie);
            result.MovieMatchType.Should().Be(MovieMatchType.FuzzyTitle);
        }

        [Test]
        public void should_match_studio_prefixed_release_end_to_end_from_the_real_parser()
        {
            // The exact release title from the issue, parsed by the real parser: the studio stays in the title and no year is found, which is what kept these releases off every existing match path.
            var parsed = Parser.Parser.ParseMovieTitle("NewSensations.The.Submission.Of.Emma.Marx.Evolved.XXX.1080p.MP4-KTR");
            parsed.Should().NotBeNull();
            parsed.PrimaryMovieTitle.Should().Be(StudioPrefixedTitle);
            parsed.Year.Should().Be(0);

            GivenInteractiveMatch(_movie);

            var result = Subject.Map(parsed, "", 0, new MovieSearchCriteria { Movie = _movie });

            result.Movie.Should().Be(_movie);
            result.MovieMatchType.Should().Be(MovieMatchType.FuzzyTitle);
        }

        [Test]
        public void should_not_match_from_an_interactive_search_when_the_searched_movie_is_not_in_the_release()
        {
            // The mock stands in for MovieService.FindFuzzyMovieByTitle returning null: neither the structural suffix nor the fuzzy score carried the searched movie.
            GivenInteractiveMatch(null);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, new MovieSearchCriteria { Movie = _movie });

            result.Movie.Should().BeNull();
        }

        [Test]
        public void should_not_attempt_suffix_matching_for_an_item_that_is_not_a_movie()
        {
            var studio = Builder<Movie>.CreateNew()
                                       .With(m => m.Id = 2)
                                       .With(m => m.Title = "NewSensations")
                                       .With(m => m.MovieMetadata.Value.CleanTitle = "newsensations")
                                       .With(m => m.MovieMetadata.Value.ItemType = ItemType.Studio)
                                       .Build();

            var result = Subject.Map(_studioPrefixedRelease, "", 0, new MovieSearchCriteria { Movie = studio });

            result.Movie.Should().BeNull();

            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.FindFuzzyMovieByTitle(It.IsAny<string>(), It.IsAny<Movie>()), Times.Never());
        }

        [Test]
        public void should_match_from_rss_when_a_library_movie_title_is_a_suffix_of_the_release()
        {
            GivenLibraryMatches(_movie);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, null);

            result.Movie.Should().Be(_movie);
            result.MovieMatchType.Should().Be(MovieMatchType.FuzzyTitle);
        }

        [Test]
        public void should_prefer_the_most_specific_title_from_rss()
        {
            var shorter = Builder<Movie>.CreateNew()
                                        .With(m => m.Id = 2)
                                        .With(m => m.Title = "Emma Marx Evolved")
                                        .With(m => m.MovieMetadata.Value.CleanTitle = "emmamarxevolved")
                                        .With(m => m.MovieMetadata.Value.ItemType = ItemType.Movie)
                                        .Build();

            GivenLibraryMatches(shorter, _movie);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, null);

            result.Movie.Should().Be(_movie);
        }

        [Test]
        public void should_not_match_from_rss_when_two_titles_are_equally_long()
        {
            var shorter = Builder<Movie>.CreateNew()
                                        .With(m => m.Id = 2)
                                        .With(m => m.Title = "Emma Marx Evolved")
                                        .With(m => m.MovieMetadata.Value.CleanTitle = "emmamarxevolved")
                                        .With(m => m.MovieMetadata.Value.ItemType = ItemType.Movie)
                                        .Build();

            var equallyLong = Builder<Movie>.CreateNew()
                                            .With(m => m.Id = 3)
                                            .With(m => m.Title = "Anna Marx Evolved")
                                            .With(m => m.MovieMetadata.Value.CleanTitle = "annamarxevolved")
                                            .With(m => m.MovieMetadata.Value.ItemType = ItemType.Movie)
                                            .Build();

            GivenLibraryMatches(shorter, equallyLong);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, null);

            result.Movie.Should().BeNull();
        }

        [Test]
        public void should_not_match_from_rss_when_no_library_title_is_a_suffix()
        {
            GivenLibraryMatches();

            var result = Subject.Map(_studioPrefixedRelease, "", 0, null);

            result.Movie.Should().BeNull();
        }

        [Test]
        public void should_not_attempt_suffix_matching_when_exact_matching_succeeds()
        {
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByTitle(It.IsAny<List<string>>(), It.IsAny<int?>(), It.IsAny<List<string>>(), It.IsAny<List<Movie>>()))
                  .Returns(_movie);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, null);

            result.MovieMatchType.Should().Be(MovieMatchType.Title);

            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.FindMoviesByTitleSuffix(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_not_attempt_suffix_matching_when_the_year_gated_fuzzy_match_succeeds()
        {
            // A release WITH a year still goes through FindFuzzyMovieByYear first; the suffix path is only for year-less releases.
            _studioPrefixedRelease.Year = 2017;

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindFuzzyMovieByYear(It.IsAny<string>(), It.IsAny<int>()))
                  .Returns(_movie);

            var result = Subject.Map(_studioPrefixedRelease, "", 0, null);

            result.Movie.Should().Be(_movie);
            result.MovieMatchType.Should().Be(MovieMatchType.FuzzyTitle);

            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.FindMoviesByTitleSuffix(It.IsAny<string>()), Times.Never());
        }

        private void GivenInteractiveMatch(Movie movie)
        {
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindFuzzyMovieByTitle(It.IsAny<string>(), It.IsAny<Movie>()))
                  .Returns(movie);
        }

        private void GivenLibraryMatches(params Movie[] movies)
        {
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindMoviesByTitleSuffix(It.IsAny<string>()))
                  .Returns(movies.ToList());
        }
    }
}
