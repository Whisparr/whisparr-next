using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public interface IAddAndImportSceneService
    {
        AddAndImportResult AddAndImport(AddAndImportRequest request);
    }

    public class AddAndImportRequest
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

    public class AddAndImportResult
    {
        public Movie Movie { get; set; }
        public int CommandId { get; set; }
        public string StagedPath { get; set; }
        public List<ImportRejection> Rejections { get; set; } = new();
    }

    public class AmbiguousSceneMatchException : Exception
    {
        public AmbiguousSceneMatchException()
        {
            CandidateMovieIds = new List<int>();
        }

        public AmbiguousSceneMatchException(string message)
            : base(message)
        {
            CandidateMovieIds = new List<int>();
        }

        public AmbiguousSceneMatchException(string message, Exception innerException)
            : base(message, innerException)
        {
            CandidateMovieIds = new List<int>();
        }

        public AmbiguousSceneMatchException(string message, IEnumerable<int> candidateMovieIds)
            : base(message)
        {
            CandidateMovieIds = candidateMovieIds.Distinct().OrderBy(id => id).ToList();
        }

        public List<int> CandidateMovieIds { get; }
    }
}
