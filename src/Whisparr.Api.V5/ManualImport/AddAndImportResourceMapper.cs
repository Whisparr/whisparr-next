using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using Whisparr.Api.V5.Movies;

namespace Whisparr.Api.V5.ManualImport
{
    public static class AddAndImportResourceMapper
    {
        public static AddAndImportRequest ToModel(this AddAndImportRequestResource resource)
        {
            return new AddAndImportRequest
            {
                Path = resource.Path,
                LookupTerm = resource.LookupTerm,
                MovieId = resource.MovieId,
                PossibleMovieIds = resource.PossibleMovieIds ?? new List<int>(),
                Oshash = resource.Oshash,
                Phash = resource.Phash,
                Duration = resource.Duration,
                QualityProfileId = resource.QualityProfileId,
                RootFolderPath = resource.RootFolderPath,
                TargetRootFolder = resource.TargetRootFolder,
                TargetDisk = resource.TargetDisk,
                Monitored = resource.Monitored ?? true,
                Tags = resource.Tags,
                DownloadId = resource.DownloadId,
                FolderName = resource.FolderName,
                Quality = resource.Quality,
                Languages = resource.Languages,
                ReleaseGroup = resource.ReleaseGroup,
                IndexerFlags = resource.IndexerFlags ?? 0,
                ImportMode = resource.ImportMode ?? ImportMode.Auto
            };
        }

        public static AddAndImportResource ToResource(this AddAndImportResult model)
        {
            return new AddAndImportResource
            {
                Movie = model.Movie?.ToResource(0),
                CommandId = model.CommandId,
                StagedPath = model.StagedPath,
                Rejections = model.Rejections?.Select(r => r.ToResource()).ToList() ?? new List<ImportRejectionResource>()
            };
        }
    }
}
