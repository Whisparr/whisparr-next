using System;
using System.Collections.Generic;
using System.Globalization;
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

        // Called when a library file is deleted or an imported file replaces old files.
        void Invalidate(int movieFileId, int libraryMovieId);

        // Called when a library scene is deleted.
        void InvalidateLibraryMovie(int libraryMovieId);

        // Called when a scene's metadata ids change or it is refreshed.
        void InvalidateMovie(int movieId);

        // Remembers the user's "Keep Both Monitored" choice for this pair.
        void Dismiss(int movieId, int libraryMovieId, int movieFileId);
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
            // File candidates depend only on the hash. A rehash is caught by the
            // HashedFileModifiedAt check in GetFilesNeedingFingerprintCandidates,
            // so only cached match rows need invalidation here.
            var affected = _movieRepository.FindMissingMovieIdsWithPossibleDuplicate(movieFileId, libraryMovieId);

            _movieRepository.ClearPossibleDuplicatesCheckedAt(affected);
        }

        public void InvalidateLibraryMovie(int libraryMovieId)
        {
            var affected = _movieRepository.FindMissingMovieIdsWithPossibleDuplicate(null, libraryMovieId);

            _movieRepository.ClearPossibleDuplicatesCheckedAt(affected);
        }

        public void InvalidateMovie(int movieId)
        {
            _movieRepository.ClearPossibleDuplicatesCheckedAt(new[] { movieId });
        }

        public void Dismiss(int movieId, int libraryMovieId, int movieFileId)
        {
            var movie = _movieService.GetMovie(movieId);

            if (movie?.PossibleDuplicates == null)
            {
                return;
            }

            var match = movie.PossibleDuplicates.FirstOrDefault(d =>
                d.LibraryMovieId == libraryMovieId && d.MovieFileId == movieFileId);

            if (match == null || match.Dismissed)
            {
                return;
            }

            match.Dismissed = true;
            _movieRepository.SavePossibleDuplicates(new List<Movie> { movie });
        }

        private static bool TrySeedFile(MovieFile file, Dictionary<string, List<FingerprintCandidateResult>> byHash, DateTime checkedAt)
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
                return false;
            }

            file.FingerprintCandidates = candidates
                .GroupBy(c => c.SceneId, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            file.FingerprintCandidatesCheckedAt = checkedAt;

            return true;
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

        private static List<PossibleDuplicateMatch> ComputeMatches(Movie movie, Dictionary<string, List<(MovieFile File, FingerprintCandidateResult Candidate)>> index)
        {
            var dismissed = movie.PossibleDuplicates?.Where(d => d.Dismissed)
                .Select(d => $"{d.LibraryMovieId}:{d.MovieFileId}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matches = new Dictionary<string, PossibleDuplicateMatch>(StringComparer.OrdinalIgnoreCase);

            foreach (var id in SceneIds(movie))
            {
                if (!index.TryGetValue(id, out var hits))
                {
                    continue;
                }

                foreach (var (file, candidate) in hits)
                {
                    var key = $"{file.MovieId}:{file.Id}";
                    var match = BuildMatch(movie, file, candidate, dismissed.Contains(key));

                    if (match == null)
                    {
                        continue;
                    }

                    if (!matches.TryGetValue(key, out var existing) || IsBetterMatch(match, existing))
                    {
                        matches[key] = match;
                    }
                }
            }

            return matches.Values
                .OrderByDescending(m => string.Equals(m.Algorithm, FileMatchEvaluator.OsHashAlgorithm, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ThenBy(m => m.Distance)
                .ThenByDescending(m => m.Submissions)
                .ToList();
        }

        private static PossibleDuplicateMatch BuildMatch(Movie movie, MovieFile file, FingerprintCandidateResult candidate, bool dismissed)
        {
            if (file.MovieId == movie.Id)
            {
                return null;
            }

            var duration = GetFileDuration(file);

            if (candidate.Duration.HasValue && duration.HasValue &&
                Math.Abs(candidate.Duration.Value - duration.Value) > FileMatchEvaluator.MaxDurationDifferenceSeconds)
            {
                return null;
            }

            return new PossibleDuplicateMatch
            {
                LibraryMovieId = file.MovieId,
                MovieFileId = file.Id,
                Algorithm = candidate.Algorithm,
                Distance = candidate.Distance,
                Submissions = candidate.Submissions,
                CandidateDuration = candidate.Duration,
                FileDurationSeconds = duration,
                Dismissed = dismissed
            };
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

                RefreshCandidateBatch(files, checkedAt);
            }
        }

        private void RefreshCandidateBatch(List<MovieFile> files, DateTime checkedAt)
        {
            var lookupFiles = files.Select(f => new FileFingerprint
            {
                Key = f.Id.ToString(CultureInfo.InvariantCulture),
                OsHash = f.OsHash,
                PHash = f.PHash,
                Duration = GetFileDuration(f)
            }).ToList();

            var results = _fingerprintLookupClient.Lookup(lookupFiles, true);
            var updated = new List<MovieFile>(files.Count);

            foreach (var file in files)
            {
                if (!results.TryGetValue(file.Id.ToString(CultureInfo.InvariantCulture), out var result) || result.Status == FingerprintLookupStatus.TryLater)
                {
                    // Leave unstamped so a later pass retries.
                    continue;
                }

                file.FingerprintCandidates = FileMatchEvaluator.UsableCandidates(result);
                file.FingerprintCandidatesCheckedAt = checkedAt;
                updated.Add(file);
            }

            if (updated.Count == 0)
            {
                return;
            }

            _mediaFileRepository.SaveFingerprintCandidates(updated);
            InvalidateMissingScenesForCandidates(updated.SelectMany(f => f.FingerprintCandidates ?? new List<FingerprintCandidateResult>()));
        }

        private int SeedFromImportFileCandidates(DateTime checkedAt, int maxFiles)
        {
            var files = _mediaFileRepository.GetFilesNeedingFingerprintCandidates(0, maxFiles);

            if (files.Count == 0)
            {
                return 0;
            }

            var byHash = BuildImportCandidateMap();

            if (byHash.Count == 0)
            {
                return 0;
            }

            var seeded = new List<MovieFile>();

            foreach (var file in files)
            {
                if (TrySeedFile(file, byHash, checkedAt))
                {
                    seeded.Add(file);
                }
            }

            if (seeded.Count > 0)
            {
                _mediaFileRepository.SaveFingerprintCandidates(seeded);
                InvalidateMissingScenesForCandidates(seeded.SelectMany(f => f.FingerprintCandidates ?? new List<FingerprintCandidateResult>()));
            }

            return seeded.Count;
        }

        private Dictionary<string, List<FingerprintCandidateResult>> BuildImportCandidateMap()
        {
            var byHash = new Dictionary<string, List<FingerprintCandidateResult>>(StringComparer.OrdinalIgnoreCase);
            var importFiles = _importFileRepository.GetFilesWithCandidates()
                .Where(f => f.Candidates is { Count: > 0 } &&
                            (f.OsHash.IsNotNullOrWhiteSpace() || f.PHash.IsNotNullOrWhiteSpace()));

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

            return byHash;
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
                movie.PossibleDuplicates = ComputeMatches(movie, index);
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
    }
}
