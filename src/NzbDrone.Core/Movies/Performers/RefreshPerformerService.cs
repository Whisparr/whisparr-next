using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.ImportLists.ImportExclusions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Movies.Performers.Commands;

namespace NzbDrone.Core.Movies.Performers
{
    public class RefreshPerformerService : IExecute<RefreshPerformersCommand>
    {
        private readonly IProvideMovieInfo _movieInfo;
        private readonly IPerformerService _performerService;
        private readonly IAddPerformerService _addPerformerService;
        private readonly IMovieService _movieService;
        private readonly IAddMovieService _addMovieService;
        private readonly ISceneCatalogImporter _sceneCatalogImporter;
        private readonly IConfigService _configService;
        private readonly IJavAvailability _javAvailability;
        private readonly IDiskScanService _diskScanService;
        private readonly IRescanAfterRefreshFilter _rescanAfterRefreshFilter;
        private readonly IImportListExclusionService _importListExclusionService;

        private readonly Logger _logger;

        public RefreshPerformerService(IProvideMovieInfo movieInfo,
                                        IAddPerformerService addPerformerService,
                                        IPerformerService performerService,
                                        IMovieService movieService,
                                        IAddMovieService addMovieService,
                                        ISceneCatalogImporter sceneCatalogImporter,
                                        IConfigService configService,
                                        IJavAvailability javAvailability,
                                        IDiskScanService diskScanService,
                                        IRescanAfterRefreshFilter rescanAfterRefreshFilter,
                                        ImportListExclusionService importListExclusionsService,
                                        Logger logger)
        {
            _movieInfo = movieInfo;
            _performerService = performerService;
            _addPerformerService = addPerformerService;
            _movieService = movieService;
            _addMovieService = addMovieService;
            _sceneCatalogImporter = sceneCatalogImporter;
            _configService = configService;
            _javAvailability = javAvailability;
            _diskScanService = diskScanService;
            _rescanAfterRefreshFilter = rescanAfterRefreshFilter;
            _importListExclusionService = importListExclusionsService;
            _logger = logger;
        }

