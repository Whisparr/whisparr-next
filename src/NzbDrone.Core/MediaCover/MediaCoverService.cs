using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using NLog;
using NzbDrone.Common;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.LegacyMigration;
using NzbDrone.Core.LegacyMigration.Events;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Movies.Performers.Events;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.Movies.Studios.Events;

namespace NzbDrone.Core.MediaCover
{
    public interface IMapCoversToLocal
    {
        void ConvertToLocalUrls(int movieId, IEnumerable<MediaCover> covers, DateTime? added = null);
        void ConvertToLocalPerformerUrls(int performerId, IEnumerable<MediaCover> covers, DateTime? added = null);
        void DeleteMovieCovers(int movieId, IEnumerable<MediaCoverTypes> coverTypes);

        /// <summary>Purges covers of movies that lost artwork and queues those that gained it, keyed on the pre-edit KeepsArtwork.</summary>
        void ConvergeMovieCovers(IReadOnlyDictionary<int, bool> keptArtworkBefore, IEnumerable<Movie> movies);

        /// <summary>Purges covers of studios that lost artwork, keyed on the pre-edit KeepsArtwork. Gained artwork downloads on the update event.</summary>
        void ConvergeStudioCovers(IReadOnlyDictionary<int, bool> keptArtworkBefore, IEnumerable<Studio> studios);

        /// <summary>Purges covers of performers that lost artwork, keyed on the pre-edit KeepsArtwork. Gained artwork downloads on the update event.</summary>
        void ConvergePerformerCovers(IReadOnlyDictionary<int, bool> keptArtworkBefore, IEnumerable<Performer> performers);
        void ConvertToLocalStudioUrls(int studioId, IEnumerable<MediaCover> covers, DateTime? added = null);
        string GetMovieCoverPath(int movieId, MediaCoverTypes coverType, int? height = null);
        string GetPerformerCoverPath(int performerId, MediaCoverTypes coverType, int? height = null);
        string GetStudioCoverPath(int studioId, MediaCoverTypes coverType, int? height = null);
    }

