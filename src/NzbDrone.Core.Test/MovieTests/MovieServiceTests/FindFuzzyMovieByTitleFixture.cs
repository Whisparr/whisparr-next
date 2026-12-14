using Moq;
using NUnit.Framework;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.Test.MovieTests.MovieServiceTests
{
    [TestFixture]
    public class FindFuzzyMovieByTitleFixture
    {
        // Regression: indexers and studios prepend the studio or network name to the release title, e.g. "NewSensations.The.Submission.Of.Emma.Marx.Evolved.XXX.1080p.MP4-KTR". The parser keeps the studio in the title and such releases carry no year, so they never reach the year-gated fuzzy pass and exact-title matching fails on the leading words alone - every one was rejected as Unknown Movie (whisparr/whisparr-next#181). The movie's full title survives at the END of the release title, so the match is made on that structure.
        private const string ReleaseTitle = "NewSensations The Submission Of Emma Marx Evolved";
        private const string MovieTitle = "The Submission of Emma Marx: Evolved";

        private Mock<IMovieRepository> _movieRepositoryMock;
        private Mock<IConfigService> _configServiceMock;
        private MovieService _movieService;

        [SetUp]
        public void Setup()
        {
            _movieRepositoryMock = new Mock<IMovieRepository>();
            _configServiceMock = new Mock<IConfigService>();

            // Constructor order: IMovieRepository, ICreditsService, IStudioService, IEventAggregator, IConfigService, IBuildMoviePaths, IAutoTaggingService, ICacheManager, IJavAvailability, Logger
            _movieService = new MovieService(
                _movieRepositoryMock.Object,
                null, // ICreditsService
                null, // IStudioService
                null, // IEventAggregator
                _configServiceMock.Object,
                null, // IBuildMoviePaths
                null, // IAutoTaggingService
                null, // ICacheManager
                null, // IJavAvailability
                NzbDroneLogger.GetLogger(typeof(MovieService)));

            // Mirror the production default (ConfigService.GetValueInt(..., 80)) so these positives prove the fix works for unconfigured users.
            _configServiceMock.SetupGet(c => c.WhisparrFuzzyTitleMatchingThreshold).Returns(80);
        }

        private static Movie CreateMovie(string title, int id = 0)
        {
            var movie = new Movie { Id = id, Title = title };

            // Populate CleanTitle exactly as AddMovieService and SkyHookProxy do, so these tests exercise the branch production actually takes rather than the Title fallback.
            movie.MovieMetadata.Value.CleanTitle = title.CleanMovieTitle();

            return movie;
        }

        [Test]
        public void Should_match_movie_whose_title_is_a_whole_word_suffix_of_the_release()
        {
            // The #181 release: the library entry is stored without the studio name, the release carries it in front.
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle(ReleaseTitle, movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo(MovieTitle));
        }

        [Test]
        public void Should_match_when_the_studio_prefix_is_separated_by_spaces()
        {
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle("New Sensations The Submission Of Emma Marx Evolved", movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo(MovieTitle));
        }

        [Test]
        public void Should_match_exact_title_without_any_prefix()
        {
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle("The Submission Of Emma Marx Evolved", movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo(MovieTitle));
        }

        [Test]
        public void Should_match_category_tagged_release_without_a_year()
        {
            // The whisparr/whisparr#1257 releases normally reach the year-gated fuzzy pass; a year-less one now matches here on the same structure.
            var movie = CreateMovie("To the Last Man: The Gathering Storm");

            var result = _movieService.FindFuzzyMovieByTitle("GAY: To the Last Man: The Gathering Storm", movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo("To the Last Man: The Gathering Storm"));
        }

        [Test]
        public void Should_match_end_to_end_when_real_parser_produces_studio_prefixed_title()
        {
            // Full chain for whisparr/whisparr-next#181: the exact release title from the issue, parsed by the real parser. The parser keeps the studio in the title and finds no year, which is what kept these releases off every existing match path.
            var parsed = Parser.Parser.ParseMovieTitle("NewSensations.The.Submission.Of.Emma.Marx.Evolved.XXX.1080p.MP4-KTR");
            Assert.That(parsed, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(parsed.PrimaryMovieTitle, Is.EqualTo("NewSensations The Submission Of Emma Marx Evolved"));
                Assert.That(parsed.Year, Is.EqualTo(0));
            });

            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle(parsed.PrimaryMovieTitle, movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo(MovieTitle));
        }

        [Test]
        public void Should_match_via_fuzzy_threshold_when_the_suffix_check_fails()
        {
            // A trailing typo breaks the structural check ("storms" is not a suffix of "storm"), but the similarity score still clears the threshold.
            var movie = CreateMovie("To the Last Man: The Gathering Storm");

            var result = _movieService.FindFuzzyMovieByTitle("To the Last Man: The Gathering Storms", movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo("To the Last Man: The Gathering Storm"));
        }

        [Test]
        public void Should_match_when_sequel_number_agrees()
        {
            var movie = CreateMovie("Taboo 2");

            var result = _movieService.FindFuzzyMovieByTitle("Studio Taboo 2", movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo("Taboo 2"));
        }

        [Test]
        public void Should_not_match_unrelated_title()
        {
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle("NewSensations Some Completely Different Film", movie);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_not_match_typo_below_threshold()
        {
            // "Marxx" breaks the suffix check and the 78% score falls under the 80 default; a wrong film must not be pulled in by a near-miss.
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle("NewSensations The Submission Of Emma Marxx Evolved", movie);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_not_match_across_a_different_sequel_number()
        {
            // A sequel scores ~95 against its predecessor, well above any usable threshold - only the trailing number tells them apart.
            var movie = CreateMovie("Taboo 2");

            var result = _movieService.FindFuzzyMovieByTitle("Studio Taboo 3", movie);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_not_match_when_fuzzy_matching_is_disabled()
        {
            var movie = CreateMovie("To the Last Man: The Gathering Storm");
            _configServiceMock.SetupGet(c => c.WhisparrFuzzyTitleMatchingThreshold).Returns(0); // below 70 disables fuzzy matching; the shipped default is 80

            var result = _movieService.FindFuzzyMovieByTitle("To the Last Man: The Gathering Storms", movie);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_still_match_structurally_when_fuzzy_is_disabled()
        {
            // The structural check is exact, not approximate, so it does not depend on the fuzzy threshold.
            var movie = CreateMovie(MovieTitle);
            _configServiceMock.SetupGet(c => c.WhisparrFuzzyTitleMatchingThreshold).Returns(0);

            var result = _movieService.FindFuzzyMovieByTitle(ReleaseTitle, movie);

            Assert.That(result, Is.Not.Null);
            Assert.That(result.Title, Is.EqualTo(MovieTitle));
        }

        [Test]
        public void Should_not_match_partial_word_suffix()
        {
            // "evolved" sits inside "unevolved", so the word boundary fails and the low score cannot carry it.
            var movie = CreateMovie("Evolved");

            var result = _movieService.FindFuzzyMovieByTitle("Studio UnEvolved", movie);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_not_match_when_movie_title_is_longer_than_release()
        {
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle("Emma Marx", movie);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_not_match_null_candidate()
        {
            var result = _movieService.FindFuzzyMovieByTitle(ReleaseTitle, null);

            Assert.That(result, Is.Null);
        }

        [Test]
        public void Should_not_match_blank_title()
        {
            var movie = CreateMovie(MovieTitle);

            var result = _movieService.FindFuzzyMovieByTitle("   ", movie);

            Assert.That(result, Is.Null);
        }
    }
}
