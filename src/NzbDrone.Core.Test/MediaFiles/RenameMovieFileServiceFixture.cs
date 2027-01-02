using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles
{
    public class RenameMovieFileServiceFixture : CoreTest<RenameMovieFileService>
    {
        private Movie _movie;
        private List<MovieFile> _movieFiles;

        [SetUp]
        public void Setup()
        {
            _movie = Builder<Movie>.CreateNew()
                                     .Build();

            _movieFiles = Builder<MovieFile>.CreateListOfSize(2)
                                                .All()
                                                .With(e => e.MovieId = _movie.Id)
                                                .Build()
                                                .ToList();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(_movie.Id))
                  .Returns(_movie);

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns<IEnumerable<int>>(ids => new List<Movie> { _movie }.Where(m => ids.Contains(m.Id)).ToList());

            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.RunLocked(It.IsAny<Movie>(), It.IsAny<string>(), It.IsAny<Action>()))
                  .Callback<Movie, string, Action>((_, _, action) => action());
        }

        [Test]
        public void should_move_and_record_each_file_under_the_scan_locks_of_its_folder()
        {
            GivenMovieFiles();

            var folder = _movie.Path;
            var inLock = false;
            var misplaced = new List<string>();

            void Record(bool wrong, string what)
            {
                if (wrong)
                {
                    misplaced.Add(what);
                }
            }

            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.RunLocked(_movie, folder, It.IsAny<Action>()))
                  .Callback<Movie, string, Action>((_, _, action) =>
                  {
                      inLock = true;
                      action();
                      inLock = false;
                  });

            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(It.IsAny<MovieFile>(), _movie, true, It.IsAny<IReadOnlyCollection<string>>()))
                  .Callback(() => Record(!inLock, "move"));

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.Update(It.IsAny<MovieFile>()))
                  .Callback(() => Record(!inLock, "update"));

            // A handler may scan the item, which takes the same locks, so events go out after they're released
            Mocker.GetMock<IEventAggregator>()
                  .Setup(s => s.PublishEvent(It.IsAny<MovieFileRenamedEvent>()))
                  .Callback(() => Record(inLock, "event"));

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { 1 }));

            misplaced.Should().BeEmpty();
            Mocker.GetMock<IDiskScanService>()
                  .Verify(v => v.RunLocked(_movie, folder, It.IsAny<Action>()), Times.Exactly(_movieFiles.Count));
        }

        [Test]
        public void should_not_publish_event_if_no_files_to_rename()
        {
            GivenNoMovieFiles();

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { 1 }));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieRenamedEvent>()), Times.Never());
        }

        [Test]
        public void should_not_publish_event_if_no_files_are_renamed()
        {
            GivenMovieFiles();

            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(It.IsAny<MovieFile>(), It.IsAny<Movie>(), true, It.IsAny<IReadOnlyCollection<string>>()))
                  .Throws(new SameFilenameException("Same file name", "Filename"));

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { 1 }));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieRenamedEvent>()), Times.Never());
        }

        [Test]
        public void should_publish_event_if_files_are_renamed()
        {
            GivenMovieFiles();
            GivenMovedFiles();

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { 1 }));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieRenamedEvent>()), Times.Once());
        }

        [Test]
        public void should_update_moved_files()
        {
            GivenMovieFiles();
            GivenMovedFiles();

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { 1 }));

            Mocker.GetMock<IMediaFileService>()
                  .Verify(v => v.Update(It.IsAny<MovieFile>()), Times.Exactly(2));
        }

        [Test]
        public void should_get_moviefiles_by_ids_only()
        {
            GivenMovieFiles();
            GivenMovedFilesAndRenameFolder();

            var files = new List<int> { 1 };

            Subject.Execute(new RenameFilesCommand(_movie.Id, files));

            Mocker.GetMock<IMediaFileService>()
                  .Verify(v => v.GetMovies(files), Times.Once());
        }

        [Test]
        public void should_rename_each_file_against_its_own_movie()
        {
            var movies = GivenMoviesWithFiles(1, 2);

            Subject.Execute(new RenameFilesCommand { Files = new List<int> { 1, 2 } });

            Mocker.GetMock<IMoveMovieFiles>()
                  .Verify(v => v.MoveMovieFile(It.Is<MovieFile>(f => f.Id == 1), movies[0], true, It.IsAny<IReadOnlyCollection<string>>()), Times.Once());

            Mocker.GetMock<IMoveMovieFiles>()
                  .Verify(v => v.MoveMovieFile(It.Is<MovieFile>(f => f.Id == 2), movies[1], true, It.IsAny<IReadOnlyCollection<string>>()), Times.Once());

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieRenamedEvent>()), Times.Exactly(2));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<RenameCompletedEvent>()), Times.Once());
        }

        [Test]
        public void should_get_performer_previews_for_each_title_once()
        {
            GivenPreviewNaming();

            var movies = GivenMoviesWithFiles(1, 1, 2);

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetByPerformerForeignId("performer"))
                  .Returns(movies);

            Subject.GetRenamePreviewsForPerformer("performer");

            Mocker.GetMock<IMediaFileService>()
                  .Verify(v => v.GetFilesByMovies(It.Is<IEnumerable<int>>(ids => ids.OrderBy(i => i).SequenceEqual(new[] { 1, 2 }))), Times.Once());
        }

        [Test]
        public void should_only_preview_files_whose_name_would_change()
        {
            GivenPreviewNaming();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetByStudioForeignId("studio"))
                  .Returns(GivenMoviesWithFiles(1, 2));

            var previews = Subject.GetRenamePreviewsForStudio("studio");

            previews.Should().ContainSingle();
            previews[0].MovieId.Should().Be(1);
            previews[0].MovieFileId.Should().Be(1);
            previews[0].ExistingPath.Should().Be("file1.mkv");
            previews[0].NewPath.Should().Be("renamed.mkv");
        }

        [Test]
        public void should_return_no_previews_when_no_file_would_change()
        {
            GivenPreviewNaming();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetByStudioForeignId("studio"))
                  .Returns(GivenMoviesWithFiles(2, 3));

            Subject.GetRenamePreviewsForStudio("studio").Should().BeEmpty();
        }

        [Test]
        public void should_return_no_previews_for_a_performer_without_titles()
        {
            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetByPerformerForeignId("performer"))
                  .Returns(new List<Movie>());

            Subject.GetRenamePreviewsForPerformer("performer").Should().BeEmpty();

            Mocker.GetMock<IMediaFileService>()
                  .Verify(v => v.GetFilesByMovies(It.IsAny<IEnumerable<int>>()), Times.Never());
        }

        private string _rootFolder;
        private string _studioFolder;
        private string _oldFolder;

        private (Movie Movie, MovieFile File) GivenSceneInOwnFolder()
        {
            _rootFolder = @"C:\lib".AsOsAgnostic();
            _studioFolder = Path.Combine(_rootFolder, "scenes", "Shady Spa");
            _oldFolder = Path.Combine(_studioFolder, "2020 - Buffy [id]");

            var movie = Builder<Movie>.CreateNew()
                                      .With(m => m.Id = 7)
                                      .With(m => m.Path = _oldFolder)
                                      .Build();

            var file = Builder<MovieFile>.CreateNew()
                                         .With(f => f.Id = 70)
                                         .With(f => f.MovieId = 7)
                                         .With(f => f.RelativePath = "s1.mp4")
                                         .Build();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<Movie> { movie });

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile> { file });

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile> { file });

            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.GetBestRootFolderPath(It.IsAny<string>(), null))
                  .Returns(_rootFolder);

            Mocker.GetMock<IBuildMoviePaths>()
                  .Setup(s => s.BuildPath(movie, false))
                  .Returns(_studioFolder);

            return (movie, file);
        }

        private void GivenFlatNaming()
        {
            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFileName(It.IsAny<Movie>(), It.IsAny<MovieFile>(), null, null, false, It.IsAny<string>(), It.IsAny<string>()))
                  .Returns("Buffy - 2020");

            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<Movie>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<Movie, string, string>((m, name, ext) => Path.Combine(m.Path, name + ext));
        }

        private void GivenMoveRenamesToStudioFolder(MovieFile file)
        {
            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(file, It.IsAny<Movie>(), true, It.IsAny<IReadOnlyCollection<string>>()))
                  .Callback<MovieFile, Movie, bool, IReadOnlyCollection<string>>((f, m, r, _) => f.RelativePath = "Buffy - 2020.mp4")
                  .Returns(file);
        }

        [TestCase(false, 1)]
        [TestCase(true, 0)]
        public void rename_removes_old_folder_when_empty_unless_it_is_a_root_folder(bool isRootFolder, int deletes)
        {
            var (_, file) = GivenSceneInOwnFolder();
            GivenMoveRenamesToStudioFolder(file);

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_oldFolder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderEmpty(_oldFolder)).Returns(true);
            Mocker.GetMock<IRootFolderService>().Setup(s => s.IsRootFolder(_oldFolder)).Returns(isRootFolder);

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            Mocker.GetMock<IDiskProvider>().Verify(v => v.RemoveEmptySubfolders(_oldFolder), Times.Once());
            Mocker.GetMock<IDiskProvider>().Verify(v => v.DeleteFolder(_oldFolder, false), Times.Exactly(deletes));
        }

        [Test]
        public void rename_that_moves_folder_publishes_pre_move_relative_path()
        {
            var (_, file) = GivenSceneInOwnFolder();
            GivenMoveRenamesToStudioFolder(file);

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            Mocker.GetMock<IEventAggregator>()
                  .Verify(
                      v => v.PublishEvent(It.Is<MovieFileRenamedEvent>(e =>
                          e.OriginalRelativePath == "s1.mp4" &&
                          e.OriginalPath == Path.Combine(_oldFolder, "s1.mp4") &&
                          e.Movie.Path == _studioFolder)),
                      Times.Once());
        }

        [Test]
        public void rename_in_shared_folder_does_not_sweep_folders_holding_other_items()
        {
            var (movie, file) = GivenSceneInOwnFolder();
            movie.Path = _studioFolder;
            file.RelativePath = "old.mp4";

            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(file, It.IsAny<Movie>(), true, It.IsAny<IReadOnlyCollection<string>>()))
                  .Callback<MovieFile, Movie, bool, IReadOnlyCollection<string>>((f, m, r, _) => f.RelativePath = "Buffy - 2020.mp4")
                  .Returns(file);

            // A sibling scene shares the folder and a movie sits in a folder nested under it
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.HoldsOtherItems(7, It.IsAny<string>()))
                  .Returns(true);

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            Mocker.GetMock<IDiskProvider>().Verify(v => v.RemoveEmptySubfolders(It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IDiskProvider>().Verify(v => v.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void rename_removes_old_folder_after_the_sidecars_have_moved()
        {
            var (_, file) = GivenSceneInOwnFolder();
            GivenMoveRenamesToStudioFolder(file);

            var calls = new List<string>();

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_oldFolder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderEmpty(_oldFolder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.DeleteFolder(_oldFolder, false)).Callback(() => calls.Add("delete"));
            Mocker.GetMock<IEventAggregator>()
                  .Setup(s => s.PublishEvent(It.IsAny<MovieRenamedEvent>()))
                  .Callback(() => calls.Add("event"));

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            calls.Should().Equal("event", "delete");
        }

        [Test]
        public void rename_leaves_old_folder_with_untracked_files()
        {
            var (_, file) = GivenSceneInOwnFolder();
            GivenMoveRenamesToStudioFolder(file);

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_oldFolder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderEmpty(_oldFolder)).Returns(false);

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            Mocker.GetMock<IDiskProvider>().Verify(v => v.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void rename_does_not_remove_the_scene_folder_when_it_did_not_change()
        {
            var (movie, file) = GivenSceneInOwnFolder();
            movie.Path = _studioFolder;
            file.RelativePath = "old.mp4";

            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(file, It.IsAny<Movie>(), true, It.IsAny<IReadOnlyCollection<string>>()))
                  .Callback<MovieFile, Movie, bool, IReadOnlyCollection<string>>((f, m, r, _) => f.RelativePath = "Buffy - 2020.mp4")
                  .Returns(file);

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            Mocker.GetMock<IDiskProvider>().Verify(v => v.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void rename_skips_when_destination_exists_and_keeps_both_files()
        {
            var (_, file) = GivenSceneInOwnFolder();

            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(file, It.IsAny<Movie>(), true, It.IsAny<IReadOnlyCollection<string>>()))
                  .Throws(new FileAlreadyExistsException("exists", "/lib/scenes/Shady Spa/Buffy - 2020.mp4"));

            Subject.Execute(new RenameFilesCommand(7, new List<int> { 70 }));

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Update(It.IsAny<MovieFile>()), Times.Never());
            Mocker.GetMock<IEventAggregator>().Verify(v => v.PublishEvent(It.IsAny<MovieRenamedEvent>()), Times.Never());
            Mocker.GetMock<IDiskProvider>().Verify(v => v.DeleteFolder(It.IsAny<string>(), It.IsAny<bool>()), Times.Never());
            file.RelativePath.Should().Be("s1.mp4");

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void preview_paths_are_root_relative_when_folder_changes()
        {
            var (movie, _) = GivenSceneInOwnFolder();
            GivenFlatNaming();

            var previews = Subject.GetRenamePreviews(new List<int> { 7 });

            previews.Should().ContainSingle();
            previews[0].ExistingRootRelativePath.Should().Be(Path.Combine("scenes", "Shady Spa", "2020 - Buffy [id]", "s1.mp4"));
            previews[0].NewRootRelativePath.Should().Be(Path.Combine("scenes", "Shady Spa", "Buffy - 2020.mp4"));

            // The movie-relative paths V3 reads are untouched
            previews[0].ExistingPath.Should().Be("s1.mp4");
            movie.Path.Should().Be(_studioFolder);
        }

        [Test]
        public void preview_paths_stay_movie_relative_when_folder_unchanged()
        {
            var (movie, _) = GivenSceneInOwnFolder();
            movie.Path = _studioFolder;
            GivenFlatNaming();

            var previews = Subject.GetRenamePreviews(new List<int> { 7 });

            previews.Should().ContainSingle();
            previews[0].ExistingRootRelativePath.Should().BeNull();
            previews[0].NewRootRelativePath.Should().BeNull();
            previews[0].ExistingPath.Should().Be("s1.mp4");
            previews[0].NewPath.Should().Be("Buffy - 2020.mp4");
        }

        private void GivenPreviewNaming()
        {
            // File 1 gets a new name, every other file already matches the naming format
            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFileName(It.IsAny<Movie>(), It.IsAny<MovieFile>(), null, null, false, It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<Movie, MovieFile, NamingConfig, List<CustomFormat>, bool, string, string>((m, f, n, c, sample, extension, suffix) =>
                      f.Id == 1 ? "renamed" : Path.GetFileNameWithoutExtension(f.RelativePath));

            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<Movie>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<Movie, string, string>((m, name, ext) => Path.Combine(m.Path, name + ext));
        }

        private List<Movie> GivenMoviesWithFiles(params int[] movieIds)
        {
            var movies = movieIds.Distinct()
                                 .Select(id => Builder<Movie>.CreateNew()
                                                             .With(m => m.Id = id)
                                                             .With(m => m.Path = Path.Combine(@"C:\media", $"movie{id}").AsOsAgnostic())
                                                             .Build())
                                 .ToList();

            var files = movies.Select(m => Builder<MovieFile>.CreateNew()
                                                           .With(f => f.Id = m.Id)
                                                           .With(f => f.MovieId = m.Id)
                                                           .With(f => f.RelativePath = $"file{m.Id}.mkv")
                                                           .Build())
                              .ToList();

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns<IEnumerable<int>>(ids => movies.Where(m => ids.Contains(m.Id)).ToList());

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns<IEnumerable<int>>(ids => files.Where(f => ids.Contains(f.MovieId)).ToList());

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns<IEnumerable<int>>(ids => files.Where(f => ids.Contains(f.Id)).ToList());

            // Mirrors a performer credited more than once on the same title
            return movieIds.Select(id => movies.Single(m => m.Id == id)).ToList();
        }

        private void GivenNoMovieFiles()
        {
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile>());
        }

        private void GivenMovieFiles()
        {
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(_movieFiles);
        }

        private void GivenMovedFiles()
        {
            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(It.IsAny<MovieFile>(), _movie, false, It.IsAny<IReadOnlyCollection<string>>()));
        }

        private void GivenMovedFilesAndRenameFolder()
        {
            Mocker.GetMock<IMoveMovieFiles>()
                  .Setup(s => s.MoveMovieFile(It.IsAny<MovieFile>(), _movie, true, It.IsAny<IReadOnlyCollection<string>>()));
        }

        private void GivenStackedFilesWithPreviewNaming()
        {
            _movie.Path = @"C:\media\movie1".AsOsAgnostic();

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<Movie> { _movie });

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile>
                  {
                      new MovieFile { Id = 1, MovieId = _movie.Id, RelativePath = "Money Shot (2011) - cd1.avi" },
                      new MovieFile { Id = 2, MovieId = _movie.Id, RelativePath = "Money Shot (2011) - cd2.avi" }
                  });

            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFileName(It.IsAny<Movie>(), It.IsAny<MovieFile>(), null, null, false, It.IsAny<string>(), It.IsAny<string>()))
                  .Returns("Money Shot (2011) [Remux-1080p]");

            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<Movie>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<Movie, string, string>((m, name, ext) => Path.Combine(m.Path, name + ext));

            Mocker.GetMock<IBuildMoviePaths>()
                  .Setup(s => s.BuildPath(It.IsAny<Movie>(), It.IsAny<bool>()))
                  .Returns<Movie, bool>((m, _) => m.Path);
        }

        [Test]
        public void should_keep_part_suffixes_distinct_when_renaming_a_stack()
        {
            GivenStackedFilesWithPreviewNaming();

            var previews = Subject.GetRenamePreviews(new List<int> { _movie.Id });

            previews.Should().HaveCount(2);
            previews.Select(p => p.NewPath).Should().OnlyHaveUniqueItems();
            previews.Should().Contain(p => p.NewPath.EndsWith(" - cd1.avi"));
            previews.Should().Contain(p => p.NewPath.EndsWith(" - cd2.avi"));
        }

        [Test]
        public void should_keep_part_suffixes_when_renaming_a_stack_one_file_at_a_time()
        {
            GivenStackedFilesWithPreviewNaming();
            var destinations = GivenRealMover();
            GivenStackedFilesInDatabase();

            Subject.Execute(new RenameMovieCommand { MovieIds = new List<int> { _movie.Id } });

            destinations.Should().HaveCount(2);
            destinations.Should().Contain(d => d.EndsWith(" - cd1.avi"));
            destinations.Should().Contain(d => d.EndsWith(" - cd2.avi"));

            // The files are loaded once to rename and once to resolve the stacks
            Mocker.GetMock<IMediaFileService>()
                  .Verify(v => v.GetFilesByMovie(_movie.Id), Times.Exactly(2));
        }

        [Test]
        public void should_normalize_bare_p_suffixes_when_renaming_existing_stack()
        {
            GivenStackedFilesWithPreviewNaming();
            var destinations = GivenRealMover();
            GivenFilesInDatabase(
                "Money Shot (2011) - p1.avi",
                "Money Shot (2011) - p2.avi");

            Subject.Execute(new RenameMovieCommand { MovieIds = new List<int> { _movie.Id } });

            destinations.Should().HaveCount(2);
            destinations.Should().OnlyHaveUniqueItems();
            destinations.Should().Contain(d => d.EndsWith(" - pt1.avi"));
            destinations.Should().Contain(d => d.EndsWith(" - pt2.avi"));
        }

        [TestCase("Money Shot (2011) - p1.avi", "Money Shot (2011) - p2.avi")]
        [TestCase("Clip1.avi", "Clip2.avi")]
        [TestCase("MovieP1.avi", "MovieP2.avi")]
        public void should_not_append_second_suffix_when_rename_movies_is_off(string first, string second)
        {
            var destinations = GivenRealMoverWithNaming(new NamingConfig { RenameMovies = false });
            var files = GivenFilesInDatabase(first, second);

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(files);

            Subject.GetRenamePreviews(new List<int> { _movie.Id }).Should().BeEmpty();

            Subject.Execute(new RenameMovieCommand { MovieIds = new List<int> { _movie.Id } });

            destinations.Should().BeEmpty();
        }

        [TestCase("Clip1.avi", "Clip2.avi")]
        [TestCase("MovieP1.avi", "MovieP2.avi")]
        public void should_not_append_second_suffix_when_naming_format_ends_in_original_title(string first, string second)
        {
            var destinations = GivenRealMoverWithNaming(new NamingConfig
            {
                RenameMovies = true,
                StandardMovieFormat = "{Original Title}"
            });
            var files = GivenFilesInDatabase(first, second);

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(files);

            Subject.GetRenamePreviews(new List<int> { _movie.Id }).Should().BeEmpty();

            Subject.Execute(new RenameMovieCommand { MovieIds = new List<int> { _movie.Id } });

            destinations.Should().BeEmpty();
        }

        [Test]
        public void should_keep_part_suffix_when_renaming_only_one_part_of_a_stack()
        {
            GivenStackedFilesWithPreviewNaming();
            var destinations = GivenRealMover();
            var files = GivenStackedFilesInDatabase();

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile> { files[1] });

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { files[1].Id }));

            destinations.Should().ContainSingle().Which.Should().EndWith(" - cd2.avi");
        }

        [Test]
        public void should_keep_part_suffixes_when_stored_files_cannot_be_loaded()
        {
            GivenStackedFilesWithPreviewNaming();
            var destinations = GivenRealMover();

            var files = new List<MovieFile>
            {
                new MovieFile { Id = 1, MovieId = _movie.Id, RelativePath = "Money Shot (2011) - cd1.avi" },
                new MovieFile { Id = 2, MovieId = _movie.Id, RelativePath = "Money Shot (2011) - cd2.avi" }
            };

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(files);

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovie(_movie.Id))
                  .Throws(new InvalidOperationException("database unavailable"));

            Subject.Execute(new RenameFilesCommand(_movie.Id, new List<int> { 1, 2 }));

            destinations.Should().HaveCount(2);
            destinations.Should().Contain(d => d.EndsWith(" - cd1.avi"));
            destinations.Should().Contain(d => d.EndsWith(" - cd2.avi"));

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_keep_part_suffix_when_first_part_of_a_stack_has_no_marker()
        {
            GivenStackedFilesWithPreviewNaming();
            var destinations = GivenRealMover();
            GivenFilesInDatabase(
                "Money Shot (2011) [Unknown].avi",
                "Money Shot (2011) [Unknown] - cd2.avi");

            Subject.Execute(new RenameMovieCommand { MovieIds = new List<int> { _movie.Id } });

            destinations.Should().HaveCount(2);
            destinations.Should().OnlyHaveUniqueItems();
            destinations.Should().ContainSingle(d => d.EndsWith(" - cd2.avi"));
        }

        private List<string> GivenRealMoverWithNaming(NamingConfig namingConfig)
        {
            _movie.Path = @"C:\media\movie1".AsOsAgnostic();

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);

            Mocker.SetConstant<IBuildFileNames>(Mocker.Resolve<FileNameBuilder>());
            Mocker.GetMock<INamingConfigService>()
                  .Setup(s => s.GetConfig())
                  .Returns(namingConfig);
            Mocker.GetMock<IBuildMoviePaths>()
                  .Setup(s => s.BuildPath(It.IsAny<Movie>(), It.IsAny<bool>()))
                  .Returns<Movie, bool>((m, _) => m.Path);

            Mocker.SetConstant<IMoveMovieFiles>(Mocker.Resolve<MovieFileMovingService>());

            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.GetBestRootFolderPath(It.IsAny<string>(), null))
                  .Returns(@"C:\media".AsOsAgnostic());

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(It.IsAny<string>()))
                  .Returns(true);

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(It.IsAny<string>()))
                  .Returns(true);

            var destinations = new List<string>();

            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, destination, _, _) => destinations.Add(destination));

            return destinations;
        }

        // Uses the real mover so the database update between the moves is visible
        private List<string> GivenRealMover()
        {
            Mocker.SetConstant<IMoveMovieFiles>(Mocker.Resolve<MovieFileMovingService>());

            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<string, string, string>((path, name, ext) => Path.Combine(path, name + ext));

            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.GetBestRootFolderPath(It.IsAny<string>(), null))
                  .Returns(@"C:\media".AsOsAgnostic());

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(It.IsAny<string>()))
                  .Returns(true);

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(It.IsAny<string>()))
                  .Returns(true);

            var destinations = new List<string>();

            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, destination, _, _) => destinations.Add(destination));

            return destinations;
        }

        // The stored instances are the ones the rename updates, so a second move
        // sees the first part's new name, as it would after a database update
        private List<MovieFile> GivenStackedFilesInDatabase()
        {
            return GivenFilesInDatabase(
                "Money Shot (2011) - cd1.avi",
                "Money Shot (2011) - cd2.avi");
        }

        private List<MovieFile> GivenFilesInDatabase(params string[] relativePaths)
        {
            var files = relativePaths.Select((name, index) => new MovieFile { Id = index + 1, MovieId = _movie.Id, RelativePath = name }).ToList();

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovie(_movie.Id))
                  .Returns(files);

            return files;
        }

        [Test]
        public void should_not_add_a_part_suffix_when_renaming_without_one()
        {
            GivenStackedFilesWithPreviewNaming();

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile>
                  {
                      new MovieFile { Id = 1, MovieId = _movie.Id, RelativePath = "Money Shot (2011).avi" }
                  });

            var preview = Subject.GetRenamePreviews(new List<int> { _movie.Id }).Should().ContainSingle().Subject;
            preview.NewPath.Should().Be("Money Shot (2011) [Remux-1080p].avi");
        }

        [Test]
        public void should_not_preserve_part_suffixes_when_multi_file_movies_are_disabled()
        {
            GivenStackedFilesWithPreviewNaming();

            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(false);

            var previews = Subject.GetRenamePreviews(new List<int> { _movie.Id });

            // Without the setting the suffix is not preserved, so both parts
            // map onto the same name (Rename Files would then skip the collision).
            previews.Should().HaveCount(2);
            previews.Should().OnlyContain(p => p.NewPath == "Money Shot (2011) [Remux-1080p].avi");
        }

        [Test]
        public void should_not_preserve_colliding_suffixes_when_renaming()
        {
            GivenStackedFilesWithPreviewNaming();

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile>
                  {
                      new MovieFile { Id = 1, MovieId = _movie.Id, RelativePath = "Movie.2011.CD1.DVD5.avi" },
                      new MovieFile { Id = 2, MovieId = _movie.Id, RelativePath = "Movie.2011.CD2.DVD5.avi" }
                  });

            var previews = Subject.GetRenamePreviews(new List<int> { _movie.Id });

            previews.Should().HaveCount(2);
            previews.Should().OnlyContain(p => !p.NewPath.Contains(" - cd") && !p.NewPath.Contains(" - dvd"));
        }
    }
}
