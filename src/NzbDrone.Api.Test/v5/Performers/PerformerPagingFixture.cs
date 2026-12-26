using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Movies.Performers;
using Whisparr.Api.V5.Performers.Helpers;
using Whisparr.Http;

namespace NzbDrone.Api.Test.v5.Performers
{
    [Parallelizable(ParallelScope.All)]
    public class PerformerPagingFixture
    {
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void should_filter_on_download_covers(bool value, bool downloadCovers)
        {
            var pageSpec = new PagingSpec<Performer>();
            var filters = new List<PerformerFilterResource>
            {
                new() { Key = "downloadcovers", Type = "equal", Value = JsonDocument.Parse($"[\"{value.ToString().ToLowerInvariant()}\"]").RootElement }
            };

            Paging.ApplyPerformerFiltersToPagingSpec(filters, pageSpec);

            pageSpec.FilterExpressions.Should().ContainSingle();
            pageSpec.FilterExpressions.Single().Compile()(new Performer { DownloadCovers = downloadCovers }).Should().Be(value == downloadCovers);
        }
    }
}
