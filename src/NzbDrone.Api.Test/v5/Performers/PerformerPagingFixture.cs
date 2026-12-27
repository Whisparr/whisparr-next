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

        [TestCase("equal", 50, 50, true)]
        [TestCase("equal", 50, 51, false)]
        [TestCase("notequal", 100, 75, true)]
        [TestCase("notequal", 100, 100, false)]
        [TestCase("lessthan", 100, 75, true)]
        [TestCase("lessthan", 100, 100, false)]
        public void should_filter_on_scene_progress(string type, double value, double progress, bool matches)
        {
            var pageSpec = new PagingSpec<Performer>();
            var filters = new List<PerformerFilterResource>
            {
                new() { Key = "sceneProgress", Type = type, Value = JsonDocument.Parse($"[{value}]").RootElement }
            };

            Paging.ApplyPerformerFiltersToPagingSpec(filters, pageSpec);

            pageSpec.FilterExpressions.Should().ContainSingle();
            pageSpec.FilterExpressions.Single().Compile()(new Performer { SceneProgress = progress }).Should().Be(matches);
        }

        [Test]
        public void should_sort_on_scene_progress()
        {
            Sorting.GetSortValue(new Performer { SceneProgress = 42 }, "sceneprogress").Should().Be(42);
        }
    }
}
