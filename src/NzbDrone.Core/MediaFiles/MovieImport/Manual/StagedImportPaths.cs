using System;
using System.IO;
using NzbDrone.Common.Extensions;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public static class StagedImportPaths
    {
        public const string StagingFolderName = ".whisparr-staging";

        // Only a <root>/.whisparr-staging/<guid>/... path is owned by the one-call import flow.
        public static string GetStagingRoot(string path)
        {
            if (path.IsNullOrWhiteSpace())
            {
                return null;
            }

            var batchFolder = Path.GetDirectoryName(path);

            if (batchFolder.IsNullOrWhiteSpace())
            {
                return null;
            }

            var stagingFolder = Path.GetDirectoryName(batchFolder);

            if (stagingFolder.IsNullOrWhiteSpace() ||
                !Path.GetFileName(stagingFolder).Equals(StagingFolderName, StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact(Path.GetFileName(batchFolder), "N", out _))
            {
                return null;
            }

            return batchFolder;
        }
    }
}
