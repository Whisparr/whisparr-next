using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Movies;
using Whisparr.Api.V5.Movies.Helpers;
using Whisparr.Http;

namespace NzbDrone.Api.Test.v5.Movies
{
    [Parallelizable(ParallelScope.All)]
    public class MoviePagingFixture
    {
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void should_filter_on_download_covers(bool value, bool downloadCovers)
        {
            var pageSpec = new PagingSpec<Movie>();
            var filters = new List<MovieFilterResource>
            {
                new() { Key = "downloadcovers", Type = "equal", Value = JsonDocument.Parse($"[\"{value.ToString().ToLowerInvariant()}\"]").RootElement }
            };

            Paging.ApplyMovieFiltersToPagingSpec(filters, pageSpec);

            pageSpec.FilterExpressions.Should().ContainSingle();
            pageSpec.FilterExpressions.Single().Compile()(new Movie { DownloadCovers = downloadCovers }).Should().Be(value == downloadCovers);
        }
    }
}
