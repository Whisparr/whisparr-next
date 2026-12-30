using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.Fingerprints
{
    [TestFixture]
    public class PossibleDuplicateServiceFixture : CoreTest<PossibleDuplicateService>
    {
        private List<Movie> _movies;
        private List<MovieFile> _files;
        private List<ImportFile> _importFiles;
        private Dictionary<string, FingerprintLookupResult> _results;
        private List<IReadOnlyCollection<FileFingerprint>> _lookups;
        private List<bool> _localOnlyFlags;
        private List<IList<Movie>> _duplicateSaves;

        [SetUp]
        public void Setup()
        {
            _movies = new List<Movie>();
            _files = new List<MovieFile>();
            _importFiles = new List<ImportFile>();
            _results = new Dictionary<string, FingerprintLookupResult>();
            _lookups = new List<IReadOnlyCollection<FileFingerprint>>();
            _localOnlyFlags = new List<bool>();
            _duplicateSaves = new List<IList<Movie>>();

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                .Returns<IEnumerable<int>>(ids => _movies.Where(m => ids.Contains(m.Id)).ToList());

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMovie(It.IsAny<int>()))
                .Returns<int>(id => _movies.FirstOrDefault(m => m.Id == id));

            Mocker.GetMock<IMediaFileRepository>()
                .Setup(r => r.GetFilesNeedingFingerprintCandidates(It.IsAny<int>(), It.IsAny<int>()))
                .Returns<int, int>((afterId, limit) => _files
                    .Where(f => f.FingerprintCandidatesCheckedAt == null &&
                                f.Id > afterId &&
                                (f.OsHash != null || f.PHash != null))
                    .OrderBy(f => f.Id)
                    .Take(limit)
                    .ToList());

            Mocker.GetMock<IMediaFileRepository>()
                .Setup(r => r.GetFilesWithFingerprintCandidates())
                .Returns(() => _files.Where(f => f.FingerprintCandidates != null).ToList());

            Mocker.GetMock<IImportFileRepository>()
                .Setup(r => r.GetFilesWithCandidates())
                .Returns(() => _importFiles);

            Mocker.GetMock<IFingerprintLookupClient>()
                .Setup(c => c.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), It.IsAny<bool>()))
                .Callback<IReadOnlyCollection<FileFingerprint>, bool>((f, localOnly) =>
                {
                    _lookups.Add(f);
                    _localOnlyFlags.Add(localOnly);
                })
                .Returns(() => _results);

            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.FindMissingMovieIdsBySceneIds(It.IsAny<IReadOnlyCollection<string>>()))
                .Returns(new List<int>());

            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.FindMissingMovieIdsWithPossibleDuplicate(It.IsAny<int?>(), It.IsAny<int?>()))
                .Returns(new List<int>());

            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.SavePossibleDuplicates(It.IsAny<IList<Movie>>()))
                .Callback<IList<Movie>>(movies => _duplicateSaves.Add(movies.ToList()));
        }

        [Test]
        public void should_flag_missing_scene_when_cached_library_file_matches_foreign_id()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = new List<FingerprintCandidateResult>
            {
                new() { SceneId = "scene-a", Algorithm = "OSHASH", Distance = 0, Submissions = 3, Duration = 3600 },
                new() { SceneId = "scene-b", Algorithm = "OSHASH", Distance = 0, Submissions = 5, Duration = 3600 }
            };

            var result = Subject.CheckMovies(new[] { missing.Id });

            result.Should().ContainSingle();
            result[0].PossibleDuplicates.Should().ContainSingle();
            result[0].PossibleDuplicates[0].LibraryMovieId.Should().Be(1);
            result[0].PossibleDuplicates[0].MovieFileId.Should().Be(10);
            result[0].PossibleDuplicates[0].Algorithm.Should().Be("OSHASH");
            result[0].PossibleDuplicatesCheckedAt.Should().NotBeNull();
            _lookups.Should().BeEmpty();
        }

        [Test]
        public void should_match_tpdb_id_case_insensitively()
        {
            var missing = Missing(2, "tpdbid:abc", "ABC");
            var file = File(10, 1);
            file.FingerprintCandidates = new List<FingerprintCandidateResult>
            {
                new() { SceneId = "abc", Algorithm = "OSHASH", Distance = 0, Submissions = 2, Duration = 3600 }
            };

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().ContainSingle();
            result[0].PossibleDuplicates[0].LibraryMovieId.Should().Be(1);
        }

        [Test]
        public void should_ignore_phash_above_distance_threshold()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = new List<FingerprintCandidateResult>
            {
                new() { SceneId = "scene-b", Algorithm = "PHASH", Distance = FileMatchEvaluator.MaxPHashDistance + 1, Submissions = 2, Duration = 3600 }
            };

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().BeEmpty();
            result[0].PossibleDuplicatesCheckedAt.Should().NotBeNull();
        }

        [Test]
        public void should_ignore_duration_mismatch()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1, runtimeSeconds: 3600);
            file.FingerprintCandidates = new List<FingerprintCandidateResult>
            {
                new() { SceneId = "scene-b", Algorithm = "OSHASH", Distance = 0, Submissions = 5, Duration = 100 }
            };

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().BeEmpty();
        }

        [Test]
        public void should_run_local_only_lookup_and_persist_candidates_on_manual_check()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = null;
            file.FingerprintCandidatesCheckedAt = null;
            _results["10"] = Matched(("scene-b", "OSHASH", 0, 4, 3600));

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().ContainSingle();
            file.FingerprintCandidates.Should().ContainSingle();
            file.FingerprintCandidatesCheckedAt.Should().NotBeNull();
            _lookups.Should().ContainSingle();
            _localOnlyFlags.Should().OnlyContain(localOnly => localOnly);
        }

        [Test]
        public void should_leave_trylater_rows_unstamped_for_retry()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = null;
            file.FingerprintCandidatesCheckedAt = null;
            _results["10"] = new FingerprintLookupResult { Status = FingerprintLookupStatus.TryLater };

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().BeEmpty();
            file.FingerprintCandidatesCheckedAt.Should().BeNull();
            _lookups.Should().ContainSingle();
        }

        [Test]
        public void should_budget_manual_check_to_one_batch()
        {
            var missing = Missing(2, "scene-b");
            var files = Enumerable.Range(1, 150)
                .Select(i =>
                {
                    var f = File(i, 1, $"os-{i}");
                    f.FingerprintCandidates = null;
                    f.FingerprintCandidatesCheckedAt = null;
                    return f;
                })
                .ToList();

            foreach (var file in files)
            {
                _results[file.Id.ToString(CultureInfo.InvariantCulture)] = Matched(("scene-b", "OSHASH", 0, 1, 3600));
            }

            Subject.CheckMovies(new[] { missing.Id });

            _lookups.Should().ContainSingle();
            _lookups[0].Should().HaveCount(PossibleDuplicateService.OnDemandFileBudget);
        }

        [Test]
        public void should_seed_candidates_from_cached_import_files_without_provider_lookup()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = null;
            file.FingerprintCandidatesCheckedAt = null;

            _importFiles.Add(new ImportFile
            {
                Id = 3,
                OsHash = "os-1",
                Candidates = new List<FingerprintCandidate>
                {
                    new() { SceneId = "scene-b", Algorithm = "OSHASH", Distance = 0, Submissions = 2, Duration = 3600 }
                },
                CandidatesCheckedAt = DateTime.UtcNow
            });

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().ContainSingle();
            file.FingerprintCandidatesCheckedAt.Should().NotBeNull();
            _lookups.Should().BeEmpty();
        }

        [Test]
        public void should_prefer_oshash_over_phash_evidence()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = new List<FingerprintCandidateResult>
            {
                new() { SceneId = "scene-b", Algorithm = "PHASH", Distance = 0, Submissions = 9, Duration = 3600 },
                new() { SceneId = "scene-b", Algorithm = "OSHASH", Distance = 0, Submissions = 1, Duration = 3600 }
            };

            var result = Subject.CheckMovies(new[] { missing.Id });

            result[0].PossibleDuplicates.Should().ContainSingle();
            result[0].PossibleDuplicates[0].Algorithm.Should().Be("OSHASH");
        }

        [Test]
        public void should_only_check_missing_movies()
        {
            var withFile = new Movie
            {
                Id = 1,
                MovieFileId = 10,
                Monitored = true,
                MovieMetadata = new MovieMetadata { ForeignId = "scene-a" }
            };
            _movies.Add(withFile);

            var result = Subject.CheckMovies(new[] { withFile.Id });

            result.Should().BeEmpty();
            _lookups.Should().BeEmpty();
            _duplicateSaves.Should().BeEmpty();
        }

        [Test]
        public void should_invalidate_affected_missing_movies_without_clearing_file_candidates()
        {
            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.FindMissingMovieIdsWithPossibleDuplicate(10, 1))
                .Returns(new List<int> { 2 });

            Subject.Invalidate(10, 1);

            Mocker.GetMock<IMovieRepository>()
                .Verify(r => r.ClearPossibleDuplicatesCheckedAt(It.Is<IReadOnlyCollection<int>>(ids => ids.Contains(2))), Times.Once);
        }

        [Test]
        public void should_invalidate_missing_movies_when_library_scene_is_deleted()
        {
            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.FindMissingMovieIdsWithPossibleDuplicate(null, 1))
                .Returns(new List<int> { 2 });

            Subject.InvalidateLibraryMovie(1);

            Mocker.GetMock<IMovieRepository>()
                .Verify(r => r.ClearPossibleDuplicatesCheckedAt(It.Is<IReadOnlyCollection<int>>(ids => ids.Contains(2))), Times.Once);
        }

        [Test]
        public void should_persist_and_preserve_dismissal_for_pair_on_recheck()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates.Add(new FingerprintCandidateResult
            {
                SceneId = "scene-b",
                Algorithm = "OSHASH",
                Distance = 0,
                Submissions = 5,
                Duration = 3600
            });

            Subject.CheckMovies(new[] { missing.Id });
            missing.PossibleDuplicates.Should().ContainSingle(d => !d.Dismissed);

            Subject.Dismiss(2, 1, 10);
            missing.PossibleDuplicates.Single().Dismissed.Should().BeTrue();
            _duplicateSaves.Last().Single().PossibleDuplicates.Single().Dismissed.Should().BeTrue();

            var rechecked = Subject.CheckMovies(new[] { missing.Id });
            rechecked.Single().PossibleDuplicates.Should().ContainSingle(d => d.Dismissed);
        }

        [Test]
        public void should_invalidate_cached_no_duplicate_scenes_when_new_file_candidates_arrive()
        {
            var missing = Missing(2, "scene-b");
            missing.PossibleDuplicates = new List<PossibleDuplicateMatch>();
            missing.PossibleDuplicatesCheckedAt = DateTime.UtcNow.AddDays(-1);

            var file = File(10, 1);
            file.FingerprintCandidates = null;
            file.FingerprintCandidatesCheckedAt = null;
            _results["10"] = Matched(("scene-b", "OSHASH", 0, 4, 3600));

            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.FindMissingMovieIdsBySceneIds(It.IsAny<IReadOnlyCollection<string>>()))
                .Returns(new List<int> { 2 });

            Subject.CheckMovies(new[] { missing.Id });

            Mocker.GetMock<IMovieRepository>()
                .Verify(r => r.ClearPossibleDuplicatesCheckedAt(It.Is<IReadOnlyCollection<int>>(ids => ids.Contains(2))), Times.Once);
        }

        [Test]
        public void should_schedule_incremental_refresh_via_command()
        {
            var missing = Missing(2, "scene-b");
            var file = File(10, 1);
            file.FingerprintCandidates = null;
            file.FingerprintCandidatesCheckedAt = null;
            _results["10"] = Matched(("scene-b", "OSHASH", 0, 4, 3600));

            Mocker.GetMock<IMovieRepository>()
                .Setup(r => r.GetMoviesNeedingPossibleDuplicatesCheck(It.IsAny<DateTime>(), It.IsAny<int>()))
                .Returns(new List<Movie> { missing });

            Subject.Execute(new NzbDrone.Core.MediaFiles.Fingerprints.Commands.CheckPossibleDuplicatesCommand());

            _lookups.Should().ContainSingle();
            _localOnlyFlags.Should().OnlyContain(localOnly => localOnly);
            missing.PossibleDuplicates.Should().ContainSingle();
            _duplicateSaves.Should().ContainSingle();
        }

        [Test]
        public void should_skip_import_candidate_scan_when_no_files_need_refresh()
        {
            var missing = Missing(2, "scene-b");

            Subject.CheckMovies(new[] { missing.Id });

            Mocker.GetMock<IImportFileRepository>()
                .Verify(r => r.GetFilesWithCandidates(), Times.Never);
            _lookups.Should().BeEmpty();
        }

        private static FingerprintLookupResult Matched(params (string SceneId, string Algorithm, int Distance, int Submissions, int? Duration)[] candidates)
        {
            return new FingerprintLookupResult
            {
                Status = FingerprintLookupStatus.Matched,
                Candidates = candidates.Select(c => new FingerprintCandidateResult
                {
                    SceneId = c.SceneId,
                    Algorithm = c.Algorithm,
                    Distance = c.Distance,
                    Submissions = c.Submissions,
                    Duration = c.Duration
                }).ToList()
            };
        }

        private Movie Missing(int id, string foreignId, string tpdbId = null)
        {
            var movie = new Movie
            {
                Id = id,
                MovieFileId = 0,
                Monitored = true,
                MovieMetadata = new MovieMetadata
                {
                    ForeignId = foreignId,
                    TpdbId = tpdbId,
                    ItemType = ItemType.Scene
                }
            };

            _movies.Add(movie);

            return movie;
        }

        private MovieFile File(int id, int movieId, string osHash = "os-1", string pHash = null, int runtimeSeconds = 3600)
        {
            var file = new MovieFile
            {
                Id = id,
                MovieId = movieId,
                OsHash = osHash,
                PHash = pHash,
                MediaInfo = new MediaInfoModel { RunTime = TimeSpan.FromSeconds(runtimeSeconds) },
                FingerprintCandidates = new List<FingerprintCandidateResult>(),
                FingerprintCandidatesCheckedAt = DateTime.UtcNow
            };

            _files.Add(file);

            return file;
        }
    }
}
