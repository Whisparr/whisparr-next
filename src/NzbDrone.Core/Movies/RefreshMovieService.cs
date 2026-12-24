using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc.ImTools;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.LegacyMigration;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies.AlternativeTitles;
using NzbDrone.Core.Movies.Collections;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.Movies
{
    public interface IRefreshNewScenes
    {
        /// <summary>
        /// Refreshes freshly added scenes inline and scans them, without queuing commands or publishing MovieUpdatedEvent.
        /// While a library migration runs the scan is skipped.
        /// </summary>
        void RefreshNewScenes(List<Movie> movies);

        /// <summary>
        /// As above; with rescan false the scan is skipped, for a caller that linked the scene's file itself.
        /// Its folder may hold other videos, which a scan would import into the scene.
        /// </summary>
        void RefreshNewScenes(List<Movie> movies, bool rescan);
    }

    public class RefreshMovieService : IExecute<RefreshMovieCommand>, IRefreshNewScenes
    {
        internal const int ScanBatchSize = 1000;

        private readonly IProvideMovieInfo _movieInfo;
        private readonly IMovieService _movieService;
        private readonly IAddMovieCollectionService _movieCollectionService;
        private readonly IMovieMetadataService _movieMetadataService;
        private readonly IRootFolderService _folderService;
        private readonly IDiskProvider _diskProvider;
        private readonly IBuildMoviePaths _buildMoviePaths;
        private readonly IAlternativeTitleService _alternativeTitleService;
        private readonly IAddPerformerService _performerService;
        private readonly ICreditService _creditService;
        private readonly IAddStudioService _studioService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IDiskScanService _diskScanService;
        private readonly ICheckIfMovieShouldBeRefreshed _checkIfMovieShouldBeRefreshed;
        private readonly IConfigService _configService;
        private readonly IJavAvailability _javAvailability;
        private readonly IRenameMovieFileService _renameMovieFileService;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly ICommandResultReporter _commandResultReporter;
        private readonly ILegacyMigrationGate _migrationGate;
        private readonly IRescanAfterRefreshFilter _rescanAfterRefreshFilter;
        private readonly IQueueNewMovieCovers _queueNewMovieCovers;
        private readonly IMapCoversToLocal _mediaCoverService;
        private readonly Logger _logger;

        public RefreshMovieService(IProvideMovieInfo movieInfo,
                                    IMovieService movieService,
                                    IAddMovieCollectionService movieCollectionService,
                                    IMovieMetadataService movieMetadataService,
                                    IRootFolderService folderService,
                                    IDiskProvider diskProvider,
                                    IBuildMoviePaths buildMoviePaths,
                                    IAlternativeTitleService alternativeTitleService,
                                    IAddStudioService studioService,
                                    IAddPerformerService performerService,
                                    ICreditService creditService,
                                    IEventAggregator eventAggregator,
                                    IDiskScanService diskScanService,
                                    ICheckIfMovieShouldBeRefreshed checkIfMovieShouldBeRefreshed,
                                    IConfigService configService,
                                    IJavAvailability javAvailability,
                                    IRenameMovieFileService renameMovieFileService,
                                    IManageCommandQueue commandQueueManager,
                                    ICommandResultReporter commandResultReporter,
                                    ILegacyMigrationGate migrationGate,
                                    IRescanAfterRefreshFilter rescanAfterRefreshFilter,
                                    IQueueNewMovieCovers queueNewMovieCovers,
                                    IMapCoversToLocal mediaCoverService,
                                    Logger logger)
        {
            _movieInfo = movieInfo;
            _movieService = movieService;
            _movieCollectionService = movieCollectionService;
            _movieMetadataService = movieMetadataService;
            _folderService = folderService;
            _diskProvider = diskProvider;
            _buildMoviePaths = buildMoviePaths;
            _alternativeTitleService = alternativeTitleService;
            _studioService = studioService;
            _performerService = performerService;
            _creditService = creditService;
            _eventAggregator = eventAggregator;
            _diskScanService = diskScanService;
            _checkIfMovieShouldBeRefreshed = checkIfMovieShouldBeRefreshed;
            _configService = configService;
            _javAvailability = javAvailability;
            _renameMovieFileService = renameMovieFileService;
            _commandQueueManager = commandQueueManager;
            _commandResultReporter = commandResultReporter;
            _migrationGate = migrationGate;
            _rescanAfterRefreshFilter = rescanAfterRefreshFilter;
            _queueNewMovieCovers = queueNewMovieCovers;
            _mediaCoverService = mediaCoverService;
            _logger = logger;
        }

        // Cover types the source no longer sends leave stale files behind. An empty new list is more likely a
        // metadata failure than a real change, so it never deletes.
        private void DeleteStaleCovers(int movieId, List<MediaCover.MediaCover> oldImages, List<MediaCover.MediaCover> newImages)
        {
            if (oldImages == null || newImages == null || newImages.Count == 0)
            {
                return;
            }

            var newTypes = newImages.Select(i => i.CoverType).ToHashSet();
            var removedTypes = oldImages.Select(i => i.CoverType).Where(t => t != MediaCoverTypes.Unknown && !newTypes.Contains(t)).Distinct().ToList();

            if (removedTypes.Count > 0)
            {
                _logger.Debug("Removing stale covers ({0}) for movie {1}", string.Join(", ", removedTypes), movieId);
                _mediaCoverService.DeleteMovieCovers(movieId, removedTypes);
            }
        }

        private Movie RefreshMovieInfo(int movieId, bool publishUpdated = true)
        {
            // Get the movie before updating, that way any changes made to the movie after the refresh started,
            // but before this movie was refreshed won't be lost.
            var movie = _movieService.GetMovie(movieId);
            var movieMetadata = _movieMetadataService.Get(movie.MovieMetadataId);

            if (movie.IsJavLookup() && !_javAvailability.IsAvailable())
            {
                _logger.Warn("Skipping refresh of {0}: JAV needs the TPDB scene metadata source", movie);

                return movie;
            }

            _logger.ProgressInfo("Updating info for {0}", movie.Title);

            MovieMetadata movieInfo;
            Studio studioInfo;
            List<Performer> performerInfo;
            List<Credit> creditInfo;

            try
            {
                var tupleInfo = GetMetadata(movie);
                movieInfo = tupleInfo.Item1;
                studioInfo = tupleInfo.Item2;
                performerInfo = tupleInfo.Item3;
                creditInfo = tupleInfo.Item4;
            }
            catch (MovieNotFoundException)
            {
                if (movieMetadata.Status != MovieStatusType.Deleted)
                {
                    movieMetadata.Status = MovieStatusType.Deleted;
                    _movieMetadataService.Upsert(movieMetadata);
                    _logger.Debug("Movie metadata source has marked it as deleted: {0}", movie);

                    if (publishUpdated)
                    {
                        _eventAggregator.PublishEvent(new MovieUpdatedEvent(movie));
                    }
                }

                throw;
            }

            if (movieMetadata.ForeignId != movieInfo.ForeignId)
            {
                _logger.Warn("Movie '{0}' (TMDb: {1}) was replaced with '{2}' (TMDb: {3}), because the original was a duplicate.", movie.Title, movie.ForeignId, movieInfo.Title, movieInfo.ForeignId);
                movieMetadata.ForeignId = movieInfo.ForeignId;
            }

            movieMetadata.Title = movieInfo.Title;
            movieMetadata.Code = movieInfo.Code;
            movieMetadata.StashId = movieInfo.StashId;
            movieMetadata.ImdbId = movieInfo.ImdbId;
            movieMetadata.TmdbId = movieInfo.TmdbId;
            movieMetadata.TpdbId = movieInfo.TpdbId;
            movieMetadata.TpdbNumericId = movieInfo.TpdbNumericId;
            movieMetadata.Overview = movieInfo.Overview;
            movieMetadata.Status = movieInfo.Status;
            DeleteStaleCovers(movie.Id, movieMetadata.Images, movieInfo.Images);
            movieMetadata.Images = movieInfo.Images;
            movieMetadata.CleanTitle = movieInfo.CleanTitle;
            movieMetadata.SortTitle = movieInfo.SortTitle;
            movieMetadata.LastInfoSync = DateTime.UtcNow;
            movieMetadata.Runtime = movieInfo.Runtime;
            movieMetadata.Ratings = movieInfo.Ratings;
            movieMetadata.ItemType = movieInfo.ItemType;
            movieMetadata.MetadataSource = movieInfo.MetadataSource;
            movieMetadata.Credits = creditInfo; // Store credits for so they can be used for the initial naming
            movieMetadata.Genres = movieInfo.Genres;
            movieMetadata.Website = movieInfo.Website;

            movieMetadata.Year = movieInfo.Year;
            movieMetadata.ReleaseDateUtc = movieInfo.ReleaseDateUtc;
            movieMetadata.ReleaseDate = movieInfo.ReleaseDate;
            movieMetadata.StudioTitle = movieInfo.StudioTitle;
            movieMetadata.Studio = movieInfo.Studio;
            movieMetadata.OriginalLanguage = movieInfo.OriginalLanguage;

            if (studioInfo != null && studioInfo.ForeignId.IsNotNullOrWhiteSpace())
            {
                var newCollection = _studioService.AddStudio(new Studio
                {
                    ForeignId = studioInfo.ForeignId,
                    Monitored = false,
                    SearchOnAdd = movie.AddOptions?.SearchForMovie ?? false,
                    QualityProfileId = movie.QualityProfileId,
                    RootFolderPath = _folderService.GetBestRootFolderPath(movie.Path).GetCleanPath(),
                    Tags = movie.Tags
                },
                true);

                if (newCollection != null)
                {
                    movieMetadata.StudioForeignId = newCollection.ForeignId;
                    movieMetadata.StudioTitle = newCollection.Title;
                }
            }
            else
            {
                movieMetadata.StudioForeignId = null;
            }

            // add collection
            if (movieInfo.CollectionTmdbId > 0)
            {
                var newCollection = _movieCollectionService.AddMovieCollection(new MovieCollection
                {
                    TmdbId = movieInfo.CollectionTmdbId,
                    Title = movieInfo.CollectionTitle,
                    Monitored = false,
                    SearchOnAdd = movie.AddOptions?.SearchForMovie ?? false,
                    QualityProfileId = movie.QualityProfileId,
                    RootFolderPath = _folderService.GetBestRootFolderPath(movie.Path).GetCleanPath(),
                    Tags = movie.Tags
                });

                if (newCollection != null)
                {
                    movieMetadata.CollectionTmdbId = newCollection.TmdbId;
                    movieMetadata.CollectionTitle = newCollection.Title;
                }
            }
            else
            {
                movieMetadata.CollectionTmdbId = 0;
                movieMetadata.CollectionTitle = null;
            }

            movieMetadata.AlternativeTitles = _alternativeTitleService.UpdateTitles(movieInfo.AlternativeTitles, movieMetadata);

            performerInfo.ForEach(p =>
                    {
                        p.Monitored = false;
                        p.Visibility = PerformerVisibility.Hidden;
                        p.RootFolderPath = _folderService.GetBestRootFolderPath(movie.Path);
                        p.SearchOnAdd = movie.AddOptions?.SearchForMovie ?? false;
                        p.QualityProfileId = movie.QualityProfileId;
                        p.Tags = movie.Tags;
                    });

            var performerList = performerInfo.Where(p => !string.IsNullOrWhiteSpace(p.ForeignId)).ToList();
            _performerService.AddPerformers(performerList, true);

            // Reset flattened performer lists before repopulating
            movieMetadata.PerformerForeignIds = new List<string>();
            movieMetadata.PerformerNames = new List<string>();

            // Update the flattened performer lists on the movie metadata
            performerList.ForEach(performer => movieMetadata.PerformerForeignIds.Add(performer.ForeignId));

            creditInfo.ForEach(credit => movieMetadata.PerformerNames.Add(credit.PersonName));

            _movieMetadataService.Upsert(movieMetadata);
            _creditService.UpdateCredits(creditInfo, movieMetadata);

            movie.MovieMetadata = movieMetadata;

            var movieFolderExists = _diskProvider.FolderExists(movie.Path);
            if (!movie.HasFile && !movieFolderExists)
            {
                var path = movie.Path;
                movie.Path = _buildMoviePaths.BuildPath(movie, false);
                if (path != movie.Path)
                {
                    _logger.ProgressInfo("Updating path for {0} to {1}", movie.Title, movie.Path);
                    _movieService.UpdateMovie(movie);
                }
            }
            else if (_configService.AutoRenameFolders)
            {
                var renameMovieFilePreviews = _renameMovieFileService.GetRenamePreviews(new List<int> { movie.Id });
                if (renameMovieFilePreviews.Any())
                {
                    var files = new List<int>();

                    foreach (var renameMovieFilePreview in renameMovieFilePreviews)
                    {
                        files.Add(renameMovieFilePreview.MovieFileId);
                    }

                    _commandQueueManager.Push(new RenameFilesCommand(movie.Id, files));
                }
            }

            _logger.Debug("Finished movie metadata refresh for {0}", movieMetadata.Title);

            if (publishUpdated)
            {
                _eventAggregator.PublishEvent(new MovieUpdatedEvent(movie));
            }

            return movie;
        }

        private Tuple<MovieMetadata, Studio, List<Performer>, List<Credit>> GetMetadata(Movie movie)
        {
            if (movie.MovieMetadata.Value != null)
            {
                if (movie.MovieMetadata.Value.MetadataSource == MetadataSource.Tmdb)
                {
                    return _movieInfo.GetMovieInfo(movie.TmdbId);
                }
                else if (movie.MovieMetadata.Value.MetadataSource == MetadataSource.TpdbMovie)
                {
                    return _movieInfo.GetTpdbMovieInfo(movie.TpdbId);
                }
                else if (movie.MovieMetadata.Value.MetadataSource == MetadataSource.TpdbJav)
                {
                    return _movieInfo.GetJavInfo(movie.ForeignId);
                }
                else if (movie.MovieMetadata.Value.MetadataSource is MetadataSource.Stash or MetadataSource.TpdbScene)
                {
                    return _movieInfo.GetSceneInfo(movie.ForeignId);
                }
            }

            if (int.TryParse(movie.ForeignId, out var tmdbId))
            {
                return _movieInfo.GetMovieInfo(tmdbId);
            }
            else if (movie.TmdbId > 0)
            {
                return _movieInfo.GetMovieInfo(movie.TmdbId);
            }
            else if (movie.TpdbId.IsNotNullOrWhiteSpace())
            {
                return _movieInfo.GetTpdbMovieInfo(movie.TpdbId);
            }
            else if (movie.ForeignId.StartsWith("tpdbid:"))
            {
                return _movieInfo.GetTpdbMovieInfo(movie.ForeignId.Replace("tpdbid:", ""));
            }
            else
            {
                return _movieInfo.GetSceneInfo(movie.ForeignId);
            }
        }

        private void ScanMovies(List<int> movieIds)
        {
            if (movieIds.Empty())
            {
                return;
            }

            try
            {
                // A copy, as QueueScan clears the list after a batch
                _diskScanService.Scan(movieIds.ToList());
            }
            catch (Exception e)
            {
                _logger.Error(e, "Couldn't rescan {0} movies", movieIds.Count);
            }
        }

        // Scanned in batches, so a long refresh doesn't hold every scan until it ends
        private void QueueScan(List<int> scanIds, int movieId)
        {
            scanIds.Add(movieId);

            if (scanIds.Count >= ScanBatchSize)
            {
                ScanMovies(scanIds);
                scanIds.Clear();
            }
        }

        private void UpdateTags(Movie movie, bool isNew)
        {
            if (isNew)
            {
                _logger.Trace("Skipping tag update for {0}. Reason: New movie", movie);
                return;
            }

            var tagsUpdated = _movieService.UpdateTags(movie);

            if (tagsUpdated)
            {
                _movieService.UpdateMovie(movie);
            }
        }

        public void RefreshNewScenes(List<Movie> movies)
        {
            RefreshNewScenes(movies, true);
        }

        public void RefreshNewScenes(List<Movie> movies, bool rescan)
        {
            var scanIds = new List<int>();
            var coverIds = new List<int>();

            try
            {
                foreach (var scene in movies)
                {
                    try
                    {
                        var movie = RefreshMovieInfo(scene.Id, publishUpdated: false);
                        ScanNewScene(movie, scanIds, rescan);
                        if (movie.KeepsArtwork && _configService.DefaultDownloadSceneCovers)
                        {
                            coverIds.Add(scene.Id);
                        }
                    }
                    catch (MovieNotFoundException e)
                    {
                        _logger.Error(e, "Movie '{0}' was not found upstream, it may have been removed.", scene);
                    }
                    catch (Exception e)
                    {
                        _logger.Error(e, "Couldn't refresh info for {0}", scene);

                        // Same as Execute: a failed refresh still gets its rescan, so search on add
                        // and clearing AddOptions happen.
                        var fallbackMovie = _movieService.GetMovie(scene.Id);
                        ScanNewScene(fallbackMovie, scanIds, rescan);
                        if (fallbackMovie.KeepsArtwork && _configService.DefaultDownloadSceneCovers)
                        {
                            coverIds.Add(scene.Id);
                        }
                    }
                }
            }
            finally
            {
                // Queued first so a failing scan can't skip it; the queue call never throws for a migration gate failure.
                if (coverIds.Count > 0)
                {
                    _queueNewMovieCovers.QueueNewMovieCovers(coverIds);
                }

                // Items already refreshed still get their scan (search on add, AddOptions) if the loop throws
                ScanMovies(scanIds);
            }
        }

        private void ScanNewScene(Movie movie, List<int> scanIds, bool rescan)
        {
            // The caller linked the file itself; the skip event still clears AddOptions
            if (!rescan)
            {
                _eventAggregator.PublishEvent(new MovieScanSkippedEvent(movie, MovieScanSkippedReason.FileLinkedInPlace));

                return;
            }

            // A studio's scenes share one folder, so scanning each new scene re-reads that whole folder every time.
            // The migration links its files itself; the skip event still clears AddOptions.
            if (_migrationGate.AutomationPaused)
            {
                _eventAggregator.PublishEvent(new MovieScanSkippedEvent(movie, MovieScanSkippedReason.MigrationInProgress));

                return;
            }

            // A new scene is always rescanned, so the RescanAfterRefresh filter has nothing to decide.
            QueueScan(scanIds, movie.Id);
        }

        public void Execute(RefreshMovieCommand message)
        {
            _eventAggregator.PublishEvent(new MovieRefreshStartingEvent(message.Trigger == CommandTrigger.Manual));

            var scanIds = new List<int>();

            try
            {
                RefreshMovies(message, scanIds);
            }
            finally
            {
                // Items already refreshed still get their scan (search on add, AddOptions) if the loop throws
                ScanMovies(scanIds);
            }

            _eventAggregator.PublishEvent(new MovieRefreshCompleteEvent());
        }

        private void RefreshMovies(RefreshMovieCommand message, List<int> scanIds)
        {
            var trigger = message.Trigger;
            var isNew = message.IsNewMovie;

            if (message.MovieIds.Any())
            {
                foreach (var movieId in message.MovieIds)
                {
                    message.CancellationToken.ThrowIfCancellationRequested();

                    var movie = _movieService.GetMovie(movieId);

                    try
                    {
                        movie = RefreshMovieInfo(movieId);
                        UpdateTags(movie, isNew);

                        if (_rescanAfterRefreshFilter.ShouldRescan(movie, isNew, trigger))
                        {
                            QueueScan(scanIds, movie.Id);
                        }
                    }
                    catch (OperationCanceledException) when (message.CancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (MovieNotFoundException e)
                    {
                        _logger.Error(e, "Movie '{0}' (TMDb {1}) was not found, it may have been removed from The Movie Database.", movie.Title, movie.ForeignId);

                        // Mark the result as indeterminate so it's not marked as a full success,
                        // but we can still process the remaining movies.
                        _commandResultReporter.Report(CommandResult.Indeterminate);
                    }
                    catch (Exception e)
                    {
                        _logger.Error(e, "Couldn't refresh info for {0}", movie);
                        UpdateTags(movie, isNew);

                        if (_rescanAfterRefreshFilter.ShouldRescan(movie, isNew, trigger))
                        {
                            QueueScan(scanIds, movie.Id);
                        }

                        // Mark the result as indeterminate so it's not marked as a full success,
                        // but we can still process the remaining movies.
                        _commandResultReporter.Report(CommandResult.Indeterminate);
                    }
                }
            }
            else
            {
                var updatedMovies = new HashSet<string>();
                var updatedScenes = new HashSet<string>();
                HashSet<string> updatedJav = [];

                if (message.LastStartTime.HasValue && message.LastStartTime.Value.AddDays(14) > DateTime.UtcNow)
                {
                    if (_configService.WhisparrMovieMetadataSource == MovieMetadataType.TMDB)
                    {
                        updatedMovies = _movieInfo.GetChangedMovies(message.LastStartTime.Value).Select(x => x.ToString()).ToHashSet();
                    }
                    else if (_configService.WhisparrMovieMetadataSource == MovieMetadataType.TPDB)
                    {
                        updatedMovies = _movieInfo.GetChangedTpdbMovies(message.LastStartTime.Value).Select(x => x.ToString()).ToHashSet();
                        updatedMovies = updatedMovies.Map(up => up.Insert(0, "tpdbid:")).ToHashSet();
                    }

                    updatedScenes = _movieInfo.GetChangedScenes(message.LastStartTime.Value);

                    if (_javAvailability.IsAvailable())
                    {
                        updatedJav = _movieInfo.GetChangedJav(message.LastStartTime.Value);
                    }
                }

                var movieLists = _movieService.AllMovieIdsOrderByLastInfoSync().Chunk(1000);
                foreach (var movieList in movieLists)
                {
                    message.CancellationToken.ThrowIfCancellationRequested();

                    var allMovie = _movieService.GetMovies(movieList).ToList();

                    foreach (var movie in allMovie)
                    {
                        message.CancellationToken.ThrowIfCancellationRequested();
                        var movieLocal = movie;
                        var isScene = movie.MovieMetadata.Value.ItemType is ItemType.Scene or ItemType.Jav;

                        // JAV ids only add to what refreshes; the scene schedule fallback stays keyed to the scene feed alone.
                        var inChangedList = isScene ? updatedScenes.Contains(movie.ForeignId) || updatedJav.Contains(movie.ForeignId) : updatedMovies.Contains(movie.ForeignId);
                        var noChangedList = isScene ? updatedScenes.Count == 0 : updatedMovies.Count == 0;
                        if ((
                            noChangedList
                            && _checkIfMovieShouldBeRefreshed.ShouldRefresh(movie.MovieMetadata))
                            || inChangedList
                            || message.Trigger == CommandTrigger.Manual)
                        {
                            try
                            {
                                movieLocal = RefreshMovieInfo(movieLocal.Id);
                            }
                            catch (MovieNotFoundException e)
                            {
                                _logger.Error(e, "Item '{0}' (ForeignId {1}) was not found, it may have been removed from the metadata source.", movieLocal.Title, movieLocal.ForeignId);
                                continue;
                            }
                            catch (OperationCanceledException) when (message.CancellationToken.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception e)
                            {
                                _logger.Error(e, "Couldn't refresh info for {0}", movieLocal);
                            }

                            UpdateTags(movieLocal, false);

                            if (_rescanAfterRefreshFilter.ShouldRescan(movieLocal, false, trigger))
                            {
                                QueueScan(scanIds, movieLocal.Id);
                            }
                        }
                        else
                        {
                            _logger.Debug("Skipping refresh of movie: {0}", movieLocal.Title);
                        }
                    }
                }
            }
        }
    }
}
