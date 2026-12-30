using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.Cache;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Movies.Studios.Events;
using NzbDrone.Core.MovieStats;
using NzbDrone.Core.Parser;

namespace NzbDrone.Core.Movies.Studios
{
    public interface IStudioService : IHandleAsync<StudioUpdatedEvent>,
                                      IHandle<MovieUpdatedEvent>,
                                      IHandle<MoviesImportedEvent>
    {
        Studio AddStudio(Studio studio);
        List<Studio> AddStudios(List<Studio> studios);
        List<Studio> GetStudios(IEnumerable<int> studioIds);
        Studio GetById(int id);
        Studio FindByForeignId(string foreignId);
        List<Studio> FindByForeignIds(List<string> foreignIds);
        List<Studio> SearchStudios(string query);
        List<Studio> GetAllStudios();
        List<string> AllStudioForeignIds();
        List<int> AllStudioIdsByLastInfoSync();
        List<StudioNetwork> GetNetworks();
        Studio Update(Studio performer);
        List<Studio> Update(List<Studio> studios);
        Studio FindByTitle(string title);
        List<Studio> FindAllByTitle(string title);
        void RemoveStudio(Studio studio);
        PagingSpec<Studio> Paged(PagingSpec<Studio> pagingSpec);
        public int Count();
        int CountByQualityProfile(int qualityProfileId);
    }

    public class StudioService : IStudioService
    {
        private readonly IStudioRepository _studioRepo;
        private readonly IEventAggregator _eventAggregator;
        private readonly ICacheManager _cacheManager;
        private readonly IMovieRepository _movieRepository;
        private readonly IMovieStatisticsService _movieStatisticsService;

        // RSS looks up a studio for every release, and reading every studio to clean its aliases cost ~40ms each time.
        // Only ids are cached so callers always get fresh studios; writes clear it, and the lifetime is a backstop.
        private static readonly TimeSpan TitleCacheLifetime = TimeSpan.FromMinutes(10);
        private readonly ICached<Dictionary<string, List<int>>> _titleCache;

        public StudioService(
            IStudioRepository studioRepo,
            IEventAggregator eventAggregator,
            ICacheManager cacheManager,
            IMovieRepository movieRepository,
            IMovieStatisticsService movieStatisticsService)
        {
            _studioRepo = studioRepo;
            _eventAggregator = eventAggregator;
            _cacheManager = cacheManager;
            _movieRepository = movieRepository;
            _movieStatisticsService = movieStatisticsService;
            _titleCache = cacheManager.GetCache<Dictionary<string, List<int>>>(GetType(), "studioTitles");
        }

        public Studio AddStudio(Studio studio)
        {
            var newStudio = _studioRepo.Insert(studio);
            _titleCache.Clear();

            _eventAggregator.PublishEvent(new StudioAddedEvent(newStudio));

            return newStudio;
        }

        public List<Studio> AddStudios(List<Studio> studios)
        {
            _studioRepo.InsertMany(studios);
            _titleCache.Clear();

            _eventAggregator.PublishEvent(new StudiosAddedEvent(studios));

            return studios;
        }

        public Studio GetById(int id)
        {
            return _studioRepo.Get(id);
        }

        public List<Studio> GetStudios(IEnumerable<int> studioIds)
        {
            return _studioRepo.Get(studioIds).ToList();
        }

        public List<Studio> GetAllStudios()
        {
            return _studioRepo.All().ToList();
        }

        public Studio Update(Studio studio)
        {
            RemoveStudioResourcesCache(studio.ForeignId);
            var updatedStudio = _studioRepo.Update(studio);
            _titleCache.Clear();
            _eventAggregator.PublishEvent(new StudioUpdatedEvent(updatedStudio));
            return updatedStudio;
        }

        public List<Studio> Update(List<Studio> studios)
        {
            _studioRepo.UpdateMany(studios);
            _titleCache.Clear();

            foreach (var studio in studios)
            {
                RemoveStudioResourcesCache(studio.ForeignId);
                _eventAggregator.PublishEvent(new StudioUpdatedEvent(studio));
            }

            return studios;
        }

        public void RemoveStudio(Studio studio)
        {
            _studioRepo.Delete(studio);
            _titleCache.Clear();
            _eventAggregator.PublishEvent(new StudiosDeletedEvent(new List<Studio> { studio }));
            RemoveStudioResourcesCache(studio.ForeignId);
        }

        public Studio FindByTitle(string title)
        {
            return FindAllByTitle(title).FirstOrDefault();
        }

