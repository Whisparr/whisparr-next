using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.PagedFilters;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.Test.Datastore.PagedFilters
{
    [TestFixture]
    public class TagsFilterFixture
    {
        [Test]
        public void contains_matches_when_any_tag_present()
        {
            var spec = new PagingSpec<Movie>();
            var doc = JsonDocument.Parse("[1,2]");
            TagsFilter.Apply(spec, doc.RootElement, "contains");

            Evaluate(spec, new Movie { Tags = new HashSet<int> { 2, 5 } }).Should().BeTrue();
            Evaluate(spec, new Movie { Tags = new HashSet<int> { 9 } }).Should().BeFalse();
        }

        [Test]
        public void notcontains_matches_when_no_tags_present()
        {
            var spec = new PagingSpec<Movie>();
            var doc = JsonDocument.Parse("[1,2]");
            TagsFilter.Apply(spec, doc.RootElement, "notcontains");

            Evaluate(spec, new Movie { Tags = new HashSet<int> { 9 } }).Should().BeTrue();
            Evaluate(spec, new Movie { Tags = new HashSet<int> { 2, 5 } }).Should().BeFalse();
        }

        [Test]
        public void notcontains_matches_when_tags_null()
        {
            var spec = new PagingSpec<Movie>();
            var doc = JsonDocument.Parse("[1,2]");
            TagsFilter.Apply(spec, doc.RootElement, "notcontains");

            Evaluate(spec, new Movie { Tags = null }).Should().BeTrue();
        }

        [Test]
        public void contains_does_not_match_when_tags_null()
        {
            var spec = new PagingSpec<Movie>();
            var doc = JsonDocument.Parse("[1,2]");
            TagsFilter.Apply(spec, doc.RootElement, "contains");

            Evaluate(spec, new Movie { Tags = null }).Should().BeFalse();
        }

        private static bool Evaluate(PagingSpec<Movie> spec, Movie movie)
        {
            return spec.FilterExpressions.All(expr => expr.Compile()(movie));
        }
    }
}
