using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport
{
    [TestFixture]

    // TODO: Update all of this for movies.
    public class ImportApprovedMoviesFixture : CoreTest<ImportApprovedMovie>
    {
        private List<ImportDecision> _rejectedDecisions;
        private List<ImportDecision> _approvedDecisions;

        private DownloadClientItem _downloadClientItem;

        [SetUp]
        public void Setup()
        {
            _rejectedDecisions = new List<ImportDecision>();
            _approvedDecisions = new List<ImportDecision>();

            var outputPath = @"C:\Test\Unsorted\TV\30.Rock.S01E01".AsOsAgnostic();

            var movie = Builder<Movie>.CreateNew()
                .With(e => e.QualityProfile = new QualityProfile { Items = Qualities.QualityFixture.GetDefaultQualities() })
                .With(s => s.Path = @"C:\Test\TV\30 Rock".AsOsAgnostic())
                .Build();

            _rejectedDecisions.Add(new ImportDecision(new LocalMovie(), new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")));
            _rejectedDecisions.Add(new ImportDecision(new LocalMovie(), new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")));
            _rejectedDecisions.Add(new ImportDecision(new LocalMovie(), new ImportRejection(ImportRejectionReason.Unknown, "Rejected!")));

            _approvedDecisions.Add(new ImportDecision(
                                       new LocalMovie
                                       {
                                           Movie = movie,
                                           Path = Path.Combine(movie.Path, "30 Rock - S01E01 - Pilot.avi"),
                                           Quality = new QualityModel(),
                                           ReleaseGroup = "DRONE"
                                       }));

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()))
                  .Returns(new MovieFileMoveResult());

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.ClearExistingMovieFiles(It.IsAny<Movie>()))
                  .Returns(new List<DeletedMovieFile>());

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.MoveNewMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()))
                  .Returns(new MovieFileMoveResult());

            Mocker.GetMock<IHistoryService>()
                .Setup(x => x.FindByDownloadId(It.IsAny<string>()))
                .Returns(new List<MovieHistory>());

            _downloadClientItem = Builder<DownloadClientItem>.CreateNew()
                .With(d => d.OutputPath = new OsPath(outputPath))
                .Build();
        }

        private void GivenNewDownload()
        {
            _approvedDecisions.ForEach(a => a.LocalMovie.Path = Path.Combine(_downloadClientItem.OutputPath.ToString(), Path.GetFileName(a.LocalMovie.Path)));
        }

        private void GivenExistingFileOnDisk()
        {
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesWithRelativePath(It.IsAny<int>(), It.IsAny<string>()))
                  .Returns(new List<MovieFile>());
        }

        [Test]
        public void should_not_import_any_if_there_are_no_approved_decisions()
        {
            Subject.Import(_rejectedDecisions, false).Where(i => i.Result == ImportResultType.Imported).Should().BeEmpty();

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.IsAny<MovieFile>()), Times.Never());
        }

        [Test]
        public void should_import_each_approved()
        {
            GivenExistingFileOnDisk();

            Subject.Import(_approvedDecisions, false).Should().HaveCount(1);
        }

        [Test]
        public void should_only_import_approved()
        {
            GivenExistingFileOnDisk();

            var all = new List<ImportDecision>();
            all.AddRange(_rejectedDecisions);
            all.AddRange(_approvedDecisions);

            var result = Subject.Import(all, false);

            result.Should().HaveCount(all.Count);
            result.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(_approvedDecisions.Count);
        }

        [Test]
        public void should_reject_approved_decision_when_file_contains_executable_content()
        {
            GivenExistingFileOnDisk();

            var contentPath = GetTempFilePath();
            File.WriteAllBytes(contentPath, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.OpenReadStream(It.IsAny<string>()))
                  .Returns(() => File.OpenRead(contentPath));

            var result = Subject.Import(_approvedDecisions, false);

            result.Should().ContainSingle();
            result[0].Result.Should().Be(ImportResultType.Rejected);
            result[0].ImportDecision.Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.DangerousFile);
            result[0].Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.DangerousFile);
            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_reject_approved_decision_when_extension_is_dangerous()
        {
            GivenExistingFileOnDisk();

            _approvedDecisions[0].LocalMovie.Path = Path.Combine(_approvedDecisions[0].LocalMovie.Movie.Path, "30 Rock - S01E01 - Pilot.mkv.exe");

            var result = Subject.Import(_approvedDecisions, false);

            result.Should().ContainSingle();
            result[0].Result.Should().Be(ImportResultType.Rejected);
            result[0].ImportDecision.Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.ExecutableFile);
            result[0].Rejections.Should().Contain(r => r.Reason == ImportRejectionReason.ExecutableFile);
            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_only_import_each_movie_once()
        {
            GivenExistingFileOnDisk();

            var all = new List<ImportDecision>();
            all.AddRange(_approvedDecisions);
            all.Add(new ImportDecision(_approvedDecisions[0].LocalMovie));

            var result = Subject.Import(all, false);

            result.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(_approvedDecisions.Count);
        }

        [Test]
        public void should_import_all_files_for_multi_file_movies_when_allowed()
        {
            GivenExistingFileOnDisk();
            GivenAllowMultiFileMovies(true);

            var movie = _approvedDecisions[0].LocalMovie.Movie;
            movie.MovieMetadata.Value.ItemType = ItemType.Movie;

            var second = new ImportDecision(
                new LocalMovie
                {
                    Movie = movie,
                    Path = Path.Combine(movie.Path, "30 Rock - S01E01 - Pilot-cd2.avi"),
                    Quality = new QualityModel(),
                    ReleaseGroup = "DRONE"
                });

            var results = Subject.Import(new List<ImportDecision> { _approvedDecisions[0], second }, true);

            results.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(2);
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.ClearExistingMovieFiles(movie), Times.Once());
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.MoveNewMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Exactly(2));
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_import_multi_file_movie_only_once_per_path_when_allowed()
        {
            GivenExistingFileOnDisk();
            GivenAllowMultiFileMovies(true);

            var movie = _approvedDecisions[0].LocalMovie.Movie;
            movie.MovieMetadata.Value.ItemType = ItemType.Movie;

            var all = new List<ImportDecision>();
            all.AddRange(_approvedDecisions);
            all.Add(new ImportDecision(_approvedDecisions[0].LocalMovie));

            var result = Subject.Import(all, true);

            result.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(1);
        }

        [Test]
        public void should_only_import_each_scene_once_even_when_multi_file_allowed()
        {
            GivenExistingFileOnDisk();
            GivenAllowMultiFileMovies(true);

            var movie = _approvedDecisions[0].LocalMovie.Movie;
            movie.MovieMetadata.Value.ItemType = ItemType.Scene;

            var second = new ImportDecision(
                new LocalMovie
                {
                    Movie = movie,
                    Path = Path.Combine(movie.Path, "30 Rock - S01E01 - Pilot-cd2.avi"),
                    Quality = new QualityModel(),
                    ReleaseGroup = "DRONE"
                });

            var result = Subject.Import(new List<ImportDecision> { _approvedDecisions[0], second }, true);

            result.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(1);
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.ClearExistingMovieFiles(It.IsAny<Movie>()), Times.Never());
        }

        [Test]
        public void should_import_only_first_of_two_encodes_for_same_movie_even_when_allowed()
        {
            GivenExistingFileOnDisk();
            GivenAllowMultiFileMovies(true);

            var movie = _approvedDecisions[0].LocalMovie.Movie;
            movie.MovieMetadata.Value.ItemType = ItemType.Movie;

            var second = new ImportDecision(
                new LocalMovie
                {
                    Movie = movie,
                    Path = Path.Combine(movie.Path, "30 Rock - S01E01 - Pilot.Directors.Cut.avi"),
                    Quality = new QualityModel(),
                    ReleaseGroup = "DRONE"
                });

            var result = Subject.Import(new List<ImportDecision> { _approvedDecisions[0], second }, true);

            result.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(1);
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.ClearExistingMovieFiles(It.IsAny<Movie>()), Times.Never());
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Once());
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.MoveNewMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Never());
        }

        [Test]
        public void should_not_clear_for_a_stack_whose_suffixes_collide()
        {
            GivenExistingFileOnDisk();
            GivenAllowMultiFileMovies(true);

            var movie = _approvedDecisions[0].LocalMovie.Movie;
            movie.MovieMetadata.Value.ItemType = ItemType.Movie;

            var first = new ImportDecision(
                new LocalMovie
                {
                    Movie = movie,
                    Path = Path.Combine(movie.Path, "Movie.2011.CD1.DVD5.avi"),
                    Quality = new QualityModel(),
                    ReleaseGroup = "DRONE"
                });
            var second = new ImportDecision(
                new LocalMovie
                {
                    Movie = movie,
                    Path = Path.Combine(movie.Path, "Movie.2011.CD2.DVD5.avi"),
                    Quality = new QualityModel(),
                    ReleaseGroup = "DRONE"
                });

            var result = Subject.Import(new List<ImportDecision> { first, second }, true);

            result.Where(i => i.Result == ImportResultType.Imported).Should().HaveCount(1);
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.ClearExistingMovieFiles(It.IsAny<Movie>()), Times.Never());
            Mocker.GetMock<IUpgradeMediaFiles>().Verify(v => v.MoveNewMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()), Times.Never());
        }

        private void GivenAllowMultiFileMovies(bool allowed)
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(allowed);
        }

        [Test]
        public void should_move_new_downloads()
        {
            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), _approvedDecisions[0].LocalMovie, false),
                          Times.Once());
        }

        [Test]
        public void import_collision_is_rejected_not_overwritten()
        {
            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()))
                  .Throws(new DestinationAlreadyExistsException("exists"));

            var results = Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            results.Should().ContainSingle();
            results[0].Result.Should().Be(ImportResultType.Skipped);
            results[0].Errors.Should().ContainSingle().Which.Should().Contain("Destination already exists");

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.IsAny<MovieFile>()), Times.Never());
            Mocker.GetMock<IDiskTransferService>()
                  .Verify(v => v.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), true), Times.Never());

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void permission_failure_is_reported_with_its_message_and_published()
        {
            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()))
                  .Throws(new UnauthorizedAccessException("Access to the path is denied."));

            var results = Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            results.Should().ContainSingle();
            results[0].Errors.Should().Equal("Failed to import movie due to permission issues.", "Access to the path is denied.");

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.IsAny<MovieImportFailedEvent>()), Times.Once());

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void unexpected_failure_includes_the_exception_message()
        {
            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()))
                  .Throws(new IOException("Disk full"));

            var results = Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            results.Should().ContainSingle();
            results[0].Errors.Should().Equal("Failed to import movie", "Disk full");

            ExceptionVerification.ExpectedWarns(1);
        }

        // ownerMovieId: 0 is an untracked file, 1 the scene being imported, 99 another scene, 98 a scene since deleted
        [TestCase("/library/Studio/Studio - 2026-08-13 - Title.mp4", 0, true)]
        [TestCase("/library/Studio/Studio - 2026-08-13 - Title.mp4", 99, false)]
        [TestCase("/library/Studio/Studio - 2026-08-13 - Title.mp4", 98, false)]
        [TestCase("/library/Studio/Studio - 2026-08-13 - Title.mp4", 1, false)]
        [TestCase(null, 99, true)]
        public void import_collision_rescans_only_when_destination_is_untracked(string target, int ownerMovieId, bool expectRescan)
        {
            _approvedDecisions[0].LocalMovie.Movie.Id.Should().Be(1);

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Setup(s => s.UpgradeMovieFile(It.IsAny<MovieFile>(), It.IsAny<LocalMovie>(), It.IsAny<bool>()))
                  .Throws(new DestinationAlreadyExistsException("exists") { TargetPath = target });

            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.FindByFullPath(It.IsAny<string>()))
                  .Returns(ownerMovieId == 0 ? null : new MovieFile { Id = 7, MovieId = ownerMovieId });

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(99))
                  .Returns(new Movie { Id = 99 });

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(98))
                  .Throws(new ModelNotFoundException(typeof(Movie), 98));

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            // A rescan can't link a file another scene already tracks, and the download is retried on every check.
            Mocker.GetMock<IManageCommandQueue>()
                  .Verify(v => v.Push(It.IsAny<RescanMovieCommand>(), It.IsAny<CommandPriority>(), It.IsAny<CommandTrigger>()),
                          expectRescan ? Times.Once() : Times.Never());

            if (target == null)
            {
                Mocker.GetMock<IMediaFileService>().Verify(v => v.FindByFullPath(It.IsAny<string>()), Times.Never());
            }

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void should_publish_MovieImportedEvent_for_new_downloads()
        {
            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            Mocker.GetMock<IEventAggregator>()
                .Verify(v => v.PublishEvent(It.IsAny<MovieFileImportedEvent>()), Times.Once());
        }

        [Test]
        public void should_not_move_existing_files()
        {
            GivenExistingFileOnDisk();

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, false);

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), _approvedDecisions[0].LocalMovie, false),
                          Times.Never());
        }

        [Test]
        public void should_import_larger_files_first()
        {
            GivenExistingFileOnDisk();

            var fileDecision = _approvedDecisions[0];
            fileDecision.LocalMovie.Size = 1.Gigabytes();

            var sampleDecision = new ImportDecision(
                new LocalMovie
                {
                    Movie = fileDecision.LocalMovie.Movie,
                    Path = @"C:\Test\TV\30 Rock\30 Rock - 2017 - Pilot.avi".AsOsAgnostic(),
                    Quality = new QualityModel(),
                    Size = 80.Megabytes()
                });

            var all = new List<ImportDecision>();
            all.Add(fileDecision);
            all.Add(sampleDecision);

            var results = Subject.Import(all, false);

            results.Should().HaveCount(all.Count);
            results.Should().ContainSingle(d => d.Result == ImportResultType.Imported);
            results.Should().ContainSingle(d => d.Result == ImportResultType.Imported && d.ImportDecision.LocalMovie.Size == fileDecision.LocalMovie.Size);
        }

        [Test]
        public void should_copy_when_cannot_move_files_downloads()
        {
            GivenNewDownload();
            _downloadClientItem.Title = "30.Rock.S01E01";
            _downloadClientItem.CanMoveFiles = false;

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), _approvedDecisions[0].LocalMovie, true), Times.Once());
        }

        [Test]
        public void should_use_override_importmode()
        {
            GivenNewDownload();
            _downloadClientItem.Title = "30.Rock.S01E01";
            _downloadClientItem.CanMoveFiles = false;

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem, ImportMode.Move);

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.IsAny<MovieFile>(), _approvedDecisions[0].LocalMovie, false), Times.Once());
        }

        [Test]
        public void should_use_file_name_only_for_download_client_item_without_a_job_folder()
        {
            var fileName = "Series.Title.S01E01.720p.HDTV.x264-Sonarr.mkv";
            var path = Path.Combine(@"C:\Test\Unsorted\TV\".AsOsAgnostic(), fileName);

            _downloadClientItem.OutputPath = new OsPath(path);
            _approvedDecisions[0].LocalMovie.Path = path;

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == fileName)));
        }

        [Test]
        public void should_use_folder_and_file_name_only_for_download_client_item_with_a_job_folder()
        {
            var name = "Series.Title.S01E01.720p.HDTV.x264-Sonarr";
            var outputPath = Path.Combine(@"C:\Test\Unsorted\TV\".AsOsAgnostic(), name);

            _downloadClientItem.OutputPath = new OsPath(outputPath);
            _approvedDecisions[0].LocalMovie.Path = Path.Combine(outputPath, name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"{name}\\{name}.mkv".AsOsAgnostic())));
        }

        [Test]
        public void should_include_intermediate_folders_for_download_client_item_with_a_job_folder()
        {
            var name = "Series.Title.S01E01.720p.HDTV.x264-Sonarr";
            var outputPath = Path.Combine(@"C:\Test\Unsorted\TV\".AsOsAgnostic(), name);

            _downloadClientItem.OutputPath = new OsPath(outputPath);
            _approvedDecisions[0].LocalMovie.Path = Path.Combine(outputPath, "subfolder", name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"{name}\\subfolder\\{name}.mkv".AsOsAgnostic())));
        }

        [Test]
        public void should_use_folder_info_original_title_to_find_relative_path()
        {
            var name = "Transformers.2007.720p.BluRay.x264-Whisparr";
            var outputPath = Path.Combine(@"C:\Test\Unsorted\movies\".AsOsAgnostic(), name);
            var localMovie = _approvedDecisions[0].LocalMovie;

            localMovie.FolderMovieInfo = new ParsedMovieInfo { OriginalTitle = name };
            localMovie.Path = Path.Combine(outputPath, "subfolder", name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, null);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"{name}\\subfolder\\{name}.mkv".AsOsAgnostic())));
        }

        [Test]
        public void should_get_relative_path_when_there_is_no_grandparent_windows()
        {
            WindowsOnly();

            var name = "Transformers.2007.720p.BluRay.x264-Whisparr";
            var outputPath = @"C:\".AsOsAgnostic();
            var localMovie = _approvedDecisions[0].LocalMovie;
            localMovie.FolderMovieInfo = new ParsedMovieInfo { ReleaseTitle = name };
            localMovie.Path = Path.Combine(outputPath, name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, null);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"{name}.mkv".AsOsAgnostic())));
        }

        [Test]
        public void should_get_relative_path_when_there_is_no_grandparent_for_UNC_path()
        {
            WindowsOnly();

            var name = "Transformers.2007.720p.BluRay.x264-Whisparr";
            var outputPath = @"\\server\share";
            var localMovie = _approvedDecisions[0].LocalMovie;

            localMovie.FolderMovieInfo = new ParsedMovieInfo { ReleaseTitle = name };
            localMovie.Path = Path.Combine(outputPath, name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, null);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"{name}.mkv")));
        }

        [Test]
        public void should_use_folder_info_original_title_to_find_relative_path_when_file_is_not_in_download_client_item_output_directory()
        {
            var name = "Transformers.2007.720p.BluRay.x264-Whisparr";
            var outputPath = Path.Combine(@"C:\Test\Unsorted\movie\".AsOsAgnostic(), name);
            var localMovie = _approvedDecisions[0].LocalMovie;

            _downloadClientItem.OutputPath = new OsPath(Path.Combine(@"C:\Test\Unsorted\movie-Other\".AsOsAgnostic(), name));
            localMovie.FolderMovieInfo = new ParsedMovieInfo { ReleaseTitle = name };
            localMovie.Path = Path.Combine(outputPath, "subfolder", name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"subfolder\\{name}.mkv".AsOsAgnostic())));
        }

        [Test]
        public void should_use_folder_info_original_title_to_find_relative_path_when_download_client_item_has_an_empty_output_path()
        {
            var name = "Transformers.2007.720p.BluRay.x264-Whisparr";
            var outputPath = Path.Combine(@"C:\Test\Unsorted\movies\".AsOsAgnostic(), name);
            var localMovie = _approvedDecisions[0].LocalMovie;

            localMovie.FolderMovieInfo = new ParsedMovieInfo { ReleaseTitle = name };
            localMovie.Path = Path.Combine(outputPath, "subfolder", name + ".mkv");

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.OriginalFilePath == $"subfolder\\{name}.mkv".AsOsAgnostic())));
        }

        [Test]
        public void should_include_scene_name_with_new_downloads()
        {
            var firstDecision = _approvedDecisions[0];
            firstDecision.LocalMovie.SceneName = "Movie.Title.2022.dvdrip-DRONE";

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true);

            Mocker.GetMock<IUpgradeMediaFiles>()
                  .Verify(v => v.UpgradeMovieFile(It.Is<MovieFile>(e => e.SceneName == firstDecision.LocalMovie.SceneName), _approvedDecisions[0].LocalMovie, false),
                      Times.Once());
        }

        [Test]
        public void should_set_relative_path_for_existing_files()
        {
            GivenExistingFileOnDisk();

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, false);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.RelativePath == "30 Rock - S01E01 - Pilot.avi")));
        }

        [Test]
        public void should_use_indexer_flags_from_grab_history()
        {
            GivenNewDownload();
            GivenGrabHistory(new Dictionary<string, string> { { "indexerFlags", "G_Halfleech" } });
            _approvedDecisions[0].LocalMovie.IndexerFlags = IndexerFlags.G_Freeleech;

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.IndexerFlags == IndexerFlags.G_Halfleech)));
        }

        [Test]
        public void should_keep_indexer_flags_of_the_file_when_grab_history_has_none()
        {
            GivenNewDownload();
            GivenGrabHistory(new Dictionary<string, string>());
            _approvedDecisions[0].LocalMovie.IndexerFlags = IndexerFlags.G_Freeleech;

            Subject.Import(new List<ImportDecision> { _approvedDecisions[0] }, true, _downloadClientItem);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(c => c.IndexerFlags == IndexerFlags.G_Freeleech)));
        }

        [Test]
        public void should_hash_the_source_file_and_record_its_last_write()
        {
            GivenExistingFileOnDisk();

            var sourcePath = _approvedDecisions[0].LocalMovie.Path;
            var lastWrite = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);

            Mocker.GetMock<IVideoHashService>().Setup(s => s.ComputeOsHash(sourcePath)).Returns("0123456789abcdef");
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileGetLastWrite(sourcePath)).Returns(lastWrite);

            Subject.Import(_approvedDecisions, false);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(f => f.OsHash == "0123456789abcdef" && f.HashedFileModifiedAt == lastWrite)), Times.Once());
        }

        [Test]
        public void should_reuse_the_hash_the_decision_maker_computed()
        {
            GivenExistingFileOnDisk();

            var lastWrite = new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);
            _approvedDecisions[0].LocalMovie.OsHash = "fedcba9876543210";
            _approvedDecisions[0].LocalMovie.HashedFileModifiedAt = lastWrite;

            Subject.Import(_approvedDecisions, false);

            Mocker.GetMock<IVideoHashService>().Verify(s => s.ComputeOsHash(It.IsAny<string>()), Times.Never());
            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(f => f.OsHash == "fedcba9876543210" && f.HashedFileModifiedAt == lastWrite)), Times.Once());
        }

        [Test]
        public void should_persist_the_match_tier()
        {
            GivenExistingFileOnDisk();

            _approvedDecisions[0].LocalMovie.MatchTier = MatchTier.Confirmed;

            Subject.Import(_approvedDecisions, false);

            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(f => f.MatchTier == MatchTier.Confirmed)), Times.Once());
        }

        [Test]
        public void should_still_import_when_hashing_returns_null()
        {
            GivenExistingFileOnDisk();

            Mocker.GetMock<IVideoHashService>().Setup(s => s.ComputeOsHash(It.IsAny<string>())).Returns((string)null);

            var results = Subject.Import(_approvedDecisions, false);

            results.Should().ContainSingle(r => r.Result == ImportResultType.Imported);
            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(f => f.OsHash == null)), Times.Once());
        }

        [Test]
        public void should_still_import_when_hash_service_throws()
        {
            GivenExistingFileOnDisk();

            Mocker.GetMock<IVideoHashService>().Setup(s => s.ComputeOsHash(It.IsAny<string>())).Throws(new IOException("boom"));

            var results = Subject.Import(_approvedDecisions, false);

            results.Should().ContainSingle(r => r.Result == ImportResultType.Imported);
            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(f => f.OsHash == null)), Times.Once());
        }

        [Test]
        public void should_still_import_when_last_write_cannot_be_read()
        {
            GivenExistingFileOnDisk();

            Mocker.GetMock<IVideoHashService>().Setup(s => s.ComputeOsHash(It.IsAny<string>())).Returns("0123456789abcdef");
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileGetLastWrite(It.IsAny<string>())).Throws(new FileNotFoundException());

            var results = Subject.Import(_approvedDecisions, false);

            results.Should().ContainSingle(r => r.Result == ImportResultType.Imported);
            Mocker.GetMock<IMediaFileService>().Verify(v => v.Add(It.Is<MovieFile>(f => f.OsHash == "0123456789abcdef" && f.HashedFileModifiedAt == null)), Times.Once());
        }

        private void GivenGrabHistory(Dictionary<string, string> data)
        {
            Mocker.GetMock<IHistoryService>()
                .Setup(x => x.FindByDownloadId(_downloadClientItem.DownloadId))
                .Returns(new List<MovieHistory>
                {
                    new() { EventType = MovieHistoryEventType.Grabbed, DownloadId = _downloadClientItem.DownloadId, Data = data }
                });
        }
    }
}
