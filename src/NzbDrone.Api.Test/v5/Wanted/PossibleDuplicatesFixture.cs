using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.MovieStats;
using NzbDrone.Core.Qualities;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.Wanted;
using Whisparr.Http;

namespace NzbDrone.Api.Test.v5.Wanted
{
    [Parallelizable(ParallelScope.Self)]
    public class PossibleDuplicatesFixture : TestBase<MissingController>
    {
        private Movie _missing;
        private Movie _library;

        [SetUp]
        public void Setup()
        {
            _missing = new Movie
            {
                Id = 2,
                MovieFileId = 0,
                Monitored = true,
                PossibleDuplicatesCheckedAt = DateTime.UtcNow,
                PossibleDuplicates = new List<PossibleDuplicateMatch>
                {
                    new()
                    {
                        LibraryMovieId = 1,
                        MovieFileId = 10,
                        Algorithm = "OSHASH",
                        Distance = 0,
                        Submissions = 5,
                        CandidateDuration = 3600,
                        FileDurationSeconds = 3600
                    }
                },
                MovieMetadata = new MovieMetadata
                {
                    ForeignId = "scene-b",
                    Title = "Missing Scene",
                    ItemType = ItemType.Scene
                }
            };

            _library = new Movie
            {
                Id = 1,
                MovieFileId = 10,
                Monitored = true,
                MovieMetadata = new MovieMetadata
                {
                    ForeignId = "scene-a",
                    Title = "Library Scene",
                    StudioTitle = "Studio A",
                    ReleaseDate = "2026-10-01",
                    Runtime = 60,
                    TpdbId = "tpdb-a",
                    ItemType = ItemType.Scene
                },
                MovieFile = new MovieFile
                {
                    Id = 10,
                    MovieId = 1,
                    Size = 1024 * 1024,
                    Quality = new QualityModel(Quality.HDTV720p),
                    MatchTier = MatchTier.Confirmed
                }
            };

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.MoviesWithoutFiles(It.IsAny<PagingSpec<Movie>>(), It.IsAny<HashSet<int>>()))
                .Returns((PagingSpec<Movie> spec, HashSet<int> tags) =>
                {
                    spec.Records = new List<Movie> { _missing };
                    spec.TotalRecords = 1;
                    return spec;
                });

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.FindByIds(It.IsAny<List<int>>()))
                .Returns<List<int>>(ids => new List<Movie> { _missing, _library }.Where(m => ids.Contains(m.Id)).ToList());

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetMovie(2))
                .Returns(_missing);

            Mocker.GetMock<IMovieStatisticsService>()
                .Setup(s => s.MovieStatistics(It.IsAny<int>()))
                .Returns(new MovieStatistics { MovieFileCount = 0 });
        }

        [Test]
        public void should_hydrate_possible_duplicates_on_missing_page()
        {
            var page = Subject.GetMissingMovies(new PagingRequestResource { Page = 1, PageSize = 10 });

            page.Records.Should().ContainSingle();
            var resource = page.Records.Single();
            resource.PossibleDuplicatesCheckedAt.Should().NotBeNull();
            resource.PossibleDuplicates.Should().ContainSingle();

            var duplicate = resource.PossibleDuplicates.Single();
            duplicate.LibraryMovieId.Should().Be(1);
            duplicate.LibraryTitle.Should().Be("Library Scene");
            duplicate.LibraryTitleSlug.Should().Be("scene-a");
            duplicate.LibraryStudioTitle.Should().Be("Studio A");
            duplicate.LibraryReleaseDate.Should().Be("2026-10-01");
            duplicate.LibraryRuntime.Should().Be(60);
            duplicate.LibraryTpdbId.Should().Be("tpdb-a");
            duplicate.LibraryMonitored.Should().BeTrue();
            duplicate.MovieFileId.Should().Be(10);
            duplicate.Size.Should().Be(1024 * 1024);
            duplicate.Quality.Quality.Name.Should().Be("HDTV-720p");
            duplicate.MatchTier.Should().Be(MatchTier.Confirmed);
            duplicate.Algorithm.Should().Be("OSHASH");
            duplicate.Distance.Should().Be(0);
            duplicate.Submissions.Should().Be(5);
        }

        [Test]
        public void should_check_selected_movies_and_return_hydrated_resources()
        {
            Mocker.GetMock<IPossibleDuplicateService>()
                .Setup(s => s.CheckMovies(It.IsAny<IReadOnlyCollection<int>>()))
                .Returns(new List<Movie> { _missing });

            var resources = Subject.CheckPossibleDuplicates(new PossibleDuplicatesCheckResource
            {
                MovieIds = new List<int> { 2, 2 }
            });

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.CheckMovies(It.Is<IReadOnlyCollection<int>>(ids => ids.Count == 1 && ids.Contains(2))), Times.Once);

            resources.Should().ContainSingle();
            resources.Single().PossibleDuplicates.Should().ContainSingle();
        }

        [Test]
        public void should_skip_check_when_no_ids_are_supplied()
        {
            var resources = Subject.CheckPossibleDuplicates(new PossibleDuplicatesCheckResource());

            resources.Should().BeEmpty();
            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.CheckMovies(It.IsAny<IReadOnlyCollection<int>>()), Times.Never);
        }

        [Test]
        public void should_hide_dismissed_matches_and_matches_for_deleted_library_scenes()
        {
            _missing.PossibleDuplicates[0].Dismissed = true;

            Subject.GetMissingMovies(new PagingRequestResource { Page = 1, PageSize = 10 })
                .Records.Single().PossibleDuplicates.Should().BeNullOrEmpty();

            _missing.PossibleDuplicates[0].Dismissed = false;
            _missing.PossibleDuplicates[0].LibraryMovieId = 999;

            Subject.GetMissingMovies(new PagingRequestResource { Page = 1, PageSize = 10 })
                .Records.Single().PossibleDuplicates.Should().BeNullOrEmpty();

            // GetMovies throws ModelNotFoundException on a deleted library scene; FindByIds skips it.
            Mocker.GetMock<IMovieService>()
                .Verify(s => s.GetMovies(It.IsAny<IEnumerable<int>>()), Times.Never);
        }

        [Test]
        public void should_persist_dismissal_for_selected_pair()
        {
            var result = Subject.DismissPossibleDuplicate(new PossibleDuplicateDismissResource
            {
                MovieId = 2,
                LibraryMovieId = 1,
                MovieFileId = 10
            });

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.Dismiss(2, 1, 10), Times.Once);

            result.Value.Id.Should().Be(2);
        }

        [Test]
        public void should_reject_invalid_dismissal_request()
        {
            var result = Subject.DismissPossibleDuplicate(new PossibleDuplicateDismissResource());

            result.Result.Should().BeOfType<BadRequestResult>();
            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.Dismiss(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<int>()), Times.Never);
        }

        [Test]
        public void should_return_not_found_when_dismissing_for_deleted_movie()
        {
            var result = Subject.DismissPossibleDuplicate(new PossibleDuplicateDismissResource
            {
                MovieId = 999,
                LibraryMovieId = 1,
                MovieFileId = 10
            });

            result.Result.Should().BeOfType<NotFoundResult>();
        }
    }
}
