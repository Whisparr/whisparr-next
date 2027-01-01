using System;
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
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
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
            _namingConfig.RenameMovies = true;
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

        [TestCase(".mp4")]
        [TestCase(".m2ts")]
        public void should_reserve_part_suffix_before_trimming_title(string extension)
        {
            const string suffix = " - part1";
            var fileName = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension, suffix: suffix);
            fileName = MovieMultiPartHelper.WithPartSuffixToken(fileName, suffix);
            var result = Path.GetFileName(Subject.BuildFilePath("/media", fileName, extension));

            result.Should().EndWith("WEBDL-720p - part1" + extension);
            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
        }

        [Test]
        public void should_only_limit_last_component_when_file_name_contains_subfolders()
        {
            _scene.Title = new string('a', 150);
            _namingConfig.StandardSceneFormat = "{Scene Title}/{Studio CleanTitleSlug} - {Scene CleanTitle} {[Scene ForeignId]} {Quality Title}";

            const string extension = ".mp4";
            var fileName = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension);
            var path = Subject.BuildFilePath("/media", fileName, extension);

            var components = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            components.Skip(1).Should().OnlyContain(c => GetEncodedLength(c) <= _namingConfig.MaxFilePathLength);
            components.Last().Should().Contain("11111111-1111-4111-8111-111111111111");
            components.Last().Should().EndWith("WEBDL-720p.mp4");
        }

        [Test]
        public void should_not_shorten_valid_folder_components_in_build_file_path()
        {
            var folder = new string('x', 253);
            var path = Subject.BuildFilePath("/media", folder + "/" + new string('y', 253), ".mp4");
            var components = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);

            components[1].Should().Be(folder);
            GetEncodedLength(components[2]).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
        }

        [Test]
        public void should_not_split_emoji_when_trimming()
        {
            _scene.Title = string.Concat(Enumerable.Repeat("\U0001F600", 80));
            _namingConfig.StandardSceneFormat = "{Scene Title}{[Quality Title]}";

            const string extension = ".mp4";
            var fileName = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension);
            var result = Path.GetFileName(Subject.BuildFilePath("/media", fileName, extension));

            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
            HasUnpairedSurrogate(result).Should().BeFalse();
        }

        [Test]
        public void should_not_split_emoji_when_custom_formatter_truncates()
        {
            _scene.Title = string.Concat(Enumerable.Repeat("\U0001F600", 20));
            _namingConfig.StandardSceneFormat = "{Scene Title:20}";

            var result = Subject.BuildFileName(_scene, _movieFile, _namingConfig, new List<CustomFormat>());

            HasUnpairedSurrogate(result).Should().BeFalse();
        }

        [TestCase(240, null, ".mp4")]
        [TestCase(240, " - part1", ".mp4")]
        [TestCase(240, " - part1", ".m2ts")]
        public void should_preserve_year_and_quality_for_long_movie_titles(int titleLength, string suffix, string extension)
        {
            var movie = CreateMovie(new string('a', titleLength));
            _namingConfig.StandardMovieFormat = "{Movie Title} {(Release Year)} {[Quality Title]}";

            var fileName = Subject.BuildFileName(movie, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension, suffix: suffix);
            fileName = MovieMultiPartHelper.WithPartSuffixToken(fileName, suffix);
            var result = Path.GetFileName(Subject.BuildFilePath("/media", fileName, extension));

            result.Should().EndWith("(2020) [WEBDL-720p]" + (suffix ?? string.Empty) + extension);
            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
        }

        [Test]
        public void should_preserve_year_and_quality_for_long_multibyte_movie_titles()
        {
            var movie = CreateMovie(string.Concat(Enumerable.Repeat("漢", 82)));
            _namingConfig.StandardMovieFormat = "{Movie Title} {(Release Year)} {[Quality Title]}";

            const string extension = ".mp4";
            var fileName = Subject.BuildFileName(movie, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension);
            var result = Path.GetFileName(Subject.BuildFilePath("/media", fileName, extension));

            result.Should().EndWith("(2020) [WEBDL-720p].mp4");
            GetEncodedLength(result).Should().BeLessThanOrEqualTo(_namingConfig.MaxFilePathLength);
        }

        [Test]
        public void should_preserve_year_and_quality_with_smaller_file_length_limit()
        {
            _namingConfig.MaxFilePathLength = 200;
            var movie = CreateMovie(new string('a', 240));
            _namingConfig.StandardMovieFormat = "{Movie Title} {(Release Year)} {[Quality Title]}";

            const string extension = ".mp4";
            var fileName = Subject.BuildFileName(movie, _movieFile, _namingConfig, new List<CustomFormat>(), extension: extension);
            var result = Path.GetFileName(Subject.BuildFilePath("/media", fileName, extension));

            result.Should().EndWith("(2020) [WEBDL-720p].mp4");
            GetEncodedLength(result).Should().BeLessThanOrEqualTo(200);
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

        private static Movie CreateMovie(string title)
        {
            return Builder<Movie>
                   .CreateNew()
                   .With(m => m.Title = title)
                   .With(m => m.Year = 2020)
                   .With(m => m.MovieMetadata.Value.ItemType = ItemType.Movie)
                   .Build();
        }

        private static int GetEncodedLength(string input)
        {
            return OsInfo.IsWindows ? input.Length : Encoding.UTF8.GetByteCount(input);
        }

        private static bool HasUnpairedSurrogate(string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsHighSurrogate(value[i]))
                {
                    if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                    {
                        return true;
                    }

                    i++;
                }
                else if (char.IsLowSurrogate(value[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
