using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnsureThat;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public class AddAndImportSceneService : IAddAndImportSceneService
    {
        private readonly IDiskProvider _diskProvider;
        private readonly IDiskTransferService _diskTransferService;
        private readonly IAddMovieService _addMovieService;
        private readonly IRefreshNewScenes _refreshNewScenes;
        private readonly IMovieService _movieService;
        private readonly IManualImportService _manualImportService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IQualityProfileService _qualityProfileService;
        private readonly IRootFolderService _rootFolderService;
        private readonly IAddAndImportSceneResolver _sceneResolver;
        private readonly Logger _logger;

        [SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "Constructor injection")]
        public AddAndImportSceneService(IDiskProvider diskProvider,
                                        IDiskTransferService diskTransferService,
                                        IAddMovieService addMovieService,
                                        IRefreshNewScenes refreshNewScenes,
                                        IMovieService movieService,
                                        IManualImportService manualImportService,
                                        IManageCommandQueue commandQueueManager,
                                        IQualityProfileService qualityProfileService,
                                        IRootFolderService rootFolderService,
                                        IAddAndImportSceneResolver sceneResolver,
                                        Logger logger)
        {
            _diskProvider = diskProvider;
            _diskTransferService = diskTransferService;
            _addMovieService = addMovieService;
            _refreshNewScenes = refreshNewScenes;
            _movieService = movieService;
            _manualImportService = manualImportService;
            _commandQueueManager = commandQueueManager;
            _qualityProfileService = qualityProfileService;
            _rootFolderService = rootFolderService;
            _sceneResolver = sceneResolver;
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

                var movie = _sceneResolver.Resolve(request, stagedPath);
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

                _logger.Info("Queued one-call import of [{0}] for movie {1} as command {2}", request.Path.ForLog(), movie.Id, command.Id);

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

        [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Best-effort cleanup must not mask the original failure")]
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
                _logger.Debug(ex, "Unable to clean up staged import folder {0}", stagingDir.ForLog());
            }
        }
    }
}
