using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public class StagedImportCleanupHandler : IHandleAsync<CommandExecutedEvent>
    {
        private readonly IDiskProvider _diskProvider;
        private readonly Logger _logger;

        public StagedImportCleanupHandler(IDiskProvider diskProvider, Logger logger)
        {
            _diskProvider = diskProvider;
            _logger = logger;
        }

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Cleanup must not fail command completion")]
        public void HandleAsync(CommandExecutedEvent message)
        {
            if (message?.Command?.Body is not ManualImportCommand command)
            {
                return;
            }

            var stagingRoots = (command.Files ?? Enumerable.Empty<ManualImportFile>())
                .Select(f => StagedImportPaths.GetStagingRoot(f.Path))
                .Where(p => p.IsNotNullOrWhiteSpace())
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var stagingRoot in stagingRoots)
            {
                try
                {
                    if (_diskProvider.FolderExists(stagingRoot))
                    {
                        _diskProvider.DeleteFolder(stagingRoot, true);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to clean up staged import folder {0}", stagingRoot.ForLog());
                }
            }
        }
    }
}
