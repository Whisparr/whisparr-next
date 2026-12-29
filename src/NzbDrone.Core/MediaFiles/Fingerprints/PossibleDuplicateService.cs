using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.MediaFiles.Fingerprints.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.MediaFiles.Fingerprints
{
    public interface IPossibleDuplicateService
    {
        // Recomputes cached matches for the given missing scenes using the local
        // fingerprint index (and at most one bounded local-only lookup batch).
        List<Movie> CheckMovies(IReadOnlyCollection<int> movieIds);

        // Called by the cache invalidator when a library file changes.
        void Invalidate(int movieFileId, int libraryMovieId);

        // Called when a scene's metadata ids change.
        void InvalidateMovie(int movieId);
    }

    public class PossibleDuplicateService : IPossibleDuplicateService, IExecute<CheckPossibleDuplicatesCommand>
    {
        internal const int LookupBatchSize = 100;
        internal const int OnDemandFileBudget = 100;
        internal const int ScheduledFileBudget = 500;
        internal const int ScheduledMovieBudget = 200;
        internal static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(7);

        private readonly IMovieService _movieService;
        private readonly IMovieRepository _movieRepository;
        private readonly IMediaFileRepository _mediaFileRepository;
        private readonly IImportFileRepository _importFileRepository;
        private readonly IFingerprintLookupClient _fingerprintLookupClient;
        private readonly Logger _logger;

        public PossibleDuplicateService(IMovieService movieService,
                                        IMovieRepository movieRepository,
                                        IMediaFileRepository mediaFileRepository,
                                        IImportFileRepository importFileRepository,
                                        IFingerprintLookupClient fingerprintLookupClient,
                                        Logger logger)
        {
            _movieService = movieService;
            _movieRepository = movieRepository;
            _mediaFileRepository = mediaFileRepository;
            _importFileRepository = importFileRepository;
            _fingerprintLookupClient = fingerprintLookupClient;
            _logger = logger;
        }

        public void Execute(CheckPossibleDuplicatesCommand message)
        {
            RefreshFileCandidates(ScheduledFileBudget);

            var stale = _movieRepository.GetMoviesNeedingPossibleDuplicatesCheck(
                DateTime.UtcNow - CacheLifetime,
                ScheduledMovieBudget);

            UpdateMatches(stale);
        }

        public List<Movie> CheckMovies(IReadOnlyCollection<int> movieIds)
        {
            var movies = _movieService.GetMovies(movieIds)
                .Where(m => m.MovieFileId == 0)
                .ToList();

            if (movies.Count == 0)
            {
                return movies;
            }

            // Only the explicitly selected scenes trigger work, and the lookup is
            // local-only and bounded; Wanted listing and search never call this.
            RefreshFileCandidates(OnDemandFileBudget);

            return UpdateMatches(movies);
        }

        public void Invalidate(int movieFileId, int libraryMovieId)
        {
            _mediaFileRepository.ClearFingerprintCandidates(new[] { movieFileId });

            var affected = _movieRepository.GetMoviesWithCachedPossibleDuplicates()
                .Where(m => m.PossibleDuplicates?.Any(d => d.MovieFileId == movieFileId || d.LibraryMovieId == libraryMovieId) == true)
                .Select(m => m.Id)
                .ToList();

            _movieRepository.ClearPossibleDuplicatesCheckedAt(affected);
        }

        public void InvalidateMovie(int movieId)
        {
            _movieRepository.ClearPossibleDuplicatesCheckedAt(new[] { movieId });
        }

        private void RefreshFileCandidates(int maxFiles)
        {
            if (maxFiles <= 0)
            {
                return;
            }

            var checkedAt = DateTime.UtcNow;
            var seeded = SeedFromImportFileCandidates(checkedAt, maxFiles);
            var remaining = maxFiles - seeded;

            if (seeded > 0)
            {
                _logger.Debug("Seeded fingerprint candidates for {0} library file(s) from cached import matches", seeded);
            }

            // Step past TryLater rows with an Id watermark so they don't block later files.
            var afterId = 0;

            while (remaining > 0)
            {
                var files = _mediaFileRepository.GetFilesNeedingFingerprintCandidates(afterId, Math.Min(remaining, LookupBatchSize));

                if (files.Count == 0)
                {
                    break;
                }

                afterId = files.Max(f => f.Id);
                remaining -= files.Count;

                var lookupFiles = files.Select(f => new FileFingerprint
                {
                    Key = f.Id.ToString(),
                    OsHash = f.OsHash,
                    PHash = f.PHash,
                    Duration = GetFileDuration(f)
                }).ToList();

                var results = _fingerprintLookupClient.Lookup(lookupFiles, true);
                var updated = new List<MovieFile>(files.Count);

                foreach (var file in files)
                {
                    if (!results.TryGetValue(file.Id.ToString(), out var result) || result.Status == FingerprintLookupStatus.TryLater)
                    {
                        // Leave unstamped so a later pass retries.
                        continue;
                    }

                    file.FingerprintCandidates = FileMatchEvaluator.UsableCandidates(result);
                    file.FingerprintCandidatesCheckedAt = checkedAt;
                    updated.Add(file);
                }

                if (updated.Count > 0)
                {
                    _mediaFileRepository.SaveFingerprintCandidates(updated);
                    InvalidateMissingScenesForCandidates(updated.SelectMany(f => f.FingerprintCandidates ?? new List<FingerprintCandidateResult>()));
                }
            }
        }

        private int SeedFromImportFileCandidates(DateTime checkedAt, int maxFiles)
        {
            var importFiles = _importFileRepository.GetFilesWithCandidates()
                .Where(f => f.Candidates is { Count: > 0 } &&
                            (f.OsHash.IsNotNullOrWhiteSpace() || f.PHash.IsNotNullOrWhiteSpace()))
                .ToList();

            if (importFiles.Count == 0)
            {
                return 0;
            }

            var byHash = new Dictionary<string, List<FingerprintCandidateResult>>(StringComparer.OrdinalIgnoreCase);

            foreach (var importFile in importFiles)
            {
                var candidates = importFile.Candidates
                    .Where(c => c != null && c.SceneId.IsNotNullOrWhiteSpace() &&
                                (string.Equals(c.Algorithm, FileMatchEvaluator.OsHashAlgorithm, StringComparison.OrdinalIgnoreCase) ||
                                 c.Distance <= FileMatchEvaluator.MaxPHashDistance))
                    .Select(c => new FingerprintCandidateResult
                    {
                        SceneId = c.SceneId,
                        Algorithm = c.Algorithm,
                        Distance = c.Distance,
                        Submissions = c.Submissions,
                        Duration = c.Duration
                    })
                    .ToList();

                if (candidates.Count == 0)
                {
                    continue;
                }

                AddCandidates(byHash, importFile.OsHash, candidates);
                AddCandidates(byHash, importFile.PHash, candidates);
            }

            var files = _mediaFileRepository.GetFilesNeedingFingerprintCandidates(0, maxFiles);
            var seeded = new List<MovieFile>();

            foreach (var file in files)
            {
                var candidates = new List<FingerprintCandidateResult>();

                if (file.OsHash.IsNotNullOrWhiteSpace() && byHash.TryGetValue(file.OsHash, out var osHashCandidates))
                {
                    candidates.AddRange(osHashCandidates);
                }

                if (file.PHash.IsNotNullOrWhiteSpace() && byHash.TryGetValue(file.PHash, out var pHashCandidates))
                {
                    candidates.AddRange(pHashCandidates);
                }

                if (candidates.Count == 0)
                {
                    continue;
                }

                file.FingerprintCandidates = candidates
                    .GroupBy(c => c.SceneId, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .ToList();
                file.FingerprintCandidatesCheckedAt = checkedAt;
                seeded.Add(file);
            }

            if (seeded.Count > 0)
            {
                _mediaFileRepository.SaveFingerprintCandidates(seeded);
                InvalidateMissingScenesForCandidates(seeded.SelectMany(f => f.FingerprintCandidates ?? new List<FingerprintCandidateResult>()));
            }

            return seeded.Count;
        }

        private void InvalidateMissingScenesForCandidates(IEnumerable<FingerprintCandidateResult> candidates)
        {
            var sceneIds = candidates
                .Where(c => c?.SceneId.IsNotNullOrWhiteSpace() == true)
                .Select(c => c.SceneId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (sceneIds.Count == 0)
            {
                return;
            }

            // A scene previously checked as "no duplicates" must be rechecked when
            // a library file's hash newly resolves to it.
            var affected = _movieRepository.FindMissingMovieIdsBySceneIds(sceneIds);

            if (affected.Count > 0)
            {
                _movieRepository.ClearPossibleDuplicatesCheckedAt(affected);
            }
        }

        private static void AddCandidates(Dictionary<string, List<FingerprintCandidateResult>> byHash, string hash, List<FingerprintCandidateResult> candidates)
        {
            if (hash.IsNullOrWhiteSpace())
            {
                return;
            }

            if (!byHash.TryGetValue(hash, out var existing))
            {
                byHash[hash] = new List<FingerprintCandidateResult>(candidates);
                return;
            }

            existing.AddRange(candidates);
        }

        private List<Movie> UpdateMatches(IReadOnlyCollection<Movie> movies)
        {
            if (movies.Count == 0)
            {
                return new List<Movie>();
            }

            var index = BuildCandidateIndex();
            var checkedAt = DateTime.UtcNow;
            var updated = new List<Movie>(movies.Count);

            foreach (var movie in movies)
            {
                var ids = SceneIds(movie);
                var matches = new Dictionary<string, PossibleDuplicateMatch>(StringComparer.OrdinalIgnoreCase);

                foreach (var id in ids)
                {
                    if (!index.TryGetValue(id, out var hits))
                    {
                        continue;
                    }

                    foreach (var (file, candidate) in hits)
                    {
                        if (file.MovieId == movie.Id)
                        {
                            continue;
                        }

                        var duration = GetFileDuration(file);

                        if (candidate.Duration.HasValue && duration.HasValue &&
                            Math.Abs(candidate.Duration.Value - duration.Value) > FileMatchEvaluator.MaxDurationDifferenceSeconds)
                        {
                            continue;
                        }

                        var match = new PossibleDuplicateMatch
                        {
                            LibraryMovieId = file.MovieId,
                            MovieFileId = file.Id,
                            Algorithm = candidate.Algorithm,
                            Distance = candidate.Distance,
                            Submissions = candidate.Submissions,
                            CandidateDuration = candidate.Duration,
                            FileDurationSeconds = duration
                        };

                        var key = $"{file.MovieId}:{file.Id}";

                        if (!matches.TryGetValue(key, out var existing) || IsBetterMatch(match, existing))
                        {
                            matches[key] = match;
                        }
                    }
                }

                movie.PossibleDuplicates = matches.Values
                    .OrderByDescending(m => string.Equals(m.Algorithm, FileMatchEvaluator.OsHashAlgorithm, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenBy(m => m.Distance)
                    .ThenByDescending(m => m.Submissions)
                    .ToList();
                movie.PossibleDuplicatesCheckedAt = checkedAt;
                updated.Add(movie);
            }

            _movieRepository.SavePossibleDuplicates(updated);

            return updated;
        }

        private Dictionary<string, List<(MovieFile File, FingerprintCandidateResult Candidate)>> BuildCandidateIndex()
        {
            var index = new Dictionary<string, List<(MovieFile, FingerprintCandidateResult)>>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in _mediaFileRepository.GetFilesWithFingerprintCandidates())
            {
                foreach (var candidate in file.FingerprintCandidates ?? new List<FingerprintCandidateResult>())
                {
                    if (candidate == null || candidate.SceneId.IsNullOrWhiteSpace())
                    {
                        continue;
                    }

                    if (!FileMatchEvaluator.IsOsHash(candidate) && candidate.Distance > FileMatchEvaluator.MaxPHashDistance)
                    {
                        continue;
                    }

                    var key = candidate.SceneId.ToLowerInvariant();

                    if (!index.TryGetValue(key, out var hits))
                    {
                        index[key] = new List<(MovieFile, FingerprintCandidateResult)> { (file, candidate) };
                    }
                    else
                    {
                        hits.Add((file, candidate));
                    }
                }
            }

            return index;
        }

        private static IEnumerable<string> SceneIds(Movie movie)
        {
            var ids = new List<string>();

            if (movie.ForeignId.IsNotNullOrWhiteSpace())
            {
                ids.Add(movie.ForeignId);
            }

            if (movie.TpdbId.IsNotNullOrWhiteSpace())
            {
                ids.Add(movie.TpdbId);
            }

            return ids.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsBetterMatch(PossibleDuplicateMatch candidate, PossibleDuplicateMatch existing)
        {
            var candidateOsHash = string.Equals(candidate.Algorithm, FileMatchEvaluator.OsHashAlgorithm, StringComparison.OrdinalIgnoreCase);
            var existingOsHash = string.Equals(existing.Algorithm, FileMatchEvaluator.OsHashAlgorithm, StringComparison.OrdinalIgnoreCase);

            if (candidateOsHash != existingOsHash)
            {
                return candidateOsHash;
            }

            if (candidate.Distance != existing.Distance)
            {
                return candidate.Distance < existing.Distance;
            }

            return candidate.Submissions > existing.Submissions;
        }

        private static double? GetFileDuration(MovieFile file)
        {
            var seconds = file.MediaInfo?.RunTime.TotalSeconds ?? 0;

            return seconds > 0 ? seconds : null;
        }
    }
}
