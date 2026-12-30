using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Crypto;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Qualities;
using Whisparr.Api.V5.CustomFormats;
using Whisparr.Api.V5.Movies;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.ManualImport
{
    public class ManualImportResource : RestResource
    {
        public string Path { get; set; }
        public string RelativePath { get; set; }
        public string FolderName { get; set; }
        public string Name { get; set; }
        public long Size { get; set; }
        public MovieResource Movie { get; set; }
        public int? MovieFileId { get; set; }
        public string ReleaseGroup { get; set; }
        public QualityModel Quality { get; set; }
        public List<Language> Languages { get; set; }
        public int QualityWeight { get; set; }
        public string DownloadId { get; set; }
        public List<CustomFormatResource> CustomFormats { get; set; }
        public int CustomFormatScore { get; set; }
        public int IndexerFlags { get; set; }
        public IEnumerable<ImportRejectionResource> Rejections { get; set; }
        public List<FingerprintCandidate> FingerprintCandidates { get; set; }
        public List<int> PossibleMovieIds { get; set; }
        public int? FingerprintConflictMovieId { get; set; }
        public string TargetRootFolder { get; set; }
        public string TargetDisk { get; set; }
    }

    public static class ManualImportResourceMapper
    {
        public static ManualImportResource ToResource(this ManualImportItem model)
        {
            if (model == null)
            {
                return null;
            }

            var customFormats = model.CustomFormats;
            var customFormatScore = model.Movie?.QualityProfile?.CalculateCustomFormatScore(customFormats) ?? 0;

            return new ManualImportResource
            {
                Id = HashConverter.GetHashInt31(model.Path),
                Path = model.Path,
                RelativePath = model.RelativePath,
                FolderName = model.FolderName,
                Name = model.Name,
                Size = model.Size,
                Movie = model.Movie.ToResource(0),
                MovieFileId = model.MovieFileId,
                ReleaseGroup = model.ReleaseGroup,
                Quality = model.Quality,
                Languages = model.Languages,
                CustomFormats = customFormats.ToResource(false),
                CustomFormatScore = customFormatScore,

                // QualityWeight
                DownloadId = model.DownloadId,
                IndexerFlags = model.IndexerFlags,
                Rejections = model.Rejections.Select(r => r.ToResource()),
                FingerprintCandidates = model.FingerprintCandidates,
                PossibleMovieIds = model.PossibleMovies?.Select(m => m.Id).ToList() ?? new List<int>(),
                FingerprintConflictMovieId = model.FingerprintConflictMovieId,
                TargetRootFolder = model.TargetRootFolder,
                TargetDisk = model.TargetDisk
            };
        }

        public static List<ManualImportResource> ToResource(this IEnumerable<ManualImportItem> models)
        {
            return models.Select(ToResource).ToList();
        }
    }

    public class ImportRejectionResource
    {
        public string Reason { get; set; }
        public ImportRejectionReason ReasonType { get; set; }
        public RejectionType Type { get; set; }
        public double? ExpectedRuntime { get; set; }
        public double? FoundRuntime { get; set; }
    }

    public static class ImportRejectionResourceMapper
    {
        public static ImportRejectionResource ToResource(this ImportRejection rejection)
        {
            if (rejection == null)
            {
                return null;
            }

            return new ImportRejectionResource
            {
                Reason = rejection.Message,
                ReasonType = rejection.Reason,
                Type = rejection.Type,
                ExpectedRuntime = rejection.ExpectedRuntime,
                FoundRuntime = rejection.FoundRuntime
            };
        }
    }

    public class ManualImportOutcomeResource
    {
        public string Path { get; set; }
        public string Status { get; set; }
        public ImportRejectionReason? ReasonType { get; set; }
        public RejectionType? Type { get; set; }
        public string Reason { get; set; }
        public double? ExpectedRuntime { get; set; }
        public double? FoundRuntime { get; set; }
        public int? MovieFileId { get; set; }
    }

    public class ManualImportOutcomesResource
    {
        public int CommandId { get; set; }
        public string Status { get; set; }
        public int Total { get; set; }
        public int Processed { get; set; }
        public int Imported { get; set; }
        public int Rejected { get; set; }
        public int Skipped { get; set; }
        public int Failed { get; set; }
        public List<ManualImportOutcomeResource> Files { get; set; } = new List<ManualImportOutcomeResource>();
    }

    public static class ManualImportOutcomeResourceMapper
    {
        public static ManualImportOutcomeResource ToResource(this ManualImportOutcome model)
        {
            return new ManualImportOutcomeResource
            {
                Path = model.Path,
                Status = model.Status.ToString().ToLowerInvariant(),
                ReasonType = model.ReasonType,
                Type = model.RejectionType,
                Reason = model.Reason,
                ExpectedRuntime = model.ExpectedRuntime,
                FoundRuntime = model.FoundRuntime,
                MovieFileId = model.MovieFileId
            };
        }

        public static List<ManualImportOutcomeResource> ToResource(this IEnumerable<ManualImportOutcome> models)
        {
            return models.Select(ToResource).ToList();
        }
    }

    public class ManualImportScanResource
    {
        public List<ManualImportResource> Items { get; set; } = new List<ManualImportResource>();
        public string NextCursor { get; set; }
        public bool HasMore { get; set; }
        public bool Truncated { get; set; }
        public long ReturnedBytes { get; set; }
    }

    public class ManualImportTargetRootResource
    {
        public string Path { get; set; }
        public string Disk { get; set; }
        public string Label { get; set; }
        public long? FreeSpace { get; set; }
    }

    public class ManualImportTargetDiskResource
    {
        public string Mount { get; set; }
        public string Label { get; set; }
        public long? FreeSpace { get; set; }
    }

    public class ManualImportTargetsResource
    {
        public List<ManualImportTargetRootResource> RootFolders { get; set; } = new List<ManualImportTargetRootResource>();
        public List<ManualImportTargetDiskResource> Disks { get; set; } = new List<ManualImportTargetDiskResource>();
    }

    public static class ManualImportTargetsResourceMapper
    {
        public static ManualImportTargetsResource ToResource(this ManualImportTargets model)
        {
            return new ManualImportTargetsResource
            {
                RootFolders = model.RootFolders.Select(r => new ManualImportTargetRootResource
                {
                    Path = r.Path,
                    Disk = r.Disk,
                    Label = r.Label,
                    FreeSpace = r.FreeSpace
                }).ToList(),
                Disks = model.Disks.Select(d => new ManualImportTargetDiskResource
                {
                    Mount = d.Mount,
                    Label = d.Label,
                    FreeSpace = d.FreeSpace
                }).ToList()
            };
        }
    }
}
