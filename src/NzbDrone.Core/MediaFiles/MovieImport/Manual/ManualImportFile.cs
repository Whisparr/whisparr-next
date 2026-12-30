using System;
using System.Collections.Generic;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public class ManualImportFile : IEquatable<ManualImportFile>
    {
        public string Path { get; set; }
        public string FolderName { get; set; }
        public QualityModel Quality { get; set; } = new();
        public List<Language> Languages { get; set; } = new();
        public string ReleaseGroup { get; set; }
        public int IndexerFlags { get; set; }
        public string DownloadId { get; set; }
        public int MovieId { get; set; }
        public string TargetRootFolder { get; set; }
        public string TargetDisk { get; set; }
        public List<ImportRejection> Rejections { get; set; } = new();

        public ImportDecision ToDecision(LocalMovie localMovie)
        {
            return new ImportDecision(localMovie, (Rejections ?? new List<ImportRejection>()).ToArray());
        }

        public bool Equals(ManualImportFile other)
        {
            if (other == null)
            {
                return false;
            }

            return Path.PathEquals(other.Path) &&
                   string.Equals(TargetRootFolder, other.TargetRootFolder, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(TargetDisk, other.TargetDisk, StringComparison.OrdinalIgnoreCase);
        }

        public override bool Equals(object obj)
        {
            if (obj == null)
            {
                return false;
            }

            if (obj.GetType() != GetType())
            {
                return false;
            }

            return Equals((ManualImportFile)obj);
        }

        public override int GetHashCode()
        {
            var comparer = StringComparer.FromComparison(DiskProviderBase.PathStringComparison);

            return HashCode.Combine(
                Path != null ? comparer.GetHashCode(Path.TrimEnd('/', '\\')) : 0,
                TargetRootFolder != null ? comparer.GetHashCode(TargetRootFolder.TrimEnd('/', '\\')) : 0,
                TargetDisk != null ? comparer.GetHashCode(TargetDisk.TrimEnd('/', '\\')) : 0);
        }
    }
}
