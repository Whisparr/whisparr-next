using System;
using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class MovieFileMovingServiceFixture : CoreTest<MovieFileMovingService>
    {
        private Movie _movie;
        private string _folder;

        [SetUp]
        public void Setup()
        {
            _folder = @"C:\Test\Downloaded".AsOsAgnostic();

            _movie = new Movie
            {
                Id = 1,
                Path = @"C:\Test\Movies\Money Shot (2011)".AsOsAgnostic(),
                MovieMetadata = new MovieMetadata { ItemType = ItemType.Movie }
            };

            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFileName(It.IsAny<Movie>(), It.IsAny<MovieFile>(), It.IsAny<NamingConfig>(), It.IsAny<List<CustomFormat>>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns("Money Shot (2011) [Unknown]");
            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<Movie>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<Movie, string, string>((m, name, ext) => Path.Combine(m.Path, name + ext));
            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<string, string, string>((path, name, ext) => Path.Combine(path, name + ext));
            Mocker.GetMock<IBuildMoviePaths>()
                  .Setup(s => s.BuildPath(It.IsAny<Movie>(), It.IsAny<bool>()))
                  .Returns<Movie, bool>((m, _) => m.Path);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetParentFolder(It.IsAny<string>()))
                  .Returns<string>(Path.GetDirectoryName);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(It.IsAny<string>()))
                  .Returns(true);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FileExists(It.IsAny<string>()))
                  .Returns(true);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(Array.Empty<string>());
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.GetBestRootFolderPath(It.IsAny<string>()))
                  .Returns(@"C:\Test".AsOsAgnostic());
            Mocker.GetMock<IImportScript>()
                  .Setup(s => s.TryImport(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<LocalMovie>(), It.IsAny<MovieFile>(), It.IsAny<TransferMode>()))
                  .Returns(ScriptImportDecision.DeferMove);
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(true);
        }

        private LocalMovie GivenPart(string fileName)
        {
            var path = Path.Combine(_folder, fileName);

            return new LocalMovie
            {
                Movie = _movie,
                Path = path.AsOsAgnostic(),
                Quality = new QualityModel(Quality.Unknown)
            };
        }

        private MovieFile GivenMovieFile(string sourceFileName)
        {
            return new MovieFile
            {
                MovieId = _movie.Id,
                Movie = _movie,
                Path = Path.Combine(_folder, sourceFileName).AsOsAgnostic()
            };
        }

        [Test]
        public void should_append_part_suffix_when_importing_a_stack_member()
        {
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[]
                  {
                      Path.Combine(_folder, "jiggly-mshot-cd1.avi").AsOsAgnostic(),
                      Path.Combine(_folder, "jiggly-mshot-cd2.avi").AsOsAgnostic()
                  });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile("jiggly-mshot-cd1.avi"), GivenPart("jiggly-mshot-cd1.avi"));

            destination.Should().EndWith("Money Shot (2011) [Unknown] - cd1.avi");
        }

        [Test]
        public void should_append_pt_suffix_when_importing_a_bare_p_stack_member()
        {
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[]
                  {
                      Path.Combine(_folder, "Stacked.Movie.P1.mkv").AsOsAgnostic(),
                      Path.Combine(_folder, "Stacked.Movie.P2.mkv").AsOsAgnostic()
                  });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile("Stacked.Movie.P1.mkv"), GivenPart("Stacked.Movie.P1.mkv"));

            destination.Should().EndWith("Money Shot (2011) [Unknown] - pt1.mkv");
        }

        [TestCase("Stacked.Movie.P1.mkv", "Stacked.Movie.P2.mkv")]
        [TestCase("Clip1.mkv", "Clip2.mkv")]
        [TestCase("MovieP1.mkv", "MovieP2.mkv")]
        public void should_not_append_second_suffix_when_rename_movies_is_off(string first, string second)
        {
            GivenRenameMoviesDisabled();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[]
                  {
                      Path.Combine(_folder, first).AsOsAgnostic(),
                      Path.Combine(_folder, second).AsOsAgnostic()
                  });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile(first), GivenPart(first));

            destination.Should().EndWith(first);
        }

        [Test]
        public void should_not_append_suffix_when_setting_is_off()
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(false);
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[]
                  {
                      Path.Combine(_folder, "jiggly-mshot-cd1.avi").AsOsAgnostic(),
                      Path.Combine(_folder, "jiggly-mshot-cd2.avi").AsOsAgnostic()
                  });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile("jiggly-mshot-cd1.avi"), GivenPart("jiggly-mshot-cd1.avi"));

            destination.Should().EndWith(@"Money Shot (2011) [Unknown].avi");
        }

        [Test]
        public void should_not_append_suffix_for_a_lone_part_like_name()
        {
            var file = Path.Combine(_folder, "Top.10.Babes.mkv").AsOsAgnostic();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[] { file });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile("Top.10.Babes.mkv"), GivenPart("Top.10.Babes.mkv"));

            destination.Should().EndWith("Money Shot (2011) [Unknown].mkv");
        }

        [Test]
        public void should_not_append_suffix_when_siblings_share_a_colliding_suffix()
        {
            var folder = _folder.AsOsAgnostic();
            var first = Path.Combine(folder, "Movie.2011.CD1.DVD5.avi");
            var second = Path.Combine(folder, "Movie.2011.CD2.DVD5.avi");

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[] { first, second });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile("Movie.2011.CD1.DVD5.avi"), GivenPart("Movie.2011.CD1.DVD5.avi"));

            destination.Should().EndWith("Money Shot (2011) [Unknown].avi");
        }

        [Test]
        public void should_preserve_part_suffix_from_the_given_stack_keys_without_reading_the_database()
        {
            var movieFile = GivenMovieFile("Money Shot (2011) - cd2.avi");
            movieFile.RelativePath = "Money Shot (2011) - cd2.avi";

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            var stackedKeys = new[] { MovieMultiPartHelper.GetStackKey(movieFile.RelativePath) };

            Subject.MoveMovieFile(movieFile, _movie, false, stackedKeys);

            destination.Should().EndWith("Money Shot (2011) [Unknown] - cd2.avi");

            Mocker.GetMock<IMediaFileService>()
                  .Verify(v => v.GetFilesByMovie(It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void should_normalize_bare_p_suffix_when_renaming_a_stack()
        {
            var movieFile = GivenMovieFile("Stacked.Movie.P1.mkv");
            movieFile.RelativePath = "Stacked.Movie.P1.mkv";

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            var stackedKeys = new[] { MovieMultiPartHelper.GetStackKey(movieFile.RelativePath) };

            Subject.MoveMovieFile(movieFile, _movie, false, stackedKeys);

            destination.Should().EndWith("Money Shot (2011) [Unknown] - pt1.mkv");
        }

        [Test]
        public void should_not_append_suffix_for_an_ordinary_movie_file_when_allowed()
        {
            var file = Path.Combine(_folder, "Some.Movie.2011.1080p.mkv").AsOsAgnostic();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(It.IsAny<string>(), It.IsAny<bool>()))
                  .Returns(new[] { file });

            string destination = null;
            Mocker.GetMock<IDiskTransferService>()
                  .Setup(s => s.TransferFile(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TransferMode>(), It.IsAny<bool>()))
                  .Callback<string, string, TransferMode, bool>((_, dest, _, _) => destination = dest);

            Subject.MoveMovieFile(GivenMovieFile("Some.Movie.2011.1080p.mkv"), GivenPart("Some.Movie.2011.1080p.mkv"));

            destination.Should().EndWith("Money Shot (2011) [Unknown].mkv");
        }

        private void GivenRenameMoviesDisabled()
        {
            Mocker.SetConstant<IBuildFileNames>(Mocker.Resolve<FileNameBuilder>());
            Mocker.GetMock<INamingConfigService>()
                  .Setup(s => s.GetConfig())
                  .Returns(new NamingConfig { RenameMovies = false });
        }
    }
}
