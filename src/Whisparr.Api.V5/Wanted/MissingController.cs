using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.PagedFilters;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies;
using NzbDrone.Core.MovieStats;
using NzbDrone.SignalR;
using Whisparr.Api.V5.Movies;
using Whisparr.Http;
using Whisparr.Http.Extensions;

namespace Whisparr.Api.V5.Wanted
{
    [V5ApiController("wanted/missing")]
    public class MissingController : MovieControllerWithSignalR
    {
        public MissingController(IMovieService movieService,
                            IMovieStatisticsService movieStatisticsService,
                            IUpgradableSpecification upgradableSpecification,
                            ICustomFormatCalculationService formatCalculator,
                            IConfigService configService,
                            IMapCoversToLocal coverMapper,
                            IBroadcastSignalRMessage signalRBroadcaster,
                            IBroadcastResourceIds idBroadcaster)
            : base(movieService, movieStatisticsService, upgradableSpecification, formatCalculator, configService, coverMapper, signalRBroadcaster, idBroadcaster)
        {
        }

        [NonAction]
        public override ActionResult<MovieResource> GetResourceByIdWithErrorHandler(int id)
        {
            throw new NotImplementedException();
        }

        [HttpGet]
        [Produces("application/json")]
        public PagingResource<MovieResource> GetMissingMovies([FromQuery] PagingRequestResource paging, bool monitored = true, [FromQuery] string[] movieTitle = null, [FromQuery] string[] movieTitleOp = null, [FromQuery] List<int> qualityProfileIds = null, [FromQuery] List<int> movieTags = null)
        {
            var pagingResource = new PagingResource<MovieResource>(paging);
            var pagingSpec = pagingResource.MapToPagingSpec<MovieResource, Movie>(
                new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "movieMetadata.sortTitle",
                    "movieMetadata.year",
                    "movieMetadata.releaseDate",
                    "movies.lastSearchTime"
                },
                "movieMetadata.sortTitle",
                SortDirection.Ascending);

            pagingSpec.FilterExpressions.Add(v => v.Monitored == monitored);

            if (movieTitle is { Length: > 0 })
            {
                StringFilter.Apply(pagingSpec, movieTitle, StringFilter.ResolveOperation(movieTitleOp), m => m.MovieMetadata.Value.Title);
            }

            if (qualityProfileIds?.Any() == true)
            {
                pagingSpec.FilterExpressions.Add(m => qualityProfileIds.Contains(m.QualityProfileId));
            }

            var tags = movieTags?.Any() == true ? new HashSet<int>(movieTags) : null;

            var resource = pagingSpec.ApplyToPage(spec => _movieService.MoviesWithoutFiles(spec, tags), v => MapToResource(v));

            return resource;
        }
    }
}
