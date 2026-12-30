using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnsureThat;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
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
        public List<int> CandidateMovieIds { get; }

        public AmbiguousSceneMatchException(string message, IEnumerable<int> candidateMovieIds)
            : base(message)
        {
            CandidateMovieIds = candidateMovieIds.Distinct().OrderBy(id => id).ToList();
        }
    }

    public interface IAddAndImportSceneService
    {
        AddAndImportResult AddAndImport(AddAndImportRequest request);
    }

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

    public class AddAndImportSceneService : IAddAndImportSceneService
    {
        private readonly IDiskProvider _diskProvider;
        private readonly IDiskTransferService _diskTransferService;
        private readonly IAddMovieService _addMovieService;
        private readonly IRefreshNewScenes _refreshNewScenes;
        private readonly IMovieService _movieService;
        private readonly ISearchForNewMovie _searchProxy;
        private readonly IManualImportService _manualImportService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IQualityProfileService _qualityProfileService;
        private readonly IRootFolderService _rootFolderService;
        private readonly IVideoHashService _videoHashService;
        private readonly IFingerprintLookupClient _fingerprintLookupClient;
        private readonly IFileMatchEvaluator _fileMatchEvaluator;
        private readonly Logger _logger;

        public AddAndImportSceneService(IDiskProvider diskProvider,
                                        IDiskTransferService diskTransferService,
                                        IAddMovieService addMovieService,
                                        IRefreshNewScenes refreshNewScenes,
                                        IMovieService movieService,
                                        ISearchForNewMovie searchProxy,
                                        IManualImportService manualImportService,
                                        IManageCommandQueue commandQueueManager,
                                        IQualityProfileService qualityProfileService,
                                        IRootFolderService rootFolderService,
                                        IVideoHashService videoHashService,
                                        IFingerprintLookupClient fingerprintLookupClient,
                                        IFileMatchEvaluator fileMatchEvaluator,
                                        Logger logger)
        {
            _diskProvider = diskProvider;
            _diskTransferService = diskTransferService;
            _addMovieService = addMovieService;
            _refreshNewScenes = refreshNewScenes;
            _movieService = movieService;
            _searchProxy = searchProxy;
            _manualImportService = manualImportService;
            _commandQueueManager = commandQueueManager;
            _qualityProfileService = qualityProfileService;
            _rootFolderService = rootFolderService;
            _videoHashService = videoHashService;
            _fingerprintLookupClient = fingerprintLookupClient;
            _fileMatchEvaluator = fileMatchEvaluator;
            _logger = logger;
        }

        public AddAndImportResult AddAndImport(AddAndImportRequest request)
        {
            Ensure.That(request, () => request).IsNotNull();

            if (request.Path.IsNullOrWhiteSpace())
            {
                throw new BadRequestException("Path must be provided");
            }

            if (!_diskProvider.FileExists(request.Path, DiskProviderBase.PathStringComparison))
            {
                throw new NzbDroneClientException(HttpStatusCode.Conflict, "{0} is no longer on disk", request.Path);
            }

            var extension = Path.GetExtension(request.Path);

            if (!MediaFileExtensions.Extensions.Contains(extension))
            {
                throw new BadRequestException("Unsupported media file extension: {0}", extension);
            }

            if (request.MovieId is not > 0 &&
                request.LookupTerm.IsNullOrWhiteSpace() &&
                request.Oshash.IsNullOrWhiteSpace() &&
                request.Phash.IsNullOrWhiteSpace() &&
                (request.PossibleMovieIds == null || request.PossibleMovieIds.Count == 0))
            {
                throw new BadRequestException("MovieId, LookupTerm or fingerprint evidence must be provided");
            }

            var (targetRoot, targetError) = _manualImportService.ResolveTargetRootFolder(request.TargetRootFolder, request.TargetDisk);

            if (targetError.IsNotNullOrWhiteSpace())
            {
                throw new BadRequestException(targetError);
            }

            var roots = _rootFolderService.All();
            var configuredRoot = request.RootFolderPath.IsNotNullOrWhiteSpace()
                ? roots.FirstOrDefault(r => r.Path.PathEquals(request.RootFolderPath))
                : null;

            if (request.RootFolderPath.IsNotNullOrWhiteSpace() && configuredRoot == null)
            {
                throw new BadRequestException("Root folder '{0}' is not configured", request.RootFolderPath);
            }

            targetRoot ??= roots.Where(r => r.Path.IsParentPath(request.Path))
                                .MaxBy(r => r.Path.Length)?.Path
                            ?? configuredRoot?.Path
                            ?? roots.OrderBy(r => r.Id).FirstOrDefault()?.Path;

            if (targetRoot.IsNullOrWhiteSpace())
            {
                throw new BadRequestException("No target root folder is configured");
            }

            var stagingDir = Path.Combine(targetRoot, StagedImportPaths.StagingFolderName, Guid.NewGuid().ToString("N"));
            var stagedPath = Path.Combine(stagingDir, Path.GetFileName(request.Path));
            var folderName = request.FolderName.IsNotNullOrWhiteSpace()
                ? request.FolderName
                : Path.GetFileName(Path.GetDirectoryName(request.Path));
            var commandPushed = false;

            try
            {
                // Stage before resolving or adding: once this returns, the queued import no longer
                // depends on the caller leaving the original staged path in place.
                _diskProvider.CreateFolder(stagingDir);
                _diskTransferService.TransferFile(request.Path, stagedPath, TransferMode.HardLinkOrCopy);

                var movie = ResolveMovie(request, stagedPath);
                movie = AddOrEnforce(request, movie, configuredRoot?.Path ?? targetRoot);

                var item = _manualImportService.ReprocessItem(
                    stagedPath,
                    request.DownloadId,
                    movie.Id,
                    request.ReleaseGroup,
                    request.Quality,
                    request.Languages,
                    request.IndexerFlags,
                    targetRootFolder: targetRoot);

                var file = new ManualImportFile
                {
                    Path = stagedPath,
                    FolderName = folderName,
                    MovieId = movie.Id,
                    Quality = item.Quality,
                    Languages = item.Languages ?? new List<Language>(),
                    ReleaseGroup = item.ReleaseGroup,
                    IndexerFlags = item.IndexerFlags,
                    DownloadId = request.DownloadId,
                    TargetRootFolder = targetRoot,
                    Rejections = item.Rejections?.ToList() ?? new List<ImportRejection>()
                };

                var command = _commandQueueManager.Push(
                    new ManualImportCommand
                    {
                        Files = new List<ManualImportFile> { file },
                        ImportMode = request.ImportMode
                    },
                    CommandPriority.High,
                    CommandTrigger.Manual);

                commandPushed = true;

                _logger.Info("Queued one-call import of [{0}] for movie {1} as command {2}", request.Path, movie.Id, command.Id);

                return new AddAndImportResult
                {
                    Movie = movie,
                    CommandId = command.Id,
                    StagedPath = stagedPath,
                    Rejections = file.Rejections
                };
            }
            finally
            {
                if (!commandPushed)
                {
                    TryCleanupStaging(stagingDir);
                }
            }
        }

        private Movie ResolveMovie(AddAndImportRequest request, string stagedPath)
        {
            if (request.MovieId is > 0)
            {
                return _movieService.GetMovie(request.MovieId.Value);
            }

            var candidates = new List<Movie>();

            if (request.LookupTerm.IsNotNullOrWhiteSpace())
            {
                candidates.AddRange(LookupMovies(request.LookupTerm));
            }
            else
            {
                var (osHash, _) = _videoHashService.ComputeOsHashStamp(_diskProvider, stagedPath, _logger);
                var fingerprint = new FileFingerprint
                {
                    Key = stagedPath,
                    OsHash = request.Oshash.IsNotNullOrWhiteSpace() ? request.Oshash : osHash,
                    PHash = request.Phash,
                    Duration = request.Duration
                };

                if (fingerprint.OsHash.IsNotNullOrWhiteSpace() || fingerprint.PHash.IsNotNullOrWhiteSpace())
                {
                    var lookups = _fingerprintLookupClient.Lookup(new[] { fingerprint }, false);

                    if (lookups != null && lookups.TryGetValue(stagedPath, out var lookup) && lookup?.Candidates is { Count: > 0 })
                    {
                        foreach (var candidate in _fileMatchEvaluator.BuildCandidates(lookup, false) ?? new List<FingerprintCandidate>())
                        {
                            if (candidate.MovieId is > 0)
                            {
                                candidates.Add(_movieService.GetMovie(candidate.MovieId.Value));
                            }
                            else if (candidate.LookupTerm.IsNotNullOrWhiteSpace())
                            {
                                candidates.AddRange(LookupMovies(candidate.LookupTerm));
                            }
                        }
                    }
                }
            }

            candidates = candidates.DistinctBy(m => m.Id > 0 ? $"id:{m.Id}" : $"foreign:{m.ForeignId}")
                                   .Where(m => m.Id == 0 || m.ForeignId.IsNotNullOrWhiteSpace())
                                   .ToList();

            if (request.PossibleMovieIds is { Count: > 0 })
            {
                var allowed = request.PossibleMovieIds.ToHashSet();
                var filtered = candidates.Where(m => m.Id > 0 && allowed.Contains(m.Id)).ToList();

                if (filtered.Count == 1)
                {
                    return filtered[0];
                }

                if (candidates.Count == 0)
                {
                    foreach (var id in allowed)
                    {
                        candidates.Add(_movieService.GetMovie(id));
                    }

                    candidates = candidates.DistinctBy(m => m.Id).ToList();
                }
                else if (candidates.Count > 1)
                {
                    candidates = filtered.Count > 0 ? filtered : candidates.Where(m => allowed.Contains(m.Id)).ToList();
                }
            }

            if (candidates.Count == 1)
            {
                return candidates[0];
            }

            if (candidates.Count > 1)
            {
                throw new AmbiguousSceneMatchException("Multiple scenes match the supplied evidence", candidates.Select(m => m.Id).Where(id => id > 0));
            }

            throw new BadRequestException("No scene matched the supplied lookup term or fingerprint");
        }

        private List<Movie> LookupMovies(string term)
        {
            var results = _searchProxy.SearchForNewEntity(term) ?? new List<object>();

            return results.OfType<Movie>()
                          .Select(m => _movieService.FindByForeignId(m.ForeignId) ?? m)
                          .ToList();
        }

        private Movie AddOrEnforce(AddAndImportRequest request, Movie movie, string rootFolderPath)
        {
            var profileId = ResolveQualityProfileId(movie, request.QualityProfileId);

            if (movie.Id == 0)
            {
                var stub = new Movie
                {
                    ForeignId = movie.ForeignId,
                    Monitored = request.Monitored,
                    QualityProfileId = profileId,
                    RootFolderPath = rootFolderPath,
                    Tags = request.Tags?.ToHashSet() ?? new HashSet<int>(),
                    AddOptions = new AddMovieOptions { SearchForMovie = false }
                };

                stub.MovieMetadata.Value.ItemType = movie.MovieMetadata?.Value?.ItemType ?? ItemType.Scene;

                // Inline refresh, so no refresh command is still running with a stale movie when the import executes.
                movie = _addMovieService.AddMovies(new List<Movie> { stub }, false, refreshInline: true).FirstOrDefault()
                    ?? throw new NzbDroneClientException(HttpStatusCode.Conflict, "{0} could not be added", stub.ForeignId);

                _refreshNewScenes.RefreshNewScenes(new List<Movie> { movie }, false);

                return _movieService.GetMovie(movie.Id);
            }

            if (movie.QualityProfileId == profileId &&
                movie.Monitored == request.Monitored &&
                (!request.Monitored || movie.Visibility == MovieVisibility.Visible))
            {
                return movie;
            }

            movie.QualityProfileId = profileId;
            movie.Monitored = request.Monitored;
            movie.ApplyVisibility(request.Monitored ? MovieVisibility.Visible : movie.Visibility);

            return _movieService.UpdateMovie(movie);
        }

        private int ResolveQualityProfileId(Movie movie, int? requestedProfileId)
        {
            var profileId = requestedProfileId ?? (movie.QualityProfileId > 0 && _qualityProfileService.Exists(movie.QualityProfileId)
                ? movie.QualityProfileId
                : _qualityProfileService.All().OrderBy(p => p.Id).FirstOrDefault()?.Id ?? 0);

            if (profileId <= 0 || !_qualityProfileService.Exists(profileId))
            {
                throw new BadRequestException("A valid quality profile is required");
            }

            return profileId;
        }

        private void TryCleanupStaging(string stagingDir)
        {
            try
            {
                if (_diskProvider.FolderExists(stagingDir))
                {
                    _diskProvider.DeleteFolder(stagingDir, true);
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to clean up staged import folder {0}", stagingDir);
            }
        }
    }
}