        private Performer RefreshPerformerInfo(int performerId)
        {
            // Get the movie before updating, that way any changes made to the movie after the refresh started,
            // but before this movie was refreshed won't be lost.
            var performer = _performerService.GetById(performerId);

            _logger.ProgressInfo("Updating info for {0}", performer.Name);

            Performer performerInfo;

            try
            {
                performerInfo = _movieInfo.GetPerformerInfo(performer.ForeignId);
            }
            catch (MovieNotFoundException ex)
            {
                if (performer.Status != PerformerStatus.Deleted)
                {
                    performer.Status = PerformerStatus.Deleted;
                    _performerService.Update(performer);
                    _logger.Debug(ex, "Performer not found on StashDB for {0}", performer);
                }

                throw;
            }

            if (performer.ForeignId != performerInfo.ForeignId)
            {
                _logger.Warn("Performer '{0}' (StashDb: {1}) was replaced with '{2}' (StashDb: {3}), because the original was a duplicate.", performer.Name, performer.ForeignId, performer.Name, performer.ForeignId);
                performer.ForeignId = performerInfo.ForeignId;
            }

            performer.TmdbId = performerInfo.TmdbId;
            performer.TpdbId = performerInfo.TpdbId;
            performer.TpdbNumericId = performerInfo.TpdbNumericId;
            performer.Gender = performerInfo.Gender;
            performer.Age = performerInfo.Age;
            performer.BirthDate = performerInfo.BirthDate;
            performer.DeathDate = performerInfo.DeathDate;
            performer.Ethnicity = performerInfo.Ethnicity;
            performer.Country = performerInfo.Country;
            performer.EyeColor = performerInfo.EyeColor;
            performer.HairColor = performerInfo.HairColor;
            performer.Height = performerInfo.Height;
            performer.CupSize = performerInfo.CupSize;
            performer.BandSize = performerInfo.BandSize;
            performer.WaistSize = performerInfo.WaistSize;
            performer.HipSize = performerInfo.HipSize;
            performer.BreastType = performerInfo.BreastType;
            performer.Tattoos = performerInfo.Tattoos;
            performer.Piercings = performerInfo.Piercings;
            performer.Status = performerInfo.Status;
            performer.CareerStart = performerInfo.CareerStart;
            performer.CareerEnd = performerInfo.CareerEnd;
            performer.Name = performerInfo.Name;
            performer.SortName = performerInfo.SortName;
            performer.Aliases = performerInfo.Aliases;
            performer.CleanName = performerInfo.CleanName;
            performer.Images = performerInfo.Images;
            performer.LastInfoSync = DateTime.UtcNow;
            performer.Status = performerInfo.Status;

            if (performerInfo.MergedIntoId.IsNotNullOrWhiteSpace())
            {
                var mergedPerformer = _performerService.FindByForeignId(performerInfo.MergedIntoId);

                if (mergedPerformer == null)
                {
                    _logger.Info("Performer '{0}' (StashId {1}) was merged into performer (StashId {2}) which is not in the system. Adding performer.", performer.Name, performer.ForeignId, performerInfo.MergedIntoId);

                    var newPerformer = new Performer
                    {
                        ForeignId = performerInfo.MergedIntoId,
                        Monitored = performer.Monitored,
                        WhisparrMonitorNewItems = performer.WhisparrMonitorNewItems,
                        QualityProfileId = performer.QualityProfileId,
                        RootFolderPath = performer.RootFolderPath,
                        SearchOnAdd = performer.SearchOnAdd,
                        Tags = performer.Tags,
                        Visibility = performer.Visibility
                    };

                    _addPerformerService.AddPerformer(newPerformer, true);
                }
            }

            // A null answer keeps the stored value; the next refresh tries again.
            var hasJav = performerInfo.HasJavReported ?? (_javAvailability.IsAvailable() ? _movieInfo.GetPerformerHasJav(performer.ForeignId) : null);

            if (hasJav.HasValue)
            {
                performer.HasJav = hasJav.Value;
            }

            _performerService.Update(performer);

            _logger.Debug("Finished performer metadata refresh for {0}", performer.Name);

            return performer;
        }

