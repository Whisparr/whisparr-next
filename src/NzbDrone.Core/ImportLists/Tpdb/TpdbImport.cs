using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbImport : TpdbImportBase<TpdbSettings>
    {
        private const string ApiBaseUrl = "https://api.theporndb.net/";

        private readonly IHttpRequestBuilderFactory _requestBuilder;

        public TpdbImport(IHttpClient httpClient,
                          IImportListStatusService importListStatusService,
                          IConfigService configService,
                          IParsingService parsingService,
                          Logger logger)
            : base(httpClient, importListStatusService, configService, parsingService, logger)
        {
            _requestBuilder = new HttpRequestBuilder(ApiBaseUrl).CreateFactory();
        }

        public override string Name => "ThePornDB";

        public override IImportListRequestGenerator GetRequestGenerator()
        {
            return new TpdbRequestGenerator(PageSize, EffectiveLimit, RateLimit)
            {
                RequestBuilder = _requestBuilder,
                Settings = Settings,
                Logger = _logger,
                HttpClient = _httpClient
            };
        }
    }
}
