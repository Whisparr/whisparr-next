using System;
using System.IO;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.Housekeeping.Housekeepers
{
    public class CleanupStaleStagedImports : IHousekeepingTask
    {
        private static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);

        private readonly IDiskProvider _diskProvider;
        private readonly IRootFolderService _rootFolderService;
        private readonly Logger _logger;

        public CleanupStaleStagedImports(IDiskProvider diskProvider, IRootFolderService rootFolderService, Logger logger)
        {
            _diskProvider = diskProvider;
            _rootFolderService = rootFolderService;
            _logger = logger;
        }

        public void Clean()
        {
            var cutoff = DateTime.UtcNow - StaleAfter;

            foreach (var root in _rootFolderService.All())
            {
                var stagingRoot = Path.Combine(root.Path, StagedImportPaths.StagingFolderName);

                if (!_diskProvider.FolderExists(stagingRoot))
                {
                    continue;
                }

                foreach (var batch in _diskProvider.GetDirectoryInfos(stagingRoot))
                {
                    if (!Guid.TryParseExact(batch.Name, "N", out _) || batch.LastWriteTimeUtc >= cutoff)
                    {
                        continue;
                    }

                    try
                    {
                        _diskProvider.DeleteFolder(batch.FullName, true);
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "Unable to clean up stale staged import folder {0}", batch.FullName);
                    }
                }
            }
        }
    }
}
