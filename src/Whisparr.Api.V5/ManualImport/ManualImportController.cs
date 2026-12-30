using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Qualities;
using Whisparr.Api.V5.CustomFormats;
using Whisparr.Api.V5.Movies;
using Whisparr.Http;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.ManualImport
{
    [V5ApiController]
    public class ManualImportController : Controller
    {
        private readonly IManualImportService _manualImportService;
        private readonly IManualImportOutcomeRepository _outcomeRepository;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IAddAndImportSceneService _addAndImportSceneService;

        public ManualImportController(IManualImportService manualImportService,
                                      IManualImportOutcomeRepository outcomeRepository,
                                      IManageCommandQueue commandQueueManager,
                                      IAddAndImportSceneService addAndImportSceneService)
        {
            _manualImportService = manualImportService;
            _outcomeRepository = outcomeRepository;
            _commandQueueManager = commandQueueManager;
            _addAndImportSceneService = addAndImportSceneService;
        }

        [HttpGet]
        [Produces("application/json")]
        public List<ManualImportResource> GetMediaFiles(string folder, string downloadId, [FromQuery] string[] downloadIds, int? movieId, bool filterExistingFiles = true)
        {
            // downloadId is kept for existing API clients; downloadIds lets the queue import several downloads at once
            var allDownloadIds = (downloadIds ?? Enumerable.Empty<string>())
                .Append(downloadId)
                .Where(id => id.IsNotNullOrWhiteSpace())
                .Distinct()
                .ToList();

            if (movieId.HasValue && allDownloadIds.Empty())
            {
                return _manualImportService.GetMediaFiles(movieId.Value).ToResource().Select(AddQualityWeight).ToList();
            }

            if (allDownloadIds.Any())
            {
                return allDownloadIds
                    .SelectMany(id => _manualImportService.GetMediaFiles(null, id, movieId, filterExistingFiles))
                    .ToResource()
                    .Select(AddQualityWeight)
                    .ToList();
            }

            return _manualImportService.GetMediaFiles(folder, null, movieId, filterExistingFiles).ToResource().Select(AddQualityWeight).ToList();
        }

        [HttpGet("scan")]
        [Produces("application/json")]
        public ManualImportScanResource ScanMediaFiles(string folder, string downloadId, [FromQuery] string[] downloadIds, int? movieId, bool filterExistingFiles = true, int pageSize = 0, int maxSizeMb = 0, string cursor = null)
        {
            var ids = (downloadIds ?? Enumerable.Empty<string>())
                .Append(downloadId)
                .Where(id => id.IsNotNullOrWhiteSpace())
                .Distinct()
                .ToList();

            if (ids.Count > 1)
            {
                throw new BadRequestException("The paged manual import scan accepts a single download id.");
            }

            var result = _manualImportService.ScanMediaFiles(folder, ids.FirstOrDefault(), movieId, filterExistingFiles, pageSize, maxSizeMb, cursor);

            return new ManualImportScanResource
            {
                Items = result.Items.ToResource().Select(AddQualityWeight).ToList(),
                NextCursor = result.NextCursor,
                HasMore = result.HasMore,
                Truncated = result.Truncated,
                ReturnedBytes = result.ReturnedBytes
            };
        }

        [HttpGet("outcomes")]
        [Produces("application/json")]
        public ManualImportOutcomesResource GetOutcomes(int commandId)
        {
            if (commandId <= 0)
            {
                throw new BadRequestException("commandId must be provided");
            }

            CommandModel command;

            try
            {
                command = _commandQueueManager.Get(commandId);
            }
            catch (ModelNotFoundException)
            {
                command = null;
            }

            var outcomes = _outcomeRepository.GetByCommandId(commandId);

            return new ManualImportOutcomesResource
            {
                CommandId = commandId,
                Status = command?.Status.ToString().ToLowerInvariant() ?? "unknown",
                Total = command?.Body is ManualImportCommand manualImport
                    ? manualImport.Files?.Select(f => f.Path).Distinct().Count() ?? outcomes.Count
                    : outcomes.Count,
                Processed = outcomes.Count,
                Imported = outcomes.Count(o => o.Status == ManualImportOutcomeStatus.Imported),
                Rejected = outcomes.Count(o => o.Status == ManualImportOutcomeStatus.Rejected),
                Skipped = outcomes.Count(o => o.Status == ManualImportOutcomeStatus.Skipped),
                Failed = outcomes.Count(o => o.Status == ManualImportOutcomeStatus.Failed),
                Files = outcomes.OrderBy(o => o.Path, StringComparer.Ordinal).ToResource()
            };
        }

        [HttpGet("targets")]
        [Produces("application/json")]
        public ManualImportTargetsResource GetTargets()
        {
            return _manualImportService.GetTargets().ToResource();
        }

        [HttpPost("add-and-import")]
        [Consumes("application/json")]
        [Produces("application/json")]
        public ActionResult<AddAndImportResource> AddAndImport([FromBody] AddAndImportRequestResource resource)
        {
            if (resource == null)
            {
                throw new BadRequestException("Request body must be provided");
            }

            try
            {
                var result = _addAndImportSceneService.AddAndImport(resource.ToModel());

                return StatusCode(StatusCodes.Status201Created, result.ToResource());
            }
            catch (AmbiguousSceneMatchException ex)
            {
                return Conflict(new { possibleMovieIds = ex.CandidateMovieIds });
            }
        }

        [HttpPost]
        [Consumes("application/json")]
        public List<ManualImportReprocessResource> ReprocessItems([FromBody] List<ManualImportReprocessResource> items)
        {
            if (items is { Count: 0 })
            {
                throw new BadRequestException("items must be provided");
            }

            foreach (var item in items)
            {
                var processedItem = _manualImportService.ReprocessItem(item.Path, item.DownloadId, item.MovieId, item.ReleaseGroup, item.Quality, item.Languages, item.IndexerFlags, item.FingerprintConflictMovieId, item.TargetRootFolder, item.TargetDisk);

                item.TargetRootFolder = processedItem.TargetRootFolder;

                item.Movie = processedItem.Movie.ToResource(0);
                item.FingerprintConflictMovieId = processedItem.FingerprintConflictMovieId;
                item.FingerprintCandidates = processedItem.FingerprintCandidates;
                item.IndexerFlags = processedItem.IndexerFlags;
                item.Rejections = processedItem.Rejections.Select(r => r.ToResource());
                item.CustomFormats = processedItem.CustomFormats.ToResource(false);
                item.CustomFormatScore = processedItem.CustomFormatScore;

                // Only set the language/quality if they're unknown and languages were returned.
                if (item.Languages?.Count <= 1 && (item.Languages?.SingleOrDefault() ?? Language.Unknown) == Language.Unknown && processedItem.Languages.Any())
                {
                    item.Languages = processedItem.Languages;
                }

                if (item.Quality?.Quality == Quality.Unknown)
                {
                    item.Quality = processedItem.Quality;
                }

                if (item.ReleaseGroup.IsNullOrWhiteSpace())
                {
                    item.ReleaseGroup = processedItem.ReleaseGroup;
                }
            }

            return items;
        }

        private ManualImportResource AddQualityWeight(ManualImportResource item)
        {
            if (item.Quality != null)
            {
                item.QualityWeight = Quality.DefaultQualityDefinitions.Single(q => q.Quality == item.Quality.Quality).Weight;
                item.QualityWeight += item.Quality.Revision.Real * 10;
                item.QualityWeight += item.Quality.Revision.Version;
            }

            return item;
        }
    }
}
