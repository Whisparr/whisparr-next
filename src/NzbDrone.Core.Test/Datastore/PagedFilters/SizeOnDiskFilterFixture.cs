using System.Linq;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.PagedFilters;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.PagedFilters
{
    [TestFixture]
    public class SizeOnDiskFilterFixture : CoreTest
    {
        [OneTimeSetUp]
        public void MapTables()
        {
            // Generate table mapping (needed for the WhereBuilder translation tests)
            Mocker.Resolve<DbFactory>();
        }

        // ── regression: tags + sizeOnDisk in-memory path must not NRE (#182) ──

        [TestCase("greaterthan", "[0]")]
        [TestCase("greaterthan", "[1000]")]
        [TestCase("lessthan", "[1000]")]
        [TestCase("greaterthanorequal", "[1000]")]
        [TestCase("lessthanorequal", "[1000]")]
        [TestCase("equal", "[1000]")]
        [TestCase("notequal", "[1000]")]
        public void comparison_with_movie_without_file_is_excluded_without_nre(string operation, string value)
        {
            var spec = Apply(value, operation);

            spec.FilterExpressions.Should().NotBeEmpty();
            Evaluate(spec, MovieWithoutFile()).Should().BeFalse(operation + " should exclude a movie with no file");
        }

        // ── comparisons against movies that have a file ──────────────────────

        [TestCase("greaterthan", "[500]", true)]
        [TestCase("greaterthan", "[2000]", false)]
        [TestCase("lessthan", "[2000]", true)]
        [TestCase("lessthan", "[1000]", false)]
        [TestCase("greaterthanorequal", "[1000]", true)]
        [TestCase("greaterthanorequal", "[2000]", false)]
        [TestCase("lessthanorequal", "[1000]", true)]
        [TestCase("lessthanorequal", "[500]", false)]
        [TestCase("equal", "[1000]", true)]
        [TestCase("equal", "[2000]", false)]
        [TestCase("notequal", "[2000]", true)]
        [TestCase("notequal", "[1000]", false)]
        public void comparison_with_movie_with_file(string operation, string value, bool expected)
        {
            var spec = Apply(value, operation);

            Evaluate(spec, MovieWithFile(1000)).Should().Be(expected);
        }

        // ── zero special cases keep working ──────────────────────────────────

        [Test]
        public void equal_zero_matches_movie_without_file()
        {
            var spec = Apply("[0]", "equal");

            Evaluate(spec, MovieWithoutFile()).Should().BeTrue();
            Evaluate(spec, MovieWithFile(0)).Should().BeTrue();
            Evaluate(spec, MovieWithFile(1000)).Should().BeFalse();
        }

        [Test]
        public void notequal_zero_matches_only_movies_with_nonzero_file()
        {
            var spec = Apply("[0]", "notequal");

            Evaluate(spec, MovieWithoutFile()).Should().BeFalse();
            Evaluate(spec, MovieWithFile(0)).Should().BeFalse();
            Evaluate(spec, MovieWithFile(1000)).Should().BeTrue();
        }

        // ── SQL translation path (standard paged queries) ────────────────────

        [Test]
        public void guarded_comparison_translates_to_sql()
        {
            var spec = Apply("[1000]", "greaterthan");

            var builder = new WhereBuilderSqlite(spec.FilterExpressions.Single(), true, 0);

            builder.ToString().Should().Contain("\"Movies\".\"MovieFileId\"");
            builder.ToString().Should().Contain("\"MovieFiles\".\"Size\"");
        }

        [Test]
        public void zero_special_cases_translate_to_sql()
        {
            var equalSpec = Apply("[0]", "equal");
            new WhereBuilderSqlite(equalSpec.FilterExpressions.Single(), true, 0)
                .ToString().Should().Contain("\"Movies\".\"MovieFileId\"");

            var notequalSpec = Apply("[0]", "notequal");
            new WhereBuilderSqlite(notequalSpec.FilterExpressions.Single(), true, 0)
                .ToString().Should().Contain("\"Movies\".\"MovieFileId\"");
        }

        private static bool Evaluate(PagingSpec<Movie> spec, Movie movie)
        {
            return spec.FilterExpressions.All(expr => expr.Compile()(movie));
        }

        private static PagingSpec<Movie> Apply(string jsonValue, string operation)
        {
            var spec = new PagingSpec<Movie>();
            var element = JsonDocument.Parse(jsonValue).RootElement;
            SizeOnDiskFilter.Apply(spec, element, operation);
            return spec;
        }

        private static Movie MovieWithoutFile()
        {
            return new Movie { MovieFileId = 0, MovieFile = null };
        }

        private static Movie MovieWithFile(long size)
        {
            return new Movie
            {
                MovieFileId = 1,
                MovieFile = new MovieFile { Id = 1, Size = size }
            };
        }
    }
}
