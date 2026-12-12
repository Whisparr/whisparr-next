using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public static class TpdbQuery
    {
        // The /scenes search endpoint caps per_page at 25.
        public const int MaxPageSize = 25;

        public static HttpRequest BuildScenesRequest(IHttpRequestBuilderFactory requestBuilder, TpdbSettings settings, int page, int perPage)
        {
            var builder = requestBuilder.Create()
                .SetHeader("Authorization", $"Bearer {settings.ApiKey}")
                .SetHeader("Accept", "application/json")
                .AddQueryParam("page", page)
                .AddQueryParam("per_page", perPage)
                .AddQueryParam("orderBy", SortValue((TpdbSort)settings.Sort));

            if (settings.FavouritesOnly)
            {
                builder.AddQueryParam("is_favourite", "true");
            }

            if (settings.AfterDate.IsNotNullOrWhiteSpace())
            {
                builder.AddQueryParam("date", settings.AfterDate);
                builder.AddQueryParam("date_operation", ">");
            }

            AddIdFilter(builder, "tags", settings.Tags);

            return builder.Build();
        }

        private static List<string> SettingToList(string value)
        {
            if (value.IsNullOrWhiteSpace())
            {
                return new List<string>();
            }

            return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }

        private static void AddIdFilter(HttpRequestBuilder builder, string deepObjectName, string value)
        {
            foreach (var id in SettingToList(value))
            {
                builder.AddQueryParam($"{deepObjectName}[{id}]", id);
            }
        }

        private static string SortValue(TpdbSort sort)
        {
            return sort switch
            {
                TpdbSort.RecentlyReleased => "recently_released",
                TpdbSort.RecentlyCreated => "recently_created",
                TpdbSort.RecentlyUpdated => "recently_updated",
                TpdbSort.DurationDescending => "duration_desc",
                _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, null)
            };
        }
    }
}
