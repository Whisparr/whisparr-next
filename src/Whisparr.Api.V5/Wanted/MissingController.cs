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
using NzbDrone.Core.MediaFiles.Fingerprints;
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
        private readonly IPossibleDuplicateService _possibleDuplicateService;

        public MissingController(IMovieService movieService,
                            IMovieStatisticsService movieStatisticsService,
                            IUpgradableSpecification upgradableSpecification,
                            ICustomFormatCalculationService formatCalculator,
                            IConfigService configService,
                            IMapCoversToLocal coverMapper,
                            IPossibleDuplicateService possibleDuplicateService,
                            IBroadcastSignalRMessage signalRBroadcaster,
                            IBroadcastResourceIds idBroadcaster)
            : base(movieService, movieStatisticsService, upgradableSpecification, formatCalculator, configService, coverMapper, signalRBroadcaster, idBroadcaster)
        {
            _possibleDuplicateService = possibleDuplicateService;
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
            AttachPossibleDuplicates(resource.Records, pagingSpec.Records);

            return resource;
        }

        // Explicit, on-demand check for selected missing scenes. Uses the cached
        // local fingerprint index and at most one bounded local-only lookup batch.
        [HttpPost("possible-duplicates/check")]
        [Produces("application/json")]
        public List<MovieResource> CheckPossibleDuplicates([FromBody] PossibleDuplicatesCheckResource resource)
        {
            var ids = resource?.MovieIds?.Distinct().ToList() ?? new List<int>();

            if (ids.Count == 0)
            {
                return new List<MovieResource>();
            }

            var movies = _possibleDuplicateService.CheckMovies(ids);
            var resources = MapToResource(movies);
            AttachPossibleDuplicates(resources, movies);

            return resources;
        }

        private void AttachPossibleDuplicates(List<MovieResource> resources, IReadOnlyCollection<Movie> movies)
        {
            var ids = movies.Where(m => m.PossibleDuplicates is { Count: > 0 })
                .SelectMany(m => m.PossibleDuplicates.Select(d => d.LibraryMovieId))
                .Distinct()
                .ToList();

            if (ids.Count == 0)
            {
                return;
            }

            var library = _movieService.GetMovies(ids).ToDictionary(m => m.Id);
            var byMovieId = new Dictionary<int, List<PossibleDuplicateResource>>();

            foreach (var movie in movies)
            {
                if (movie.PossibleDuplicates is not { Count: > 0 })
                {
                    continue;
                }

                byMovieId[movie.Id] = movie.PossibleDuplicates
                    .Select(d => d.ToResource(library.TryGetValue(d.LibraryMovieId, out var item) ? item : null))
                    .ToList();
            }

            foreach (var resource in resources)
            {
                if (byMovieId.TryGetValue(resource.Id, out var matches))
                {
                    resource.PossibleDuplicates = matches;
                }
            }
        }
    }
}
