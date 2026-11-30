using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Movies.Performers;
using Whisparr.Http;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.Performers
{
    [V5ApiController("performer/editor")]
    public class PerformerEditorController : Controller
    {
        private readonly IPerformerService _performerService;
        private readonly PerformerEditorValidator _performerEditorValidator;
        private readonly IMapCoversToLocal _coverMapper;

        public PerformerEditorController(IPerformerService performerService, PerformerEditorValidator performerEditorValidator, IMapCoversToLocal coverMapper)
        {
            _performerService = performerService;
            _performerEditorValidator = performerEditorValidator;
            _coverMapper = coverMapper;
        }

        /// <summary>
        /// Edits multiple performers
        /// </summary>
        /// <param name="resource"></param>
        /// <returns>PerformerEditorResource containing as-edited values</returns>
        [HttpPut]
        [Consumes("application/json")]
        [Produces("application/json")]
        [ProducesResponseType(typeof(List<PerformerResource>), StatusCodes.Status202Accepted)]
        public ActionResult<List<PerformerResource>> SaveAll([FromBody] PerformerEditorResource resource)
        {
            if (resource.PerformerIds == null || resource.PerformerIds.Count == 0)
            {
                throw new BadRequestException("performerIds must be provided");
            }

            var performersToUpdate = _performerService.GetPerformers(resource.PerformerIds);

            // Snapshot before the loop below mutates the models in place.
            var keptArtworkBefore = performersToUpdate.ToDictionary(p => p.Id, p => p.KeepsArtwork);

            // A bulk date has three states the wire can't express with a plain DateTime?:
            // absent leaves each performer's own date alone, empty clears it, and anything
            // else has to parse here rather than silently clearing every selected performer.
            DateTime? afterDate = null;

            if (resource.AfterDate.IsNotNullOrWhiteSpace())
            {
                if (!DateTime.TryParse(resource.AfterDate, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedAfterDate))
                {
                    throw new ValidationException(new[] { new ValidationFailure(nameof(resource.AfterDate), $"Invalid after date: {resource.AfterDate}") });
                }

                afterDate = parsedAfterDate;
            }

            foreach (var performer in performersToUpdate)
            {
                if (resource.Monitored.HasValue)
                {
                    performer.Monitored = resource.Monitored.Value;
                }

                if (resource.MoviesMonitored.HasValue)
                {
                    performer.MoviesMonitored = resource.MoviesMonitored.Value;
                }

                if (resource.JavMonitored.HasValue)
                {
                    performer.JavMonitored = resource.JavMonitored.Value;
                }

                if (resource.WhisparrMonitorNewItems.HasValue)
                {
                    performer.WhisparrMonitorNewItems = resource.WhisparrMonitorNewItems.Value;
                }

                // After the monitored flags, so hiding can unmonitor and monitoring can unhide
                performer.ApplyVisibility(resource.Visibility ?? performer.Visibility);

                if (resource.DownloadCovers.HasValue)
                {
                    performer.DownloadCovers = resource.DownloadCovers.Value;
                }

                if (resource.QualityProfileId.HasValue)
                {
                    performer.QualityProfileId = resource.QualityProfileId.Value;
                }

                if (resource.RootFolderPath.IsNotNullOrWhiteSpace())
                {
                    performer.RootFolderPath = resource.RootFolderPath;
                }

                if (resource.SearchOnAdd.HasValue)
                {
                    performer.SearchOnAdd = resource.SearchOnAdd.Value;
                }

                if (resource.AfterDate != null)
                {
                    performer.AfterDate = afterDate;
                }

                if (resource.Tags != null)
                {
                    var newTags = resource.Tags;
                    var applyTags = resource.ApplyTags;

                    switch (applyTags)
                    {
                        case ApplyTags.Add:
                            newTags.ForEach(t => performer.Tags.Add(t));
                            break;
                        case ApplyTags.Remove:
                            newTags.ForEach(t => performer.Tags.Remove(t));
                            break;
                        case ApplyTags.Replace:
                            performer.Tags = new HashSet<int>(newTags);
                            break;
                    }
                }

                var validationResult = _performerEditorValidator.Validate(performer);

                if (!validationResult.IsValid)
                {
                    throw new ValidationException(validationResult.Errors);
                }
            }

            // Purges only performers whose artwork setting actually changed; re-downloads happen
            // through the regular update path.
            var updatedPerformers = _performerService.Update(performersToUpdate);

            _coverMapper.ConvergePerformerCovers(keptArtworkBefore, updatedPerformers);

            return Accepted(updatedPerformers.ToResource());
        }

        [HttpDelete]
        public void DeletePerformers([FromBody] PerformerEditorResource resource)
        {
            if (resource.PerformerIds == null || resource.PerformerIds.Count == 0)
            {
                throw new BadRequestException("performerIds must be provided");
            }

            _performerService.DeletePerformers(resource.PerformerIds, resource.DeleteFiles, resource.AddImportExclusion);
        }
    }
}
