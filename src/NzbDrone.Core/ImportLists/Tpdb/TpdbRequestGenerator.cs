using System;
using System.Collections.Generic;
using NLog;
using NzbDrone.Common.Http;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbRequestGenerator : IImportListRequestGenerator
    {
        private readonly int _pageSize;
        private readonly int _maxResultsPerQuery;
        private readonly TimeSpan _rateLimit;

        public TpdbRequestGenerator(int pageSize, int maxResultsPerQuery, TimeSpan rateLimit)
        {
            _pageSize = pageSize;
            _maxResultsPerQuery = maxResultsPerQuery;
            _rateLimit = rateLimit;
        }

        public TpdbSettings Settings { get; set; }
        public IHttpClient HttpClient { get; set; }
        public IHttpRequestBuilderFactory RequestBuilder { get; set; }
        public Logger Logger { get; set; }

        public virtual ImportListPageableRequestChain GetMovies()
        {
            var pageableRequests = new ImportListPageableRequestChain();

            pageableRequests.Add(GetSceneRequests());

            return pageableRequests;
        }

        private IEnumerable<ImportListRequest> GetSceneRequests()
        {
            Logger.Info("Importing ThePornDB scenes");

            // One cheap request tells us how many pages to ask for; the search endpoint
            // caps per_page at 25, so the probe asks for a single scene.
            var probeRequest = TpdbQuery.BuildScenesRequest(RequestBuilder, Settings, 1, 1);
            probeRequest.RateLimit = _rateLimit;

            var probe = TpdbResponse.FetchScenes(HttpClient, new ImportListRequest(probeRequest));
            var total = probe.Meta?.Total ?? probe.Data.Count;
            var pages = Math.Max(1, GetPageCount(Math.Min(total, _maxResultsPerQuery), _pageSize));

            for (var page = 1; page <= pages; page++)
            {
                var request = TpdbQuery.BuildScenesRequest(RequestBuilder, Settings, page, _pageSize);
                request.RateLimit = _rateLimit;

                Logger.Debug($"Importing ThePornDB scenes from {request.Url}");

                yield return new ImportListRequest(request);
            }
        }

        private static int GetPageCount(int itemCount, int pageSize)
        {
            var pageCount = itemCount / pageSize;

            return itemCount % pageSize == 0 ? pageCount : pageCount + 1;
        }
    }
}
