using System;
using System.Linq;
using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    // Marks lists that only work against ThePornDB, so they can be hidden when scenes come from StashDB.
    public interface ITpdbImportList : IImportList
    {
    }

    public class TpdbImport : HttpImportListBase<TpdbSettings>, ITpdbImportList
    {
        private const string ApiBaseUrl = "https://api.theporndb.net/";

        // ThePornDB allows 120 requests/minute per account and Cloudflare enforces a
        // 20 requests/10 seconds burst limit. 600 ms between starts is 100/minute and
        // at most 17 starts in any 10 second window, so both limits hold with margin.
        // The limiter is keyed on the host, so all TPDB lists in this instance share it.
        private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(600);

        private readonly IHttpRequestBuilderFactory _requestBuilder;
        private readonly ITpdbIdResolver _idResolver;

        public TpdbImport(IHttpClient httpClient,
                          IImportListStatusService importListStatusService,
                          IConfigService configService,
                          IParsingService parsingService,
                          ITpdbIdResolver idResolver,
                          Logger logger)
            : base(httpClient, importListStatusService, configService, parsingService, logger)
        {
            _requestBuilder = new HttpRequestBuilder(ApiBaseUrl).CreateFactory();
            _idResolver = idResolver;
        }

        public override string Name => "ThePornDB";
        public override ImportListType ListType => ImportListType.Tpdb;
        public override TimeSpan MinRefreshInterval => TimeSpan.FromHours(1);

        public override TimeSpan RateLimit => TimeSpan.FromSeconds(Math.Max(60.0 / Math.Clamp(Settings.RateLimit, 1, 120), MinimumInterval.TotalSeconds));

        public override IImportListRequestGenerator GetRequestGenerator()
        {
            return new TpdbRequestGenerator(RateLimit)
            {
                RequestBuilder = _requestBuilder,
                Settings = Settings,
                Logger = _logger
            };
        }

        public override IParseImportListResponse GetParser()
        {
            return new TpdbParser(_idResolver);
        }

        public override ImportListFetchResult Fetch()
        {
            var result = base.Fetch();

            result.Movies = result.Movies.Take(Math.Min(Settings.Limit, MaxNumResultsPerQuery)).ToList();

            return result;
        }
    }
}
