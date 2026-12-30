using System.Collections.Generic;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.Fingerprints
{
    [TestFixture]
    public class FingerprintDurationEvidenceFixture : CoreTest
    {
        private const string SceneA = "aaaaaaaa-0000-0000-0000-000000000001";
        private const string SceneB = "bbbbbbbb-0000-0000-0000-000000000002";

        private static Movie Scene(string foreignId, string tpdbId = null)
        {
            return new Movie
            {
                MovieMetadata = new MovieMetadata { ForeignId = foreignId, TpdbId = tpdbId }
            };
        }

        private static FingerprintCandidate Candidate(string sceneId, int? duration, int submissions = 1, string algorithm = "OSHASH", int distance = 0)
        {
            return new FingerprintCandidate
            {
                SceneId = sceneId,
                Duration = duration,
                Submissions = submissions,
                Algorithm = algorithm,
                Distance = distance
            };
        }

        [Test]
        public void best_returns_null_without_candidates_or_movie()
        {
            FingerprintDurationEvidence.Best(null, Scene(SceneA)).Should().BeNull();
            FingerprintDurationEvidence.Best(new List<FingerprintCandidate>(), null).Should().BeNull();
        }

        [Test]
        public void best_ignores_unusable_candidates()
        {
            var candidates = new List<FingerprintCandidate>
            {
                null,
                Candidate(null, 944, 10),
                Candidate(SceneA, null, 10),
                Candidate(SceneA, 0, 10),
                Candidate(SceneB, 944, 10)
            };

            FingerprintDurationEvidence.Best(candidates, Scene(SceneA)).Should().BeNull();
        }

        [Test]
        public void best_prefers_oshash_over_phash()
        {
            var candidates = new List<FingerprintCandidate>
            {
                Candidate(SceneA, 940, 20, "PHASH", 1),
                Candidate(SceneA, 944, 2, "OSHASH")
            };

            var evidence = FingerprintDurationEvidence.Best(candidates, Scene(SceneA));

            evidence.Duration.Should().Be(944);
            evidence.Submissions.Should().Be(2);
            evidence.Algorithm.Should().Be("OSHASH");
            evidence.IsExactHash.Should().BeTrue();
        }

        [Test]
        public void best_prefers_most_submissions_then_closest_distance()
        {
            var candidates = new List<FingerprintCandidate>
            {
                Candidate(SceneA, 944, 3, "OSHASH"),
                Candidate(SceneA, 950, 8, "OSHASH"),
                Candidate(SceneA, 960, 8, "OSHASH")
            };

            FingerprintDurationEvidence.Best(candidates, Scene(SceneA)).Duration.Should().Be(950);
        }

        [Test]
        public void best_matches_tpdb_movie_by_tpdb_id()
        {
            var candidates = new List<FingerprintCandidate>
            {
                Candidate(SceneA, 944, 4)
            };

            var evidence = FingerprintDurationEvidence.Best(candidates, Scene("tpdbid:" + SceneA, SceneA));

            evidence.Should().NotBeNull();
            evidence.Duration.Should().Be(944);
        }

        [Test]
        public void agrees_within_five_seconds()
        {
            FingerprintDurationEvidence.Agrees(944, 944.4).Should().BeTrue();
            FingerprintDurationEvidence.Agrees(944, 949).Should().BeTrue();
            FingerprintDurationEvidence.Agrees(944, 939).Should().BeTrue();
        }

        [Test]
        public void disagrees_beyond_five_seconds_or_without_duration()
        {
            FingerprintDurationEvidence.Agrees(944, 950).Should().BeFalse();
            FingerprintDurationEvidence.Agrees(944, 938).Should().BeFalse();
            FingerprintDurationEvidence.Agrees(null, 944).Should().BeFalse();
            FingerprintDurationEvidence.Agrees(944, null).Should().BeFalse();
            FingerprintDurationEvidence.Agrees(944, 0).Should().BeFalse();
        }
    }
}
