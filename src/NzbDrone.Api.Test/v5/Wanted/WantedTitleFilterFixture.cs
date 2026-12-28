using System.Collections.Generic;
using System.Linq;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Movies;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Wanted;
using Whisparr.Http;

namespace NzbDrone.Api.Test.v5.Wanted
{
    [Parallelizable(ParallelScope.Self)]
    public class WantedTitleFilterFixture : TestBase<MissingController>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IMovieService>()
                .Setup(s => s.MoviesWithoutFiles(It.IsAny<PagingSpec<Movie>>(), It.IsAny<HashSet<int>>()))
                .Returns((PagingSpec<Movie> spec, HashSet<int> tags) =>
                {
                    spec.Records = new List<Movie>();
                    return spec;
                });

            Mocker.GetMock<IMovieCutoffService>()
                .Setup(s => s.MoviesWhereCutoffUnmet(It.IsAny<PagingSpec<Movie>>(), It.IsAny<HashSet<int>>(), It.IsAny<List<int>>()))
                .Returns((PagingSpec<Movie> spec, HashSet<int> tags, List<int> quality) =>
                {
                    spec.Records = new List<Movie>();
                    return spec;
                });
        }

        [TestCase("contains", "My Taboo Affair", true)]
        [TestCase("notContains", "My Taboo Affair", false)]
        [TestCase("startsWith", "Taboo Affair", true)]
        [TestCase("notStartsWith", "My Taboo Affair", true)]
        [TestCase("equal", "Taboo", true)]
        [TestCase("notEqual", "Other Release", true)]
        public void missing_title_filter_applies_to_paging_spec(string op, string title, bool matches)
        {
            Subject.GetMissingMovies(
                new PagingRequestResource { Page = 1, PageSize = 10 },
                movieTitle: new[] { "Taboo" },
                movieTitleOp: new[] { op });

            Mocker.GetMock<IMovieService>().Verify(s => s.MoviesWithoutFiles(
                It.Is<PagingSpec<Movie>>(p =>
                    p.FilterExpressions.Last().Compile()(new Movie { MovieMetadata = new MovieMetadata { Title = title } }) == matches),
                null));
        }

        [TestCase("contains", "My Taboo Affair", true)]
        [TestCase("notContains", "My Taboo Affair", false)]
        public void cutoff_title_filter_applies_to_paging_spec(string op, string title, bool matches)
        {
            Mocker.Resolve<CutoffController>().GetCutoffUnmetMovies(
                new PagingRequestResource { Page = 1, PageSize = 10 },
                movieTitle: new[] { "Taboo" },
                movieTitleOp: new[] { op });

            Mocker.GetMock<IMovieCutoffService>().Verify(s => s.MoviesWhereCutoffUnmet(
                It.Is<PagingSpec<Movie>>(p =>
                    p.FilterExpressions.Last().Compile()(new Movie { MovieMetadata = new MovieMetadata { Title = title } }) == matches),
                null,
                null));
        }

        [Test]
        public void conflicting_title_operators_are_rejected()
        {
            Assert.Throws<NzbDroneClientException>(() => Subject.GetMissingMovies(
                new PagingRequestResource { Page = 1, PageSize = 10 },
                movieTitle: new[] { "Taboo", "Affair" },
                movieTitleOp: new[] { "contains", "notContains" }));
        }
    }
}
