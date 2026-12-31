using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.OrganizerTests.FileNameBuilderTests
{
    [TestFixture]
    public class EncodedFileNameLengthFixture : CoreTest<FileNameBuilder>
    {
        private Movie _scene;
        private MovieFile _movieFile;
        private NamingConfig _namingConfig;

        [SetUp]
        public void Setup()
        {
            _scene = Builder<Movie>
                    .CreateNew()
                    .With(s => s.Title = new string('a', 400))
                    .With(s => s.MovieMetadata.Value.ItemType = ItemType.Scene)
                    .With(s => s.MovieMetadata.Value.StudioTitle = "Example Studio")
                    .With(s => s.MovieMetadata.Value.ReleaseDate = "2026-01-02")
                    .With(s => s.MovieMetadata.Value.ForeignId = "11111111-1111-4111-8111-111111111111")
                    .Build();

            _movieFile = new MovieFile { Quality = new QualityModel(Quality.WEBDL720p) };

            _namingConfig = NamingConfig.Default;
            _namingConfig.RenameScenes = true;
            _namingConfig.StandardSceneFormat = "{Studio CleanTitleSlug} - {Release-Date} - {Scene CleanTitle} {[Scene ForeignId]} {Quality Title}";

            Mocker.GetMock<INamingConfigService>()
                  .Setup(c => c.GetConfig()).Returns(_namingConfig);

            Mocker.GetMock<IQualityDefinitionService>()
                  .Setup(v => v.Get(Moq.It.IsAny<Quality>()))
                  .Returns<Quality>(v => Quality.DefaultQualityDefinitions.First(c => c.Quality == v));
        }

        [Test]
        public void should_include_extension_when_building_long_scene_file_path()
        {
            var fileName = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>());
            var path = Subject.BuildFilePath("/media", fileName, ".mp4");
            var result = Path.GetFileName(path);

            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
            result.Should().EndWith(".mp4");
        }

        [TestCase(".mp4")]
        [TestCase(".mkv")]
        [TestCase(".m2ts")]
        [TestCase(".mpeg")]
        public void should_trim_file_name_to_fit_extension_within_limit(string extension)
        {
            var path = Subject.BuildFilePath("/media", new string('x', 253), extension);
            var result = Path.GetFileName(path);

            result.Should().Be(new string('x', _namingConfig.MaxFilePathLength - GetEncodedLength(extension)) + extension);
            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
        }

        [TestCase(".mp4")]
        [TestCase(".m2ts")]
        public void should_trim_scene_title_to_fit_extension_without_losing_quality_token(string extension)
        {
            var fileName = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension);
            var result = Path.GetFileName(Subject.BuildFilePath("/media", fileName, extension));

            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
            result.Should().EndWith("WEBDL-720p" + extension);
        }

        [Test]
        public void should_preserve_trailing_part_suffix_when_trimming()
        {
            var path = Subject.BuildFilePath("/media", new string('x', 250) + " - part1", ".mp4");
            var result = Path.GetFileName(path);

            result.Should().EndWith(" - part1.mp4");
            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
        }

        [Test]
        public void should_limit_utf8_bytes_on_linux()
        {
            if (OsInfo.IsWindows)
            {
                Assert.Ignore("UTF-8 byte limit applies on Linux filesystems");
            }

            _scene.Title = new string('é', 200);
            var fileName = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>());

            Encoding.UTF8.GetByteCount(fileName).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);

            var path = Subject.BuildFilePath("/media", new string('é', 130), ".mp4");
            var result = Path.GetFileName(path);

            Encoding.UTF8.GetByteCount(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
            result.Should().EndWith(".mp4");
        }

        [Test]
        public void should_limit_utf8_folder_bytes_on_linux()
        {
            if (OsInfo.IsWindows)
            {
                Assert.Ignore("UTF-8 byte limit applies on Linux filesystems");
            }

            _namingConfig.SceneFolderFormat = "scenes/" + new string('é', 200);

            var folders = Subject.GetMovieFolder(_scene, _namingConfig)
                                 .Split(new[] { '/', '\\' }, System.StringSplitOptions.RemoveEmptyEntries);

            foreach (var folder in folders)
            {
                Encoding.UTF8.GetByteCount(folder).Should().BeLessThanOrEqualTo(_namingConfig.MaxFolderPathLength);
            }
        }

        private static int GetEncodedLength(string input)
        {
            return OsInfo.IsWindows ? input.Length : Encoding.UTF8.GetByteCount(input);
        }
    }
}