        public List<Studio> FindAllByTitle(string title)
        {
            var cleanTitle = title.CleanStudioTitle().ToLower();

            if (cleanTitle.IsNullOrWhiteSpace() ||
                !_titleCache.Get("all", _studioRepo.AllCleanTitles, TitleCacheLifetime).TryGetValue(cleanTitle, out var ids))
            {
                return new List<Studio>();
            }

            return _studioRepo.FindByIds(ids);
        }

        public Studio FindByForeignId(string foreignId)
        {
            return _studioRepo.FindByForeignId(foreignId);
        }

        public List<Studio> FindByForeignIds(List<string> foreignIds)
        {
            // SQLite has a default variable limit of 999, so use a safe chunk size
            // this prevents the API layer from triggering SQLite fauls based on UI requests
            const int chunkSize = 500;
            var results = new List<Studio>();
            for (var i = 0; i < foreignIds.Count; i += chunkSize)
            {
                var chunk = foreignIds.Skip(i).Take(chunkSize).ToList();
                results.AddRange(_studioRepo.FindByForeignIds(chunk));
            }

            return results;
        }

        public List<Studio> SearchStudios(string query)
        {
            var cleanTitle = query.CleanStudioTitle().ToLower();

            return _studioRepo.SearchStudios(cleanTitle, query);
        }

        public List<string> AllStudioForeignIds()
        {
            return _studioRepo.AllStudioForeignIds();
        }

        public List<int> AllStudioIdsByLastInfoSync()
        {
            return _studioRepo.AllStudioIdsByLastInfoSync();
        }

        public List<StudioNetwork> GetNetworks()
        {
            return _studioRepo.GetNetworks();
        }

        public PagingSpec<Studio> Paged(PagingSpec<Studio> pagingSpec)
        {
            return _studioRepo.GetPaged(pagingSpec);
        }

        public int Count()
        {
            return _studioRepo.Count();
        }

        public int CountByQualityProfile(int qualityProfileId)
        {
            return _studioRepo.Count(s => s.QualityProfileId == qualityProfileId);
        }

        private void RemoveStudioResourcesCache(string foreignId)
        {
            if (string.IsNullOrEmpty(foreignId))
            {
                return;
            }

            _cacheManager.Remove(ApiResourceCaches.Studio, foreignId);
        }

        // The cached studio resource carries scene counts and HasScenes, so drop it when its scenes change
        public void Handle(MovieUpdatedEvent message)
        {
            RemoveStudioResourcesCache(StudioForeignId(message.Movie));
        }

        public void Handle(MoviesImportedEvent message)
        {
            foreach (var foreignId in message.Movies.Select(StudioForeignId).Distinct())
            {
                RemoveStudioResourcesCache(foreignId);
            }
        }

        private static string StudioForeignId(Movie movie)
        {
            return movie.MovieMetadata?.Value?.StudioForeignId;
        }

        public void HandleAsync(StudioUpdatedEvent message)
        {
            var movies = _movieRepository.GetByStudioForeignId(message.Studio.ForeignId);
            var ids = movies.Select(x => x.Id).ToList();
            var movieStats = _movieStatisticsService.MovieStatistics(ids);
            var sceneMovies = movies.Where(x => x.MovieMetadata.Value.ItemType == ItemType.Scene).ToList();
            var sceneIds = sceneMovies.Select(x => x.Id).ToHashSet();

            message.Studio.MovieCount = movieStats
                .Where(stat => movies.Any(m => m.Id == stat.MovieId && m.MovieMetadata.Value.ItemType == ItemType.Movie))
                .Sum(stat => stat.MovieFileCount);
            message.Studio.SceneCount = movieStats
                .Where(stat => sceneIds.Contains(stat.MovieId))
                .Sum(stat => stat.MovieFileCount);
            message.Studio.TotalMovieCount = movies.Count(x => x.MovieMetadata.Value.ItemType == ItemType.Movie);
            message.Studio.TotalSceneCount = sceneMovies.Count;
            message.Studio.SceneProgress = SceneProgressCalculator.Calculate(
                message.Studio.SceneCount,
                sceneMovies.Count(x => x.Monitored || x.HasFile));
            message.Studio.JavCount = movieStats
                .Where(stat => movies.Any(m => m.Id == stat.MovieId && m.MovieMetadata.Value.ItemType == ItemType.Jav))
                .Sum(stat => stat.MovieFileCount);
            message.Studio.TotalJavCount = movies.Count(x => x.MovieMetadata.Value.ItemType == ItemType.Jav);
            message.Studio.SizeOnDisk = movieStats.Sum(x => x.SizeOnDisk);

            _studioRepo.Update(message.Studio);
        }
    }
}
