using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public interface IAddAndImportSceneResolver
    {
        Movie Resolve(AddAndImportRequest request, string stagedPath);
    }

    public class AddAndImportSceneResolver : IAddAndImportSceneResolver
    {
        private readonly IDiskProvider _diskProvider;
        private readonly IMovieService _movieService;
        private readonly ISearchForNewMovie _searchProxy;
        private readonly IVideoHashService _videoHashService;
        private readonly IFingerprintLookupClient _fingerprintLookupClient;
        private readonly IFileMatchEvaluator _fileMatchEvaluator;
        private readonly Logger _logger;

        public AddAndImportSceneResolver(IDiskProvider diskProvider,
                                         IMovieService movieService,
                                         ISearchForNewMovie searchProxy,
                                         IVideoHashService videoHashService,
                                         IFingerprintLookupClient fingerprintLookupClient,
                                         IFileMatchEvaluator fileMatchEvaluator,
                                         Logger logger)
        {
            _diskProvider = diskProvider;
            _movieService = movieService;
            _searchProxy = searchProxy;
            _videoHashService = videoHashService;
            _fingerprintLookupClient = fingerprintLookupClient;
            _fileMatchEvaluator = fileMatchEvaluator;
            _logger = logger;
        }

        public Movie Resolve(AddAndImportRequest request, string stagedPath)
        {
            if (request.MovieId is > 0)
            {
                return _movieService.GetMovie(request.MovieId.Value);
            }

            var candidates = request.LookupTerm.IsNotNullOrWhiteSpace()
                ? LookupMovies(request.LookupTerm)
                : ResolveByFingerprint(request, stagedPath);

            candidates = DistinctMovies(candidates);

            if (request.PossibleMovieIds is { Count: > 0 })
            {
                candidates = ApplyPossibleMovieIds(candidates, request.PossibleMovieIds);
            }

            return SelectSingle(candidates);
        }

        private List<Movie> ResolveByFingerprint(AddAndImportRequest request, string stagedPath)
        {
            var lookup = LookupFingerprint(request, stagedPath);

            if (lookup?.Candidates is not { Count: > 0 })
            {
                return new List<Movie>();
            }

            return (_fileMatchEvaluator.BuildCandidates(lookup, false) ?? new List<FingerprintCandidate>())
                .SelectMany(ResolveCandidate)
                .ToList();
        }

        private FingerprintLookupResult LookupFingerprint(AddAndImportRequest request, string stagedPath)
        {
            var (osHash, _) = _videoHashService.ComputeOsHashStamp(_diskProvider, stagedPath, _logger);
            var fingerprint = new FileFingerprint
            {
                Key = stagedPath,
                OsHash = request.Oshash.IsNotNullOrWhiteSpace() ? request.Oshash : osHash,
                PHash = request.Phash,
                Duration = request.Duration
            };

            if (fingerprint.OsHash.IsNullOrWhiteSpace() && fingerprint.PHash.IsNullOrWhiteSpace())
            {
                return null;
            }

            var lookups = _fingerprintLookupClient.Lookup(new[] { fingerprint }, false);

            return lookups != null && lookups.TryGetValue(stagedPath, out var lookup) ? lookup : null;
        }

        private IEnumerable<Movie> ResolveCandidate(FingerprintCandidate candidate)
        {
            if (candidate.MovieId is > 0)
            {
                return new[] { _movieService.GetMovie(candidate.MovieId.Value) };
            }

            return candidate.LookupTerm.IsNotNullOrWhiteSpace()
                ? LookupMovies(candidate.LookupTerm)
                : Enumerable.Empty<Movie>();
        }

        private List<Movie> LookupMovies(string term)
        {
            var results = _searchProxy.SearchForNewEntity(term) ?? new List<object>();

            return results.OfType<Movie>()
                          .Select(m => _movieService.FindByForeignId(m.ForeignId) ?? m)
                          .ToList();
        }

        private static List<Movie> DistinctMovies(IEnumerable<Movie> candidates)
        {
            return candidates.DistinctBy(m => m.Id > 0 ? $"id:{m.Id}" : $"foreign:{m.ForeignId}")
                             .Where(m => m.Id == 0 || m.ForeignId.IsNotNullOrWhiteSpace())
                             .ToList();
        }

        private List<Movie> ApplyPossibleMovieIds(List<Movie> candidates, List<int> possibleMovieIds)
        {
            var allowed = possibleMovieIds.ToHashSet();
            var filtered = candidates.Where(m => m.Id > 0 && allowed.Contains(m.Id)).ToList();

            if (filtered.Count == 1 || (filtered.Count == 0 && candidates.Count == 1 && candidates[0].Id == 0))
            {
                return filtered.Count == 1 ? filtered : candidates;
            }

            if (candidates.Count == 0)
            {
                return DistinctMovies(allowed.Select(_movieService.GetMovie));
            }

            return filtered.Count > 0 ? filtered : candidates.Where(m => allowed.Contains(m.Id)).ToList();
        }

        private static Movie SelectSingle(List<Movie> candidates)
        {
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
    }
}