        private void SyncPerformerItems(Performer performer, bool syncMovies)
        {
            if (!performer.Monitored && !performer.MoviesMonitored && !performer.JavMonitored)
            {
                return;
            }

            // Chunk the into smaller lists
            var chunkSize = 10;

            // The global master switch overrides the performer's own setting, so
            // turning it off leaves discovery intact but adds works unmonitored
            // and without a search on add.
            var monitorNewItems = _configService.WhisparrMonitorNewItems && performer.WhisparrMonitorNewItems;

            Movie BuildStub(string stashId) => new()
            {
                ForeignId = stashId,
                QualityProfileId = performer.QualityProfileId,
                RootFolderPath = performer.RootFolderPath,
                AddOptions = new AddMovieOptions
                {
                    SearchForMovie = performer.SearchOnAdd && monitorNewItems,
                    AddMethod = AddMovieMethod.Performer
                },
                Monitored = monitorNewItems,
                Tags = performer.Tags
            };

            if (performer.Monitored)
            {
                _sceneCatalogImporter.ImportScenes(
                    performer.Name,
                    cursor => _movieInfo.GetPerformerScenePage(performer.ForeignId, cursor),
                    BuildStub,
                    () => _performerService.FindByForeignId(performer.ForeignId) is { Monitored: true });
            }

            if (performer.JavMonitored && performer.HasJav && _javAvailability.IsAvailable())
            {
                _sceneCatalogImporter.ImportScenes(
                    performer.Name,
                    cursor => _movieInfo.GetPerformerJavPage(performer.ForeignId, cursor),
                    stashId =>
                    {
                        var stub = BuildStub(stashId);
                        stub.MovieMetadata.Value.ItemType = ItemType.Jav;

                        return stub;
                    },
                    () => _performerService.FindByForeignId(performer.ForeignId) is { JavMonitored: true });
            }

            if (performer.MoviesMonitored && syncMovies)
            {
                (List<string> StashdbIds, List<string> TpdbIds, List<int> TmdbIds) performerWork;

                try
                {
                    performerWork = _movieInfo.GetPerformerWorks(performer.ForeignId);
                }
                catch (WebException ex)
                {
                    _logger.Warn(
                        ex,
                        "Unable to refresh works for performer '{0}' ({1}). Skipping performer.",
                        performer.Name,
                        performer.ForeignId);

                    return;
                }

                var moviesAdded = 0;

                if (_configService.WhisparrMovieMetadataSource == MovieMetadataType.TMDB)
                {
                    var tmbdId = 0;
                    var existingMovies = _movieService.AllMovieTmdbIds();
                    var excludedMovies = _importListExclusionService.GetAllExclusions().Select(e => int.TryParse(e.ForeignId, out tmbdId)).Select(e => tmbdId).Where(e => e != 0).ToList();
                    var moviesToAdd = performerWork.TmdbIds.Where(m => !existingMovies.Contains(m)).Where(m => !excludedMovies.Contains(m));

                    if (moviesToAdd.Any())
                    {
                        var movieLists = moviesToAdd.Select(m => new Movie
                        {
                            ForeignId = m.ToString(),
                            TmdbId = m,
                            QualityProfileId = performer.QualityProfileId,
                            RootFolderPath = performer.RootFolderPath,
                            AddOptions = new AddMovieOptions
                            {
                                SearchForMovie = performer.SearchOnAdd && monitorNewItems,
                                AddMethod = AddMovieMethod.Performer
                            },
                            Monitored = monitorNewItems,
                            Tags = performer.Tags
                        }).Chunk(chunkSize);

                        foreach (var movieList in movieLists)
                        {
                            moviesAdded += _addMovieService.AddMovies(movieList.ToList(), true).Count;
                        }
                    }

                    _logger.Info("Synced performer {0} has {1} movies adding {2} and added {3}",
                        performer.Name,
                        performerWork.TmdbIds.Count,
                        moviesToAdd.Count(),
                        moviesAdded);
                }

                if (_configService.WhisparrMovieMetadataSource == MovieMetadataType.TPDB)
                {
                    var existingMovies = _movieService.AllMovieTpdbIds();
                    var excludedMovies = _importListExclusionService.GetAllExclusions().Where(e => e.Type == ImportExclusionType.Movie).Select(e => e.ForeignId).ToList();
                    var moviesToAdd = performerWork.TpdbIds.Where(m => !existingMovies.Contains(m)).Where(m => !excludedMovies.Contains(m));

                    if (moviesToAdd.Any())
                    {
                        var movieLists = moviesToAdd.Select(m => new Movie
                        {
                            ForeignId = $"tpdbid:{m}",
                            TpdbId = m,
                            QualityProfileId = performer.QualityProfileId,
                            RootFolderPath = performer.RootFolderPath,
                            AddOptions = new AddMovieOptions
                            {
                                SearchForMovie = performer.SearchOnAdd && monitorNewItems,
                                AddMethod = AddMovieMethod.Performer
                            },
                            Monitored = monitorNewItems,
                            Tags = performer.Tags
                        }).Chunk(chunkSize);

                        foreach (var movieList in movieLists)
                        {
                            moviesAdded += _addMovieService.AddMovies(movieList.ToList(), true).Count;
                        }
                    }

                    _logger.Info("Synced performer {0} has {1} movies adding {2} and added {3}",
                        performer.Name,
                        performerWork.TpdbIds.Count,
                        moviesToAdd.Count(),
                        moviesAdded);
                }
            }
        }

