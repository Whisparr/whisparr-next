using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.MediaFiles.Fingerprints
{
    // Crowd-backed duration for a scene or movie, taken from fingerprint submissions.
    public class FingerprintDurationEvidence
    {
        private const string OsHashAlgorithm = "OSHASH";

        public int? Duration { get; set; }
        public int Submissions { get; set; }
        public string Algorithm { get; set; }
        public bool IsExactHash { get; set; }

        // Prefer an exact-hash match with the most submissions; submissions are the
        // crowd's confidence in the duration attached to that fingerprint.
        public static FingerprintDurationEvidence Best(IEnumerable<FingerprintCandidate> candidates, Movie movie)
        {
            if (candidates == null || movie == null)
            {
                return null;
            }

            return candidates
                .Where(c => c != null && c.Duration > 0 && !string.IsNullOrWhiteSpace(c.SceneId) && FileMatchEvaluator.IsFingerprintOf(movie, c.SceneId))
                .OrderBy(c => IsOsHash(c) ? 0 : 1)
                .ThenByDescending(c => c.Submissions)
                .ThenBy(c => c.Distance)
                .Select(c => new FingerprintDurationEvidence
                {
                    Duration = c.Duration,
                    Submissions = c.Submissions,
                    Algorithm = c.Algorithm,
                    IsExactHash = IsOsHash(c)
                })
                .FirstOrDefault();
        }

        public static bool Agrees(int? candidateDurationSeconds, double? fileDurationSeconds)
        {
            return candidateDurationSeconds.HasValue &&
                   fileDurationSeconds.HasValue &&
                   fileDurationSeconds.Value > 0 &&
                   Math.Abs(candidateDurationSeconds.Value - fileDurationSeconds.Value) <= FileMatchEvaluator.MaxDurationDifferenceSeconds;
        }

        private static bool IsOsHash(FingerprintCandidate candidate)
        {
            return string.Equals(candidate.Algorithm, OsHashAlgorithm, StringComparison.OrdinalIgnoreCase);
        }
    }
}
