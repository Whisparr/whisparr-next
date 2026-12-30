using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Qualities;
using Whisparr.Api.V5.Movies;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.ManualImport
{
    public class AddAndImportRequestResource : RestResource
    {
        public string Path { get; set; }
        public string LookupTerm { get; set; }
        public int? MovieId { get; set; }
        public List<int> PossibleMovieIds { get; set; } = new();
        public string Oshash { get; set; }
        public string Phash { get; set; }
        public double? Duration { get; set; }
        public int? QualityProfileId { get; set; }
        public string RootFolderPath { get; set; }
        public string TargetRootFolder { get; set; }
        public string TargetDisk { get; set; }
        public bool Monitored { get; set; } = true;
        public List<int> Tags { get; set; }
        public string DownloadId { get; set; }
        public string FolderName { get; set; }
        public QualityModel Quality { get; set; }
        public List<Language> Languages { get; set; }
        public string ReleaseGroup { get; set; }
        public int IndexerFlags { get; set; }
        public ImportMode ImportMode { get; set; } = ImportMode.Auto;
    }

    public class AddAndImportResource : RestResource
    {
        public MovieResource Movie { get; set; }
        public int CommandId { get; set; }
        public string StagedPath { get; set; }
        public List<ImportRejectionResource> Rejections { get; set; } = new();
    }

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
                Monitored = resource.Monitored,
                Tags = resource.Tags,
                DownloadId = resource.DownloadId,
                FolderName = resource.FolderName,
                Quality = resource.Quality,
                Languages = resource.Languages,
                ReleaseGroup = resource.ReleaseGroup,
                IndexerFlags = resource.IndexerFlags,
                ImportMode = resource.ImportMode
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
