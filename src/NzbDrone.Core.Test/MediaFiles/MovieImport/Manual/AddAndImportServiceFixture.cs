using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Manual
{
    [TestFixture]
    public class AddAndImportServiceFixture : CoreTest<AddAndImportSceneService>
    {
        private string _stagedPath;
        private string _rootPath;
        private string _createdStagingDir;
        private Movie _resolvedMovie;

        [SetUp]
        public void SetUp()
        {
            _stagedPath = @"C:\Staging\Studio.Scene.2026.1080p.mp4".AsOsAgnostic();
            _rootPath = @"C:\Media".AsOsAgnostic();
            _resolvedMovie = CreateLibraryMovie(11, "uuid-1");
            _resolvedMovie.QualityProfileId = 3;
            _resolvedMovie.Monitored = true;

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(It.IsAny<string>(), It.IsAny<StringComparison>()))
                  .Returns(true);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(It.IsAny<string>()))
                  .Returns(true);
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, target, _, _) => _createdStagingDir = Path.GetDirectoryName(target));
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new() { Id = 1, Path = _rootPath } });
            Mocker.GetMock<IQualityProfileService>()
                  .Setup(s => s.All())
                  .Returns(new List<QualityProfile> { new() { Id = 3 } });
            Mocker.GetMock<IQualityProfileService>()
                  .Setup(s => s.Exists(It.IsAny<int>()))
                  .Returns(true);
            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.IsAny<string>()))
                  .Returns(_resolvedMovie);
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.UpdateMovie(It.IsAny<Movie>()))
                  .Returns<Movie>(m => m);
            Mocker.GetMock<IManualImportService>()
                  .Setup(s => s.ResolveTargetRootFolder(It.IsAny<string>(), It.IsAny<string>()))
                  .Returns((null, null));
            Mocker.GetMock<IManualImportService>()
                  .Setup(s => s.ReprocessItem(
                      It.IsAny<string>(),
                      It.IsAny<string>(),
                      It.IsAny<int>(),
                      It.IsAny<string>(),
                      It.IsAny<QualityModel>(),
                      It.IsAny<List<Language>>(),
                      It.IsAny<int>(),
                      It.IsAny<int?>(),
                      It.IsAny<string>(),
                      It.IsAny<string>()))
                  .Returns((string path, string downloadId, int movieId, string releaseGroup, QualityModel quality, List<Language> languages, int indexerFlags, int? conflict, string targetRoot, string targetDisk) =>
                      new ManualImportItem
                      {
                          Path = path,
                          Movie = new Movie { Id = movieId },
                          Quality = quality ?? new QualityModel(Quality.HDTV720p),
                          Languages = languages ?? new List<Language> { Language.English },
                          ReleaseGroup = releaseGroup,
                          IndexerFlags = indexerFlags,
                          Rejections = new List<ImportRejection>()
                      });
            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Push(It.IsAny<ManualImportCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                  .Returns((ManualImportCommand command, CommandPriority priority, CommandTrigger trigger) => new CommandModel { Id = 42, Body = command });
        }

        [Test]
        public void should_stage_durable_copy_add_scene_and_queue_import_in_one_call()
        {
            var lookup = CreateLookupMovie("uuid-1");
            var added = CreateLibraryMovie(11, "uuid-1");
            var expectedStagingRoot = Path.Combine(_rootPath, StagedImportPaths.StagingFolderName);
            var stagedBeforeAdd = false;
            var command = (ManualImportCommand)null;

            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.Is<string>(p => p.StartsWith(expectedStagingRoot, StringComparison.Ordinal))))
                  .Returns(() =>
                  {
                      stagedBeforeAdd.Should().BeTrue();
                      return lookup;
                  });
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(_stagedPath, It.IsAny<string>(), TransferMode.HardLinkOrCopy, false))
                  .Callback<string, string, TransferMode, bool>((_, target, _, _) => stagedBeforeAdd = target.StartsWith(expectedStagingRoot, StringComparison.Ordinal));
            Mocker.GetMock<IAddMovieService>()
                  .Setup(s => s.AddMovies(It.IsAny<List<Movie>>(), false, true))
                  .Callback(() => stagedBeforeAdd.Should().BeTrue())
                  .Returns(new List<Movie> { added });
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(11))
                  .Returns(added);
            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Push(It.IsAny<ManualImportCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()))
                  .Callback<ManualImportCommand, CommandPriority, CommandTrigger>((c, _, _) => command = c)
                  .Returns(new CommandModel { Id = 42 });

            var result = Subject.AddAndImport(new AddAndImportRequest
            {
                Path = _stagedPath,
                LookupTerm = "tpdb:uuid-1"
            });

            result.Movie.Id.Should().Be(11);
            result.CommandId.Should().Be(42);
            result.StagedPath.Should().StartWith(expectedStagingRoot);

            Mocker.GetMock<IDiskTransferService>()
                  .Verify(s => s.TransferFile(_stagedPath, It.IsAny<string>(), TransferMode.HardLinkOrCopy, false), Times.Once());
            Func<List<Movie>, bool> matches = l => l.Count == 1 &&
                                                   l[0].ForeignId == "uuid-1" &&
                                                   l[0].Monitored &&
                                                   l[0].QualityProfileId == 3 &&
                                                   l[0].RootFolderPath == _rootPath &&
                                                   l[0].AddOptions != null &&
                                                   !l[0].AddOptions.SearchForMovie;

            Mocker.GetMock<IAddMovieService>()
                  .Verify(s => s.AddMovies(It.Is<List<Movie>>(l => matches(l)), false, true), Times.Once());
            Mocker.GetMock<IRefreshNewScenes>()
                  .Verify(s => s.RefreshNewScenes(It.IsAny<List<Movie>>(), false), Times.Once());
            Mocker.GetMock<IManageCommandQueue>()
                  .Verify(s => s.Push(It.IsAny<ManualImportCommand>(), CommandPriority.High, CommandTrigger.Manual), Times.Once());

            command.Files.Should().ContainSingle();
            command.Files[0].Path.Should().Be(result.StagedPath);
            command.Files[0].MovieId.Should().Be(11);
            command.Files[0].TargetRootFolder.Should().Be(_rootPath);
            command.Files[0].FolderName.Should().Be(Path.GetFileName(Path.GetDirectoryName(_stagedPath)));
            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(It.IsAny<string>(), true), Times.Never());
        }

        [Test]
        public void should_add_new_movie_when_resolver_returns_a_new_lookup()
        {
            var lookup = CreateLookupMovie("uuid-new");
            var added = CreateLibraryMovie(12, "uuid-new");

            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.IsAny<string>()))
                  .Returns(lookup);
            Mocker.GetMock<IAddMovieService>()
                  .Setup(s => s.AddMovies(It.IsAny<List<Movie>>(), false, true))
                  .Returns(new List<Movie> { added });
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(12))
                  .Returns(added);

            var result = Subject.AddAndImport(new AddAndImportRequest { Path = _stagedPath, LookupTerm = "tpdb:uuid-new" });

            result.Movie.Id.Should().Be(12);
            Mocker.GetMock<IAddMovieService>().Verify(s => s.AddMovies(It.IsAny<List<Movie>>(), false, true), Times.Once());
        }

        [Test]
        public void should_reuse_existing_movie_and_enforce_profile_and_monitored()
        {
            var existing = CreateLibraryMovie(7, "uuid-7");
            existing.QualityProfileId = 0;
            existing.Monitored = false;
            existing.Visibility = MovieVisibility.Hidden;

            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.IsAny<string>()))
                  .Returns(existing);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(7)).Returns(existing);
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.UpdateMovie(It.IsAny<Movie>()))
                  .Returns<Movie>(m => m);

            var result = Subject.AddAndImport(new AddAndImportRequest { Path = _stagedPath, MovieId = 7 });

            result.Movie.Id.Should().Be(7);
            existing.Monitored.Should().BeTrue();
            existing.QualityProfileId.Should().Be(3);
            existing.Visibility.Should().Be(MovieVisibility.Visible);
            Mocker.GetMock<IMovieService>().Verify(s => s.UpdateMovie(existing), Times.Once());
            Mocker.GetMock<IAddMovieService>().Verify(s => s.AddMovies(It.IsAny<List<Movie>>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_not_update_existing_movie_when_profile_and_monitored_are_already_valid()
        {
            var existing = CreateLibraryMovie(7, "uuid-7");
            existing.QualityProfileId = 3;
            existing.Monitored = true;

            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.IsAny<string>()))
                  .Returns(existing);
            Mocker.GetMock<IMovieService>().Setup(s => s.GetMovie(7)).Returns(existing);

            Subject.AddAndImport(new AddAndImportRequest { Path = _stagedPath, MovieId = 7 });

            Mocker.GetMock<IMovieService>().Verify(s => s.UpdateMovie(It.IsAny<Movie>()), Times.Never());
        }

        [Test]
        public void should_refuse_when_staged_file_is_missing()
        {
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(_stagedPath, It.IsAny<StringComparison>()))
                  .Returns(false);

            var exception = Assert.Throws<NzbDroneClientException>(() => Subject.AddAndImport(new AddAndImportRequest
            {
                Path = _stagedPath,
                MovieId = 7
            }));

            exception.StatusCode.Should().Be(HttpStatusCode.Conflict);
            Mocker.GetMock<IDiskTransferService>().Verify(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()), Times.Never());
            Mocker.GetMock<IAddMovieService>().Verify(s => s.AddMovies(It.IsAny<List<Movie>>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never());
            Mocker.GetMock<IManageCommandQueue>().Verify(s => s.Push(It.IsAny<ManualImportCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()), Times.Never());
        }

        [Test]
        public void should_reject_unsupported_file_extension()
        {
            var path = @"C:\Staging\notes.txt".AsOsAgnostic();

            Assert.Throws<BadRequestException>(() => Subject.AddAndImport(new AddAndImportRequest
            {
                Path = path,
                MovieId = 7
            }));

            Mocker.GetMock<IDiskTransferService>().Verify(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_clean_up_staging_when_resolution_is_ambiguous()
        {
            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.IsAny<string>()))
                  .Throws(new AmbiguousSceneMatchException("Multiple scenes match", new List<int> { 7, 9 }));

            var exception = Assert.Throws<AmbiguousSceneMatchException>(() => Subject.AddAndImport(new AddAndImportRequest
            {
                Path = _stagedPath,
                PossibleMovieIds = new List<int> { 7, 9 }
            }));

            exception.CandidateMovieIds.Should().Equal(7, 9);
            Mocker.GetMock<IManageCommandQueue>().Verify(s => s.Push(It.IsAny<ManualImportCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()), Times.Never());
            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(_createdStagingDir, true), Times.Once());
        }

        [Test]
        public void should_clean_up_staging_when_add_fails()
        {
            Mocker.GetMock<IAddAndImportSceneResolver>()
                  .Setup(s => s.Resolve(It.IsAny<AddAndImportRequest>(), It.IsAny<string>()))
                  .Returns(CreateLookupMovie("uuid-new"));
            Mocker.GetMock<IAddMovieService>()
                  .Setup(s => s.AddMovies(It.IsAny<List<Movie>>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Throws(new InvalidOperationException("metadata unavailable"));

            Assert.Throws<InvalidOperationException>(() => Subject.AddAndImport(new AddAndImportRequest
            {
                Path = _stagedPath,
                LookupTerm = "tpdb:uuid-1"
            }));

            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(_createdStagingDir, true), Times.Once());
            Mocker.GetMock<IManageCommandQueue>().Verify(s => s.Push(It.IsAny<ManualImportCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()), Times.Never());
        }

        [Test]
        public void should_forward_reprocess_rejections_onto_the_command_file()
        {
            var rejection = new ImportRejection(ImportRejectionReason.NotQualityUpgrade, "below cutoff", RejectionType.Permanent);

            Mocker.GetMock<IManualImportService>()
                  .Setup(s => s.ReprocessItem(
                      It.IsAny<string>(),
                      It.IsAny<string>(),
                      It.IsAny<int>(),
                      It.IsAny<string>(),
                      It.IsAny<QualityModel>(),
                      It.IsAny<List<Language>>(),
                      It.IsAny<int>(),
                      It.IsAny<int?>(),
                      It.IsAny<string>(),
                      It.IsAny<string>()))
                  .Returns(new ManualImportItem
                  {
                      Path = "/staged/scene.mp4",
                      Movie = _resolvedMovie,
                      Rejections = new List<ImportRejection> { rejection }
                  });

            var result = Subject.AddAndImport(new AddAndImportRequest { Path = _stagedPath, MovieId = 11 });

            result.Rejections.Should().ContainSingle().Which.Should().BeSameAs(rejection);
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
