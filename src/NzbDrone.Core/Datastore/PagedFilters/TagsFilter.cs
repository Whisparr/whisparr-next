using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Movies.Studios;

namespace NzbDrone.Core.Datastore.PagedFilters
{
    public static class TagsFilter
    {
        /// <summary>Apply tags filter, with special-casing for contains and notcontains operations</summary>
        /// <param name="pageSpec">The paging specification to which the filter expressions will be added</param>
        /// <param name="jsonElement">The JSON element containing the filter value, expected to be an array of integers representing tag IDs</param>
        /// <param name="op">The filter operation, expected to be either "contains" or "notcontains"</param>
        public static void Apply(PagingSpec<Movie> pageSpec, JsonElement jsonElement, string op)
        {
            Apply(pageSpec, jsonElement, op, m => m.Tags);
        }

        /// <summary>Apply tags filter, with special-casing for contains and notcontains operations</summary>
        /// <param name="pageSpec">The paging specification to which the filter expressions will be added</param>
        /// <param name="jsonElement">The JSON element containing the filter value, expected to be an array of integers representing tag IDs</param>
        /// <param name="op">The filter operation, expected to be either "contains" or "notcontains"</param>
        public static void Apply(PagingSpec<Performer> pageSpec, JsonElement jsonElement, string op)
        {
            Apply(pageSpec, jsonElement, op, p => p.Tags);
        }

        /// <summary>Apply tags filter, with special-casing for contains and notcontains operations</summary>
        /// <param name="pageSpec">The paging specification to which the filter expressions will be added</param>
        /// <param name="jsonElement">The JSON element containing the filter value, expected to be an array of integers representing tag IDs</param>
        /// <param name="op">The filter operation, expected to be either "contains" or "notcontains"</param>
        public static void Apply(PagingSpec<Studio> pageSpec, JsonElement jsonElement, string op)
        {
            Apply(pageSpec, jsonElement, op, s => s.Tags);
        }

        private static void Apply<T>(
            PagingSpec<T> pageSpec,
            JsonElement jsonElement,
            string op,
            Expression<Func<T, HashSet<int>>> tagsSelector)
        {
            if (jsonElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            var tagIds = jsonElement.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out _))
                .Select(e => e.GetInt32())
                .ToList();

            if (tagIds.Count == 0)
            {
                return;
            }

            var param = tagsSelector.Parameters[0];
            var tagsProp = tagsSelector.Body;
            var nullConst = Expression.Constant(null, typeof(HashSet<int>));
            var tagsNotNull = Expression.NotEqual(tagsProp, nullConst);

            var containsMethod = typeof(HashSet<int>).GetMethod("Contains", new[] { typeof(int) });

            var perTagMatches = tagIds
                .Select(tagId => (Expression)Expression.Call(tagsProp, containsMethod, Expression.Constant(tagId)))
                .ToList();

            if (string.Equals(op, "contains", StringComparison.OrdinalIgnoreCase))
            {
                var anyMatch = perTagMatches.Aggregate(Expression.OrElse);
                pageSpec.FilterExpressions.Add(Expression.Lambda<Func<T, bool>>(Expression.AndAlso(tagsNotNull, anyMatch), param));
            }
            else if (string.Equals(op, "notcontains", StringComparison.OrdinalIgnoreCase))
            {
                var anyMatch = perTagMatches.Aggregate(Expression.OrElse);
                pageSpec.FilterExpressions.Add(Expression.Lambda<Func<T, bool>>(
                    Expression.OrElse(Expression.Equal(tagsProp, nullConst), Expression.Not(anyMatch)), param));
            }
        }
    }
}
