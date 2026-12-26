using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Movies.Studios;
using Whisparr.Api.V5.Studios.Helpers;
using Whisparr.Http;

namespace NzbDrone.Api.Test.v5.Studios
{
    [Parallelizable(ParallelScope.All)]
    public class StudioPagingFixture
    {
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void should_filter_on_download_covers(bool value, bool downloadCovers)
        {
            var pageSpec = new PagingSpec<Studio>();
            var filters = new List<StudioFilterResource>
            {
                new() { Key = "downloadcovers", Type = "equal", Value = JsonDocument.Parse($"[\"{value.ToString().ToLowerInvariant()}\"]").RootElement }
            };

            Paging.ApplyStudioFiltersToPagingSpec(filters, pageSpec);

            pageSpec.FilterExpressions.Should().ContainSingle();
            pageSpec.FilterExpressions.Single().Compile()(new Studio { DownloadCovers = downloadCovers }).Should().Be(value == downloadCovers);
        }
    }
}
