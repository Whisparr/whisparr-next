using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.MediaFiles.MovieImport.Specifications
{
    public class NotMultiPartSpecification : IImportDecisionEngineSpecification
    {
        private static readonly TimeSpan FolderLifetime = TimeSpan.FromMinutes(1);

        private readonly IDiskProvider _diskProvider;
        private readonly ICached<FolderParts> _folderCache;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public NotMultiPartSpecification(IDiskProvider diskProvider, ICacheManager cacheManager, IConfigService configService, Logger logger)
        {
            _diskProvider = diskProvider;
            _folderCache = cacheManager.GetCache<FolderParts>(GetType(), "folders");
            _configService = configService;
            _logger = logger;
        }

        public ImportSpecDecision IsSatisfiedBy(LocalMovie localMovie, DownloadClientItem downloadClientItem)
        {
            if (MovieMultiPartHelper.IsMultiPartPath(localMovie.Path))
            {
                var parts = GetFolderParts(localMovie.Path);
                var regexes = MovieMultiPartHelper.Regexes;

                for (var i = 0; i < regexes.Count; i++)
                {
                    if (parts.Counts[i].GetValueOrDefault(regexes[i].Replace(localMovie.Path, "")) > 1)
                    {
                        // Multi-file stacks are movies-only and opt-in. Scenes/JAV always reject
                        // so a shared scene folder never merges separate scenes into one item.
                        if (_configService.AllowMultiFileMovies &&
                            localMovie.Movie?.MovieMetadata?.Value?.ItemType == ItemType.Movie)
                        {
                            return ImportSpecDecision.Accept();
                        }

                        _logger.Debug("Rejected Multi-Part File: {0}", localMovie.Path);

                        return ImportSpecDecision.Reject(ImportRejectionReason.MultiPartMovie, "File is suspected multi-part file, Whisparr doesn't support this");
                    }
                }
            }

            return ImportSpecDecision.Accept();
        }

        // A flat folder holds the whole library and ".mp4" alone matches the regex, so list and strip each folder once per batch
        private FolderParts GetFolderParts(string path)
        {
            var folder = path.GetParentPath();
            var parts = _folderCache.Get(folder, () => ListFolder(folder), FolderLifetime);

            // A file newer than the cached listing means the folder changed: list it again
            if (!parts.Files.Contains(path))
            {
                parts = ListFolder(folder);
                _folderCache.Set(folder, parts, FolderLifetime);
            }

            return parts;
        }

        private FolderParts ListFolder(string folder)
        {
            var files = _diskProvider.GetFiles(folder, false).ToList();
            var regexes = MovieMultiPartHelper.Regexes;

            return new FolderParts
            {
                Files = files.ToHashSet(),
                Counts = regexes.Select(r => files.GroupBy(f => r.Replace(f, "")).ToDictionary(g => g.Key, g => g.Count())).ToArray()
            };
        }

        private class FolderParts
        {
            public HashSet<string> Files { get; init; }
            public Dictionary<string, int>[] Counts { get; init; }
        }
    }
}