        private void ScanItems(List<int> scanIds, bool manual)
        {
            if (scanIds.Count == 0)
            {
                return;
            }

            try
            {
                _diskScanService.Scan(scanIds, manual);
            }
            catch (Exception e)
            {
                _logger.Error(e, "Couldn't rescan {0} item(s)", scanIds.Count);
            }
        }

        public void Execute(RefreshPerformersCommand message)
        {
            // Decided once per refresh, so the reason is logged once rather than for every performer.
            var syncMovies = !TpdbMovieSync.IsBlocked(_configService);

            if (!syncMovies)
            {
                _logger.Info(TpdbMovieSync.NeedsTpdbMovieSourceMessage);
            }

            if (message.PerformerIds.Any())
            {
                // Collected across performers and scanned once, so a studio folder they share is listed once
                var scanIds = new List<int>();

                try
                {
                    foreach (var performerId in message.PerformerIds)
                    {
                        message.CancellationToken.ThrowIfCancellationRequested();

                        var performer = _performerService.GetById(performerId);
                        var items = _movieService.GetByPerformerForeignId(performer.ForeignId);
                        var trigger = message.Trigger;
                        var isNew = false;

                        try
                        {
                            performer = RefreshPerformerInfo(performerId);
                        }
                        catch (OperationCanceledException) when (message.CancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception e)
                        {
                            _logger.Error(e, "Couldn't refresh info for {0}", performer.Name);
                        }

                        // Taken before sync, since syncing adds new movies that scan themselves
                        scanIds.AddRange(items
                            .Where(movieItem => _rescanAfterRefreshFilter.ShouldRescan(movieItem, isNew, trigger))
                            .Select(movieItem => movieItem.Id));

                        // The scene import and GetPerformerWorks both let HTTP errors propagate
                        // (HttpException, or MovieNotFoundException on a 404). Without this,
                        // either one drops every performer the user selected after the one that failed.
                        try
                        {
                            SyncPerformerItems(performer, syncMovies);
                        }
                        catch (OperationCanceledException) when (message.CancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception e)
                        {
                            _logger.Error(e, "Couldn't sync items for {0}", performer.Name);
                        }
                    }
                }
                finally
                {
                    ScanItems(scanIds, message.Trigger == CommandTrigger.Manual);
                }
            }
            else
            {
                var performerIdChunks = _performerService.AllPerformerIdsByLastInfoSync().Chunk(1000);
                var updatePerformers = new HashSet<string>();

                if (message.LastStartTime.HasValue && message.LastStartTime.Value.AddDays(14) > DateTime.UtcNow)
                {
                    updatePerformers = _movieInfo.GetChangedPerformers(message.LastStartTime.Value);
                }

                foreach (var chunk in performerIdChunks)
                {
                    message.CancellationToken.ThrowIfCancellationRequested();

                    foreach (var performer in _performerService.GetPerformers(chunk))
                    {
                        message.CancellationToken.ThrowIfCancellationRequested();

                        try
                        {
                            if ((updatePerformers.Count == 0 && performer.LastInfoSync < DateTime.UtcNow.AddDays(-14)) ||
                                updatePerformers.Contains(performer.ForeignId) ||
                                message.Trigger == CommandTrigger.Manual)
                            {
                                RefreshPerformerInfo(performer.Id);
                            }

                            SyncPerformerItems(performer, syncMovies);
                        }
                        catch (MovieNotFoundException ex)
                        {
                            _logger.Error(ex, "Performer '{0}' (StashDb {1}) was not found, it may have been removed from The Movie Database.", performer.Name, performer.ForeignId);
                        }
                        catch (OperationCanceledException) when (message.CancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception e)
                        {
                            _logger.Error(e, "Couldn't refresh info for {0}", performer.Name);
                        }
                    }
                }
            }
        }
    }
}
