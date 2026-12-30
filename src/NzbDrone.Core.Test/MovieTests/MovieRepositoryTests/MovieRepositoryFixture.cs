using System;
using System.Collections.Generic;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.AlternativeTitles;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.CustomFormats;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MovieTests.MovieRepositoryTests
{
    [TestFixture]

    public class MovieRepositoryFixture : DbTest<MovieRepository, Movie>
    {
        private IQualityProfileRepository _profileRepository;
        private int _metadataSequence;

        [SetUp]
        public void Setup()
        {
            _metadataSequence = 0;
            _profileRepository = Mocker.Resolve<QualityProfileRepository>();
            Mocker.SetConstant<IQualityProfileRepository>(_profileRepository);

            Mocker.GetMock<ICustomFormatService>()
                .Setup(x => x.All())
                .Returns(new List<CustomFormat>());
        }

        [Test]
        public void should_load_quality_profile()
        {
            var profile = new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p, Quality.DVD, Quality.HDTV720p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                MinFormatScore = 0,
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            };

            _profileRepository.Insert(profile);

            var movie = Builder<Movie>.CreateNew().BuildNew();
            movie.QualityProfileId = profile.Id;

            Subject.Insert(movie);

            Subject.All().Single().QualityProfile.Should().NotBeNull();
        }

        [Test]
        public void should_find_ids_of_movies_added_since()
        {
            var since = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
            var movies = Builder<Movie>.CreateListOfSize(3)
                                       .All().With(m => m.Id = 0)
                                       .TheFirst(1).With(m => m.Added = since.AddMinutes(-1))
                                       .TheNext(1).With(m => m.Added = since)
                                       .TheNext(1).With(m => m.Added = since.AddDays(1))
                                       .BuildListOfNew();

            Subject.InsertMany(movies);

            Subject.AllMovieIdsAddedSince(since).Should().BeEquivalentTo(new[] { movies[1].Id, movies[2].Id });
        }

        [Test]
        public void should_load_quality_profile_when_finding_movie_by_year()
        {
            var profile = GivenProfile();
            var movie = GivenTitledMovie(profile.Id, "Regression Test Movie", ItemType.Movie);

            var result = Subject.FindByYear(ItemType.Movie, 2020).Should().ContainSingle().Which;

            result.Id.Should().Be(movie.Id);
            result.QualityProfile.Should().NotBeNull();
            result.QualityProfile.Id.Should().Be(profile.Id);
        }

        [Test]
        public void should_fall_back_to_a_quality_profile_when_finding_movie_by_year_with_missing_profile()
        {
            var profile = GivenProfile();
            GivenTitledMovie(profile.Id + 100, "Orphaned Profile Movie", ItemType.Movie);

            var result = Subject.FindByYear(ItemType.Movie, 2020).Should().ContainSingle().Which;

            result.QualityProfile.Should().NotBeNull();
            result.QualityProfile.Id.Should().Be(profile.Id);
        }

        // whisparr/whisparr-next#178: decision specs read subject.Movie.MovieFile, so the
        // fuzzy-year candidates must carry the file the movie points at.
        [Test]
        public void should_load_movie_file_when_finding_movie_by_year()
        {
            var profile = GivenProfile();
            var movie = GivenTitledMovieWithFile(profile.Id, "Fuzzy Year Movie", ItemType.Movie, Quality.HDTV720p);

            var result = Subject.FindByYear(ItemType.Movie, 2020).Should().ContainSingle().Which;

            result.Id.Should().Be(movie.Id);
            result.MovieFile.Should().NotBeNull();
            result.MovieFile.Id.Should().Be(movie.MovieFileId);
            result.MovieFile.Quality.Quality.Id.Should().Be(Quality.HDTV720p.Id);
            result.QualityProfile.Should().NotBeNull();
        }

        [Test]
        public void should_not_load_movie_file_when_finding_movie_by_year_and_movie_has_none()
        {
            var profile = GivenProfile();
            GivenTitledMovie(profile.Id, "Fileless Movie", ItemType.Movie);

            var result = Subject.FindByYear(ItemType.Movie, 2020).Should().ContainSingle().Which;

            result.MovieFile.Should().BeNull();
        }

        // The file columns exclude MediaInfo, the ~7KB ffprobe blob no decision spec reads.
        [Test]
        public void should_not_load_media_info_when_finding_movie_by_year()
        {
            var profile = GivenProfile();
            GivenTitledMovieWithFile(profile.Id, "Fuzzy Year Movie", ItemType.Movie, Quality.HDTV720p);

            var result = Subject.FindByYear(ItemType.Movie, 2020).Should().ContainSingle().Which;

            result.MovieFile.Should().NotBeNull();
            result.MovieFile.MediaInfo.Should().BeNull();
        }

        // A multi-file movie (#146) must yield ONE candidate: joining every file of the movie
        // (Movies.Id = MovieFiles.MovieId) would duplicate it, and the identical duplicate
        // scores trip FindFuzzyMovieByYear's ambiguity margin (#178).
        [Test]
        public void should_return_a_single_candidate_for_a_multi_file_movie_when_finding_movie_by_year()
        {
            var profile = GivenProfile();
            var movie = GivenTitledMovieWithFile(profile.Id, "Multi File Movie", ItemType.Movie, Quality.HDTV720p);

            var secondFile = Db.Insert(Builder<MovieFile>.CreateNew()
                .With(f => f.Id = 0)
                .With(f => f.MovieId = movie.Id)
                .With(f => f.Quality = new QualityModel(Quality.Bluray1080p))
                .With(f => f.Languages = new List<Language> { Language.English })
                .BuildNew());

            var results = Subject.FindByYear(ItemType.Movie, 2020);

            results.Should().ContainSingle();
            results.Single().Id.Should().Be(movie.Id);

            // The movie's own pointer wins: the referenced file is loaded, the sibling is not.
            results.Single().MovieFile.Id.Should().Be(movie.MovieFileId);
            results.Single().MovieFile.Id.Should().NotBe(secondFile.Id);
        }

        [Test]
        public void should_load_movie_file_on_paged()
        {
            var profile = GivenProfile();
            var movieFile = GivenMovieFile(Quality.HDTV720p);
            GivenPagedMovie(profile.Id, movieFile.Id);

            var movie = Subject.GetPaged(PagingSpec()).Records.Single();

            movie.MovieFile.Should().NotBeNull();
            movie.MovieFile.Quality.Quality.Id.Should().Be(Quality.HDTV720p.Id);
        }

        [Test]
        public void should_load_quality_profile_on_paged()
        {
            var profile = GivenProfile();
            var movieFile = GivenMovieFile(Quality.HDTV720p);
            GivenPagedMovie(profile.Id, movieFile.Id);

            // MovieFileResource.ToResource dereferences this to compute QualityCutoffNotMet.
            Subject.GetPaged(PagingSpec()).Records.Single().QualityProfile.Should().NotBeNull();
        }

        [Test]
        public void should_not_load_media_info_on_paged()
        {
            var profile = GivenProfile();
            var movieFile = GivenMovieFile(Quality.HDTV720p);
            GivenPagedMovie(profile.Id, movieFile.Id);

            // The paged index never renders MediaInfo, so its ~7KB blob is left out of the query.
            Subject.GetPaged(PagingSpec()).Records.Single().MovieFile.MediaInfo.Should().BeNull();
        }

        [Test]
        public void should_not_load_movie_file_when_movie_has_none()
        {
            var profile = GivenProfile();
            GivenPagedMovie(profile.Id, 0);

            Subject.GetPaged(PagingSpec()).Records.Single().MovieFile.Should().BeNull();
        }

        // A dangling QualityProfileId must still resolve to a profile: MovieFileResource.ToResource
        // dereferences it unconditionally, so a null here would throw when mapping the resource.
        [Test]
        public void should_fall_back_to_a_profile_when_quality_profile_is_missing()
        {
            var profile = GivenProfile();
            var movieFile = GivenMovieFile(Quality.HDTV720p);
            GivenPagedMovie(qualityProfileId: 999, movieFileId: movieFile.Id);

            var movie = Subject.GetPaged(PagingSpec()).Records.Single();

            movie.QualityProfile.Should().NotBeNull();
            movie.QualityProfile.Id.Should().Be(profile.Id);
            movie.MovieFile.Should().NotBeNull();
        }

        // MoviesWithoutFiles shares PagedQuery with GetPaged but GROUPs BY Movies.Id, so it must
        // keep selecting only Movies/MovieMetadata columns: a bare MovieFile column under that
        // GROUP BY errors on Postgres.
        [Test]
        public void should_still_page_movies_without_files()
        {
            var profile = GivenProfile();
            GivenPagedMovie(profile.Id, movieFileId: 0);

            var spec = PagingSpec();
            Subject.MoviesWithoutFiles(spec);

            spec.Records.Should().HaveCount(1);
            spec.TotalRecords.Should().Be(1);
        }

        [Test]
        public void should_filter_movies_without_files_by_tag()
        {
            var profile = GivenProfile();
            var tagged = GivenPagedMovie(profile.Id, movieFileId: 0, tags: new HashSet<int> { 1, 2 });
            GivenPagedMovie(profile.Id, movieFileId: 0, tags: new HashSet<int> { 3 });
            GivenPagedMovie(profile.Id, movieFileId: 0);

            var spec = PagingSpec();
            Subject.MoviesWithoutFiles(spec, new HashSet<int> { 2 });

            spec.Records.Should().ContainSingle().Which.Id.Should().Be(tagged.Id);
            spec.TotalRecords.Should().Be(1);
        }

        [Test]
        public void should_match_a_movie_carrying_any_of_the_filtered_tags()
        {
            var profile = GivenProfile();
            GivenPagedMovie(profile.Id, movieFileId: 0, tags: new HashSet<int> { 7 });
            GivenPagedMovie(profile.Id, movieFileId: 0, tags: new HashSet<int> { 8 });

            var spec = PagingSpec();
            Subject.MoviesWithoutFiles(spec, new HashSet<int> { 7, 8 });

            spec.Records.Should().HaveCount(2);
        }

        [Test]
        public void should_not_filter_movies_without_files_when_no_tags_given()
        {
            var profile = GivenProfile();
            GivenPagedMovie(profile.Id, movieFileId: 0, tags: new HashSet<int> { 1 });
            GivenPagedMovie(profile.Id, movieFileId: 0);

            var spec = PagingSpec();
            Subject.MoviesWithoutFiles(spec, new HashSet<int>());

            spec.Records.Should().HaveCount(2);
        }

        [Test]
        public void should_filter_cutoff_unmet_by_tag()
        {
            var profile = GivenProfile();
            var tagged = GivenPagedMovieWithFile(profile.Id, Quality.HDTV720p, tags: new HashSet<int> { 4 });
            GivenPagedMovieWithFile(profile.Id, Quality.HDTV720p, tags: new HashSet<int> { 5 });

            var spec = PagingSpec();
            Subject.MoviesWhereCutoffUnmet(spec, GivenQualitiesBelowCutoff(profile), new HashSet<int> { 4 });

            spec.Records.Should().ContainSingle().Which.Id.Should().Be(tagged.Id);
        }

        [Test]
        public void should_filter_cutoff_unmet_by_quality()
        {
            var profile = GivenProfile();
            var dvdMovie = GivenPagedMovieWithFile(profile.Id, Quality.DVD);
            GivenPagedMovieWithFile(profile.Id, Quality.HDTV720p);

            var spec = PagingSpec();
            Subject.MoviesWhereCutoffUnmet(spec, GivenQualitiesBelowCutoff(profile), quality: new List<int> { Quality.DVD.Id });

            spec.Records.Should().ContainSingle().Which.Id.Should().Be(dvdMovie.Id);
        }

        [Test]
        public void should_not_filter_cutoff_unmet_when_no_tags_or_qualities_given()
        {
            var profile = GivenProfile();
            GivenPagedMovieWithFile(profile.Id, Quality.DVD, tags: new HashSet<int> { 1 });
            GivenPagedMovieWithFile(profile.Id, Quality.HDTV720p);

            var spec = PagingSpec();
            Subject.MoviesWhereCutoffUnmet(spec, GivenQualitiesBelowCutoff(profile));

            spec.Records.Should().HaveCount(2);
        }

        [Test]
        public void should_search_movie_titles_by_clean_title_or_foreign_id()
        {
            var profile = GivenProfile();
            var scene = GivenTitledMovie(profile.Id, "Anna Goes To The Beach", ItemType.Scene);
            var movie = GivenTitledMovie(profile.Id, "Meet Anna", ItemType.Movie);
            var byId = GivenTitledMovie(profile.Id, "Unrelated", ItemType.Scene);
            GivenTitledMovie(profile.Id, "Someone Else", ItemType.Scene);

            var foreignId = Db.All<MovieMetadata>().Single(m => m.Id == byId.MovieMetadataId).ForeignId;

            var results = Subject.SearchMovieTitles("anna", foreignId);

            results.Select(r => r.Id).Should().BeEquivalentTo(new[] { scene.Id, movie.Id, byId.Id });

            var sceneMatch = results.Single(r => r.Id == scene.Id);
            sceneMatch.Title.Should().Be("Anna Goes To The Beach");
            sceneMatch.CleanTitle.Should().Be("Anna Goes To The Beach".CleanMovieTitle());
            sceneMatch.ItemType.Should().Be(ItemType.Scene);
            results.Single(r => r.Id == movie.Id).ItemType.Should().Be(ItemType.Movie);
        }

        [TestCase("GAR-204")]
        [TestCase("gar204")]
        [TestCase("GAR 204")]
        [TestCase("GAR")]
        public void should_search_movie_titles_by_jav_code(string query)
        {
            var profile = GivenProfile();
            var jav = GivenTitledMovie(profile.Id, "A Long English Title", ItemType.Jav);
            var other = GivenTitledMovie(profile.Id, "Another Long Title", ItemType.Jav);
            GivenCode(jav, "GAR-204");
            GivenCode(other, "ABC-100");

            var results = Subject.SearchMovieTitles(query.CleanMovieTitle(), query);

            results.Should().ContainSingle();
            results[0].Id.Should().Be(jav.Id);
            results[0].Code.Should().Be("GAR-204");
        }

        [Test]
        public void should_not_search_movie_titles_by_code_infix()
        {
            var profile = GivenProfile();
            var jav = GivenTitledMovie(profile.Id, "A Long English Title", ItemType.Jav);
            GivenCode(jav, "GAR-204");

            Subject.SearchMovieTitles("204", "204").Should().BeEmpty();
        }

        [Test]
        public void should_not_match_every_code_when_query_has_no_letters_or_digits()
        {
            var profile = GivenProfile();
            var jav = GivenTitledMovie(profile.Id, "A Long English Title", ItemType.Jav);
            GivenCode(jav, "GAR-204");

            Subject.SearchMovieTitles("zzzz", "---").Should().BeEmpty();
        }

        [Test]
        public void should_page_ids_then_hydrate_in_order()
        {
            var profile = GivenProfile();
            var first = GivenPagedMovie(profile.Id, movieFileId: 0);
            var second = GivenPagedMovie(profile.Id, movieFileId: 0);
            var third = GivenPagedMovie(profile.Id, movieFileId: 0);

            var page1 = Subject.GetPaged(new PagingSpec<Movie> { Page = 1, PageSize = 2 });
            var page2 = Subject.GetPaged(new PagingSpec<Movie> { Page = 2, PageSize = 2 });

            page1.TotalRecords.Should().Be(3);
            page1.Records.Select(m => m.Id).Should().ContainInOrder(first.Id, second.Id);
            page1.Records.Should().OnlyContain(m => m.MovieMetadata.Value != null);

            page2.TotalRecords.Should().Be(3);
            page2.Records.Select(m => m.Id).Should().ContainSingle().Which.Should().Be(third.Id);
        }

        [Test]
        public void should_return_empty_records_with_total_when_page_out_of_range()
        {
            var profile = GivenProfile();
            GivenPagedMovie(profile.Id, movieFileId: 0);

            var spec = Subject.GetPaged(new PagingSpec<Movie> { Page = 5, PageSize = 10 });

            spec.Records.Should().BeEmpty();
            spec.TotalRecords.Should().Be(1);
        }

        [Test]
        public void should_keep_sorttitle_order_when_hydrating_page()
        {
            var profile = GivenProfile();
            var charlie = GivenPagedMovie(profile.Id, movieFileId: 0);
            var alpha = GivenPagedMovie(profile.Id, movieFileId: 0);
            var bravo = GivenPagedMovie(profile.Id, movieFileId: 0);
            GivenSortTitle(charlie, "charlie");
            GivenSortTitle(alpha, "alpha");
            GivenSortTitle(bravo, "bravo");

            var spec = Subject.GetPaged(new PagingSpec<Movie>
            {
                Page = 1,
                PageSize = 10,
                SortKey = "MovieMetadata.SortTitle",
                SortDirection = SortDirection.Ascending
            });

            spec.TotalRecords.Should().Be(3);
            spec.Records.Select(m => m.Id).Should().ContainInOrder(alpha.Id, bravo.Id, charlie.Id);
        }

        [Test]
        public void should_find_movie_by_tpdb_id_and_stash_id()
        {
            var profile = GivenProfile();
            var movie = GivenPagedMovie(profile.Id, movieFileId: 0);
            var metadata = Db.All<MovieMetadata>().Single(m => m.Id == movie.MovieMetadataId);
            metadata.TpdbId = "tpdb-uuid";
            metadata.StashId = "stash-uuid";
            Db.Update(metadata);

            Subject.FindByTpdbId("tpdb-uuid").Id.Should().Be(movie.Id);
            Subject.FindByStashId("stash-uuid").Id.Should().Be(movie.Id);
            Subject.FindByStashId("missing").Should().BeNull();
        }

        [Test]
        public void should_get_movies_in_ascending_id_order_after_cursor()
        {
            var profile = GivenProfile();
            var first = GivenPagedMovie(profile.Id, movieFileId: 0);
            var second = GivenPagedMovie(profile.Id, movieFileId: 0);
            var third = GivenPagedMovie(profile.Id, movieFileId: 0);

            var page1 = Subject.GetMoviesAfterId(0, 2);
            page1.Movies.Select(m => m.Id).Should().ContainInOrder(first.Id, second.Id);
            page1.Movies.Should().OnlyContain(m => m.MovieMetadata.Value != null);
            page1.NextCursorId.Should().Be(second.Id);

            var page2 = Subject.GetMoviesAfterId(page1.NextCursorId.Value, 2);
            page2.Movies.Select(m => m.Id).Should().ContainSingle().Which.Should().Be(third.Id);
            page2.NextCursorId.Should().BeNull();

            Subject.GetMoviesAfterId(third.Id, 2).Movies.Should().BeEmpty();
        }

        [Test]
        public void should_derive_cursor_from_id_query_even_when_a_row_is_orphaned()
        {
            var profile = GivenProfile();
            var first = GivenPagedMovie(profile.Id, movieFileId: 0);
            var orphan = GivenPagedMovie(profile.Id, movieFileId: 0);
            var third = GivenPagedMovie(profile.Id, movieFileId: 0);
            var fourth = GivenPagedMovie(profile.Id, movieFileId: 0);

            Db.Delete(Db.All<MovieMetadata>().Single(m => m.Id == orphan.MovieMetadataId));

            var page1 = Subject.GetMoviesAfterId(0, 2);
            page1.Movies.Select(m => m.Id).Should().ContainSingle().Which.Should().Be(first.Id);
            page1.NextCursorId.Should().Be(orphan.Id);

            var page2 = Subject.GetMoviesAfterId(page1.NextCursorId.Value, 2);
            page2.Movies.Select(m => m.Id).Should().ContainInOrder(third.Id, fourth.Id);
            page2.NextCursorId.Should().BeNull();
        }

        [Test]
        public void should_load_alternative_titles_and_media_info_on_cursor_page()
        {
            var profile = GivenProfile();
            var movie = GivenPagedMovieWithFile(profile.Id, Quality.HDTV720p);
            Db.Insert(new AlternativeTitle("Alternate Cut") { MovieMetadataId = movie.MovieMetadataId });

            var page = Subject.GetMoviesAfterId(0, 10);

            var result = page.Movies.Should().ContainSingle().Which;
            result.MovieMetadata.Value.AlternativeTitles.Should().ContainSingle().Which.Title.Should().Be("Alternate Cut");
            result.MovieFile.Should().NotBeNull();
            result.MovieFile.MediaInfo.Should().NotBeNull();
            result.MovieFile.MediaInfo.VideoFormat.Should().Be("h264");
        }

        [Test]
        public void should_get_titles_of_only_the_studios_scenes()
        {
            var profile = GivenProfile();
            var scene = GivenTitledMovie(profile.Id, "Shower Sex", ItemType.Scene);
            var other = GivenTitledMovie(profile.Id, "Poolside", ItemType.Scene);

            var metadata = Db.All<MovieMetadata>().ToDictionary(m => m.Id);
            metadata[scene.MovieMetadataId].StudioForeignId = "helix";
            metadata[other.MovieMetadataId].StudioForeignId = "other";
            Db.Update(metadata[scene.MovieMetadataId]);
            Db.Update(metadata[other.MovieMetadataId]);

            var results = Subject.GetStudioTitles("helix");

            results.Should().ContainSingle();
            results[0].Id.Should().Be(scene.Id);
            results[0].Title.Should().Be("Shower Sex");
            results[0].ForeignId.Should().Be(metadata[scene.MovieMetadataId].ForeignId);
        }

        [Test]
        public void should_get_existing_movies_and_skip_deleted_ids()
        {
            var profile = GivenProfile();
            var scene = GivenTitledMovie(profile.Id, "Shower Sex", ItemType.Scene);

            var results = Subject.GetExisting(new List<int> { scene.Id, scene.Id + 1000 });

            results.Should().ContainSingle();
            results[0].Id.Should().Be(scene.Id);
            results[0].MovieMetadata.Value.Title.Should().Be("Shower Sex");
            Subject.GetExisting(new List<int>()).Should().BeEmpty();
        }

        [Test]
        public void should_return_only_scene_and_jav_foreign_ids()
        {
            var profile = GivenProfile();
            var scene = GivenTitledMovie(profile.Id, "A Scene", ItemType.Scene);
            var jav = GivenTitledMovie(profile.Id, "A Jav", ItemType.Jav);
            GivenTitledMovie(profile.Id, "A Movie", ItemType.Movie);

            var ids = Db.All<MovieMetadata>().Where(m => m.Id == scene.MovieMetadataId || m.Id == jav.MovieMetadataId).Select(m => m.ForeignId);

            Subject.AllSceneForeignIds().Should().BeEquivalentTo(ids);
        }

        [Test]
        public void should_find_only_the_requested_scene_and_jav_foreign_ids()
        {
            var profile = GivenProfile();
            var scene = GivenTitledMovie(profile.Id, "A Scene", ItemType.Scene);
            var otherScene = GivenTitledMovie(profile.Id, "Another Scene", ItemType.Scene);
            var jav = GivenTitledMovie(profile.Id, "A Jav", ItemType.Jav);
            var movie = GivenTitledMovie(profile.Id, "A Movie", ItemType.Movie);

            var foreignIds = Db.All<MovieMetadata>().ToDictionary(m => m.Id, m => m.ForeignId);

            var found = Subject.FindSceneForeignIds(new List<string>
            {
                foreignIds[scene.MovieMetadataId],
                foreignIds[jav.MovieMetadataId],
                foreignIds[movie.MovieMetadataId],
                "not-in-library"
            });

            found.Should().BeEquivalentTo(foreignIds[scene.MovieMetadataId], foreignIds[jav.MovieMetadataId]);
            found.Should().NotContain(foreignIds[otherScene.MovieMetadataId]);
        }

        [Test]
        public void should_find_nothing_for_no_foreign_ids()
        {
            Subject.FindSceneForeignIds(new List<string>()).Should().BeEmpty();
        }

        [Test]
        public void find_by_jav_code_ignores_scene_with_same_code()
        {
            var profile = GivenProfile();
            var scene = GivenTitledMovie(profile.Id, "A Scene", ItemType.Scene);
            var jav = GivenTitledMovie(profile.Id, "A Jav", ItemType.Jav);

            foreach (var id in new[] { scene.MovieMetadataId, jav.MovieMetadataId })
            {
                var metadata = Db.All<MovieMetadata>().Single(m => m.Id == id);
                metadata.Code = "ABP-123";
                Db.Update(metadata);
            }

            Subject.FindByJavCode("ABP-123").Id.Should().Be(jav.Id);
            Subject.FindByJavCode("ABP-124").Should().BeNull();
        }

        [Test]
        public void should_get_only_monitored_movies_between_dates()
        {
            var profile = GivenProfile();
            var monitored = GivenPagedMovie(profile.Id, movieFileId: 0);
            var unmonitored = GivenPagedMovie(profile.Id, movieFileId: 0);

            unmonitored.Monitored = false;
            Subject.Update(unmonitored);

            foreach (var metadata in Db.All<MovieMetadata>())
            {
                metadata.ReleaseDateUtc = new System.DateTime(2020, 6, 1, 0, 0, 0, System.DateTimeKind.Utc);
                Db.Update(metadata);
            }

            monitored.Monitored = true;
            Subject.Update(monitored);

            Subject.MoviesBetweenDates(new System.DateTime(2020, 1, 1, 0, 0, 0, System.DateTimeKind.Utc), new System.DateTime(2020, 12, 31, 0, 0, 0, System.DateTimeKind.Utc), false)
                .Should().ContainSingle().Which.Id.Should().Be(monitored.Id);

            Subject.MoviesBetweenDates(new System.DateTime(2020, 1, 1, 0, 0, 0, System.DateTimeKind.Utc), new System.DateTime(2020, 12, 31, 0, 0, 0, System.DateTimeKind.Utc), true)
                .Should().HaveCount(2);
        }

        // Cutoff is Bluray1080p, so anything below it is unmet.
        private static List<QualitiesBelowCutoff> GivenQualitiesBelowCutoff(QualityProfile profile)
        {
            return new List<QualitiesBelowCutoff>
            {
                new QualitiesBelowCutoff(profile.Id, new[] { Quality.HDTV720p.Id, Quality.DVD.Id })
            };
        }

        private static PagingSpec<Movie> PagingSpec() => new PagingSpec<Movie>
        {
            Page = 1,
            PageSize = 10
        };

        private QualityProfile GivenProfile()
        {
            var profile = new QualityProfile
            {
                Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p, Quality.DVD, Quality.HDTV720p),
                FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                MinFormatScore = 0,
                Cutoff = Quality.Bluray1080p.Id,
                Name = "TestProfile"
            };

            _profileRepository.Insert(profile);

            return profile;
        }

        private MovieFile GivenMovieFile(Quality quality)
        {
            var movieFile = Builder<MovieFile>.CreateNew()
                .With(f => f.Id = 0)
                .With(f => f.Quality = new QualityModel(quality))
                .With(f => f.Languages = new List<Language> { Language.English })
                .With(f => f.MediaInfo = new MediaInfoModel { RawStreamData = "{ \"streams\": [] }", VideoFormat = "h264" })
                .BuildNew();

            return Db.Insert(movieFile);
        }

        // PagedBuilder INNER JOINs MovieMetadata, so a paged movie needs a metadata row to match.
        private Movie GivenPagedMovie(int qualityProfileId, int movieFileId, int year = 2020, HashSet<int> tags = null)
        {
            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.Year = year)
                .With(m => m.ForeignId = $"metadata-{++_metadataSequence}")
                .BuildNew());

            var movie = Builder<Movie>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.MovieMetadataId = metadata.Id)
                .With(m => m.QualityProfileId = qualityProfileId)
                .With(m => m.MovieFileId = movieFileId)
                .With(m => m.Tags = tags ?? new HashSet<int>())
                .BuildNew();

            return Subject.Insert(movie);
        }

        // Builder() joins MovieFiles on MovieFile.MovieId, while the paging spec filters on
        // Movie.MovieFileId, so a movie with a file has to have both sides pointing at each other.
        private Movie GivenPagedMovieWithFile(int qualityProfileId, Quality quality, HashSet<int> tags = null)
        {
            var movie = GivenPagedMovie(qualityProfileId, movieFileId: 0, tags: tags);

            var movieFile = Db.Insert(Builder<MovieFile>.CreateNew()
                .With(f => f.Id = 0)
                .With(f => f.MovieId = movie.Id)
                .With(f => f.Quality = new QualityModel(quality))
                .With(f => f.Languages = new List<Language> { Language.English })
                .With(f => f.MediaInfo = new MediaInfoModel { RawStreamData = "{ \"streams\": [] }", VideoFormat = "h264" })
                .BuildNew());

            movie.MovieFileId = movieFile.Id;
            Subject.Update(movie);

            return movie;
        }

        private void GivenCode(Movie movie, string code)
        {
            var metadata = Db.All<MovieMetadata>().Single(m => m.Id == movie.MovieMetadataId);

            metadata.Code = code;
            Db.Update(metadata);
        }

        private Movie GivenTitledMovie(int qualityProfileId, string title, ItemType itemType)
        {
            var movie = GivenPagedMovie(qualityProfileId, movieFileId: 0);
            var metadata = Db.All<MovieMetadata>().Single(m => m.Id == movie.MovieMetadataId);

            metadata.Title = title;
            metadata.CleanTitle = title.CleanMovieTitle();
            metadata.ItemType = itemType;
            Db.Update(metadata);

            return movie;
        }

        // Like GivenPagedMovieWithFile, both sides must point at each other, and the movie
        // needs a title + ItemType to be found by FindByYear.
        private Movie GivenTitledMovieWithFile(int qualityProfileId, string title, ItemType itemType, Quality quality)
        {
            var movie = GivenTitledMovie(qualityProfileId, title, itemType);

            var movieFile = Db.Insert(Builder<MovieFile>.CreateNew()
                .With(f => f.Id = 0)
                .With(f => f.MovieId = movie.Id)
                .With(f => f.Quality = new QualityModel(quality))
                .With(f => f.Languages = new List<Language> { Language.English })
                .With(f => f.MediaInfo = new MediaInfoModel { RawStreamData = "{ \"streams\": [] }", VideoFormat = "h264" })
                .BuildNew());

            movie.MovieFileId = movieFile.Id;
            Subject.Update(movie);

            return movie;
        }

        private void GivenSortTitle(Movie movie, string sortTitle)
        {
            var metadata = Db.All<MovieMetadata>().Single(m => m.Id == movie.MovieMetadataId);

            metadata.SortTitle = sortTitle;
            Db.Update(metadata);
        }

        [Test]
        public void should_find_missing_movie_ids_by_scene_id_case_insensitively()
        {
            var matchByForeign = GivenMissingMovie("Scene-B");
            var matchByTpdb = GivenMissingMovie("other-foreign", "ABC-123");
            var withFile = GivenMissingMovie("other-2");
            var file = Db.Insert(Builder<MovieFile>.CreateNew()
                .With(f => f.Id = 0)
                .With(f => f.MovieId = withFile.Id)
                .With(f => f.Quality = new QualityModel())
                .With(f => f.Languages = new List<Language> { Language.English })
                .BuildNew());
            withFile.MovieFileId = file.Id;
            Subject.Update(withFile);

            var ids = Subject.FindMissingMovieIdsBySceneIds(new[] { "scene-b", "abc-123" });

            ids.Should().BeEquivalentTo(new[] { matchByForeign.Id, matchByTpdb.Id });
        }

        [Test]
        public void should_round_trip_possible_duplicates_and_clear_checked_at()
        {
            var movie = GivenMissingMovie("scene-b");

            movie.PossibleDuplicates = new List<NzbDrone.Core.MediaFiles.Fingerprints.PossibleDuplicateMatch>
            {
                new() { LibraryMovieId = 1, MovieFileId = 10, Algorithm = "OSHASH", Distance = 0, Submissions = 3 }
            };
            movie.PossibleDuplicatesCheckedAt = DateTime.UtcNow;
            Subject.SavePossibleDuplicates(new List<Movie> { movie });

            var stored = Subject.Get(movie.Id);
            stored.PossibleDuplicates.Should().ContainSingle(d => d.LibraryMovieId == 1 && d.MovieFileId == 10);
            stored.PossibleDuplicatesCheckedAt.Should().NotBeNull();
            Subject.FindMissingMovieIdsWithPossibleDuplicate(10, null).Should().ContainSingle(id => id == movie.Id);
            Subject.FindMissingMovieIdsWithPossibleDuplicate(null, 1).Should().ContainSingle(id => id == movie.Id);
            Subject.GetMoviesNeedingPossibleDuplicatesCheck(DateTime.UtcNow.AddMinutes(-1), 100).Should().BeEmpty();

            Subject.ClearPossibleDuplicatesCheckedAt(new[] { movie.Id });

            stored = Subject.Get(movie.Id);
            stored.PossibleDuplicates.Should().BeNullOrEmpty();
            stored.PossibleDuplicatesCheckedAt.Should().BeNull();
            Subject.GetMoviesNeedingPossibleDuplicatesCheck(DateTime.UtcNow.AddDays(1), 100).Should().ContainSingle(m => m.Id == movie.Id);
        }

        [Test]
        public void should_preserve_dismissed_matches_when_invalidating_cached_duplicates()
        {
            var movie = GivenMissingMovie("scene-b");

            movie.PossibleDuplicates = new List<NzbDrone.Core.MediaFiles.Fingerprints.PossibleDuplicateMatch>
            {
                new() { LibraryMovieId = 1, MovieFileId = 10, Algorithm = "OSHASH", Dismissed = true },
                new() { LibraryMovieId = 2, MovieFileId = 20, Algorithm = "OSHASH" }
            };
            movie.PossibleDuplicatesCheckedAt = DateTime.UtcNow;
            Subject.SavePossibleDuplicates(new List<Movie> { movie });

            Subject.ClearPossibleDuplicatesCheckedAt(new[] { movie.Id });

            var stored = Subject.Get(movie.Id);
            stored.PossibleDuplicates.Should().ContainSingle(d => d.LibraryMovieId == 1 && d.MovieFileId == 10 && d.Dismissed);
            stored.PossibleDuplicatesCheckedAt.Should().BeNull();
            Subject.GetMoviesNeedingPossibleDuplicatesCheck(DateTime.UtcNow.AddDays(1), 100).Should().ContainSingle(m => m.Id == movie.Id);
        }

        [Test]
        public void should_not_match_empty_or_unrelated_duplicate_rows()
        {
            var empty = GivenMissingMovie("scene-empty", checkedAt: DateTime.UtcNow);
            empty.PossibleDuplicates = new List<NzbDrone.Core.MediaFiles.Fingerprints.PossibleDuplicateMatch>();
            empty.PossibleDuplicatesCheckedAt = DateTime.UtcNow;
            Subject.SavePossibleDuplicates(new List<Movie> { empty });

            Subject.FindMissingMovieIdsWithPossibleDuplicate(10, 1).Should().BeEmpty();
        }

        [Test]
        public void should_queue_only_monitored_missing_movies_needing_a_duplicate_check()
        {
            var neverChecked = GivenMissingMovie("scene-unchecked");
            var stale = GivenMissingMovie("scene-stale", checkedAt: DateTime.UtcNow.AddDays(-10));
            GivenMissingMovie("scene-fresh", checkedAt: DateTime.UtcNow);
            GivenMissingMovie("scene-unmonitored", monitored: false);

            var queued = Subject.GetMoviesNeedingPossibleDuplicatesCheck(DateTime.UtcNow.AddDays(-7), 100);

            queued.Select(m => m.Id).Should().BeEquivalentTo(new[] { neverChecked.Id, stale.Id });
            Subject.GetMoviesNeedingPossibleDuplicatesCheck(DateTime.UtcNow.AddDays(-7), 1).Should().HaveCount(1);
        }

        private Movie GivenMissingMovie(string foreignId, string tpdbId = null, bool monitored = true, DateTime? checkedAt = null)
        {
            if (!_profileRepository.All().Any())
            {
                _profileRepository.Insert(new QualityProfile
                {
                    Items = Qualities.QualityFixture.GetDefaultQualities(Quality.Bluray1080p),
                    FormatItems = CustomFormatsTestHelpers.GetDefaultFormatItems(),
                    MinFormatScore = 0,
                    Cutoff = Quality.Bluray1080p.Id,
                    Name = "TestProfile"
                });
            }

            var metadata = Db.Insert(Builder<MovieMetadata>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.ForeignId = foreignId)
                .With(m => m.TpdbId = tpdbId)
                .With(m => m.Title = foreignId)
                .BuildNew());

            return Subject.Insert(Builder<Movie>.CreateNew()
                .With(m => m.Id = 0)
                .With(m => m.MovieMetadataId = metadata.Id)
                .With(m => m.MovieFileId = 0)
                .With(m => m.Monitored = monitored)
                .With(m => m.PossibleDuplicatesCheckedAt = checkedAt)
                .BuildNew());
        }
    }
}
