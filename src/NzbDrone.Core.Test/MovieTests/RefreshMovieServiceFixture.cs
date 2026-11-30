using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.AutoTagging;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.LegacyMigration;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Movies.Studios;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MovieTests
{
    [TestFixture]
    public class RefreshMovieServiceFixture : CoreTest<RefreshMovieService>
    {
        private MovieMetadata _movie;
        private Movie _existingMovie;

        [SetUp]
        public void Setup()
        {
            _movie = Builder<MovieMetadata>.CreateNew()
                .With(s => s.Status = MovieStatusType.Released)
                .Build();

            _existingMovie = Builder<Movie>.CreateNew()
                .With(s => s.MovieMetadata.Value.Status = MovieStatusType.Released)
                .Build();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(_movie.Id))
                  .Returns(_existingMovie);

            Mocker.GetMock<IMovieMetadataService>()
                  .Setup(s => s.Get(_movie.Id))
                  .Returns(_movie);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetMovieInfo(It.IsAny<int>()))
                  .Callback<int>((i) => { throw new MovieNotFoundException(i); });

            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.GetBestRootFolderPath(It.IsAny<string>(), null))
                  .Returns(string.Empty);

            Mocker.GetMock<IAutoTaggingService>()
                .Setup(s => s.GetTagChanges(_existingMovie))
                .Returns(new AutoTaggingChanges());
        }

        private void GivenNewMovieInfo(MovieMetadata movie, List<Performer> performers = null)
        {
            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetMovieInfo(_movie.TmdbId))
                  .Returns(new System.Tuple<MovieMetadata, Studio, List<Performer>, List<Credit>>(movie, new Studio(), performers ?? new List<Performer>(), new List<Credit>()));
        }

        [Test]
        public void should_add_co_stars_hidden_and_unmonitored()
        {
            var coStar = new Performer { ForeignId = "co-star-foreign-id", Monitored = true };

            GivenNewMovieInfo(_movie.JsonClone(), new List<Performer> { coStar });

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IAddPerformerService>()
                .Verify(v => v.AddPerformers(It.Is<List<Performer>>(l => l.Count == 1 &&
                                                                          l[0].ForeignId == "co-star-foreign-id" &&
                                                                          l[0].Visibility == PerformerVisibility.Hidden &&
                                                                          !l[0].Monitored),
                                             true),
                        Times.Once());
        }

        [Test]
        public void should_delete_covers_for_cover_types_that_disappeared()
        {
            _movie.Images = new List<MediaCover.MediaCover> { new(MediaCoverTypes.Poster, "p"), new(MediaCoverTypes.Fanart, "f") };

            var newMovieInfo = _movie.JsonClone();
            newMovieInfo.Images = new List<MediaCover.MediaCover> { new(MediaCoverTypes.Fanart, "f") };

            GivenNewMovieInfo(newMovieInfo);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMapCoversToLocal>()
                .Verify(v => v.DeleteMovieCovers(_existingMovie.Id, It.Is<IEnumerable<MediaCoverTypes>>(t => t.SequenceEqual(new[] { MediaCoverTypes.Poster }))), Times.Once());
        }

        [Test]
        public void should_not_delete_covers_when_cover_types_are_unchanged()
        {
            _movie.Images = new List<MediaCover.MediaCover> { new(MediaCoverTypes.Poster, "p"), new(MediaCoverTypes.Fanart, "f") };

            var newMovieInfo = _movie.JsonClone();
            newMovieInfo.Images = new List<MediaCover.MediaCover> { new(MediaCoverTypes.Fanart, "f2"), new(MediaCoverTypes.Poster, "p2") };

            GivenNewMovieInfo(newMovieInfo);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMapCoversToLocal>()
                .Verify(v => v.DeleteMovieCovers(It.IsAny<int>(), It.IsAny<IEnumerable<MediaCoverTypes>>()), Times.Never());
        }

        [Test]
        public void should_not_delete_covers_when_new_image_list_is_empty()
        {
            _movie.Images = new List<MediaCover.MediaCover> { new(MediaCoverTypes.Poster, "p"), new(MediaCoverTypes.Fanart, "f") };

            var newMovieInfo = _movie.JsonClone();
            newMovieInfo.Images = new List<MediaCover.MediaCover>();

            GivenNewMovieInfo(newMovieInfo);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMapCoversToLocal>()
                .Verify(v => v.DeleteMovieCovers(It.IsAny<int>(), It.IsAny<IEnumerable<MediaCoverTypes>>()), Times.Never());
        }

        [Test]
        public void should_update_imdb_id_if_changed()
        {
            var newMovieInfo = _movie.JsonClone();
            newMovieInfo.ImdbId = _movie.ImdbId + 1;

            GivenNewMovieInfo(newMovieInfo);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMovieMetadataService>()
                .Verify(v => v.Upsert(It.Is<MovieMetadata>(s => s.ImdbId == newMovieInfo.ImdbId)));
        }

        [Test]
        public void should_copy_tpdb_numeric_id_on_refresh()
        {
            var newMovieInfo = _movie.JsonClone();
            newMovieInfo.TpdbNumericId = 11782053;

            GivenNewMovieInfo(newMovieInfo);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMovieMetadataService>()
                .Verify(v => v.Upsert(It.Is<MovieMetadata>(s => s.TpdbNumericId == 11782053)));
        }

        [Test]
        public void should_log_error_if_tmdb_id_not_found()
        {
            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMovieMetadataService>()
                .Verify(v => v.Upsert(It.Is<MovieMetadata>(s => s.Status == MovieStatusType.Deleted)), Times.Once());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_update_if_tmdb_id_changed()
        {
            var newMovieInfo = _movie.JsonClone();
            newMovieInfo.ForeignId = _movie.ForeignId + 1;

            GivenNewMovieInfo(newMovieInfo);

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMovieMetadataService>()
                .Verify(v => v.Upsert(It.Is<MovieMetadata>(s => s.ForeignId == newMovieInfo.ForeignId)));

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_mark_as_deleted_if_tmdb_id_not_found()
        {
            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMovieMetadataService>()
                .Verify(v => v.Upsert(It.Is<MovieMetadata>(s => s.Status == MovieStatusType.Deleted)), Times.Once());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_not_remark_as_deleted_if_tmdb_id_not_found()
        {
            _movie.Status = MovieStatusType.Deleted;

            Subject.Execute(new RefreshMovieCommand(new List<int> { _movie.Id }));

            Mocker.GetMock<IMovieMetadataService>()
                .Verify(v => v.Upsert(It.IsAny<MovieMetadata>()), Times.Never());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_continue_refreshing_remaining_movies_when_one_fails()
        {
            var otherMovie = Builder<Movie>.CreateNew()
                .With(s => s.Id = _existingMovie.Id + 1)
                .With(s => s.MovieMetadata.Value.Status = MovieStatusType.Released)
                .Build();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(otherMovie.Id))
                  .Returns(otherMovie);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetMovieInfo(_existingMovie.Id))
                  .Throws(new IOException());

            Subject.Execute(new RefreshMovieCommand(new List<int> { _existingMovie.Id, otherMovie.Id }));

            // The failing movie used to rethrow, which abandoned every movie queued behind it.
            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.GetMovie(otherMovie.Id), Times.AtLeastOnce());

            Mocker.GetMock<ICommandResultReporter>()
                  .Verify(v => v.Report(CommandResult.Indeterminate), Times.AtLeastOnce());

            // Both builder movies share TmdbId 1, so the mocked failure hits each of them.
            ExceptionVerification.ExpectedErrors(2);
        }

        private List<Movie> GivenNewScenes(int count)
        {
            var scenes = new List<Movie>();

            for (var i = 1; i <= count; i++)
            {
                var id = 100 + i;
                var metadata = new MovieMetadata
                {
                    Id = id,
                    ForeignId = $"scene-{id}",
                    Title = $"Scene {id}",
                    Status = MovieStatusType.Released,
                    MetadataSource = Core.Movies.MetadataSource.Stash
                };

                var scene = new Movie
                {
                    Id = id,
                    MovieMetadataId = id,
                    Path = string.Empty,
                    MovieMetadata = new NzbDrone.Core.Datastore.LazyLoaded<MovieMetadata>(metadata)
                };

                Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(id)).Returns(scene);
                Mocker.GetMock<IMovieMetadataService>().Setup(s => s.Get(id)).Returns(metadata);

                Mocker.GetMock<IProvideMovieInfo>()
                      .Setup(s => s.GetSceneInfo(metadata.ForeignId))
                      .Returns(new System.Tuple<MovieMetadata, Studio, List<Performer>, List<Credit>>(metadata.JsonClone(), new Studio(), new List<Performer>(), new List<Credit>()));

                scenes.Add(scene);
            }

            return scenes;
        }

        [Test]
        public void should_refresh_new_scenes_without_publishing_movie_updated()
        {
            var scenes = GivenNewScenes(2);

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<ICreditService>()
                  .Verify(v => v.UpdateCredits(It.IsAny<List<Credit>>(), It.IsAny<MovieMetadata>()), Times.Exactly(2));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieUpdatedEvent>()), Times.Never());
        }

        [Test]
        public void should_queue_covers_for_new_scenes()
        {
            var scenes = GivenNewScenes(3);

            Subject.RefreshNewScenes(scenes);

            VerifyCoversQueued(scenes);

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieUpdatedEvent>()), Times.Never());
        }

        [Test]
        public void should_queue_covers_for_a_new_scene_that_failed_to_refresh()
        {
            var scenes = GivenNewScenes(3);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetSceneInfo(scenes[1].ForeignId))
                  .Throws(new IOException());

            Subject.RefreshNewScenes(scenes);

            VerifyCoversQueued(scenes);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_queue_covers_for_collected_new_scenes_when_loop_throws()
        {
            var scenes = GivenNewScenes(3);

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(scenes[1].Id)).Throws(new IOException());

            Assert.Throws<IOException>(() => Subject.RefreshNewScenes(scenes));

            VerifyCoversQueued(scenes.Take(1).ToList());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_not_queue_covers_when_there_are_no_new_scenes()
        {
            Subject.RefreshNewScenes(new List<Movie>());

            Mocker.GetMock<IQueueNewMovieCovers>()
                  .Verify(v => v.QueueNewMovieCovers(It.IsAny<IEnumerable<int>>()), Times.Never());
        }

        [Test]
        public void should_queue_covers_before_scanning_new_scenes()
        {
            var scenes = GivenNewScenes(3);
            var calls = new List<string>();

            Mocker.GetMock<IQueueNewMovieCovers>()
                  .Setup(v => v.QueueNewMovieCovers(It.IsAny<IEnumerable<int>>()))
                  .Callback(() => calls.Add("queue"));
            Mocker.GetMock<IDiskScanService>()
                  .Setup(v => v.Scan(It.IsAny<IEnumerable<int>>(), It.IsAny<bool>()))
                  .Callback(() => calls.Add("scan"));

            Subject.RefreshNewScenes(scenes);

            calls.Should().Equal("queue", "scan");
        }

        private void VerifyCoversQueued(List<Movie> scenes)
        {
            Mocker.GetMock<IQueueNewMovieCovers>()
                  .Verify(v => v.QueueNewMovieCovers(It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(scenes.Select(x => x.Id)))), Times.Once());
        }

        [Test]
        public void should_rescan_new_scenes_so_search_on_add_runs()
        {
            var scenes = GivenNewScenes(2);

            Subject.RefreshNewScenes(scenes);

            VerifyBulkScan(scenes);
        }

        [Test]
        public void new_scenes_are_scanned_in_one_bulk_call()
        {
            var scenes = GivenNewScenes(3);

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.Is<IEnumerable<int>>(ids => ids.Count() == 3), false), Times.Once());
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.IsAny<Movie>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_scan_in_batches_during_a_long_refresh()
        {
            var scenes = GivenNewScenes(RefreshMovieService.ScanBatchSize + 1);

            Subject.RefreshNewScenes(scenes);

            VerifyBulkScan(scenes.Take(RefreshMovieService.ScanBatchSize).ToList());
            VerifyBulkScan(scenes.Skip(RefreshMovieService.ScanBatchSize).ToList());
        }

        private void VerifyBulkScan(List<Movie> scenes)
        {
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.Scan(It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(scenes.Select(x => x.Id))), false), Times.Once());
        }

        [Test]
        public void should_continue_with_next_scene_when_one_fails()
        {
            var scenes = GivenNewScenes(2);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetSceneInfo(scenes[0].ForeignId))
                  .Throws(new IOException());

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<ICreditService>()
                  .Verify(v => v.UpdateCredits(It.IsAny<List<Credit>>(), It.Is<MovieMetadata>(m => m.Id == scenes[1].MovieMetadataId)), Times.Once());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_still_rescan_new_scene_when_its_refresh_fails()
        {
            var scenes = GivenNewScenes(2);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetSceneInfo(scenes[0].ForeignId))
                  .Throws(new IOException());

            Subject.RefreshNewScenes(scenes);

            VerifyBulkScan(scenes);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_still_scan_collected_ids_when_refresh_loop_throws()
        {
            var scenes = GivenNewScenes(3);

            Mocker.GetMock<IRescanAfterRefreshFilter>()
                  .Setup(s => s.ShouldRescan(It.IsAny<Movie>(), It.IsAny<bool>(), It.IsAny<CommandTrigger>()))
                  .Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(scenes[1].Id)).Throws(new IOException());

            Assert.Throws<IOException>(() => Subject.Execute(new RefreshMovieCommand(scenes.Select(s => s.Id).ToList())));

            VerifyBulkScan(scenes.Take(1).ToList());
        }

        [Test]
        public void should_still_scan_collected_new_scenes_when_loop_throws()
        {
            var scenes = GivenNewScenes(3);

            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(scenes[1].Id)).Throws(new IOException());

            Assert.Throws<IOException>(() => Subject.RefreshNewScenes(scenes));

            VerifyBulkScan(scenes.Take(1).ToList());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_scan_new_movies_even_when_never_rescanning_after_refresh()
        {
            var scenes = GivenNewScenes(3);

            Mocker.GetMock<IConfigService>().SetupGet(s => s.RescanAfterRefresh).Returns(RescanAfterRefreshType.Never);
            Mocker.SetConstant<IRescanAfterRefreshFilter>(Mocker.Resolve<RescanAfterRefreshFilter>());

            Subject.Execute(new RefreshMovieCommand(scenes.Select(s => s.Id).ToList(), isNewMovie: true));

            VerifyBulkScan(scenes);
        }

        [Test]
        public void should_skip_scan_of_new_scenes_during_migration()
        {
            var scenes = GivenNewScenes(2);

            Mocker.GetMock<ILegacyMigrationGate>().Setup(s => s.AutomationPaused).Returns(true);

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<IDiskScanService>().Verify(v => v.Scan(It.IsAny<IEnumerable<int>>(), It.IsAny<bool>()), Times.Never());

            VerifyScanSkipped(scenes[0]);
            VerifyScanSkipped(scenes[1]);
        }

        [Test]
        public void should_skip_scan_of_new_scene_during_migration_when_its_refresh_fails()
        {
            var scenes = GivenNewScenes(1);

            Mocker.GetMock<ILegacyMigrationGate>().Setup(s => s.AutomationPaused).Returns(true);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetSceneInfo(scenes[0].ForeignId))
                  .Throws(new IOException());

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<IDiskScanService>().Verify(v => v.Scan(It.IsAny<IEnumerable<int>>(), It.IsAny<bool>()), Times.Never());

            VerifyScanSkipped(scenes[0]);

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_skip_scan_of_new_scenes_whose_file_the_caller_linked()
        {
            var scenes = GivenNewScenes(2);

            Subject.RefreshNewScenes(scenes, rescan: false);

            Mocker.GetMock<IDiskScanService>().Verify(v => v.Scan(It.IsAny<IEnumerable<int>>(), It.IsAny<bool>()), Times.Never());

            VerifyScanSkipped(scenes[0], MovieScanSkippedReason.FileLinkedInPlace);
            VerifyScanSkipped(scenes[1], MovieScanSkippedReason.FileLinkedInPlace);
        }

        [Test]
        public void should_still_refresh_new_scenes_whose_file_the_caller_linked()
        {
            var scenes = GivenNewScenes(2);

            Subject.RefreshNewScenes(scenes, rescan: false);

            Mocker.GetMock<ICreditService>()
                  .Verify(v => v.UpdateCredits(It.IsAny<List<Credit>>(), It.IsAny<MovieMetadata>()), Times.Exactly(2));
        }

        private void VerifyScanSkipped(Movie scene, MovieScanSkippedReason reason = MovieScanSkippedReason.MigrationInProgress)
        {
            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.Is<MovieScanSkippedEvent>(e => e.Movie == scene && e.Reason == reason)), Times.Once());
        }

        [Test]
        public void should_not_publish_movie_updated_when_new_scene_was_deleted_upstream()
        {
            var scenes = GivenNewScenes(1);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetSceneInfo(scenes[0].ForeignId))
                  .Throws(new MovieNotFoundException(scenes[0].ForeignId));

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<IMovieMetadataService>()
                  .Verify(v => v.Upsert(It.Is<MovieMetadata>(m => m.Status == MovieStatusType.Deleted)), Times.Once());

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieUpdatedEvent>()), Times.Never());

            ExceptionVerification.ExpectedErrors(1);
        }

        private List<Movie> GivenJav()
        {
            var javs = GivenNewScenes(1);
            var metadata = javs[0].MovieMetadata.Value;

            metadata.MetadataSource = Core.Movies.MetadataSource.TpdbJav;
            metadata.ItemType = ItemType.Jav;

            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(true);

            return javs;
        }

        [Test]
        public void refresh_tpdbjav_calls_get_jav_info()
        {
            var javs = GivenJav();
            var metadata = javs[0].MovieMetadata.Value;

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetJavInfo(metadata.ForeignId))
                  .Returns(new System.Tuple<MovieMetadata, Studio, List<Performer>, List<Credit>>(metadata.JsonClone(), new Studio(), new List<Performer>(), new List<Credit>()));

            Subject.RefreshNewScenes(javs);

            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetJavInfo(metadata.ForeignId), Times.Once());
            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetSceneInfo(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void refresh_jav_503_does_not_mark_removed()
        {
            var javs = GivenJav();
            var metadata = javs[0].MovieMetadata.Value;
            var response = new NzbDrone.Common.Http.HttpResponse(new NzbDrone.Common.Http.HttpRequest("http://localhost/x"), new NzbDrone.Common.Http.HttpHeader(), "", System.Net.HttpStatusCode.ServiceUnavailable);

            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetJavInfo(metadata.ForeignId))
                  .Throws(new NzbDrone.Common.Http.HttpException(response));

            Subject.RefreshNewScenes(javs);

            Mocker.GetMock<IMovieMetadataService>()
                  .Verify(v => v.Upsert(It.Is<MovieMetadata>(m => m.Status == MovieStatusType.Deleted)), Times.Never());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void refresh_jav_skips_with_warning_when_unavailable()
        {
            var javs = GivenJav();

            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(false);

            Subject.RefreshNewScenes(javs);

            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetJavInfo(It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IMovieMetadataService>()
                  .Verify(v => v.Upsert(It.Is<MovieMetadata>(m => m.Status == MovieStatusType.Deleted)), Times.Never());

            ExceptionVerification.ExpectedWarns(1);
        }

        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void changed_feed_includes_jav_only_when_available(bool available, int expectedJavRefreshes)
        {
            var javs = GivenJav();
            var metadata = javs[0].MovieMetadata.Value;

            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(available);
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedMovies(It.IsAny<System.DateTime>())).Returns(new HashSet<int>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedTpdbMovies(It.IsAny<System.DateTime>())).Returns(new HashSet<string>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedScenes(It.IsAny<System.DateTime>())).Returns(new HashSet<string> { "other-scene" });
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedJav(It.IsAny<System.DateTime>())).Returns(new HashSet<string> { metadata.ForeignId });
            Mocker.GetMock<IProvideMovieInfo>()
                  .Setup(s => s.GetJavInfo(metadata.ForeignId))
                  .Returns(new System.Tuple<MovieMetadata, Studio, List<Performer>, List<Credit>>(metadata.JsonClone(), new Studio(), new List<Performer>(), new List<Credit>()));
            Mocker.GetMock<IMovieService>().Setup(s => s.AllMovieIdsOrderByLastInfoSync()).Returns(new List<int> { javs[0].Id });
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>())).Returns(javs);

            Subject.Execute(new RefreshMovieCommand { LastStartTime = System.DateTime.UtcNow.AddDays(-1) });

            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetChangedJav(It.IsAny<System.DateTime>()), Times.Exactly(expectedJavRefreshes));
            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetJavInfo(metadata.ForeignId), Times.Exactly(expectedJavRefreshes));
        }

        [Test]
        public void should_update_tags_on_the_refreshed_movie_when_refreshing_all()
        {
            var scenes = GivenNewScenes(1);
            var refreshed = scenes[0];
            refreshed.MovieMetadata.Value.ItemType = ItemType.Scene;

            // GetMovies hands the loop its own copy; RefreshMovieInfo re-reads the movie.
            var stale = refreshed.JsonClone();
            stale.MovieMetadata = refreshed.MovieMetadata;

            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedMovies(It.IsAny<System.DateTime>())).Returns(new HashSet<int>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedTpdbMovies(It.IsAny<System.DateTime>())).Returns(new HashSet<string>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedScenes(It.IsAny<System.DateTime>())).Returns(new HashSet<string> { refreshed.ForeignId });
            Mocker.GetMock<IMovieService>().Setup(s => s.AllMovieIdsOrderByLastInfoSync()).Returns(new List<int> { refreshed.Id });
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>())).Returns(new List<Movie> { stale });
            Mocker.GetMock<IMovieService>().Setup(s => s.UpdateTags(It.IsAny<Movie>())).Returns(true);

            Subject.Execute(new RefreshMovieCommand { LastStartTime = System.DateTime.UtcNow.AddDays(-1) });

            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.UpdateTags(It.Is<Movie>(m => ReferenceEquals(m, refreshed))), Times.Once());

            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.UpdateTags(It.Is<Movie>(m => ReferenceEquals(m, stale))), Times.Never());

            Mocker.GetMock<IMovieService>()
                  .Verify(v => v.UpdateMovie(It.Is<Movie>(m => ReferenceEquals(m, stale))), Times.Never());
        }

        [Test]
        public void jav_changes_do_not_remove_scene_schedule_fallback()
        {
            var scenes = GivenNewScenes(1);
            var scene = scenes[0];
            scene.MovieMetadata.Value.ItemType = ItemType.Scene;

            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(true);
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedMovies(It.IsAny<System.DateTime>())).Returns(new HashSet<int>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedTpdbMovies(It.IsAny<System.DateTime>())).Returns(new HashSet<string>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedScenes(It.IsAny<System.DateTime>())).Returns(new HashSet<string>());
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetChangedJav(It.IsAny<System.DateTime>())).Returns(new HashSet<string> { "some-jav" });
            Mocker.GetMock<ICheckIfMovieShouldBeRefreshed>().Setup(s => s.ShouldRefresh(It.IsAny<MovieMetadata>())).Returns(true);
            Mocker.GetMock<IMovieService>().Setup(s => s.AllMovieIdsOrderByLastInfoSync()).Returns(new List<int> { scene.Id });
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>())).Returns(scenes);

            Subject.Execute(new RefreshMovieCommand { LastStartTime = System.DateTime.UtcNow.AddDays(-1) });

            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetSceneInfo(scene.MovieMetadata.Value.ForeignId), Times.Once());
        }

        [Test]
        public void should_refresh_tpdb_scene_through_get_scene_info()
        {
            var scenes = GivenNewScenes(1);
            var metadata = scenes[0].MovieMetadata.Value;

            // A TPDB scene keys by its bare UUID, which TpdbId also holds; it must not fall through to the TPDB movie lookup.
            metadata.MetadataSource = Core.Movies.MetadataSource.TpdbScene;
            metadata.TpdbId = metadata.ForeignId;

            Subject.RefreshNewScenes(scenes);

            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetSceneInfo(metadata.ForeignId), Times.Once());
            Mocker.GetMock<IProvideMovieInfo>().Verify(v => v.GetTpdbMovieInfo(It.IsAny<string>()), Times.Never());
        }

        [Test]
        public void should_stop_cleanly_when_cancelled()
        {
            var command = new RefreshMovieCommand(new List<int> { 5 })
            {
                CancellationToken = new CancellationToken(true)
            };

            Assert.Throws<OperationCanceledException>(() => Subject.Execute(command));

            Mocker.GetMock<IMovieService>().Verify(s => s.GetMovie(It.IsAny<int>()), Times.Never());
        }
    }
}
