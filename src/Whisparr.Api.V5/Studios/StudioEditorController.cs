using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies.Studios;
using Whisparr.Http;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.Studios
{
    [V5ApiController("studio/editor")]
    public class StudioEditorController : Controller
    {
        private readonly IStudioService _studioService;
        private readonly StudioEditorValidator _studioEditorValidator;
        private readonly IMapCoversToLocal _coverMapper;

        public StudioEditorController(IStudioService studioService, IManageCommandQueue commandQueueManager, IUpgradableSpecification upgradableSpecification, StudioEditorValidator studioEditorValidator, IMapCoversToLocal coverMapper)
        {
            _studioService = studioService;
            _coverMapper = coverMapper;
            _studioEditorValidator = studioEditorValidator;
        }

        /// <summary>
        /// Edits multiple studios
        /// </summary>
        /// <param name="resource"></param>
        /// <returns>StudioEditorResource containing as-edited values</returns>
        [HttpPut]
        [Consumes("application/json")]
        [Produces("application/json")]
        [ProducesResponseType(typeof(List<StudioResource>), StatusCodes.Status202Accepted)]
        public ActionResult<List<StudioResource>> SaveAll([FromBody] StudioEditorResource resource)
        {
            if (resource.StudioIds == null || resource.StudioIds.Count == 0)
            {
                throw new BadRequestException("studioIds must be provided");
            }

            var studiosToUpdate = _studioService.GetStudios(resource.StudioIds);

            // Snapshot before the loop below mutates the models in place.
            var coveredBefore = studiosToUpdate.ToDictionary(s => s.Id, IsCovered);

            // A bulk date has three states the wire can't express with a plain DateTime?:
            // absent leaves each studio's own date alone, empty clears it, and anything
            // else has to parse here rather than silently clearing every selected studio.
            DateTime? afterDate = null;

            if (resource.AfterDate.IsNotNullOrWhiteSpace())
            {
                if (!DateTime.TryParse(resource.AfterDate, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedAfterDate))
                {
                    throw new ValidationException(new[] { new ValidationFailure(nameof(resource.AfterDate), $"Invalid after date: {resource.AfterDate}") });
                }

                afterDate = parsedAfterDate;
            }

            foreach (var studio in studiosToUpdate)
            {
                if (resource.Monitored.HasValue)
                {
                    studio.Monitored = resource.Monitored.Value;
                }

                if (resource.MoviesMonitored.HasValue)
                {
                    studio.MoviesMonitored = resource.MoviesMonitored.Value;
                }

                if (resource.JavMonitored.HasValue)
                {
                    studio.JavMonitored = resource.JavMonitored.Value;
                }

                // After the monitored flags, so hiding can unmonitor and monitoring can unhide
                studio.ApplyVisibility(resource.Visibility ?? studio.Visibility);

                if (resource.DownloadCovers.HasValue)
                {
                    studio.DownloadCovers = resource.DownloadCovers.Value;
                }

                if (resource.WhisparrMonitorNewItems.HasValue)
                {
                    studio.WhisparrMonitorNewItems = resource.WhisparrMonitorNewItems.Value;
                }

                if (resource.QualityProfileId.HasValue)
                {
                    studio.QualityProfileId = resource.QualityProfileId.Value;
                }

                if (resource.RootFolderPath.IsNotNullOrWhiteSpace())
                {
                    studio.RootFolderPath = resource.RootFolderPath;
                }

                if (resource.SearchOnAdd.HasValue)
                {
                    studio.SearchOnAdd = resource.SearchOnAdd.Value;
                }

                if (resource.AfterDate != null)
                {
                    studio.AfterDate = afterDate;
                }

                if (resource.Tags != null)
                {
                    var newTags = resource.Tags;
                    var applyTags = resource.ApplyTags;

                    switch (applyTags)
                    {
                        case ApplyTags.Add:
                            newTags.ForEach(t => studio.Tags.Add(t));
                            break;
                        case ApplyTags.Remove:
                            newTags.ForEach(t => studio.Tags.Remove(t));
                            break;
                        case ApplyTags.Replace:
                            studio.Tags = new HashSet<int>(newTags);
                            break;
                    }
                }

                var validationResult = _studioEditorValidator.Validate(studio);

                if (!validationResult.IsValid)
                {
                    throw new ValidationException(validationResult.Errors);
                }
            }

            // Converge covers only for studios whose artwork setting actually changed: deleting is
            // idempotent per studio, and re-downloads happen through the regular update path.
            var updatedStudios = _studioService.Update(studiosToUpdate);

            foreach (var studio in updatedStudios.Where(s => coveredBefore.TryGetValue(s.Id, out var wasCovered) && wasCovered && !IsCovered(s)))
            {
                _coverMapper.DeleteStudioCovers(studio.Id);
            }

            return Accepted(updatedStudios.ToResource());
        }

        private static bool IsCovered(Studio studio)
        {
            return studio.DownloadCovers && studio.Visibility != StudioVisibility.Hidden;
        }
    }
}
