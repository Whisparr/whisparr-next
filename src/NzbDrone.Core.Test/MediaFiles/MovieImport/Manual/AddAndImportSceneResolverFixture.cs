using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.SkyHook.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Manual
{
    [TestFixture]
    public class AddAndImportSceneResolverFixture : CoreTest<AddAndImportSceneResolver>
    {
        private const string StagedPath = "/staging/scene.mp4";

        [Test]
        public void should_return_movie_by_explicit_id()
        {
            var existing = CreateLibraryMovie(7, "uuid-7");
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(7)).Returns(existing);

            Subject.Resolve(new AddAndImportRequest { Path = StagedPath, MovieId = 7 }, StagedPath).Should().BeSameAs(existing);
        }

        [Test]
        public void should_return_new_movie_from_uuid_lookup()
        {
            Mocker.GetMock<ISearchForNewMovie>()
                  .Setup(s => s.SearchForNewEntity("tpdb:uuid-1", null))
                  .Returns(new List<object> { CreateLookupMovie("uuid-1") });

            var movie = Subject.Resolve(new AddAndImportRequest { Path = StagedPath, LookupTerm = "tpdb:uuid-1" }, StagedPath);

            movie.Id.Should().Be(0);
            movie.ForeignId.Should().Be("uuid-1");
        }

        [Test]
        public void should_reuse_existing_movie_when_uuid_lookup_finds_a_library_item()
        {
            var existing = CreateLibraryMovie(9, "uuid-9");

            Mocker.GetMock<ISearchForNewMovie>()
                  .Setup(s => s.SearchForNewEntity("stash:uuid-9", null))
                  .Returns(new List<object> { CreateLookupMovie("uuid-9") });
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.FindByForeignId("uuid-9"))
                  .Returns(existing);

            var movie = Subject.Resolve(new AddAndImportRequest { Path = StagedPath, LookupTerm = "stash:uuid-9" }, StagedPath);

            movie.Id.Should().Be(9);
        }

        [Test]
        public void should_resolve_from_fingerprint_evidence()
        {
            var existing = CreateLibraryMovie(7, "uuid-7");

            Mocker.GetMock<IVideoHashService>()
                  .Setup(s => s.ComputeOsHash(StagedPath))
                  .Returns("computed-oshash");
            Mocker.GetMock<IFingerprintLookupClient>()
                  .Setup(s => s.Lookup(It.IsAny<IReadOnlyCollection<FileFingerprint>>(), false))
                  .Returns((IReadOnlyCollection<FileFingerprint> files, bool localOnly) =>
                  {
                      var key = files.First().Key;

                      return new Dictionary<string, FingerprintLookupResult>
                      {
                          { key, new FingerprintLookupResult { Key = key, Status = FingerprintLookupStatus.Matched, Candidates = new List<FingerprintCandidateResult> { new() { SceneId = "uuid-7" } } } }
                      };
                  });
            Mocker.GetMock<IFileMatchEvaluator>()
                  .Setup(s => s.BuildCandidates(It.IsAny<FingerprintLookupResult>(), false))
                  .Returns(new List<FingerprintCandidate> { new() { MovieId = 7, SceneId = "uuid-7" } });
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(7)).Returns(existing);

            var movie = Subject.Resolve(new AddAndImportRequest { Path = StagedPath, Oshash = "oshash-1" }, StagedPath);

            movie.Id.Should().Be(7);
            Mocker.GetMock<ISearchForNewMovie>().Verify(s => s.SearchForNewEntity(It.IsAny<string>(), It.IsAny<ItemType?>()), Times.Never());
        }

        [Test]
        public void should_disambiguate_with_a_single_possible_movie_id()
        {
            var existing = CreateLibraryMovie(7, "uuid-7");
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(7)).Returns(existing);

            var request = new AddAndImportRequest
            {
                Path = StagedPath,
                PossibleMovieIds = new List<int> { 7 }
            };

            var movie = Subject.Resolve(request, StagedPath);

            movie.Id.Should().Be(7);
        }

        [Test]
        public void should_throw_ambiguous_match_with_candidate_ids()
        {
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(7)).Returns(CreateLibraryMovie(7, "uuid-7"));
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(9)).Returns(CreateLibraryMovie(9, "uuid-9"));

            var request = new AddAndImportRequest
            {
                Path = StagedPath,
                PossibleMovieIds = new List<int> { 7, 9 }
            };

            var exception = Assert.Throws<AmbiguousSceneMatchException>(() => Subject.Resolve(request, StagedPath));

            exception.CandidateMovieIds.Should().Equal(7, 9);
        }

        [Test]
        public void should_throw_bad_request_when_nothing_matches()
        {
            Mocker.GetMock<ISearchForNewMovie>()
                  .Setup(s => s.SearchForNewEntity("missing", null))
                  .Returns(new List<object>());

            var request = new AddAndImportRequest
            {
                Path = StagedPath,
                LookupTerm = "missing"
            };

            Assert.Throws<BadRequestException>(() => Subject.Resolve(request, StagedPath));
        }

        private static Movie CreateLookupMovie(string foreignId)
        {
            return new Movie
            {
                MovieMetadata = new MovieMetadata
                {
                    ForeignId = foreignId,
                    TpdbId = foreignId,
                    Title = "Scene",
                    ItemType = ItemType.Scene
                }
            };
        }

        private static Movie CreateLibraryMovie(int id, string foreignId)
        {
            var movie = CreateLookupMovie(foreignId);
            movie.Id = id;
            return movie;
        }
    }
}
