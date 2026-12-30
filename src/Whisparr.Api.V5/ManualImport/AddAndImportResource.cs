using System.Collections.Generic;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.MovieImport;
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
        public bool? Monitored { get; set; } = true;
        public List<int> Tags { get; set; }
        public string DownloadId { get; set; }
        public string FolderName { get; set; }
        public QualityModel Quality { get; set; }
        public List<Language> Languages { get; set; }
        public string ReleaseGroup { get; set; }
        public int? IndexerFlags { get; set; }
        public ImportMode? ImportMode { get; set; }
    }

    public class AddAndImportResource : RestResource
    {
        public MovieResource Movie { get; set; }
        public int CommandId { get; set; }
        public string StagedPath { get; set; }
        public List<ImportRejectionResource> Rejections { get; set; } = new();
    }
}
