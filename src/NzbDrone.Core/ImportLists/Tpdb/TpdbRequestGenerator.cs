using System;
using System.Collections.Generic;
using NLog;
using NzbDrone.Common.Http;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbRequestGenerator : IImportListRequestGenerator
    {
        private readonly TimeSpan _rateLimit;

        public TpdbRequestGenerator(TimeSpan rateLimit)
        {
            _rateLimit = rateLimit;
        }

        public TpdbSettings Settings { get; set; }
        public IHttpRequestBuilderFactory RequestBuilder { get; set; }
        public Logger Logger { get; set; }

        public virtual ImportListPageableRequestChain GetMovies()
        {
            var pageableRequests = new ImportListPageableRequestChain();

            pageableRequests.Add(GetFeedRequests());

            return pageableRequests;
        }

        // The feed is a single response grouped by day, so there is nothing to page.
        private IEnumerable<ImportListRequest> GetFeedRequests()
        {
            Logger.Info("Importing ThePornDB favourites feed");

            var request = RequestBuilder.Create()
                .SetHeader("Authorization", $"Bearer {Settings.ApiKey}")
                .SetHeader("Accept", "application/json")
                .Build();

            request.RateLimit = _rateLimit;

            yield return new ImportListRequest(request);
        }
    }
}
