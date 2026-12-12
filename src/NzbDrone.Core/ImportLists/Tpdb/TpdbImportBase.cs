using System;
using System.Linq;
using NLog;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    // Marks lists that only work against ThePornDB, so they can be hidden when scenes come from StashDB.
    public interface ITpdbImportList : IImportList
    {
    }

    public abstract class TpdbImportBase<TSettings> : HttpImportListBase<TSettings>, ITpdbImportList
        where TSettings : TpdbSettings, new()
    {
        protected TpdbImportBase(IHttpClient httpClient,
                                 IImportListStatusService importListStatusService,
                                 IConfigService configService,
                                 IParsingService parsingService,
                                 Logger logger)
            : base(httpClient, importListStatusService, configService, parsingService, logger)
        {
        }

        public override int PageSize => TpdbQuery.MaxPageSize;
        public override ImportListType ListType => ImportListType.Tpdb;
        public override TimeSpan MinRefreshInterval => TimeSpan.FromHours(1);

        // ThePornDB allows 120 requests/minute per account and Cloudflare enforces a
        // 20 requests/10 seconds burst limit. 600 ms between starts is 100/minute and
        // at most 17 starts in any 10 second window, so both limits hold with margin.
        // The limiter is keyed on the host, so all TPDB lists in this instance share it.
        private static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(600);

        public override TimeSpan RateLimit => TimeSpan.FromSeconds(Math.Max(60.0 / Math.Clamp(Settings.RateLimit, 1, 120), MinimumInterval.TotalSeconds));

        protected int EffectiveLimit => Math.Min(Settings.Limit, MaxNumResultsPerQuery);

        public override ImportListFetchResult Fetch()
        {
            var result = base.Fetch();

            result.Movies = result.Movies.Take(EffectiveLimit).ToList();

            return result;
        }

        public override IParseImportListResponse GetParser()
        {
            return new TpdbParser();
        }
    }
}
