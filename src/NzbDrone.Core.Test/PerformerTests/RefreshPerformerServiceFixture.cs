using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;

using FizzWare.NBuilder;

using FluentAssertions;

using Moq;

using NLog;
using NLog.Config;
using NLog.Targets;

using NUnit.Framework;

using NzbDrone.Common.Http;

using NzbDrone.Core.Configuration;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.ImportLists.ImportExclusions;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Jav;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Movies.Performers.Commands;
using NzbDrone.Core.Movies.Performers.Events;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.PerformerTests
{
    [TestFixture]
    public class RefreshPerformerServiceFixture : CoreTest<RefreshPerformerService>
    {
        private Performer _timedOutPerformer;
        private Performer _successfulPerformer;

        [SetUp]
        public void Setup()
        {
            _timedOutPerformer = Builder<Performer>.CreateNew()
                .With(p => p.Id = 1)
                .With(p => p.ForeignId = "timed-out")
                .With(p => p.Name = "Timed Out Performer")
                .With(p => p.Monitored = true)
                .With(p => p.MoviesMonitored = true)
                .Build();

            _successfulPerformer = Builder<Performer>.CreateNew()
                .With(p => p.Id = 2)
                .With(p => p.ForeignId = "successful")
                .With(p => p.Name = "Successful Performer")
                .With(p => p.Monitored = true)
                .With(p => p.MoviesMonitored = true)
                .Build();

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.GetById(_timedOutPerformer.Id))
                .Returns(_timedOutPerformer);

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.GetById(_successfulPerformer.Id))
                .Returns(_successfulPerformer);

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetByPerformerForeignId(It.IsAny<string>()))
                .Returns(new List<Movie>());

            // We don't want metadata refresh to affect this test.
            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(It.IsAny<string>()))
                .Throws(new WebException("Http request timed out", WebExceptionStatus.Timeout));

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(_timedOutPerformer.ForeignId))
                .Throws(new WebException("Http request timed out", WebExceptionStatus.Timeout));

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(_successfulPerformer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int>()));
        }

        [TestCase(CommandTrigger.Manual, true)]
        [TestCase(CommandTrigger.Scheduled, false)]
        public void refresh_scans_performer_scenes_in_one_bulk_call(CommandTrigger trigger, bool manual)
        {
            var scenes = Builder<Movie>.CreateListOfSize(3).Build().ToList();

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetByPerformerForeignId(_successfulPerformer.ForeignId))
                .Returns(scenes);

            Mocker.GetMock<IRescanAfterRefreshFilter>()
                .Setup(s => s.ShouldRescan(It.IsAny<Movie>(), false, trigger))
                .Returns(true);

            var command = new RefreshPerformersCommand(new List<int> { _successfulPerformer.Id }) { Trigger = trigger };

            Subject.Execute(command);

            Mocker.GetMock<IDiskScanService>()
                .Verify(v => v.Scan(It.Is<IEnumerable<int>>(ids => ids.Count() == 3), manual), Times.Once());
            Mocker.GetMock<IDiskScanService>()
                .Verify(v => v.Scan(It.IsAny<Movie>(), It.IsAny<bool>()), Times.Never());

            ExceptionVerification.IgnoreErrors();
        }

        [Test]
        public void refresh_of_several_performers_scans_once()
        {
            var scenes = Builder<Movie>.CreateListOfSize(4).Build().ToList();

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetByPerformerForeignId(_timedOutPerformer.ForeignId))
                .Returns(scenes.Take(2).ToList());
            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetByPerformerForeignId(_successfulPerformer.ForeignId))
                .Returns(scenes.Skip(2).ToList());

            Mocker.GetMock<IRescanAfterRefreshFilter>()
                .Setup(s => s.ShouldRescan(It.IsAny<Movie>(), false, It.IsAny<CommandTrigger>()))
                .Returns(true);

            Subject.Execute(new RefreshPerformersCommand(new List<int> { _timedOutPerformer.Id, _successfulPerformer.Id }));

            Mocker.GetMock<IDiskScanService>()
                .Verify(v => v.Scan(It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(scenes.Select(s => s.Id))), It.IsAny<bool>()), Times.Once());

            ExceptionVerification.IgnoreErrors();
        }

        [Test]
        public void refresh_still_scans_collected_items_when_a_performer_is_missing()
        {
            var scenes = Builder<Movie>.CreateListOfSize(2).Build().ToList();

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.GetByPerformerForeignId(_successfulPerformer.ForeignId))
                .Returns(scenes);
            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.GetById(99))
                .Throws(new InvalidOperationException());

            Mocker.GetMock<IRescanAfterRefreshFilter>()
                .Setup(s => s.ShouldRescan(It.IsAny<Movie>(), false, It.IsAny<CommandTrigger>()))
                .Returns(true);

            Assert.Throws<InvalidOperationException>(() => Subject.Execute(new RefreshPerformersCommand(new List<int> { _successfulPerformer.Id, 99 })));

            Mocker.GetMock<IDiskScanService>()
                .Verify(v => v.Scan(It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(scenes.Select(s => s.Id))), It.IsAny<bool>()), Times.Once());

            ExceptionVerification.IgnoreErrors();
        }

        [Test]
        public void should_continue_refreshing_performers_when_skyhook_times_out()
        {
            var command = new RefreshPerformersCommand(
                new List<int>
                {
                    _timedOutPerformer.Id,
                    _successfulPerformer.Id
                });

            Assert.DoesNotThrow(() => Subject.Execute(command));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(
                    s => s.GetPerformerWorks(_timedOutPerformer.ForeignId),
                    Times.Once());

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(
                    s => s.GetPerformerWorks(_successfulPerformer.ForeignId),
                    Times.Once());

            // The shared Setup makes GetPerformerInfo throw for both performers,
            // so each one logs an error before the works sync is even attempted.
            ExceptionVerification.ExpectedErrors(2);

            // The timed out works call is caught and downgraded to a warning so
            // the remaining performers still get refreshed.
            ExceptionVerification.ExpectedWarns(1);
        }

        // A timeout is only one of the ways this call fails. GetPerformerWorks
        // suppresses HTTP errors and throws them itself, so anything that is not
        // a 404 arrives as HttpException, which SyncPerformerItems does not catch.
        [Test]
        public void should_continue_refreshing_performers_when_skyhook_returns_an_http_error()
        {
            var request = new HttpRequest("https://api.whisparr.com/v4/performer/timed-out/works");
            var response = new HttpResponse(request, new HttpHeader(), string.Empty, HttpStatusCode.BadGateway);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(_timedOutPerformer.ForeignId))
                .Throws(new HttpException(request, response));

            var command = new RefreshPerformersCommand(
                new List<int>
                {
                    _timedOutPerformer.Id,
                    _successfulPerformer.Id
                });

            Assert.DoesNotThrow(() => Subject.Execute(command));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(
                    s => s.GetPerformerWorks(_successfulPerformer.ForeignId),
                    Times.Once());

            // Two from the shared Setup making GetPerformerInfo throw for both
            // performers, plus the HttpException from the works call which is
            // only caught one level up and so is logged as an error.
            ExceptionVerification.ExpectedErrors(3);
        }

        private Performer GivenPerformer(bool monitorNewItems)
        {
            var performer = Builder<Performer>.CreateNew()
                .With(p => p.Id = 3)
                .With(p => p.ForeignId = "performer-with-works")
                .With(p => p.Name = "Performer With Works")
                .With(p => p.Monitored = true)
                .With(p => p.MoviesMonitored = true)
                .With(p => p.SearchOnAdd = true)
                .With(p => p.WhisparrMonitorNewItems = monitorNewItems)
                .With(p => p.MergedIntoId = null)
                .Build();

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.GetById(performer.Id))
                .Returns(performer);

            // Let the metadata refresh succeed so no unexpected errors are logged.
            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(performer.ForeignId))
                .Returns(performer);

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.AllMovieStashIds())
                .Returns(new List<string>());

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.AllMovieTmdbIds())
                .Returns(new List<int>());

            Mocker.GetMock<IMovieService>()
                .Setup(s => s.AllMovieTpdbIds())
                .Returns(new List<string>());

            Mocker.GetMock<IImportListExclusionRepository>()
                .Setup(s => s.All())
                .Returns(new List<ImportListExclusion>());

            return performer;
        }

        private void GivenGlobalNewItemMonitoring(bool enabled)
        {
            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMonitorNewItems)
                .Returns(enabled);
        }

        private Func<string, ScenePage> _fetchPage;
        private Func<string, Movie> _buildStub;
        private Func<bool> _keepGoing;

        private void GivenImporterCapturesCallbacks()
        {
            Mocker.GetMock<ISceneCatalogImporter>()
                .Setup(s => s.ImportScenes(It.IsAny<string>(), It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()))
                .Callback<string, Func<string, ScenePage>, Func<string, Movie>, Func<bool>>((title, fetchPage, buildStub, keepGoing) =>
                {
                    _fetchPage = fetchPage;
                    _buildStub = buildStub;
                    _keepGoing = keepGoing;
                })
                .Returns(new SceneCatalogImportResult(1, 0));
        }

        private List<Movie> GivenAddedMoviesAreCaptured()
        {
            var addedMovies = new List<Movie>();

            Mocker.GetMock<IAddMovieService>()
                .Setup(s => s.AddMovies(It.IsAny<List<Movie>>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .Callback((List<Movie> movies, bool ignoreErrors, bool refreshInline) => addedMovies.AddRange(movies))
                .Returns((List<Movie> movies, bool ignoreErrors, bool refreshInline) => movies);

            return addedMovies;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_use_monitor_new_items_when_adding_scenes(bool monitorNewItems)
        {
            var performer = GivenPerformer(monitorNewItems);

            GivenGlobalNewItemMonitoring(true);
            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            var stub = _buildStub("s1");

            stub.ForeignId.Should().Be("s1");
            stub.Monitored.Should().Be(monitorNewItems);
            stub.AddOptions.SearchForMovie.Should().Be(monitorNewItems);
            stub.AddOptions.AddMethod.Should().Be(AddMovieMethod.Performer);
            stub.QualityProfileId.Should().Be(performer.QualityProfileId);
            stub.RootFolderPath.Should().Be(performer.RootFolderPath);
            stub.Tags.Should().BeEquivalentTo(performer.Tags);
        }

        [Test]
        public void should_page_scenes_from_skyhook_for_monitored_performer()
        {
            var performer = GivenPerformer(true);

            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            _fetchPage("c1");

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(s => s.GetPerformerScenePage(performer.ForeignId, "c1"), Times.Once());
        }

        [TestCase(true, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        public void should_keep_importing_only_while_the_performer_exists_and_is_monitored(bool exists, bool monitored, bool expected)
        {
            var performer = GivenPerformer(true);

            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.FindByForeignId(performer.ForeignId))
                .Returns(exists ? new Performer { ForeignId = performer.ForeignId, Monitored = monitored } : null);

            _keepGoing().Should().Be(expected);
        }

        [Test]
        public void should_not_fetch_performer_works_when_movies_are_not_monitored()
        {
            var performer = GivenPerformer(true);

            performer.MoviesMonitored = false;

            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(s => s.GetPerformerWorks(performer.ForeignId), Times.Never());

            Mocker.GetMock<ISceneCatalogImporter>()
                .Verify(s => s.ImportScenes(It.IsAny<string>(), It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()), Times.Once());
        }

        [Test]
        public void should_sync_next_performer_when_scene_paging_fails()
        {
            var request = new HttpRequest("https://api.whisparr.com/v4/scenes/full");
            var response = new HttpResponse(request, new HttpHeader(), string.Empty, HttpStatusCode.BadGateway);

            Mocker.GetMock<ISceneCatalogImporter>()
                .Setup(s => s.ImportScenes(_timedOutPerformer.Name, It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()))
                .Throws(new HttpException(request, response));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { _timedOutPerformer.Id, _successfulPerformer.Id }));

            Mocker.GetMock<ISceneCatalogImporter>()
                .Verify(s => s.ImportScenes(_successfulPerformer.Name, It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()), Times.Once());

            ExceptionVerification.ExpectedErrors(3);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_use_monitor_new_items_when_adding_tmdb_movies(bool monitorNewItems)
        {
            var performer = GivenPerformer(monitorNewItems);
            var addedMovies = GivenAddedMoviesAreCaptured();

            GivenGlobalNewItemMonitoring(true);

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(MovieMetadataType.TMDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int> { 123456 }));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            addedMovies.Should().HaveCount(1);
            addedMovies.Should().OnlyContain(m => m.Monitored == monitorNewItems);
            addedMovies.Should().OnlyContain(m => m.AddOptions.SearchForMovie == monitorNewItems);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void should_use_monitor_new_items_when_adding_tpdb_movies(bool monitorNewItems)
        {
            var performer = GivenPerformer(monitorNewItems);
            var addedMovies = GivenAddedMoviesAreCaptured();

            GivenGlobalNewItemMonitoring(true);

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(MovieMetadataType.TPDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string> { "654321" },
                    new List<int>()));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            addedMovies.Should().HaveCount(1);
            addedMovies.Should().OnlyContain(m => m.Monitored == monitorNewItems);
            addedMovies.Should().OnlyContain(m => m.AddOptions.SearchForMovie == monitorNewItems);
        }

        [Test]
        public void should_log_the_tpdb_movie_sync_limit_once_per_refresh()
        {
            var performer = GivenPerformer(true);
            var logs = GivenLogsAreCaptured();

            GivenSources(SceneMetadataType.Tpdb, MovieMetadataType.TMDB);

            Subject.Execute(new RefreshPerformersCommand(new List<int> { _successfulPerformer.Id, performer.Id }));

            logs.Logs.Count(l => l == TpdbMovieSync.NeedsTpdbMovieSourceMessage).Should().Be(1);
        }

        [Test]
        public void should_skip_the_works_call_but_keep_scene_sync_for_tpdb_performers_without_tpdb_movies()
        {
            var performer = GivenPerformer(true);

            GivenSources(SceneMetadataType.Tpdb, MovieMetadataType.TMDB);

            Subject.Execute(new RefreshPerformersCommand(new List<int> { _successfulPerformer.Id, performer.Id }));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(s => s.GetPerformerWorks(It.IsAny<string>()), Times.Never());
            Mocker.GetMock<ISceneCatalogImporter>()
                .Verify(s => s.ImportScenes(It.IsAny<string>(), It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()), Times.Exactly(2));

            // The shared Setup makes GetPerformerInfo throw for the first performer.
            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_fetch_works_for_tpdb_performers_with_tpdb_movies()
        {
            var performer = GivenPerformer(true);
            var logs = GivenLogsAreCaptured();

            GivenSources(SceneMetadataType.Tpdb, MovieMetadataType.TPDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((new List<string>(), new List<string>(), new List<int>()));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { _successfulPerformer.Id, performer.Id }));

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerWorks(_successfulPerformer.ForeignId), Times.Once());
            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerWorks(performer.ForeignId), Times.Once());
            logs.Logs.Should().NotContain(TpdbMovieSync.NeedsTpdbMovieSourceMessage);
        }

        private Performer GivenJavPerformer(bool monitored, bool hasJav, bool javAvailable)
        {
            var performer = GivenPerformer(true);

            performer.Monitored = monitored;
            performer.MoviesMonitored = false;
            performer.JavMonitored = true;
            performer.HasJav = hasJav;
            performer.HasJavReported = null;

            Mocker.GetMock<IJavAvailability>().Setup(s => s.IsAvailable()).Returns(javAvailable);

            return performer;
        }

        [Test]
        public void jav_monitored_performer_walks_jav_pages()
        {
            var performer = GivenJavPerformer(true, true, true);
            var calls = new List<(Func<string, ScenePage> Fetch, Func<string, Movie> Build, Func<bool> Keep)>();

            Mocker.GetMock<ISceneCatalogImporter>()
                .Setup(s => s.ImportScenes(It.IsAny<string>(), It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()))
                .Callback<string, Func<string, ScenePage>, Func<string, Movie>, Func<bool>>((_, fetch, build, keep) => calls.Add((fetch, build, keep)))
                .Returns(new SceneCatalogImportResult(0, 0));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            calls.Should().HaveCount(2);

            var jav = calls[1];

            jav.Fetch("c1");

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerJavPage(performer.ForeignId, "c1"), Times.Once());
            jav.Build("j1").MovieMetadata.Value.ItemType.Should().Be(ItemType.Jav);
            jav.Build("j1").ForeignId.Should().Be("j1");
            calls[0].Build("s1").MovieMetadata.Value.ItemType.Should().NotBe(ItemType.Jav);

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.FindByForeignId(performer.ForeignId))
                .Returns(new Performer { ForeignId = performer.ForeignId, Monitored = true, JavMonitored = false });

            jav.Keep().Should().BeFalse();
        }

        [TestCase(false, true)]
        [TestCase(true, false)]
        public void jav_not_walked_when_has_jav_false_or_unavailable(bool hasJav, bool javAvailable)
        {
            var performer = GivenJavPerformer(true, hasJav, javAvailable);

            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            Mocker.GetMock<ISceneCatalogImporter>()
                .Verify(s => s.ImportScenes(It.IsAny<string>(), It.IsAny<Func<string, ScenePage>>(), It.IsAny<Func<string, Movie>>(), It.IsAny<Func<bool>>()), Times.Once());
        }

        [Test]
        public void only_jav_monitored_still_syncs()
        {
            var performer = GivenJavPerformer(false, true, true);

            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            _fetchPage("c1");

            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerJavPage(performer.ForeignId, "c1"), Times.Once());
            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerScenePage(It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [TestCase(true, null, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, true)]
        public void has_jav_reported_by_skyhook_is_copied_when_not_null(bool stored, bool? reported, bool expected)
        {
            var performer = GivenJavPerformer(false, stored, true);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(performer.ForeignId))
                .Returns(new Performer { ForeignId = performer.ForeignId, Name = performer.Name, HasJavReported = reported });
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetPerformerHasJav(performer.ForeignId)).Returns((bool?)null);

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            performer.HasJav.Should().Be(expected);
        }

        [TestCase(11782053)]
        [TestCase(null)]
        public void should_copy_tpdb_numeric_id_on_refresh(int? numericId)
        {
            var performer = GivenJavPerformer(false, false, true);
            performer.TpdbNumericId = 99;

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(performer.ForeignId))
                .Returns(new Performer { ForeignId = performer.ForeignId, Name = performer.Name, HasJavReported = false, TpdbNumericId = numericId });

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            performer.TpdbNumericId.Should().Be(numericId);
        }

        [Test]
        public void has_jav_null_falls_back_to_count_once()
        {
            var performer = GivenJavPerformer(false, false, true);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(performer.ForeignId))
                .Returns(new Performer { ForeignId = performer.ForeignId, Name = performer.Name });
            Mocker.GetMock<IProvideMovieInfo>().Setup(s => s.GetPerformerHasJav(performer.ForeignId)).Returns(true);

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            performer.HasJav.Should().BeTrue();
            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerHasJav(performer.ForeignId), Times.Once());
        }

        [Test]
        public void has_jav_no_fallback_when_unavailable()
        {
            var performer = GivenJavPerformer(false, true, false);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(performer.ForeignId))
                .Returns(new Performer { ForeignId = performer.ForeignId, Name = performer.Name });

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            performer.HasJav.Should().BeTrue();
            Mocker.GetMock<IProvideMovieInfo>().Verify(s => s.GetPerformerHasJav(It.IsAny<string>()), Times.Never());
        }

        private void GivenSources(SceneMetadataType sceneSource, MovieMetadataType movieSource)
        {
            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrSceneMetadataSource)
                .Returns(sceneSource);
            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(movieSource);
        }

        // Info lines don't reach ExceptionVerification, so the subject logs to a memory target instead.
        private MemoryTarget GivenLogsAreCaptured()
        {
            var target = new MemoryTarget { Layout = "${message}" };
            var config = new LoggingConfiguration();
            config.AddRuleForAllLevels(target);

            Mocker.SetConstant(new LogFactory { Configuration = config }.GetLogger("test"));

            return target;
        }

        [Test]
        public void should_still_discover_and_add_works_when_monitor_new_items_is_false()
        {
            var performer = GivenPerformer(false);
            var addedMovies = GivenAddedMoviesAreCaptured();

            GivenGlobalNewItemMonitoring(true);

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(MovieMetadataType.TMDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int> { 123456 }));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(s => s.GetPerformerWorks(performer.ForeignId), Times.Once());

            addedMovies.Should().HaveCount(1);
            addedMovies.Should().OnlyContain(m => !m.Monitored);
        }

        // The global master switch wins over the performer's own setting, so a
        // performer that asks to monitor new items still gets them unmonitored.
        [Test]
        public void should_not_monitor_new_scenes_when_global_new_item_monitoring_is_disabled()
        {
            var performer = GivenPerformer(true);

            GivenGlobalNewItemMonitoring(false);
            GivenImporterCapturesCallbacks();

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            var stub = _buildStub("s1");

            stub.Monitored.Should().BeFalse();
            stub.AddOptions.SearchForMovie.Should().BeFalse();
        }

        [Test]
        public void should_not_monitor_new_tmdb_movies_when_global_new_item_monitoring_is_disabled()
        {
            var performer = GivenPerformer(true);
            var addedMovies = GivenAddedMoviesAreCaptured();

            GivenGlobalNewItemMonitoring(false);

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(MovieMetadataType.TMDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int> { 123456 }));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            addedMovies.Should().HaveCount(1);
            addedMovies.Should().OnlyContain(m => !m.Monitored);
            addedMovies.Should().OnlyContain(m => !m.AddOptions.SearchForMovie);
        }

        [Test]
        public void should_not_monitor_new_tpdb_movies_when_global_new_item_monitoring_is_disabled()
        {
            var performer = GivenPerformer(true);
            var addedMovies = GivenAddedMoviesAreCaptured();

            GivenGlobalNewItemMonitoring(false);

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(MovieMetadataType.TPDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string> { "654321" },
                    new List<int>()));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            addedMovies.Should().HaveCount(1);
            addedMovies.Should().OnlyContain(m => !m.Monitored);
            addedMovies.Should().OnlyContain(m => !m.AddOptions.SearchForMovie);
        }

        [Test]
        public void should_still_discover_and_add_works_when_global_new_item_monitoring_is_disabled()
        {
            var performer = GivenPerformer(true);
            var addedMovies = GivenAddedMoviesAreCaptured();

            GivenGlobalNewItemMonitoring(false);

            Mocker.GetMock<IConfigService>()
                .Setup(s => s.WhisparrMovieMetadataSource)
                .Returns(MovieMetadataType.TMDB);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int> { 123456 }));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(s => s.GetPerformerWorks(performer.ForeignId), Times.Once());

            addedMovies.Should().HaveCount(1);
            addedMovies.Should().OnlyContain(m => !m.Monitored);
            addedMovies.Should().OnlyContain(m => !m.AddOptions.SearchForMovie);
        }

        [Test]
        public void should_leave_the_updated_event_to_performer_service_after_a_refresh()
        {
            var performer = GivenPerformer(true);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int>()));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            // PerformerService.Update publishes PerformerUpdatedEvent, so a second publish here
            // runs every handler twice, including two concurrent cover downloads and resizes.
            Mocker.GetMock<IPerformerService>()
                .Verify(s => s.Update(performer), Times.Once());

            Mocker.GetMock<IEventAggregator>()
                .Verify(s => s.PublishEvent(It.IsAny<PerformerUpdatedEvent>()), Times.Never());
        }

        [Test]
        public void should_leave_the_updated_event_to_performer_service_when_marking_a_performer_deleted()
        {
            var performer = GivenPerformer(true);
            performer.Status = PerformerStatus.Active;

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(performer.ForeignId))
                .Throws(new MovieNotFoundException(performer.ForeignId));

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(performer.ForeignId))
                .Returns((
                    new List<string>(),
                    new List<string>(),
                    new List<int>()));

            Subject.Execute(new RefreshPerformersCommand(new List<int> { performer.Id }));

            Mocker.GetMock<IPerformerService>()
                .Verify(s => s.Update(It.Is<Performer>(p => p.Id == performer.Id && p.Status == PerformerStatus.Deleted)), Times.Once());

            Mocker.GetMock<IEventAggregator>()
                .Verify(s => s.PublishEvent(It.IsAny<PerformerUpdatedEvent>()), Times.Never());

            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_default_monitor_new_items_to_true_for_new_performers()
        {
            new Performer().WhisparrMonitorNewItems.Should().BeTrue();
        }

        // The scheduled refresh takes the other branch of Execute, which walks
        // every performer rather than a caller-supplied list. One bad performer
        // there used to abort the whole run.
        [Test]
        public void should_continue_the_scheduled_refresh_when_skyhook_returns_an_http_error()
        {
            // Let the info refresh succeed here so the test is about the works
            // call; the shared Setup makes it throw for every performer.
            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(_timedOutPerformer.ForeignId))
                .Returns(_timedOutPerformer);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerInfo(_successfulPerformer.ForeignId))
                .Returns(_successfulPerformer);

            var request = new HttpRequest("https://api.whisparr.com/v4/performer/timed-out/works");
            var response = new HttpResponse(request, new HttpHeader(), string.Empty, HttpStatusCode.BadGateway);

            Mocker.GetMock<IProvideMovieInfo>()
                .Setup(s => s.GetPerformerWorks(_timedOutPerformer.ForeignId))
                .Throws(new HttpException(request, response));

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.AllPerformerIdsByLastInfoSync())
                .Returns(new List<int> { _timedOutPerformer.Id, _successfulPerformer.Id });

            Mocker.GetMock<IPerformerService>()
                .Setup(s => s.GetPerformers(It.IsAny<IEnumerable<int>>()))
                .Returns(new List<Performer> { _timedOutPerformer, _successfulPerformer });

            var command = new RefreshPerformersCommand { Trigger = CommandTrigger.Manual };

            Assert.DoesNotThrow(() => Subject.Execute(command));

            Mocker.GetMock<IProvideMovieInfo>()
                .Verify(
                    s => s.GetPerformerWorks(_successfulPerformer.ForeignId),
                    Times.Once());

            // Only the timed out performer fails here; the error is logged and
            // the scheduled run carries on to the next performer.
            ExceptionVerification.ExpectedErrors(1);
        }

        [Test]
        public void should_stop_cleanly_when_cancelled()
        {
            var command = new RefreshPerformersCommand(new List<int> { 1 })
            {
                CancellationToken = new CancellationToken(true)
            };

            Assert.Throws<OperationCanceledException>(() => Subject.Execute(command));
        }
    }
}
