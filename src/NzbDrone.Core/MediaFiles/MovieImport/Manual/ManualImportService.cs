using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Localization;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MovieImport.Aggregation;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.ProgressMessaging;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public interface IManualImportService
    {
        List<ManualImportItem> GetMediaFiles(int movieId);
        List<ManualImportItem> GetMediaFiles(string path, string downloadId, int? movieId, bool filterExistingFiles);
        ManualImportScanResult ScanMediaFiles(string path, string downloadId, int? movieId, bool filterExistingFiles, int pageSize, int maxSizeMb, string cursor);
        ManualImportTargets GetTargets();
        ManualImportItem ReprocessItem(string path, string downloadId, int movieId, string releaseGroup, QualityModel quality, List<Language> languages, int indexerFlags, int? fingerprintConflictMovieId = null, string targetRootFolder = null, string targetDisk = null);
    }

    public class ManualImportService : IExecute<ManualImportCommand>, IManualImportService
    {
        private readonly IDiskProvider _diskProvider;
        private readonly IParsingService _parsingService;
        private readonly IDiskScanService _diskScanService;
        private readonly IMakeImportDecision _importDecisionMaker;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IMovieService _movieService;
        private readonly IImportApprovedMovie _importApprovedMovie;
        private readonly IAggregationService _aggregationService;
        private readonly ITrackedDownloadService _trackedDownloadService;
        private readonly IDownloadedMovieImportService _downloadedMovieImportService;
        private readonly IMediaFileService _mediaFileService;
        private readonly ICustomFormatCalculationService _formatCalculator;
        private readonly ILocalMovieCustomFormatCalculationService _localMovieFormatCalculator;
        private readonly IEventAggregator _eventAggregator;
        private readonly IConfigService _configService;
        private readonly IStudioService _studioService;
        private readonly IVideoHashService _videoHashService;
        private readonly IFingerprintLookupClient _fingerprintLookupClient;
        private readonly IFileMatchEvaluator _fileMatchEvaluator;
        private readonly ILocalizationService _localizationService;
        private readonly ISceneFolderLayout _sceneFolderLayout;
        private readonly ISharedFolderScanner _sharedFolderScanner;
        private readonly IManualImportOutcomeRepository _outcomeRepository;
        private readonly IReportCommandProgress _progressReporter;
        private readonly IRootFolderService _rootFolderService;
        private readonly Logger _logger;

        public ManualImportService(IDiskProvider diskProvider,
                                   IParsingService parsingService,
                                   IDiskScanService diskScanService,
                                   IMakeImportDecision importDecisionMaker,
                                   IMediaFileRepository mediaFileRepository,
                                   IMovieService movieService,
                                   IAggregationService aggregationService,
                                   IImportApprovedMovie importApprovedMovie,
                                   ITrackedDownloadService trackedDownloadService,
                                   IDownloadedMovieImportService downloadedMovieImportService,
                                   IMediaFileService mediaFileService,
                                   ICustomFormatCalculationService formatCalculator,
                                   ILocalMovieCustomFormatCalculationService localMovieFormatCalculator,
                                   IEventAggregator eventAggregator,
                                   IConfigService configService,
                                   IStudioService studioService,
                                   IVideoHashService videoHashService,
                                   IFingerprintLookupClient fingerprintLookupClient,
                                   IFileMatchEvaluator fileMatchEvaluator,
                                   ILocalizationService localizationService,
                                   ISceneFolderLayout sceneFolderLayout,
                                   ISharedFolderScanner sharedFolderScanner,
                                   IManualImportOutcomeRepository outcomeRepository,
                                   IReportCommandProgress progressReporter,
                                   IRootFolderService rootFolderService,
                                   Logger logger)
        {
            _localizationService = localizationService;
            _videoHashService = videoHashService;
            _fingerprintLookupClient = fingerprintLookupClient;
            _fileMatchEvaluator = fileMatchEvaluator;
            _diskProvider = diskProvider;
            _parsingService = parsingService;
            _diskScanService = diskScanService;
            _importDecisionMaker = importDecisionMaker;
            _mediaFileRepository = mediaFileRepository;
            _movieService = movieService;
            _aggregationService = aggregationService;
            _importApprovedMovie = importApprovedMovie;
            _trackedDownloadService = trackedDownloadService;
            _downloadedMovieImportService = downloadedMovieImportService;
            _mediaFileService = mediaFileService;
            _formatCalculator = formatCalculator;
            _localMovieFormatCalculator = localMovieFormatCalculator;
            _eventAggregator = eventAggregator;
            _configService = configService;
            _studioService = studioService;
            _sceneFolderLayout = sceneFolderLayout;
            _sharedFolderScanner = sharedFolderScanner;
            _outcomeRepository = outcomeRepository;
            _progressReporter = progressReporter;
            _rootFolderService = rootFolderService;
            _logger = logger;
        }

        public List<ManualImportItem> GetMediaFiles(int movieId)
        {
            var movie = _movieService.GetMovie(movieId);
            var directoryInfo = new DirectoryInfo(movie.Path);
            var movieFiles = _mediaFileService.GetFilesByMovie(movieId);

            var items = movieFiles.Select(movieFile => MapItem(movieFile, movie, directoryInfo.Name)).ToList();

            if (!_diskProvider.FolderExists(movie.Path))
            {
                return items;
            }

            if (_sceneFolderLayout.IsShared(movie))
            {
                // Only this scene's own files: siblings, unknown files and nested folders stay out of the list
                var folderFiles = _diskScanService.FilterPaths(movie.Path, _diskScanService.GetVideoFiles(movie.Path, false)).ToList();
                var unowned = MediaFileService.FilterExistingFiles(folderFiles, movieFiles, movie);

                items.AddRange(_sharedFolderScanner.IdentifyOwned(movie, unowned)
                                                   .Where(d => d.LocalMovie.Movie?.Id == movie.Id)
                                                   .Select(d => MapItem(d, movie.Path, null, directoryInfo.Name)));

                return items;
            }

            var mediaFiles = _diskScanService.FilterPaths(movie.Path, _diskScanService.GetVideoFiles(movie.Path)).ToList();
            var unmappedFiles = MediaFileService.FilterExistingFiles(mediaFiles, movieFiles, movie);

            items.AddRange(unmappedFiles.Select(file =>
                new ManualImportItem
                {
                    Path = Path.Combine(movie.Path, file),
                    FolderName = directoryInfo.Name,
                    RelativePath = movie.Path.GetRelativePath(file),
                    Name = Path.GetFileNameWithoutExtension(file),
                    Movie = movie,
                    ReleaseGroup = null,
                    Quality = new QualityModel(Quality.Unknown),
                    Languages = new List<Language> { Language.Unknown },
                    Size = _diskProvider.GetFileSize(file),
                    Rejections = Enumerable.Empty<ImportRejection>()
                }));

            return items;
        }

        public List<ManualImportItem> GetMediaFiles(string path, string downloadId, int? movieId, bool filterExistingFiles)
        {
            var items = FindMediaFiles(path, downloadId, movieId, filterExistingFiles);

            AttachUpstreamCandidates(items);

            return items;
        }

        public ManualImportScanResult ScanMediaFiles(string path, string downloadId, int? movieId, bool filterExistingFiles, int pageSize, int maxSizeMb, string cursor)
        {
            if (downloadId.IsNotNullOrWhiteSpace() && !TryResolveTrackedPath(downloadId, ref path))
            {
                return new ManualImportScanResult();
            }

            var decodedCursor = ManualImportScanCursor.Decode(cursor, path);
            var result = new ManualImportScanResult();

            if (!_diskProvider.FolderExists(path))
            {
                return ScanSingleFile(path, downloadId, decodedCursor, result);
            }

            var limit = pageSize > 0 ? Math.Clamp(pageSize, 1, 500) : Math.Clamp(_configService.ManualImportScanPageSize, 1, 500);
            var sizeLimitMb = maxSizeMb > 0 ? maxSizeMb : _configService.ManualImportScanMaxSizeMb;
            var maxBytes = sizeLimitMb > 0 ? (long)sizeLimitMb * 1024 * 1024 : 0;

            var candidates = CollectCandidateFiles(path)
                .Where(file => decodedCursor == null || string.Compare(file, decodedCursor.LastPath, StringComparison.Ordinal) > 0)
                .OrderBy(file => file, StringComparer.Ordinal)
                .ToList();

            var (selected, totalBytes) = SelectBoundedFiles(candidates, limit, maxBytes);

            if (selected.Count == 0)
            {
                return result;
            }

            var lastSelected = selected[^1];
            var hasMore = candidates.Any(file => string.Compare(file, lastSelected, StringComparison.Ordinal) > 0);
            result.HasMore = hasMore;
            result.Truncated = hasMore;
            result.ReturnedBytes = totalBytes;
            result.NextCursor = hasMore ? ManualImportScanCursor.Encode(path, lastSelected) : null;

            foreach (var folderGroup in selected.GroupBy(Path.GetDirectoryName))
            {
                result.Items.AddRange(ProcessSlicedFolder(path, folderGroup.Key, folderGroup.ToList(), downloadId, movieId, filterExistingFiles));
            }

            result.Items = result.Items.OrderBy(i => i.Path, StringComparer.Ordinal).ToList();

            AttachUpstreamCandidates(result.Items);

            return result;
        }

        private bool TryResolveTrackedPath(string downloadId, ref string path)
        {
            var trackedDownload = _trackedDownloadService.Find(downloadId);

            if (trackedDownload?.ImportItem == null)
            {
                return false;
            }

            path = trackedDownload.ImportItem.OutputPath.FullPath;
            return true;
        }

        private ManualImportScanResult ScanSingleFile(string path, string downloadId, ManualImportScanCursor cursor, ManualImportScanResult result)
        {
            if (!_diskProvider.FileExists(path, DiskProviderBase.PathStringComparison) ||
                (cursor != null && string.Compare(cursor.LastPath, path, StringComparison.Ordinal) >= 0))
            {
                return result;
            }

            var rootFolder = Path.GetDirectoryName(path);
            result.Items.Add(ProcessFile(rootFolder, rootFolder, path, downloadId));
            AttachUpstreamCandidates(result.Items);

            return result;
        }

        private (List<string> Selected, long TotalBytes) SelectBoundedFiles(List<string> candidates, int limit, long maxBytes)
        {
            var selected = new List<string>();
            long totalBytes = 0;

            foreach (var candidate in candidates)
            {
                long size;

                try
                {
                    size = _diskProvider.GetFileSize(candidate);
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to read file size for {0}, skipping", candidate);
                    continue;
                }

                if (selected.Count > 0 && (selected.Count >= limit || (maxBytes > 0 && totalBytes + size > maxBytes)))
                {
                    break;
                }

                selected.Add(candidate);
                totalBytes += size;
            }

            return (selected, totalBytes);
        }

        public ManualImportTargets GetTargets()
        {
            var targets = new ManualImportTargets();

            foreach (var root in _rootFolderService.All())
            {
                long? freeSpace;

                try
                {
                    freeSpace = _diskProvider.GetAvailableSpace(root.Path);
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to read free space for target root {0}", root.Path);
                    freeSpace = null;
                }

                IMount mount = null;
                string label = null;
                var disk = _diskProvider.GetPathRoot(root.Path);

                try
                {
                    mount = _diskProvider.GetMount(root.Path);
                    label = _diskProvider.GetVolumeLabel(root.Path) ?? mount?.VolumeLabel;
                    disk = mount?.RootDirectory ?? disk;
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to resolve mount for target root {0}", root.Path);
                }

                targets.RootFolders.Add(new ManualImportTargetRoot
                {
                    Path = root.Path,
                    Disk = disk,
                    Label = label,
                    FreeSpace = freeSpace
                });

                if (disk.IsNotNullOrWhiteSpace() &&
                    targets.Disks.All(d => !string.Equals(d.Mount, disk, DiskProviderBase.PathStringComparison)))
                {
                    targets.Disks.Add(new ManualImportTargetDisk
                    {
                        Mount = disk,
                        Label = label,
                        FreeSpace = freeSpace
                    });
                }
            }

            return targets;
        }

        private List<string> CollectCandidateFiles(string rootFolder)
        {
            var files = new List<string>();
            var folders = new Stack<string>();
            folders.Push(rootFolder);

            while (folders.Count > 0)
            {
                var folder = folders.Pop();
                files.AddRange(_diskScanService.FilterPaths(rootFolder, _diskScanService.GetVideoFiles(folder, false)));

                var subfolders = _diskScanService.FilterPaths(rootFolder, _diskProvider.GetDirectories(folder));

                foreach (var subfolder in subfolders.OrderByDescending(f => f, StringComparer.Ordinal))
                {
                    folders.Push(subfolder);
                }
            }

            return files;
        }

        private List<ManualImportItem> ProcessSlicedFolder(string rootFolder, string baseFolder, List<string> files, string downloadId, int? movieId, bool filterExistingFiles)
        {
            var (movie, possibleMovies, downloadClientItem) = ResolveFolderContext(rootFolder, baseFolder, downloadId, movieId);
            var folderName = GetFolderName(baseFolder);

            if (movie == null)
            {
                return files.Select(file => ProcessFile(rootFolder, baseFolder, file, downloadId, folderPossibleMovies: possibleMovies))
                            .Where(i => i != null)
                            .ToList();
            }

            var folderInfo = Parser.Parser.ParseMovieTitle(folderName);
            var decisions = _importDecisionMaker.GetImportDecisions(files, movie, downloadClientItem, folderInfo, SceneSource(movie, baseFolder), filterExistingFiles);

            return decisions.Select(decision => MapItem(decision, rootFolder, downloadId, folderName)).ToList();
        }

        private static string GetFolderName(string folder)
        {
            return Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? string.Empty;
        }

        // One upstream lookup for every file of the request the parser could not match.
        // A failed lookup leaves the items as they are; the user can still pick a scene by hand.
        private void AttachUpstreamCandidates(List<ManualImportItem> items)
        {
            var unknown = items.Where(i => i.Movie == null &&
                                           i.Path.IsNotNullOrWhiteSpace() &&
                                           i.Rejections.Any(r => r.Reason == ImportRejectionReason.UnknownMovie))
                               .ToList();

            if (unknown.Count == 0)
            {
                return;
            }

            try
            {
                var files = new List<FileFingerprint>();

                foreach (var item in unknown)
                {
                    var (osHash, _) = _videoHashService.ComputeOsHashStamp(_diskProvider, item.Path, _logger);

                    if (osHash.IsNotNullOrWhiteSpace() && files.All(f => f.Key != item.Path))
                    {
                        files.Add(new FileFingerprint { Key = item.Path, OsHash = osHash });
                    }
                }

                if (files.Count == 0)
                {
                    return;
                }

                var lookups = _fingerprintLookupClient.Lookup(files, false);

                if (lookups == null)
                {
                    return;
                }

                foreach (var item in unknown)
                {
                    if (lookups.TryGetValue(item.Path, out var lookup) && lookup?.Candidates is { Count: > 0 })
                    {
                        item.FingerprintCandidates = _fileMatchEvaluator.BuildCandidates(lookup) ?? new List<FingerprintCandidate>();
                    }
                }
            }
            catch (Exception ex)
            {
                // A lookup problem never fails the listing
                _logger.Debug(ex, "Fingerprint lookup failed for {0} unmatched files", unknown.Count);
            }
        }

        private List<ManualImportItem> FindMediaFiles(string path, string downloadId, int? movieId, bool filterExistingFiles)
        {
            if (downloadId.IsNotNullOrWhiteSpace())
            {
                var trackedDownload = _trackedDownloadService.Find(downloadId);

                if (trackedDownload == null)
                {
                    return new List<ManualImportItem>();
                }

                // The import item is only set once the download has completed
                if (trackedDownload.ImportItem == null)
                {
                    _logger.Debug("Download {0} has not completed yet, nothing to import", downloadId.ForLog());
                    return new List<ManualImportItem>();
                }

                path = trackedDownload.ImportItem.OutputPath.FullPath;
            }

            if (!_diskProvider.FolderExists(path))
            {
                if (!_diskProvider.FileExists(path))
                {
                    return new List<ManualImportItem>();
                }

                var rootFolder = Path.GetDirectoryName(path);
                return new List<ManualImportItem> { ProcessFile(rootFolder, rootFolder, path, downloadId) };
            }

            return ProcessFolder(path, path, downloadId, movieId, filterExistingFiles);
        }

        public ManualImportItem ReprocessItem(string path, string downloadId, int movieId, string releaseGroup, QualityModel quality, List<Language> languages, int indexerFlags, int? fingerprintConflictMovieId = null, string targetRootFolder = null, string targetDisk = null)
        {
            var (targetRoot, targetError) = ResolveTargetRootFolder(new ManualImportFile
            {
                TargetRootFolder = targetRootFolder,
                TargetDisk = targetDisk
            });

            var rootFolder = Path.GetDirectoryName(path);
            var movie = _movieService.GetMovie(movieId);

            var languageParse = LanguageParser.ParseLanguages(path);

            if (languageParse.Count <= 1 && languageParse.First() == Language.Unknown && movie != null)
            {
                languageParse = new List<Language> { movie.MovieMetadata.Value.OriginalLanguage };
                _logger.Debug("Language couldn't be parsed from release, fallback to movie original language: {0}", movie.MovieMetadata.Value.OriginalLanguage.Name);
            }

            var downloadClientItem = GetTrackedDownload(downloadId)?.DownloadItem;

            // Null asks for the group to be parsed from the path; an empty string is a group the user cleared.
            var finalReleaseGroup = releaseGroup ?? ReleaseGroupParser.ParseReleaseGroup(path);
            var finalQuality = (quality?.Quality ?? Quality.Unknown) == Quality.Unknown ? QualityParser.ParseQuality(path) : quality;
            var finalLanguages =
                languages?.Count <= 1 && (languages?.SingleOrDefault() ?? Language.Unknown) == Language.Unknown
                    ? languageParse
                    : languages;

            var localMovie = new LocalMovie();
            localMovie.Movie = movie;
            localMovie.FileMovieInfo = Parser.Parser.ParseMoviePath(path);
            localMovie.DownloadClientMovieInfo = downloadClientItem == null ? null : Parser.Parser.ParseMovieTitle(downloadClientItem.Title);
            localMovie.DownloadItem = downloadClientItem;
            localMovie.Path = path;
            localMovie.TargetRootFolderPath = targetRoot;
            localMovie.SceneSource = SceneSource(movie, rootFolder);
            localMovie.ExistingFile = movie.Path.IsParentPath(path);
            localMovie.Size = _diskProvider.GetFileSize(path);
            localMovie.ReleaseGroup = finalReleaseGroup;
            localMovie.Languages = finalLanguages;
            localMovie.Quality = finalQuality;
            localMovie.IndexerFlags = (IndexerFlags)indexerFlags;

            _localMovieFormatCalculator.UpdateMovieCustomFormats(localMovie);

            // Augment movie file so imported files have all additional information an automatic import would
            localMovie = _aggregationService.Augment(localMovie, downloadClientItem);

            // Reapply the user-chosen values.
            localMovie.Movie = movie;
            localMovie.ReleaseGroup = finalReleaseGroup;
            localMovie.Quality = finalQuality;
            localMovie.Languages = finalLanguages;
            localMovie.IndexerFlags = (IndexerFlags)indexerFlags;

            var decision = _importDecisionMaker.GetDecision(localMovie, downloadClientItem);

            // The edit doesn't clear a conflict the hash raised for this same scene; picking another scene does
            if (fingerprintConflictMovieId.HasValue && movie != null && fingerprintConflictMovieId.Value == movie.Id)
            {
                decision = KeepFingerprintConflict(decision, localMovie);
            }

            var item = MapItem(decision, rootFolder, downloadId, null);

            if (targetError.IsNotNullOrWhiteSpace())
            {
                item.Rejections = item.Rejections.Append(new ImportRejection(ImportRejectionReason.InvalidFilePath, targetError));
            }

            return item;
        }

        // Re-checks the file against the local index; the rejection comes back only while the hash still contradicts the scene.
        private ImportDecision KeepFingerprintConflict(ImportDecision decision, LocalMovie localMovie)
        {
            try
            {
                var (osHash, _) = _videoHashService.ComputeOsHashStamp(_diskProvider, localMovie.Path, _logger);

                if (osHash.IsNullOrWhiteSpace())
                {
                    return decision;
                }

                var lookups = _fingerprintLookupClient.Lookup(new List<FileFingerprint> { new() { Key = localMovie.Path, OsHash = osHash } }, true);

                if (lookups == null || !lookups.TryGetValue(localMovie.Path, out var lookup))
                {
                    return decision;
                }

                var seconds = localMovie.MediaInfo?.RunTime.TotalSeconds;
                var outcome = _fileMatchEvaluator.Evaluate(localMovie.Movie, lookup, seconds > 0 ? seconds : null);

                if (outcome is not { Conflict: true })
                {
                    return decision;
                }

                localMovie.MatchTier = MatchTier.Conflict;
                localMovie.FingerprintCandidates = outcome.Candidates ?? new List<FingerprintCandidate>();

                var rejection = FingerprintConflictRejection.Create(_localizationService, localMovie.Movie, localMovie.FingerprintCandidates);

                return new ImportDecision(localMovie, decision.Rejections.Append(rejection).ToArray());
            }
            catch (Exception ex)
            {
                // A lookup problem never fails the edit
                _logger.Debug(ex, "Fingerprint re-check failed for {0}", localMovie.Path);

                return decision;
            }
        }

        private (Movie Movie, List<Movie> PossibleMovies, DownloadClientItem DownloadClientItem) ResolveFolderContext(
            string rootFolder, string baseFolder, string downloadId, int? movieId)
        {
            DownloadClientItem downloadClientItem = null;
            Movie movie;
            List<Movie> possibleMovies = null;
            var folderName = GetFolderName(baseFolder);

            if (movieId.HasValue)
            {
                movie = _movieService.GetMovie(movieId.Value);
            }
            else
            {
                (movie, possibleMovies) = ResolveMovieFromFolderName(rootFolder, baseFolder, folderName);
            }

            if (downloadId.IsNotNullOrWhiteSpace())
            {
                var trackedDownload = _trackedDownloadService.Find(downloadId);
                downloadClientItem = trackedDownload.DownloadItem;

                if (movie == null)
                {
                    movie = trackedDownload.RemoteMovie?.Movie;
                }
            }

            return (movie, possibleMovies, downloadClientItem);
        }

        private (Movie Movie, List<Movie> PossibleMovies) ResolveMovieFromFolderName(string rootFolder, string baseFolder, string folderName)
        {
            try
            {
                var hasSubfolders = _diskScanService.FilterPaths(rootFolder, _diskProvider.GetDirectories(baseFolder)).Any();

                // Check if the subfolder is a better match
                // Allow {Studio}/{Movie Title} structure
                if (!hasSubfolders)
                {
                    var movie = _parsingService.GetMovie(folderName);

                    if (movie != null &&
                        string.Equals(movie.Title.CleanStudioTitle(), folderName.CleanStudioTitle(), StringComparison.Ordinal) &&
                        _studioService.FindAllByTitle(movie.Title).Any())
                    {
                        // The folder was a studio, not a movie
                        movie = null;
                    }

                    return (movie, null);
                }
            }
            catch (MultipleMoviesFoundException e)
            {
                _logger.Warn(e, "Unable to match movie by title");
                return (null, e.Movies.DistinctBy(m => m.Id).Take(25).ToList());
            }

            return (null, null);
        }

        private List<ManualImportItem> ProcessFolder(string rootFolder, string baseFolder, string downloadId, int? movieId, bool filterExistingFiles)
        {
            var (movie, possibleMovies, downloadClientItem) = ResolveFolderContext(rootFolder, baseFolder, downloadId, movieId);
            var folderName = GetFolderName(baseFolder);

            if (movie == null)
            {
                // Filter paths based on the rootFolder, so files in subfolders that should be ignored are ignored.
                // It will lead to some extra directories being checked for files, but it saves the processing of them and is cleaner than
                // teaching FilterPaths to know whether it's processing a file or a folder and changing it's filtering based on that.
                var files = _diskScanService.FilterPaths(rootFolder, _diskScanService.GetVideoFiles(baseFolder, false));

                var folderLimit = Math.Max(1, _configService.WhisparrFolderLimit);
                if (files.Count > folderLimit)
                {
                    _logger.Warn("Found more than {0} files to import. Using only the first {0}", folderLimit);
                    files = files.GetRange(0, folderLimit);
                }

                var subfolders = _diskScanService.FilterPaths(rootFolder, _diskProvider.GetDirectories(baseFolder));

                var processedFiles = files.Select(file => ProcessFile(rootFolder, baseFolder, file, downloadId, folderPossibleMovies: possibleMovies));
                var processedFolders = subfolders.SelectMany(subfolder => ProcessFolder(rootFolder, subfolder, downloadId, null, filterExistingFiles));

                return processedFiles.Concat(processedFolders).Where(i => i != null).ToList();
            }

            var folderInfo = Parser.Parser.ParseMovieTitle(folderName);
            var movieFiles = _diskScanService.FilterPaths(rootFolder, _diskScanService.GetVideoFiles(baseFolder).ToList());
            var decisions = _importDecisionMaker.GetImportDecisions(movieFiles, movie, downloadClientItem, folderInfo, SceneSource(movie, baseFolder), filterExistingFiles);

            return decisions.Select(decision => MapItem(decision, rootFolder, downloadId, folderName)).ToList();
        }

        private ManualImportItem ProcessFile(string rootFolder, string baseFolder, string file, string downloadId, Movie movie = null, List<Movie> folderPossibleMovies = null)
        {
            List<Movie> possibleMovies = null;

            try
            {
                var trackedDownload = GetTrackedDownload(downloadId);
                var relativeFile = baseFolder.GetRelativePath(file);

                if (movie == null)
                {
                    try
                    {
                        movie = _parsingService.GetMovie(relativeFile.Split('\\', '/')[0]);
                    }
                    catch (MultipleMoviesFoundException ex)
                    {
                        possibleMovies = ex.Movies;
                    }
                }

                if (movie == null && possibleMovies == null)
                {
                    try
                    {
                        movie = _parsingService.GetMovie(relativeFile);
                    }
                    catch (MultipleMoviesFoundException ex)
                    {
                        possibleMovies = ex.Movies;
                    }
                }

                if (trackedDownload != null && movie == null)
                {
                    movie = trackedDownload?.RemoteMovie?.Movie;
                }

                if (movie == null && possibleMovies == null)
                {
                    var relativeParseInfo = Parser.Parser.ParseMoviePath(relativeFile);

                    if (relativeParseInfo != null)
                    {
                        try
                        {
                            movie = _movieService.FindByTitle(relativeParseInfo.PrimaryMovieTitle, relativeParseInfo.Year);
                        }
                        catch (MultipleMoviesFoundException ex)
                        {
                            possibleMovies = ex.Movies;
                        }
                    }
                }

                // A shared folder belongs to no single scene, so it never resolves one by path
                if (movie == null && !IsSharedFolder(baseFolder))
                {
                    movie = _movieService.FindByPath(baseFolder);
                }

                if (movie == null)
                {
                    var fileMovieInfo = Parser.Parser.ParseMoviePath(file) ?? new ParsedMovieInfo();
                    var localMovie = new LocalMovie();
                    localMovie.Path = file;
                    localMovie.ReleaseGroup = ReleaseGroupParser.ParseReleaseGroup(file);
                    localMovie.Quality = QualityParser.ParseQuality(file);
                    localMovie.Languages = LanguageParser.ParseLanguages(file);
                    localMovie.Size = _diskProvider.GetFileSize(file);
                    localMovie.FileMovieInfo = fileMovieInfo;

                    // Augment movie file so imported files have all additional information an automatic import would
                    localMovie = _aggregationService.Augment(localMovie, null);

                    var candidates = possibleMovies?.Count > 0 ? possibleMovies : folderPossibleMovies;
                    var rejectionMessage = candidates?.Count > 0
                        ? _localizationService.GetLocalizedString("ManualImportMultiplePossibleMatches", new Dictionary<string, object> { { "fileName", Path.GetFileName(file) } })
                        : "Unknown Movie";

                    var item = MapItem(new ImportDecision(localMovie,
                        new ImportRejection(ImportRejectionReason.UnknownMovie, rejectionMessage)),
                        rootFolder,
                        downloadId,
                        null);

                    item.PossibleMovies = candidates?.DistinctBy(m => m.Id).Take(25).ToList() ?? new List<Movie>();

                    return item;
                }

                var importDecisions = _importDecisionMaker.GetImportDecisions(new List<string> { file }, movie, trackedDownload?.DownloadItem, null, SceneSource(movie, baseFolder), false);

                if (importDecisions.Any())
                {
                    return MapItem(importDecisions.First(), rootFolder, downloadId, null);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Failed to process file: {0}", file);
            }

            return new ManualImportItem
            {
                DownloadId = downloadId,
                Path = file,
                RelativePath = rootFolder.GetRelativePath(file),
                Name = Path.GetFileNameWithoutExtension(file),
                Size = _diskProvider.GetFileSize(file),
                Rejections = new List<ImportRejection>(),
                PossibleMovies = (possibleMovies?.Count > 0 ? possibleMovies : folderPossibleMovies)?.DistinctBy(m => m.Id).Take(25).ToList() ?? new List<Movie>()
            };
        }

        private List<ManualImportItem> ProcessDownloadDirectory(string rootFolder, List<string> videoFiles)
        {
            var items = new List<ManualImportItem>();

            foreach (var file in videoFiles)
            {
                var localMovie = new LocalMovie();
                localMovie.Path = file;
                localMovie.Quality = new QualityModel(Quality.Unknown);
                localMovie.Languages = new List<Language> { Language.Unknown };
                localMovie.ReleaseGroup = ReleaseGroupParser.ParseReleaseGroup(file);
                localMovie.Size = _diskProvider.GetFileSize(file);

                items.Add(MapItem(new ImportDecision(localMovie), rootFolder, null, null));
            }

            return items;
        }

        private bool IsSharedFolder(string folder)
        {
            var items = _sceneFolderLayout.GetItemsInFolder(folder);

            if (items.Count > 1)
            {
                return true;
            }

            // A folder that holds one item is judged by that item's own type, so a movie folder is never "flat"
            if (items.Count == 1)
            {
                return _sceneFolderLayout.IsFlat(items[0].ItemType);
            }

            // Nothing is there yet, so either flat layout makes it shared
            return _sceneFolderLayout.IsFlat(ItemType.Scene) || _sceneFolderLayout.IsFlat(ItemType.Jav);
        }

        private bool SceneSource(Movie movie, string folder)
        {
            return !(movie.Path.PathEquals(folder) || movie.Path.IsParentPath(folder));
        }

        private TrackedDownload GetTrackedDownload(string downloadId)
        {
            if (downloadId.IsNotNullOrWhiteSpace())
            {
                var trackedDownload = _trackedDownloadService.Find(downloadId);

                return trackedDownload;
            }

            return null;
        }

        private ManualImportItem MapItem(ImportDecision decision, string rootFolder, string downloadId, string folderName)
        {
            var item = new ManualImportItem();

            item.Path = decision.LocalMovie.Path;
            item.FolderName = folderName;
            item.RelativePath = rootFolder.GetRelativePath(decision.LocalMovie.Path);
            item.Name = Path.GetFileNameWithoutExtension(decision.LocalMovie.Path);
            item.DownloadId = downloadId;

            item.Quality = decision.LocalMovie.Quality;
            item.Size = _diskProvider.GetFileSize(decision.LocalMovie.Path);
            item.Languages = decision.LocalMovie.Languages;
            item.ReleaseGroup = decision.LocalMovie.ReleaseGroup;
            item.Rejections = decision.Rejections;
            item.IndexerFlags = (int)decision.LocalMovie.IndexerFlags;
            item.FingerprintCandidates = decision.LocalMovie.FingerprintCandidates ?? new List<FingerprintCandidate>();
            item.TargetRootFolder = decision.LocalMovie.TargetRootFolderPath;

            if (decision.LocalMovie.Movie != null)
            {
                item.Movie = decision.LocalMovie.Movie;

                item.CustomFormats = _localMovieFormatCalculator.ParseMovieCustomFormats(decision.LocalMovie);
                item.CustomFormatScore = item.Movie.QualityProfile?.CalculateCustomFormatScore(item.CustomFormats) ?? 0;
            }

            return item;
        }

        private ManualImportItem MapItem(MovieFile movieFile, Movie movie, string folderName)
        {
            var item = new ManualImportItem();

            item.Path = Path.Combine(movie.Path, movieFile.RelativePath);
            item.FolderName = folderName;
            item.RelativePath = movieFile.RelativePath;
            item.Name = Path.GetFileNameWithoutExtension(movieFile.Path);
            item.Movie = movie;
            item.ReleaseGroup = movieFile.ReleaseGroup;
            item.Quality = movieFile.Quality;
            item.Languages = movieFile.Languages;
            item.IndexerFlags = (int)movieFile.IndexerFlags;
            item.Size = _diskProvider.GetFileSize(item.Path);
            item.Rejections = Enumerable.Empty<ImportRejection>();
            item.MovieFileId = movieFile.Id;
            item.CustomFormats = _formatCalculator.ParseCustomFormat(movieFile, movie);

            return item;
        }

        private (string RootFolder, string Error) ResolveTargetRootFolder(ManualImportFile file)
        {
            if (file.TargetRootFolder.IsNullOrWhiteSpace() && file.TargetDisk.IsNullOrWhiteSpace())
            {
                return (null, null);
            }

            var roots = _rootFolderService.All();

            if (file.TargetRootFolder.IsNotNullOrWhiteSpace())
            {
                var root = roots.FirstOrDefault(r => r.Path.PathEquals(file.TargetRootFolder));

                if (root == null)
                {
                    return (null, _localizationService.GetLocalizedString("ManualImportInvalidTargetRoot",
                        new Dictionary<string, object> { { "rootFolder", file.TargetRootFolder } }));
                }

                if (file.TargetDisk.IsNotNullOrWhiteSpace() && !DiskMatchesTarget(root.Path, file.TargetDisk))
                {
                    return (null, _localizationService.GetLocalizedString("ManualImportTargetRootWrongDisk",
                        new Dictionary<string, object> { { "rootFolder", file.TargetRootFolder }, { "disk", file.TargetDisk } }));
                }

                return (root.Path, null);
            }

            var matches = roots.Where(r => DiskMatchesTarget(r.Path, file.TargetDisk)).ToList();

            if (matches.Count == 1)
            {
                return (matches[0].Path, null);
            }

            if (matches.Count == 0)
            {
                return (null, _localizationService.GetLocalizedString("ManualImportTargetDiskNotFound",
                    new Dictionary<string, object> { { "disk", file.TargetDisk } }));
            }

            return (null, _localizationService.GetLocalizedString("ManualImportTargetDiskAmbiguous",
                new Dictionary<string, object> { { "disk", file.TargetDisk } }));
        }

        private bool DiskMatchesTarget(string rootPath, string targetDisk)
        {
            if (rootPath.PathEquals(targetDisk))
            {
                return true;
            }

            var mount = _diskProvider.GetMount(rootPath);
            var mountRoot = mount?.RootDirectory;
            var label = _diskProvider.GetVolumeLabel(rootPath) ?? mount?.VolumeLabel;

            return (!string.IsNullOrWhiteSpace(mountRoot) && mountRoot.PathEquals(targetDisk)) ||
                   (!string.IsNullOrWhiteSpace(label) && label.Equals(targetDisk, StringComparison.OrdinalIgnoreCase));
        }

        public void Execute(ManualImportCommand message)
        {
            _logger.ProgressTrace("Manually importing {0} files using mode {1}", message.Files.Count, message.ImportMode);

            var commandId = ProgressMessageContext.CommandModel?.Id ?? 0;
            var pendingPaths = new HashSet<string>(message.Files.Select(f => f.Path), StringComparer.FromComparison(DiskProviderBase.PathStringComparison));
            var total = pendingPaths.Count;
            var done = 0;
            var updatedMovies = new HashSet<int>();
            var imported = new List<ImportResult>();
            var importedTrackedDownload = new List<ManuallyImportedFile>();

            void Record(ManualImportOutcome outcome)
            {
                if (commandId == 0 || !pendingPaths.Remove(outcome.Path))
                {
                    return;
                }

                _outcomeRepository.Save(outcome);
                done++;
                _progressReporter.Report("Importing", done, total, total > 0 ? done * 100.0 / total : 100);
            }

            List<ImportResult> Import(List<ImportDecision> decisions, bool newDownload, DownloadClientItem downloadClientItem)
            {
                List<ImportResult> results;

                try
                {
                    results = _importApprovedMovie.Import(decisions, newDownload, downloadClientItem, message.ImportMode);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Failed to import batch of {0} file(s)", decisions.Count);

                    foreach (var decision in decisions)
                    {
                        Record(ManualImportOutcome.FromFailure(commandId, decision.LocalMovie.Path, ImportRejectionReason.Error, ex.Message));
                    }

                    return new List<ImportResult>();
                }

                foreach (var result in results)
                {
                    var path = result.ImportDecision.LocalMovie.Path;
                    var outcome = ManualImportOutcome.FromResult(commandId, path, result);

                    if (outcome.Status == ManualImportOutcomeStatus.Imported)
                    {
                        outcome.MovieFileId = result.ImportDecision.LocalMovie.Movie?.MovieFile?.Id;
                        var localMovie = result.ImportDecision.LocalMovie;

                        // MovieFileMovingService switched Movie.Path to the target root; persist it
                        // so stored RelativePath resolves to the file actually written.
                        if (localMovie.TargetRootFolderPath.IsNotNullOrWhiteSpace() &&
                            updatedMovies.Add(localMovie.Movie.Id))
                        {
                            _movieService.UpdateMovie(localMovie.Movie);
                        }
                    }

                    Record(outcome);
                }

                imported.AddRange(results);
                return results;
            }

            // Read once, not per file: a flat folder's unmapped backlog can be thousands of rows
            Dictionary<string, List<MovieFile>> unmappedByPath = null;

            // Grouped imports happen after the loop: a multi-file stack must be
            // decided and cleared as one set, while everything else keeps the
            // old per-file import.
            var pending = new List<(ManualImportFile File, LocalMovie LocalMovie, TrackedDownload Tracked)>();

            for (var i = 0; i < message.Files.Count; i++)
            {
                _logger.ProgressTrace("Processing file {0} of {1}", i + 1, message.Files.Count);

                var file = message.Files[i];
                try
                {
                    if (!_diskProvider.FileExists(file.Path))
                    {
                        _logger.Warn("File does not exist: {0}", file.Path);
                        Record(ManualImportOutcome.FromFailure(commandId, file.Path, ImportRejectionReason.InvalidFilePath, $"File does not exist: {file.Path}"));
                        continue;
                    }

                    var (targetRoot, targetError) = ResolveTargetRootFolder(file);

                    if (targetError.IsNotNullOrWhiteSpace())
                    {
                        _logger.Warn("Invalid target for {0}: {1}", file.Path, targetError);
                        Record(ManualImportOutcome.FromFailure(commandId, file.Path, ImportRejectionReason.InvalidFilePath, targetError));
                        continue;
                    }

                    var movie = _movieService.GetMovie(file.MovieId);
                    var fileMovieInfo = Parser.Parser.ParseMoviePath(file.Path) ?? new ParsedMovieInfo();
                    var existingFile = movie.Path.IsParentPath(file.Path);
                    TrackedDownload trackedDownload = null;

                    var localMovie = new LocalMovie
                    {
                        ExistingFile = existingFile,
                        FileMovieInfo = fileMovieInfo,
                        Path = file.Path,
                        TargetRootFolderPath = targetRoot,
                        ReleaseGroup = file.ReleaseGroup,
                        Quality = file.Quality,
                        Languages = file.Languages,
                        IndexerFlags = (IndexerFlags)file.IndexerFlags,
                        Movie = movie,
                        Size = 0,

                        // The user picked the scene, which outranks any automatic tier
                        MatchTier = MatchTier.Manual
                    };

                    if (file.DownloadId.IsNotNullOrWhiteSpace())
                    {
                        trackedDownload = _trackedDownloadService.Find(file.DownloadId);
                        localMovie.DownloadClientMovieInfo = trackedDownload?.RemoteMovie?.ParsedMovieInfo;
                        localMovie.DownloadItem = trackedDownload?.DownloadItem;
                    }

                    if (file.FolderName.IsNotNullOrWhiteSpace())
                    {
                        localMovie.FolderMovieInfo = Parser.Parser.ParseMovieTitle(file.FolderName);
                        localMovie.SceneSource = !existingFile;
                    }

                    // Augment movie file so imported files have all additional information an automatic import would
                    localMovie = _aggregationService.Augment(localMovie, trackedDownload?.DownloadItem);

                    // Apply the user-chosen values.
                    localMovie.Movie = movie;
                    localMovie.TargetRootFolderPath = targetRoot;
                    localMovie.ReleaseGroup = file.ReleaseGroup;
                    localMovie.Quality = file.Quality;
                    localMovie.IndexerFlags = (IndexerFlags)file.IndexerFlags;

                    if (file.Languages is { Count: > 0 } && file.Languages.All(l => l is not null && l.IsValid()))
                    {
                        localMovie.Languages = file.Languages;
                    }

                    _localMovieFormatCalculator.UpdateMovieCustomFormats(localMovie);

                    // TODO: Cleanup non-tracked downloads
                    pending.Add((file, localMovie, trackedDownload));

                    // Check if movie is in the scene layout, then cleanup the unmapped file
                    if (!movie.MovieMetadata.Value.ItemType.UsesSceneLayout())
                    {
                        continue;
                    }

                    unmappedByPath ??= (_mediaFileRepository.GetUnmappedFiles() ?? new List<MovieFile>())
                        .Where(f => f.OriginalFilePath != null)
                        .GroupBy(f => f.OriginalFilePath)
                        .ToDictionary(g => g.Key, g => g.ToList());

                    // Removed as handled, so a path listed twice deletes its rows once
                    if (unmappedByPath.Remove(file.Path, out var unmappedFiles))
                    {
                        foreach (var unmappedFile in unmappedFiles)
                        {
                            _mediaFileRepository.Delete(unmappedFile);
                            _eventAggregator.PublishEvent(new MovieFileDeletedEvent(unmappedFile, DeleteMediaFileReason.Manual));
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Failed to import file: {0}", file.Path);
                    Record(ManualImportOutcome.FromFailure(commandId, file.Path, ImportRejectionReason.Error, ex.Message));
                }
            }

            // A movie cannot be moved to two different roots by one command: the
            // second group would overwrite Movie.Path and invalidate the first import.
            var conflictingMovies = pending.GroupBy(i => i.LocalMovie.Movie.Id)
                                           .Where(g => g.Select(i => i.LocalMovie.TargetRootFolderPath ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                                           .Select(g => g.Key)
                                           .ToHashSet();

            foreach (var item in pending.Where(i => conflictingMovies.Contains(i.LocalMovie.Movie.Id)).ToList())
            {
                var reason = _localizationService.GetLocalizedString("ManualImportConflictingTargetRoots",
                    new Dictionary<string, object> { { "movieId", item.LocalMovie.Movie.Id } });
                _logger.Warn("Conflicting target roots for movie {0}", item.LocalMovie.Movie.Id);
                Record(ManualImportOutcome.FromFailure(commandId, item.File.Path, ImportRejectionReason.InvalidFilePath, reason));
                pending.Remove(item);
            }

            foreach (var movieGroup in pending.GroupBy(i => (i.LocalMovie.Movie.Id, TargetRoot: i.LocalMovie.TargetRootFolderPath ?? string.Empty)).ToList())
            {
                _logger.ProgressTrace("Manually importing {0} files for movie {1}", movieGroup.Count(), movieGroup.Key.Id);

                // Files already inside the movie folder are imported in place,
                // exactly as before, so existing mappings keep working.
                foreach (var item in movieGroup.Where(i => i.Tracked == null && i.LocalMovie.ExistingFile).ToList())
                {
                    Import(new List<ImportDecision> { new ImportDecision(item.LocalMovie) }, false, null);
                }

                var fresh = movieGroup.Where(i => i.Tracked == null && !i.LocalMovie.ExistingFile).ToList();

                // Only files sharing one stripped base are a stack and share one
                // import; anything else keeps the old per-file upgrades.
                foreach (var stackGroup in fresh.GroupBy(i => MovieMultiPartHelper.GetStackKey(i.LocalMovie.Path)).ToList())
                {
                    var items = stackGroup.ToList();
                    var isStack = items.Count > 1 &&
                                  MovieMultiPartHelper.HasDistinctPartSuffixes(items.Select(i => i.LocalMovie.Path)) &&
                                  _configService.AllowMultiFileMovies &&
                                  movieGroup.First().LocalMovie.Movie?.MovieMetadata?.Value?.ItemType == ItemType.Movie;

                    if (isStack)
                    {
                        var decisions = items.Select(i => new ImportDecision(i.LocalMovie)).ToList();
                        Import(decisions, true, null);
                    }
                    else
                    {
                        foreach (var item in items)
                        {
                            Import(new List<ImportDecision> { new ImportDecision(item.LocalMovie) }, true, null);
                        }
                    }
                }

                // A tracked download may itself be a stack: group it the same way so
                // the parts don't delete each other through per-file upgrades.
                foreach (var downloadGroup in movieGroup.Where(i => i.Tracked != null).GroupBy(i => new { i.File.DownloadId, StackKey = MovieMultiPartHelper.GetStackKey(i.LocalMovie.Path) }).ToList())
                {
                    var items = downloadGroup.ToList();
                    var downloadItem = items.First().Tracked.DownloadItem;
                    var isStack = items.Count > 1 &&
                                  MovieMultiPartHelper.HasDistinctPartSuffixes(items.Select(i => i.LocalMovie.Path)) &&
                                  _configService.AllowMultiFileMovies &&
                                  movieGroup.First().LocalMovie.Movie?.MovieMetadata?.Value?.ItemType == ItemType.Movie;

                    if (isStack)
                    {
                        var decisions = items.Select(i => new ImportDecision(i.LocalMovie)).ToList();

                        foreach (var importResult in Import(decisions, true, downloadItem))
                        {
                            importedTrackedDownload.Add(new ManuallyImportedFile
                            {
                                TrackedDownload = items.First().Tracked,
                                ImportResult = importResult
                            });
                        }
                    }
                    else
                    {
                        foreach (var item in items)
                        {
                            var importResult = Import(new List<ImportDecision> { new ImportDecision(item.LocalMovie) }, true, item.Tracked.DownloadItem)[0];

                            importedTrackedDownload.Add(new ManuallyImportedFile
                            {
                                TrackedDownload = item.Tracked,
                                ImportResult = importResult
                            });
                        }
                    }
                }
            }

            // Every input file gets exactly one terminal outcome, even if a grouping
            // path produced no ImportResult (e.g. a duplicate path in the payload).
            foreach (var remainingPath in pendingPaths)
            {
                Record(ManualImportOutcome.FromFailure(commandId, remainingPath, ImportRejectionReason.Error, "No import outcome was produced for this file."));
            }

            _logger.ProgressTrace("Manually imported {0} files", imported.Count);

            foreach (var groupedTrackedDownload in importedTrackedDownload.GroupBy(i => i.TrackedDownload.DownloadItem.DownloadId).ToList())
            {
                var trackedDownload = groupedTrackedDownload.First().TrackedDownload;

                var importMovie = groupedTrackedDownload.First().ImportResult.ImportDecision.LocalMovie.Movie;
                var outputPath = trackedDownload.ImportItem.OutputPath.FullPath;

                if (_diskProvider.FolderExists(outputPath))
                {
                    if (_downloadedMovieImportService.ShouldDeleteFolder(
                            new DirectoryInfo(outputPath),
                            importMovie) && trackedDownload.DownloadItem.CanMoveFiles)
                    {
                        _diskProvider.DeleteFolder(outputPath, true);
                    }
                }

                if (groupedTrackedDownload.Select(c => c.ImportResult).Any(c => c.Result == ImportResultType.Imported))
                {
                    trackedDownload.State = TrackedDownloadState.Imported;
                    _eventAggregator.PublishEvent(new DownloadCompletedEvent(trackedDownload, importMovie.Id));
                }
            }
        }
    }
}