    public class MediaCoverService :
        IHandle<MovieUpdatedEvent>,
        IHandle<ApplicationStartedEvent>,
        IHandle<ApplicationShutdownRequested>,
        IHandle<LegacyMigrationCompletedEvent>,
        IHandleAsync<PerformerUpdatedEvent>,
        IHandleAsync<StudioUpdatedEvent>,
        IHandleAsync<MoviesDeletedEvent>,
        IHandleAsync<PerformersDeletedEvent>,
        IHandleAsync<StudiosDeletedEvent>,
        IHandle<MovieEditedEvent>,
        IMapCoversToLocal,
        IQueueNewMovieCovers
    {
        internal const int MovieCoverQueueCapacity = 100;

        private const string DefaultStudioCoverExtension = ".jpg";
        private const string CoverDownloadFailedMessage = "Couldn't download media cover for {0}.";

        private static readonly MediaCoverTypes[] AllCoverTypes = Enum.GetValues<MediaCoverTypes>().Where(t => t != MediaCoverTypes.Unknown).ToArray();

        // Covers are downloaded asynchronously after the item is added, so for a while the URL we
        // hand out points at a file that is not on disk yet. Only newly added items are checked;
        // after this window the cover is assumed present rather than paying a stat per request.
        private static readonly TimeSpan CoverExistsCheckWindow = TimeSpan.FromDays(1);

        private static readonly Regex ResizedImageUrlRegex = new Regex(@"^(?<dir>https?://cdn\.theporndb\.net/.+/)c/(?<name>[^/]+)-(?:large|medium|small)(?<ext>\.[a-z0-9]+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled,
            RegexDefaults.Timeout);

        // Resizing is CPU bound, so limit the number of concurrent resizing tasks
        private static SemaphoreSlim _semaphore = new SemaphoreSlim((int)Math.Ceiling(Environment.ProcessorCount / 2.0));

        private readonly IMediaCoverProxy _mediaCoverProxy;
        private readonly IImageResizer _resizer;
        private readonly IHttpClient _httpClient;
        private readonly IDiskProvider _diskProvider;
        private readonly ICoverExistsSpecification _coverExistsSpecification;
        private readonly IConfigFileProvider _configFileProvider;
        private readonly IConfigService _configService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IMovieService _movieService;
        private readonly ILegacyMigrationGate _migrationGate;
        private readonly Logger _logger;

        private readonly object _movieCoverQueueLock;
        private readonly Queue<int> _movieCoverQueue;

        // Ids of newly added movies whose covers are known to be missing. Unbounded and id-only, so
        // a bulk add never blocks its caller; workers drain it after the update queue is empty.
        private readonly Queue<int> _newMovieCoverBacklog;
        private readonly HashSet<int> _newMovieCoverBacklogIds;
        private readonly Dictionary<int, PendingMovieCover> _pendingMovieCovers;

        // Retain admitted sequence high-water marks while needed to reject older producers.
        // Movie deletion purges idle marks and keeps only temporary tombstones for
        // producers or workers that entered before the deletion event.
        private readonly Dictionary<int, long> _movieCoverHighWaterSequences;
        private readonly Dictionary<int, int> _movieCoverProducerCounts;
        private readonly Dictionary<int, int> _activeMovieCoverWorkerCounts;
        private readonly HashSet<int> _deletedMovieCoversWithActiveWork;
        private readonly SemaphoreSlim _queuedMovieCovers;
        private readonly SemaphoreSlim _movieCoverQueueSlots;
        private readonly int _movieCoverWorkerCount;
        private readonly List<Thread> _movieCoverWorkers;

        private readonly ICached<bool> _coverExistsCache;
        private readonly string _coverRootFolder;

        private readonly CancellationTokenSource _movieCoverIntakeCancellation;

        private TimeSpan _movieCoverShutdownTimeout = TimeSpan.FromSeconds(5);
        private MovieCoverLifecycleState _movieCoverLifecycleState;
        private long _movieCoverSequence;
        private int _movieCoverBlockedProducerCount;

        public MediaCoverService(IMediaCoverProxy mediaCoverProxy,
                                 IImageResizer resizer,
                                 IHttpClient httpClient,
                                 IDiskProvider diskProvider,
                                 IAppFolderInfo appFolderInfo,
                                 ICoverExistsSpecification coverExistsSpecification,
                                 IConfigFileProvider configFileProvider,
                                 IConfigService configService,
                                 IEventAggregator eventAggregator,
                                 IMovieService movieService,
                                 ILegacyMigrationGate migrationGate,
                                 ICacheManager cacheManager,
                                 Logger logger)
        {
            _movieService = movieService;
            _migrationGate = migrationGate;
            _mediaCoverProxy = mediaCoverProxy;
            _resizer = resizer;
            _httpClient = httpClient;
            _diskProvider = diskProvider;
            _coverExistsSpecification = coverExistsSpecification;
            _configFileProvider = configFileProvider;
            _configService = configService;
            _eventAggregator = eventAggregator;
            _logger = logger;

            _coverExistsCache = cacheManager.GetCache<bool>(GetType(), "coverExists");
            _coverRootFolder = appFolderInfo.GetMediaCoverPath();

            _movieCoverWorkerCount = MovieCoverWorkerCount;
            _movieCoverQueueLock = new object();
            _movieCoverQueue = new Queue<int>();
            _newMovieCoverBacklog = new Queue<int>();
            _newMovieCoverBacklogIds = new HashSet<int>();
            _pendingMovieCovers = new Dictionary<int, PendingMovieCover>();
            _movieCoverHighWaterSequences = new Dictionary<int, long>();
            _movieCoverProducerCounts = new Dictionary<int, int>();
            _activeMovieCoverWorkerCounts = new Dictionary<int, int>();
            _deletedMovieCoversWithActiveWork = new HashSet<int>();
            _queuedMovieCovers = new SemaphoreSlim(0);
            _movieCoverQueueSlots = new SemaphoreSlim(MovieCoverQueueCapacity, MovieCoverQueueCapacity);
            _movieCoverWorkers = new List<Thread>();
            _movieCoverIntakeCancellation = new CancellationTokenSource();
            MovieCoverQueueTest = new MovieCoverQueueTestSeam(this);
        }

        private enum MovieCoverLifecycleState
        {
            NotStarted,
            Running,
            Stopping,
            Stopped
        }

        internal static int MovieCoverWorkerCount => (int)Math.Ceiling(Environment.ProcessorCount / 2.0);

        internal MovieCoverQueueTestSeam MovieCoverQueueTest { get; }

        public string GetMovieCoverPath(int movieId, MediaCoverTypes coverType, int? height = null)
        {
            var heightSuffix = height.HasValue ? "-" + height.ToString() : "";

            return Path.Combine(GetMovieCoverPath(movieId), coverType.ToString().ToLowerInvariant() + heightSuffix + GetExtension(coverType));
        }

        public string GetPerformerCoverPath(int performerId, MediaCoverTypes coverType, int? height = null)
        {
            var heightSuffix = height.HasValue ? "-" + height.ToString() : "";

            return Path.Combine(GetPerformerCoverPath(performerId), coverType.ToString().ToLowerInvariant() + heightSuffix + GetExtension(coverType));
        }

        public string GetStudioCoverPath(int studioId, MediaCoverTypes coverType, int? height = null)
        {
            var heightSuffix = height.HasValue ? "-" + height.ToString() : "";

            return Path.Combine(GetStudioCoverPath(studioId), coverType.ToString().ToLowerInvariant() + heightSuffix + GetExtension(coverType));
        }

        public void DeleteMovieCovers(int movieId, IEnumerable<MediaCoverTypes> coverTypes)
        {
            foreach (var coverType in coverTypes)
            {
                var mainPath = GetMovieCoverPath(movieId, coverType);
                var paths = new List<string> { mainPath, mainPath + CoverAlreadyExistsSpecification.SourceExtension };
                paths.AddRange(GetResizeHeights(coverType).Select(height => GetMovieCoverPath(movieId, coverType, height)));

                foreach (var path in paths)
                {
                    _coverExistsCache.Remove(path);

                    if (_diskProvider.FileExists(path))
                    {
                        _diskProvider.DeleteFile(path);
                    }
                }
            }
        }

        public void ConvertToLocalUrls(int movieId, IEnumerable<MediaCover> covers, DateTime? added = null)
        {
            if (movieId == 0)
            {
                // Movie isn't in Whisparr yet, map via a proxy to circumvent referrer issues
                foreach (var mediaCover in covers)
                {
                    mediaCover.Url = _mediaCoverProxy.RegisterUrl(mediaCover.RemoteUrl);
                }

                return;
            }

            var checkExists = IsRecentlyAdded(added);
            var mapped = new HashSet<MediaCoverTypes>();

            foreach (var mediaCover in covers)
            {
                if (mediaCover.CoverType == MediaCoverTypes.Unknown)
                {
                    continue;
                }

                // Only the first cover of each type is on disk (see EnsureCovers); a later one would
                // be served the first one's file
                if (!mapped.Add(mediaCover.CoverType))
                {
                    mediaCover.Url = mediaCover.RemoteUrl;
                    continue;
                }

                mediaCover.Url = $"{_configFileProvider.UrlBase}/MediaCover/movie/{movieId}/{mediaCover.CoverType.ToString().ToLowerInvariant()}{GetExtension(mediaCover.CoverType)}";

                AppendCacheBuster(mediaCover, checkExists ? GetMovieCoverPath(movieId, mediaCover.CoverType) : null);
            }
        }

        public void ConvertToLocalPerformerUrls(int performerId, IEnumerable<MediaCover> covers, DateTime? added = null)
        {
            if (performerId == 0)
            {
                // Performer isn't in Whisparr yet, map via a proxy to circumvent referrer issues
                foreach (var mediaCover in covers)
                {
                    mediaCover.Url = _mediaCoverProxy.RegisterUrl(mediaCover.RemoteUrl);
                }

                return;
            }

            var checkExists = IsRecentlyAdded(added);

            foreach (var mediaCover in covers)
            {
                if (mediaCover.CoverType == MediaCoverTypes.Unknown)
                {
                    continue;
                }

                mediaCover.Url = $"{_configFileProvider.UrlBase}/MediaCover/performer/{performerId}/{mediaCover.CoverType.ToString().ToLowerInvariant()}{GetExtension(mediaCover.CoverType)}";

                AppendCacheBuster(mediaCover, checkExists ? GetPerformerCoverPath(performerId, mediaCover.CoverType) : null);
            }
        }

        public void ConvertToLocalStudioUrls(int studioId, IEnumerable<MediaCover> covers, DateTime? added = null)
        {
            if (studioId == 0)
            {
                // Studio isn't in Whisparr yet, map via a proxy to circumvent referrer issues
                foreach (var mediaCover in covers)
                {
                    mediaCover.Url = _mediaCoverProxy.RegisterUrl(mediaCover.RemoteUrl);
                }

                return;
            }

            // Studio covers are written with an extension taken from the download's Content-Type
            // rather than from the cover type, so the folder has to be read to find out which.
            var extension = GetStudioCoverExtension(studioId);
            var checkExists = IsRecentlyAdded(added);

            foreach (var mediaCover in covers)
            {
                if (mediaCover.CoverType == MediaCoverTypes.Unknown)
                {
                    continue;
                }

                mediaCover.Url = $"{_configFileProvider.UrlBase}/MediaCover/studio/{studioId}/{mediaCover.CoverType.ToString().ToLowerInvariant()}{extension}";

                AppendCacheBuster(mediaCover, checkExists ? Path.Combine(GetStudioCoverPath(studioId), mediaCover.CoverType.ToString().ToLowerInvariant() + extension) : null);
            }
        }

        public void Handle(MovieUpdatedEvent message)
        {
            var sequence = Interlocked.Increment(ref _movieCoverSequence);
            CancellationToken intakeCancellation;

            lock (_movieCoverQueueLock)
            {
                if (_movieCoverLifecycleState != MovieCoverLifecycleState.Running)
                {
                    _logger.Debug("Ignoring movie cover update for {0} because the media cover queue is stopping", message.Movie.Id);
                    return;
                }

                if (_deletedMovieCoversWithActiveWork.Contains(message.Movie.Id))
                {
                    return;
                }

                if (!message.Movie.KeepsArtwork)
                {
                    return;
                }

                if (_movieCoverHighWaterSequences.TryGetValue(message.Movie.Id, out var highWaterSequence) && sequence <= highWaterSequence)
                {
                    return;
                }

                if (_pendingMovieCovers.TryGetValue(message.Movie.Id, out var pending))
                {
                    if (sequence > pending.Sequence)
                    {
                        _pendingMovieCovers[message.Movie.Id] = new PendingMovieCover(message.Movie, sequence);
                        _movieCoverHighWaterSequences[message.Movie.Id] = sequence;
                    }

                    return;
                }

                _movieCoverHighWaterSequences[message.Movie.Id] = sequence;
                _movieCoverProducerCounts[message.Movie.Id] = _movieCoverProducerCounts.GetValueOrDefault(message.Movie.Id) + 1;
                intakeCancellation = _movieCoverIntakeCancellation.Token;
            }

            try
            {
                Interlocked.Increment(ref _movieCoverBlockedProducerCount);

                try
                {
                    _movieCoverQueueSlots.Wait(intakeCancellation);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                finally
                {
                    Interlocked.Decrement(ref _movieCoverBlockedProducerCount);
                }

                MovieCoverQueueTest.InvokeSlotAcquired(message.Movie, sequence);

                lock (_movieCoverQueueLock)
                {
                    if (_movieCoverLifecycleState != MovieCoverLifecycleState.Running)
                    {
                        _movieCoverQueueSlots.Release();
                        return;
                    }

                    if (_movieCoverHighWaterSequences.TryGetValue(message.Movie.Id, out var highWaterSequence) && sequence < highWaterSequence)
                    {
                        _movieCoverQueueSlots.Release();
                        return;
                    }

                    if (_pendingMovieCovers.TryGetValue(message.Movie.Id, out var pending))
                    {
                        if (sequence > pending.Sequence)
                        {
                            _pendingMovieCovers[message.Movie.Id] = new PendingMovieCover(message.Movie, sequence);
                            _movieCoverHighWaterSequences[message.Movie.Id] = sequence;
                        }

                        _movieCoverQueueSlots.Release();
                        return;
                    }

                    _pendingMovieCovers.Add(message.Movie.Id, new PendingMovieCover(message.Movie, sequence));
                    _movieCoverHighWaterSequences[message.Movie.Id] = sequence;
                    _movieCoverQueue.Enqueue(message.Movie.Id);
                    _queuedMovieCovers.Release();
                }
            }
            finally
            {
                lock (_movieCoverQueueLock)
                {
                    var producerCount = _movieCoverProducerCounts[message.Movie.Id] - 1;
                    if (producerCount == 0)
                    {
                        _movieCoverProducerCounts.Remove(message.Movie.Id);

                        if (!_activeMovieCoverWorkerCounts.ContainsKey(message.Movie.Id) &&
                            _deletedMovieCoversWithActiveWork.Contains(message.Movie.Id))
                        {
                            ClearDeletedMovieCoverState(message.Movie.Id);
                        }
                    }
                    else
                    {
                        _movieCoverProducerCounts[message.Movie.Id] = producerCount;
                    }
                }
            }
        }

        public void QueueNewMovieCovers(IEnumerable<int> movieIds)
        {
            lock (_movieCoverQueueLock)
            {
                if (_movieCoverLifecycleState != MovieCoverLifecycleState.Running)
                {
                    _logger.Debug("Ignoring new movie covers because the media cover queue is not running");
                    return;
                }

                // One permit per id added and none for a duplicate. The migration gate isn't read here: a worker
                // woken while the migration runs drops the wake-up, and the completion handler releases them again.
                // Never touches the slot semaphore, so this can't block behind a full update queue.
                foreach (var movieId in movieIds)
                {
                    if (_newMovieCoverBacklogIds.Add(movieId))
                    {
                        _newMovieCoverBacklog.Enqueue(movieId);
                        _queuedMovieCovers.Release();
                    }
                }
            }
        }

        public void Handle(LegacyMigrationCompletedEvent message)
        {
            // The backlog is held for the whole migration, so nothing it added has covers yet. A restart drops the
            // held ids and a resumed migration doesn't add those scenes again, so the database is the record of
            // what to fetch. Read outside the lock; a failed read still releases what's held in memory.
            var addedIds = new List<int>();

            if (message.StartedAt.HasValue)
            {
                try
                {
                    addedIds = _movieService.AllMovieIdsAddedSince(message.StartedAt.Value);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Couldn't read the items added by the migration, only covers queued since the last start will be fetched");
                }
            }

            // MarkCompleted is the only path that unpauses the gate, so this handler is the only resume point.
            lock (_movieCoverQueueLock)
            {
                if (_movieCoverLifecycleState != MovieCoverLifecycleState.Running)
                {
                    return;
                }

                foreach (var movieId in addedIds)
                {
                    if (_newMovieCoverBacklogIds.Add(movieId))
                    {
                        _newMovieCoverBacklog.Enqueue(movieId);
                    }
                }

                // Replaces the wake-ups the workers used up while the backlog was held.
                if (_newMovieCoverBacklog.Count > 0)
                {
                    _queuedMovieCovers.Release(_newMovieCoverBacklog.Count);
                }
            }
        }

        public void Handle(ApplicationStartedEvent message)
        {
            lock (_movieCoverQueueLock)
            {
                if (_movieCoverLifecycleState != MovieCoverLifecycleState.NotStarted)
                {
                    return;
                }

                _movieCoverLifecycleState = MovieCoverLifecycleState.Running;

                _logger.Info("Starting {0} media cover workers with a queue capacity of {1}", _movieCoverWorkerCount, MovieCoverQueueCapacity);

                for (var i = 0; i < _movieCoverWorkerCount; i++)
                {
                    var thread = new Thread(ProcessMovieCoverQueue)
                    {
                        IsBackground = true,
                        Name = $"MediaCover-{i + 1}"
                    };

                    _movieCoverWorkers.Add(thread);
                    thread.Start();
                }
            }
        }

        public void Handle(ApplicationShutdownRequested message)
        {
            Thread[] workers;
            int abandonedMovieCovers;

            lock (_movieCoverQueueLock)
            {
                if (_movieCoverLifecycleState != MovieCoverLifecycleState.Running)
                {
                    return;
                }

                _movieCoverLifecycleState = MovieCoverLifecycleState.Stopping;
                _movieCoverIntakeCancellation.Cancel();
                _movieCoverIntakeCancellation.Dispose();
                workers = _movieCoverWorkers.ToArray();
                abandonedMovieCovers = _pendingMovieCovers.Count;
                _movieCoverQueue.Clear();
                _pendingMovieCovers.Clear();
                _movieCoverHighWaterSequences.Clear();
            }

            if (abandonedMovieCovers > 0)
            {
                _movieCoverQueueSlots.Release(abandonedMovieCovers);
            }

            _queuedMovieCovers.Release(workers.Length);

            var shutdownTimer = Stopwatch.StartNew();
            var allWorkersStopped = true;

            foreach (var worker in workers)
            {
                var remaining = _movieCoverShutdownTimeout - shutdownTimer.Elapsed;

                if (remaining <= TimeSpan.Zero || !worker.Join(remaining))
                {
                    allWorkersStopped = false;
                    break;
                }
            }

            if (allWorkersStopped)
            {
                lock (_movieCoverQueueLock)
                {
                    _movieCoverWorkers.Clear();
                    _movieCoverLifecycleState = MovieCoverLifecycleState.Stopped;
                }
            }
            else
            {
                lock (_movieCoverQueueLock)
                {
                    ReconcileShutdown();
                }

                _logger.Warn("Media cover shutdown deadline elapsed with {0} worker(s) still running", workers.Count(v => v.IsAlive));
            }
        }

        public void HandleAsync(MovieUpdatedEvent message)
        {
            // Artwork-less movies were already purged when they lost artwork (see ConvergeMovieCovers),
            // so a refresh only has to skip the download; EnsureCovers does that.
            var updated = EnsureCovers(message.Movie);
            _eventAggregator.PublishEvent(new MediaCoversUpdatedEvent(message.Movie, updated));
        }

        // Single edits don't publish MovieUpdatedEvent, so converge covers here.
        public void Handle(MovieEditedEvent message)
        {
            ConvergeMovieCovers(new Dictionary<int, bool> { { message.Movie.Id, message.OldMovie.KeepsArtwork } }, new[] { message.Movie });
        }

        // Only movies whose artwork state actually flipped touch the cover queue: queuing every
        // edited movie would stall bulk saves behind the bounded queue and re-fire downstream handlers.
        public void ConvergeMovieCovers(IReadOnlyDictionary<int, bool> keptArtworkBefore, IEnumerable<Movie> movies)
        {
            var gained = new List<int>();

            foreach (var movie in movies)
            {
                var before = keptArtworkBefore.TryGetValue(movie.Id, out var kept) && kept;

                if (before == movie.KeepsArtwork)
                {
                    continue;
                }

                if (movie.KeepsArtwork)
                {
                    gained.Add(movie.Id);
                }
                else
                {
                    DeleteMovieCovers(movie.Id, AllCoverTypes);
                }
            }

            if (gained.Count > 0)
            {
                QueueNewMovieCovers(gained);
            }
        }

        public void ConvergeStudioCovers(IReadOnlyDictionary<int, bool> keptArtworkBefore, IEnumerable<Studio> studios)
        {
            foreach (var studio in studios.Where(s => LostArtwork(keptArtworkBefore, s.Id, s.KeepsArtwork)))
            {
                DeleteStudioCovers(studio);
            }
        }

        public void ConvergePerformerCovers(IReadOnlyDictionary<int, bool> keptArtworkBefore, IEnumerable<Performer> performers)
        {
            foreach (var performer in performers.Where(p => LostArtwork(keptArtworkBefore, p.Id, p.KeepsArtwork)))
            {
                DeletePerformerCovers(performer);
            }
        }

        public void HandleAsync(PerformerUpdatedEvent message)
        {
            // Hidden performers are purged here, as they were before the covers setting existed. Turning
            // covers off is purged where it changes (ConvergePerformerCovers), so a refresh of a performer
            // with covers off only skips the download, which EnsureCovers does without touching the disk.
            if (message.Performer.Visibility == PerformerVisibility.Hidden)
            {
                DeletePerformerCovers(message.Performer);

                return;
            }

            _ = EnsureCovers(message.Performer);
        }

        public void HandleAsync(StudioUpdatedEvent message)
        {
            // Skipping is free (a flag check inside EnsureCovers); purging happens where the
            // flag actually changes (ConvergeStudioCovers), not on every refresh.
            _ = EnsureCovers(message.Studio);
        }

        public void HandleAsync(MoviesDeletedEvent message)
        {
            PurgeDeletedMovieCovers(message.Movies.Select(movie => movie.Id).ToHashSet());

            foreach (var movie in message.Movies)
            {
                RemoveCoverExistsCache(movie.MovieMetadata.Value.Images, coverType => GetMovieCoverPath(movie.Id, coverType));

                DeleteMovieCoverFolder(movie.Id);
            }
        }

        public void HandleAsync(PerformersDeletedEvent message)
        {
            foreach (var performer in message.Performers)
            {
                DeletePerformerCovers(performer);
            }
        }

        public void HandleAsync(StudiosDeletedEvent message)
        {
            foreach (var studio in message.Studios)
            {
                var path = GetStudioCoverPath(studio.Id);
                if (_diskProvider.FolderExists(path))
                {
                    _diskProvider.DeleteFolder(path, true);
                }
            }
        }

        private static string GetExtension(MediaCoverTypes coverType)
        {
            return coverType switch
            {
                MediaCoverTypes.Clearlogo => ".png",
                _ => ".jpg"
            };
        }

        private static bool IsRecentlyAdded(DateTime? added)
        {
            return added > DateTime.UtcNow - CoverExistsCheckWindow;
        }

        // Keyed on the remote URL rather than the file's modification time: our metadata sources
        // address images by content (a StashDB image UUID, a TPDB content hash), so the URL changes
        // when and only when the image does. A modification time changes whenever the file is
        // rewritten with identical bytes, and does not change until the local file catches up.
        // A null existsCheckPath skips the check: either the item is past the window, or the caller
        // could not tell us when it was added.
        private void AppendCacheBuster(MediaCover mediaCover, string existsCheckPath)
        {
            if (mediaCover.RemoteUrl.IsNullOrWhiteSpace())
            {
                return;
            }

            // Without the cover on disk the request 404s, and a hashed URL is cacheable, so the
            // browser would hold onto that 404 until the remote URL itself changed.
            if (existsCheckPath != null && !CoverExists(existsCheckPath))
            {
                return;
            }

            mediaCover.Url += "?h=" + mediaCover.RemoteUrl.SHA256Hash()[..20];
        }

        private bool CoverExists(string filePath)
        {
            return _coverExistsCache.Get(filePath, () => _diskProvider.FileExists(filePath));
        }

        private void RemoveCoverExistsCache(IEnumerable<MediaCover> covers, Func<MediaCoverTypes, string> pathFor)
        {
            foreach (var cover in covers ?? Enumerable.Empty<MediaCover>())
            {
                _coverExistsCache.Remove(pathFor(cover.CoverType));
            }
        }

        private string GetStudioCoverExtension(int studioId)
        {
            var folder = GetStudioCoverPath(studioId);

            if (!_diskProvider.FolderExists(folder))
            {
                return DefaultStudioCoverExtension;
            }

            var file = _diskProvider.GetFiles(folder, false).FirstOrDefault();
            return file != null ? _diskProvider.GetFileInfo(file).Extension : DefaultStudioCoverExtension;
        }

        private string GetMovieCoverPath(int movieId)
        {
            return Path.Combine(_coverRootFolder, "movie", movieId.ToString());
        }

        private string GetPerformerCoverPath(int performerId)
        {
            return Path.Combine(_coverRootFolder, "performer", performerId.ToString());
        }

        private string GetStudioCoverPath(int studioId)
        {
            return Path.Combine(_coverRootFolder, "studio", studioId.ToString());
        }

        private bool EnsureCovers(Movie movie, bool coversKnownMissing = false)
        {
            if (!movie.KeepsArtwork)
            {
                return false;
            }

            var updated = false;
            var toResize = new List<Tuple<MediaCover, bool>>();
            var cached = new HashSet<MediaCoverTypes>();

            foreach (var cover in movie.MovieMetadata.Value.Images)
            {
                // A cover is stored by its type alone, so a second screenshot would overwrite the
                // first. Everything that shows one uses the first (Poster, the NFO thumb, the UI).
                if (cover.CoverType == MediaCoverTypes.Unknown || !cached.Add(cover.CoverType))
                {
                    continue;
                }

                var fileName = GetMovieCoverPath(movie.Id, cover.CoverType);
                var alreadyExists = false;

                try
                {
                    alreadyExists = !coversKnownMissing && _coverExistsSpecification.AlreadyExists(cover.RemoteUrl, fileName);

                    if (!alreadyExists)
                    {
                        DownloadCover(movie, cover);
                        updated = true;

                        // Only on the pass that downloads. Upstream seeds on every pass inside the
                        // window, which puts a Cached.Set (and its argument-name Ensure) in the
                        // worker loop for every cover of every recently added item.
                        if (IsRecentlyAdded(movie.Added))
                        {
                            _coverExistsCache.Set(fileName, true);
                        }
                    }
                }
                catch (HttpException e)
                {
                    _logger.Warn(e, CoverDownloadFailedMessage, movie);
                }
                catch (WebException e)
                {
                    _logger.Warn(e, CoverDownloadFailedMessage, movie);
                }
                catch (Exception e)
                {
                    _logger.Error(e, CoverDownloadFailedMessage, movie);
                }

                toResize.Add(Tuple.Create(cover, alreadyExists));
            }

            try
            {
                _semaphore.Wait(CancellationToken.None);

                foreach (var tuple in toResize)
                {
                    EnsureResizedCovers(movie, tuple.Item1, !tuple.Item2);
                }
            }
            finally
            {
                _semaphore.Release();
            }

            return updated;
        }

        private bool EnsureCovers(Studio studio)
        {
            if (!studio.KeepsArtwork)
            {
                return false;
            }

            var updated = false;
            var toResize = new List<Tuple<MediaCover, bool>>();

            foreach (var cover in studio.Images)
            {
                if (cover.CoverType == MediaCoverTypes.Unknown)
                {
                    continue;
                }

                var fileName = GetStudioCoverPath(studio.Id, cover.CoverType);
                var alreadyExists = false;

                try
                {
                    alreadyExists = _coverExistsSpecification.AlreadyExists(cover.RemoteUrl, fileName);

                    if (!alreadyExists)
                    {
                        DownloadCover(studio, cover);
                        updated = true;
                    }
                }
                catch (HttpException e)
                {
                    _logger.Warn(e, CoverDownloadFailedMessage, studio);
                }
                catch (WebException e)
                {
                    _logger.Warn(e, CoverDownloadFailedMessage, studio);
                }
                catch (Exception e)
                {
                    _logger.Error(e, CoverDownloadFailedMessage, studio);
                }

                toResize.Add(Tuple.Create(cover, alreadyExists));
            }

            try
            {
                _semaphore.Wait(CancellationToken.None);

                foreach (var tuple in toResize)
                {
                    EnsureResizedCovers(studio, tuple.Item1, !tuple.Item2);
                }
            }
            finally
            {
                _semaphore.Release();
            }

            return updated;
        }

        private bool EnsureCovers(Performer performer)
        {
            if (!performer.KeepsArtwork)
            {
                return false;
            }

            var updated = false;
            var toResize = new List<Tuple<MediaCover, bool>>();

            foreach (var cover in performer.Images)
            {
                if (cover.CoverType == MediaCoverTypes.Unknown)
                {
                    continue;
                }

                var fileName = GetPerformerCoverPath(performer.Id, cover.CoverType);
                var alreadyExists = false;

                try
                {
                    alreadyExists = _coverExistsSpecification.AlreadyExists(cover.RemoteUrl, fileName);

                    if (!alreadyExists)
                    {
                        DownloadCover(performer, cover);
                        updated = true;

                        if (IsRecentlyAdded(performer.Added))
                        {
                            _coverExistsCache.Set(fileName, true);
                        }
                    }
                }
                catch (HttpException e)
                {
                    _logger.Warn(e, CoverDownloadFailedMessage, performer);
                }
                catch (WebException e)
                {
                    _logger.Warn(e, CoverDownloadFailedMessage, performer);
                }
                catch (Exception e)
                {
                    _logger.Error(e, CoverDownloadFailedMessage, performer);
                }

                toResize.Add(Tuple.Create(cover, alreadyExists));
            }

            try
            {
                _semaphore.Wait(CancellationToken.None);

                foreach (var tuple in toResize)
                {
                    EnsureResizedCovers(performer, tuple.Item1, !tuple.Item2);
                }
            }
            finally
            {
                _semaphore.Release();
            }

            return updated;
        }

        private void DownloadCover(Movie movie, MediaCover cover)
        {
            var fileName = GetMovieCoverPath(movie.Id, cover.CoverType);

            _logger.Trace("Downloading {0} for {1} {2}", cover.CoverType, movie.ToString(), cover.RemoteUrl);

            try
            {
                _httpClient.DownloadFile(cover.RemoteUrl, fileName);
            }
            catch (HttpException e) when (e.Response?.StatusCode == HttpStatusCode.NotFound && TryGetOriginalImageUrl(cover.RemoteUrl, out var originalUrl))
            {
                _logger.Debug("{0} for {1} not found at {2}, downloading the original {3}", cover.CoverType, movie, cover.RemoteUrl, originalUrl);
                _httpClient.DownloadFile(originalUrl, fileName);
            }

            // Recorded as the remote URL, so the next refresh sees this cover as current
            _coverExistsSpecification.RecordSource(cover.RemoteUrl, fileName);
        }

        // TPDB lists resized copies (<dir>/c/<name>-large<ext>) it never generated for some scenes; the original <dir>/<name><ext> is there
        internal static bool TryGetOriginalImageUrl(string url, out string originalUrl)
        {
            var match = ResizedImageUrlRegex.Match(url ?? string.Empty);

            originalUrl = match.Success ? match.Groups["dir"].Value + match.Groups["name"].Value + match.Groups["ext"].Value : null;

            return match.Success;
        }

        private void DownloadCover(Performer performer, MediaCover cover)
        {
            var fileName = GetPerformerCoverPath(performer.Id, cover.CoverType);

            _logger.Trace("Downloading {0} for {1} {2}", cover.CoverType, performer.ToString(), cover.RemoteUrl);
            _httpClient.DownloadFile(cover.RemoteUrl, fileName);
            _coverExistsSpecification.RecordSource(cover.RemoteUrl, fileName);
        }

        private void DownloadCover(Studio studio, MediaCover cover)
        {
            var req = new HttpRequest(cover.RemoteUrl);
            _logger.Trace("Downloading {0} for {1} {2}", cover.CoverType, studio.ToString(), cover.RemoteUrl);
            var imageResponse = _httpClient.Execute(req);
            var extension = imageResponse.Headers.ContentType switch
            {
                "image/svg+xml" => ".svg",
                "image/png" => ".png",
                "image/jpeg " => ".jpg",
                _ => ".png",
            };
            var filePath = GetStudioCoverPath(studio.Id);
            filePath = Path.Join(filePath, cover.CoverType.ToString().ToLowerInvariant() + extension);
            var fileInfo = _diskProvider.GetFileInfo(filePath);
            if (fileInfo.Directory != null && !fileInfo.Directory.Exists)
            {
                fileInfo.Directory.Create();
            }

            _logger.Trace("Writing studio cover to {0}", filePath);
            File.WriteAllBytes(filePath, imageResponse.ResponseData);
            _coverExistsSpecification.RecordSource(cover.RemoteUrl, filePath);
        }

        private static int[] GetResizeHeights(MediaCoverTypes coverType)
        {
            return coverType switch
            {
                MediaCoverTypes.Poster or MediaCoverTypes.Headshot => new[] { 500, 250 },
                MediaCoverTypes.Banner => new[] { 70, 35 },
                MediaCoverTypes.Fanart or MediaCoverTypes.Screenshot => new[] { 360, 180 },
                _ => Array.Empty<int>()
            };
        }

        private void EnsureResizedCovers(Movie movie, MediaCover cover, bool forceResize)
        {
            foreach (var height in GetResizeHeights(cover.CoverType))
            {
                var mainFileName = GetMovieCoverPath(movie.Id, cover.CoverType);
                var resizeFileName = GetMovieCoverPath(movie.Id, cover.CoverType, height);

                if (forceResize || !_diskProvider.FileExists(resizeFileName) || _diskProvider.GetFileSize(resizeFileName) == 0)
                {
                    _logger.Debug("Resizing {0}-{1} for {2}", cover.CoverType, height, movie);

                    try
                    {
                        _resizer.Resize(mainFileName, resizeFileName, height);
                    }
                    catch (Exception e)
                    {
                        _logger.Debug(e, "Couldn't resize media cover {0}-{1} for {2}, using full size image instead.", cover.CoverType, height, movie);
                    }
                }
            }
        }

        private void EnsureResizedCovers(Studio studio, MediaCover cover, bool forceResize)
        {
            int[] heights;

            switch (cover.CoverType)
            {
                default:
                    return;

                case MediaCoverTypes.Poster:
                case MediaCoverTypes.Headshot:
                    heights = new[] { 500, 250 };
                    break;

                case MediaCoverTypes.Banner:
                    heights = new[] { 70, 35 };
                    break;

                case MediaCoverTypes.Fanart:
                case MediaCoverTypes.Screenshot:
                    heights = new[] { 360, 180 };
                    break;
            }

            foreach (var height in heights)
            {
                var mainFileName = GetStudioCoverPath(studio.Id, cover.CoverType);
                var resizeFileName = GetStudioCoverPath(studio.Id, cover.CoverType, height);

                if (forceResize || !_diskProvider.FileExists(resizeFileName) || _diskProvider.GetFileSize(resizeFileName) == 0)
                {
                    _logger.Debug("Resizing {0}-{1} for {2}", cover.CoverType, height, studio);

                    try
                    {
                        _resizer.Resize(mainFileName, resizeFileName, height);
                    }
                    catch (Exception e)
                    {
                        _logger.Debug(e, "Couldn't resize media cover {0}-{1} for {2}, using full size image instead.", cover.CoverType, height, studio);
                    }
                }
            }
        }

        private void EnsureResizedCovers(Performer performer, MediaCover cover, bool forceResize)
        {
            int[] heights;

            switch (cover.CoverType)
            {
                default:
                    return;

                case MediaCoverTypes.Poster:
                case MediaCoverTypes.Headshot:
                    heights = new[] { 500, 250 };
                    break;

                case MediaCoverTypes.Banner:
                    heights = new[] { 70, 35 };
                    break;

                case MediaCoverTypes.Fanart:
                case MediaCoverTypes.Screenshot:
                    heights = new[] { 360, 180 };
                    break;
            }

            foreach (var height in heights)
            {
                var mainFileName = GetPerformerCoverPath(performer.Id, cover.CoverType);
                var resizeFileName = GetPerformerCoverPath(performer.Id, cover.CoverType, height);

                if (forceResize || !_diskProvider.FileExists(resizeFileName) || _diskProvider.GetFileSize(resizeFileName) == 0)
                {
                    _logger.Debug("Resizing {0}-{1} for {2}", cover.CoverType, height, performer);

                    try
                    {
                        _resizer.Resize(mainFileName, resizeFileName, height);
                    }
                    catch (Exception e)
                    {
                        _logger.Debug(e, "Couldn't resize media cover {0}-{1} for {2}, using full size image instead.", cover.CoverType, height, performer);
                    }
                }
            }
        }

        private bool IsNewMovieCoverBacklogPaused()
        {
            try
            {
                return _migrationGate.AutomationPaused;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Couldn't read the migration state, treating it as finished");
                return false;
            }
        }

        private void ProcessMovieCoverQueue()
        {
            try
            {
                while (true)
                {
                    _queuedMovieCovers.Wait(CancellationToken.None);

                    int movieId;
                    Movie movie;
                    var fromBacklog = false;

                    // Read before taking the lock: SaveProgress clears the gate's cache on every save, so during a
                    // migration this can be a database read, and producers must not wait behind it.
                    var backlogPaused = IsNewMovieCoverBacklogPaused();

                    lock (_movieCoverQueueLock)
                    {
                        if (_movieCoverQueue.Count == 0)
                        {
                            if (_movieCoverLifecycleState != MovieCoverLifecycleState.Running)
                            {
                                return;
                            }

                            // While the migration runs the backlog is held: this wake-up is used up, and
                            // the completion handler releases one permit per held id.
                            if (_newMovieCoverBacklog.Count == 0 || backlogPaused)
                            {
                                continue;
                            }

                            movieId = _newMovieCoverBacklog.Dequeue();

                            // Not in the id set: deleted while queued, or a duplicate entry left by a delete and re-add.
                            if (!_newMovieCoverBacklogIds.Remove(movieId) ||
                                _activeMovieCoverWorkerCounts.ContainsKey(movieId) ||
                                _deletedMovieCoversWithActiveWork.Contains(movieId))
                            {
                                continue;
                            }

                            _activeMovieCoverWorkerCounts[movieId] = _activeMovieCoverWorkerCounts.GetValueOrDefault(movieId) + 1;
                            movie = null;
                            fromBacklog = true;
                        }
                        else
                        {
                            movieId = _movieCoverQueue.Dequeue();
                            movie = _pendingMovieCovers[movieId].Movie;
                            _pendingMovieCovers.Remove(movieId);
                            _activeMovieCoverWorkerCounts[movieId] = _activeMovieCoverWorkerCounts.GetValueOrDefault(movieId) + 1;
                            _movieCoverQueueSlots.Release();
                        }
                    }

                    try
                    {
                        if (fromBacklog)
                        {
                            ProcessNewMovieCovers(movieId);
                        }
                        else
                        {
                            HandleAsync(new MovieUpdatedEvent(movie));
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(ex, "Error processing media covers for movie {0}", movieId);
                    }
                    finally
                    {
                        CompleteMovieCoverProcessing(movieId);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Unknown error in media cover processing thread");
            }
            finally
            {
                lock (_movieCoverQueueLock)
                {
                    ReconcileShutdown(Thread.CurrentThread);
                }
            }
        }

        private void ProcessNewMovieCovers(int movieId)
        {
            Movie movie;

            try
            {
                movie = _movieService.GetMovie(movieId);
            }
            catch (ModelNotFoundException)
            {
                _logger.Debug("Skipping covers for movie {0} because it no longer exists", movieId);
                return;
            }

            if (movie.MovieMetadata.Value.ItemType == ItemType.Scene && !_configService.DefaultDownloadSceneCovers)
            {
                return;
            }

            var updated = EnsureCovers(movie, coversKnownMissing: true);
            _eventAggregator.PublishEvent(new MediaCoversUpdatedEvent(movie, updated));
        }

        private void CompleteMovieCoverProcessing(int movieId)
        {
            bool deleteRecreatedCovers;

            lock (_movieCoverQueueLock)
            {
                var workerCount = _activeMovieCoverWorkerCounts[movieId] - 1;
                if (workerCount == 0)
                {
                    _activeMovieCoverWorkerCounts.Remove(movieId);
                }
                else
                {
                    _activeMovieCoverWorkerCounts[movieId] = workerCount;
                }

                deleteRecreatedCovers = _deletedMovieCoversWithActiveWork.Contains(movieId);
            }

            if (!deleteRecreatedCovers)
            {
                return;
            }

            DeleteMovieCoverFolder(movieId);

            lock (_movieCoverQueueLock)
            {
                if (!_activeMovieCoverWorkerCounts.ContainsKey(movieId) &&
                    !_movieCoverProducerCounts.ContainsKey(movieId))
                {
                    ClearDeletedMovieCoverState(movieId);
                }
            }
        }

        private void DeleteMovieCoverFolder(int movieId)
        {
            var path = GetMovieCoverPath(movieId);
            if (_diskProvider.FolderExists(path))
            {
                _diskProvider.DeleteFolder(path, true);
            }
        }

        private void DeletePerformerCovers(Performer performer)
        {
            RemoveCoverExistsCache(performer.Images, coverType => GetPerformerCoverPath(performer.Id, coverType));

            var path = GetPerformerCoverPath(performer.Id);
            if (_diskProvider.FolderExists(path))
            {
                _diskProvider.DeleteFolder(path, true);
            }
        }

        private void DeleteStudioCovers(Studio studio)
        {
            // Dropping the cached "exists" entries lets a later re-enable download the covers again
            RemoveCoverExistsCache(studio.Images, coverType => GetStudioCoverPath(studio.Id, coverType));

            var path = GetStudioCoverPath(studio.Id);
            if (_diskProvider.FolderExists(path))
            {
                _diskProvider.DeleteFolder(path, true);
            }
        }

        private static bool LostArtwork(IReadOnlyDictionary<int, bool> keptArtworkBefore, int id, bool keepsArtwork)
        {
            return keptArtworkBefore.TryGetValue(id, out var kept) && kept && !keepsArtwork;
        }

        private void ReconcileShutdown(Thread exitingWorker = null)
        {
            if (_movieCoverLifecycleState != MovieCoverLifecycleState.Stopping ||
                _movieCoverWorkers.Any(worker => worker != exitingWorker && worker.IsAlive))
            {
                return;
            }

            _movieCoverWorkers.Clear();
            _movieCoverLifecycleState = MovieCoverLifecycleState.Stopped;
        }

        private void ClearDeletedMovieCoverState(int movieId)
        {
            _deletedMovieCoversWithActiveWork.Remove(movieId);
            _movieCoverHighWaterSequences.Remove(movieId);
        }

        private void PurgeDeletedMovieCovers(HashSet<int> deletedMovieIds)
        {
            lock (_movieCoverQueueLock)
            {
                var retainedMovieCoverIds = _movieCoverQueue.Where(movieId => !deletedMovieIds.Contains(movieId)).ToArray();
                var removedQueuedMovieCovers = _movieCoverQueue.Count - retainedMovieCoverIds.Length;
                _movieCoverQueue.Clear();

                foreach (var movieId in retainedMovieCoverIds)
                {
                    _movieCoverQueue.Enqueue(movieId);
                }

                foreach (var movieId in deletedMovieIds)
                {
                    // The queue entry stays and the worker skips it. No permit is drained either: an extra wake-up
                    // finds nothing and continues, while draining could take a permit that belongs to an update.
                    _newMovieCoverBacklogIds.Remove(movieId);
                    _pendingMovieCovers.Remove(movieId);

                    if (_movieCoverProducerCounts.ContainsKey(movieId) || _activeMovieCoverWorkerCounts.ContainsKey(movieId))
                    {
                        _movieCoverHighWaterSequences[movieId] = Interlocked.Increment(ref _movieCoverSequence);
                        _deletedMovieCoversWithActiveWork.Add(movieId);
                    }
                    else
                    {
                        ClearDeletedMovieCoverState(movieId);
                    }
                }

                // A worker may already have consumed this permit while waiting for the
                // queue lock; its empty-queue path absorbs that wake-up instead.
                for (var i = 0; i < removedQueuedMovieCovers; i++)
                {
                    _queuedMovieCovers.Wait(0, CancellationToken.None);
                }

                if (removedQueuedMovieCovers > 0)
                {
                    _movieCoverQueueSlots.Release(removedQueuedMovieCovers);
                }
            }
        }

        internal sealed class MovieCoverQueueTestSeam
        {
            private readonly MediaCoverService _owner;

            internal MovieCoverQueueTestSeam(MediaCoverService owner)
            {
                _owner = owner;
                SlotAcquired = (_, _) => { };
            }

            internal TimeSpan ShutdownTimeout
            {
                get => _owner._movieCoverShutdownTimeout;
                set => _owner._movieCoverShutdownTimeout = value;
            }

            internal Action<Movie, long> SlotAcquired { get; set; }
            internal int BlockedProducerCount => Volatile.Read(ref _owner._movieCoverBlockedProducerCount);

            internal int PendingUniqueCount
            {
                get
                {
                    lock (_owner._movieCoverQueueLock)
                    {
                        return _owner._pendingMovieCovers.Count;
                    }
                }
            }

            internal int NewMovieCoverBacklogCount
            {
                get
                {
                    lock (_owner._movieCoverQueueLock)
                    {
                        // Live ids only: a deleted id's queue entry stays until a worker skips it
                        return _owner._newMovieCoverBacklogIds.Count;
                    }
                }
            }

            internal bool Stopping
            {
                get
                {
                    lock (_owner._movieCoverQueueLock)
                    {
                        return _owner._movieCoverLifecycleState == MovieCoverLifecycleState.Stopping;
                    }
                }
            }

            internal int WorkerPoolSize
            {
                get
                {
                    lock (_owner._movieCoverQueueLock)
                    {
                        return _owner._movieCoverWorkers.Count;
                    }
                }
            }

            internal int WorkerCountAlive
            {
                get
                {
                    lock (_owner._movieCoverQueueLock)
                    {
                        return _owner._movieCoverWorkers.Count(worker => worker.IsAlive);
                    }
                }
            }

            internal bool HasHighWaterSequence(int movieId)
            {
                lock (_owner._movieCoverQueueLock)
                {
                    return _owner._movieCoverHighWaterSequences.ContainsKey(movieId);
                }
            }

            internal void InvokeSlotAcquired(Movie movie, long sequence)
            {
                try
                {
                    SlotAcquired(movie, sequence);
                }
                catch (Exception ex)
                {
                    _owner._logger.Error(ex, "Error in media cover queue test hook");
                }
            }
        }

        private sealed class PendingMovieCover
        {
            public PendingMovieCover(Movie movie, long sequence)
            {
                Movie = movie;
                Sequence = sequence;
            }

            public Movie Movie { get; }
            public long Sequence { get; }
        }
    }
}
