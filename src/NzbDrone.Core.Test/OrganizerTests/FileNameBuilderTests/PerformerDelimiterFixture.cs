using System.Collections.Generic;
using System.IO;
using System.Linq;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Movies.Performers;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.OrganizerTests.FileNameBuilderTests
{
    [TestFixture]
    public class PerformerDelimiterFixture : CoreTest<FileNameBuilder>
    {
        private Movie _scene;
        private Movie _jav;
        private MovieFile _movieFile;
        private NamingConfig _namingConfig;

        [SetUp]
        public void Setup()
        {
            var credits = new List<Credit>
            {
                new Credit { Character = "Abby O'Mac", PersonName = "Abigail Mac", Performer = new CreditPerformer { Name = "Abigail Mac", Gender = Gender.Female } },
                new Credit { Character = null, PersonName = "Tera Patrick", Performer = new CreditPerformer { Name = "Tera Patrick", Gender = Gender.Female } },
                new Credit { Character = "Johnny Sins", PersonName = "John Holmes", Performer = new CreditPerformer { Name = "John Holmes", Gender = Gender.Male } },
                new Credit { Character = "Izzy Wilde", PersonName = "Zoe O'Wilde", Performer = new CreditPerformer { Name = "Zoe O'Wilde", Gender = Gender.NonBinary } }
            };

            _scene = Builder<Movie>
                .CreateNew()
                .With(m => m.Title = "The Last Train Home")
                .With(m => m.MovieMetadata.Value.ItemType = ItemType.Scene)
                .With(m => m.MovieMetadata.Value.StudioTitle = "Pure Taboo")
                .With(m => m.MovieMetadata.Value.ReleaseDate = "2025-11-25")
                .With(m => m.MovieMetadata.Value.Credits = credits)
                .Build();

            _jav = Builder<Movie>
                .CreateNew()
                .With(m => m.Title = "Perfect Satisfaction")
                .With(m => m.MovieMetadata.Value.ItemType = ItemType.Jav)
                .With(m => m.MovieMetadata.Value.Code = "ABP-123")
                .With(m => m.MovieMetadata.Value.Credits = credits)
                .Build();

            _movieFile = new MovieFile { Quality = new QualityModel(Quality.Bluray1080p), ReleaseGroup = "WhisparrTest" };

            _namingConfig = NamingConfig.Default;
            _namingConfig.RenameScenes = true;
            _namingConfig.RenameJav = true;

            Mocker.GetMock<INamingConfigService>()
                .Setup(c => c.GetConfig())
                .Returns(_namingConfig);

            Mocker.GetMock<IQualityDefinitionService>()
                .Setup(v => v.Get(Moq.It.IsAny<Quality>()))
                .Returns<Quality>(v => Quality.DefaultQualityDefinitions.First(c => c.Quality == v));

            Mocker.GetMock<ICustomFormatService>()
                .Setup(v => v.All())
                .Returns(new List<CustomFormat>());
        }

        [TestCase("{Scene Performers}", "Abigail Mac John Holmes Tera Patrick Zoe O'Wilde")]
        [TestCase("{Scene Performers:,}", "Abigail Mac,John Holmes,Tera Patrick,Zoe O'Wilde")]
        [TestCase("{Scene Performers:, }", "Abigail Mac, John Holmes, Tera Patrick, Zoe O'Wilde")]
        [TestCase("{Scene.Performers:,}", "Abigail.Mac,John.Holmes,Tera.Patrick,Zoe.O'Wilde")]
        [TestCase("{Scene.Performers:, }", "Abigail.Mac,.John.Holmes,.Tera.Patrick,.Zoe.O'Wilde")]
        public void should_apply_delimiter_to_performer_token(string format, string expected)
        {
            _namingConfig.StandardSceneFormat = format;

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be(expected);
        }

        [TestCase("{Scene Performers:,}", "Abigail Mac,John Holmes,Tera Patrick,Zoe O'Wilde")]
        [TestCase("{Scene PerformersFemale:,}", "Abigail Mac,Tera Patrick")]
        [TestCase("{Scene PerformersMale:,}", "John Holmes")]
        [TestCase("{Scene PerformersOther:,}", "Zoe O'Wilde")]
        [TestCase("{Scene PerformersAlias:,}", "Abby O'Mac,Johnny Sins,Tera Patrick,Izzy Wilde")]
        [TestCase("{Scene PerformersFemaleAlias:,}", "Abby O'Mac,Tera Patrick")]
        [TestCase("{Scene PerformersMaleAlias:,}", "Johnny Sins")]
        [TestCase("{Scene PerformersOtherAlias:,}", "Izzy Wilde")]
        [TestCase("{Scene CleanPerformers:,}", "Abigail Mac,John Holmes,Tera Patrick,Zoe OWilde")]
        [TestCase("{Scene CleanPerformersFemale:,}", "Abigail Mac,Tera Patrick")]
        [TestCase("{Scene CleanPerformersMale:,}", "John Holmes")]
        [TestCase("{Scene CleanPerformersOther:,}", "Zoe OWilde")]
        [TestCase("{Scene CleanPerformersAlias:,}", "Abby OMac,Johnny Sins,Tera Patrick,Izzy Wilde")]
        [TestCase("{Scene CleanPerformersFemaleAlias:,}", "Abby OMac,Tera Patrick")]
        [TestCase("{Scene CleanPerformersMaleAlias:,}", "Johnny Sins")]
        [TestCase("{Scene CleanPerformersOtherAlias:,}", "Izzy Wilde")]
        public void should_apply_delimiter_to_every_performer_variant(string format, string expected)
        {
            _namingConfig.StandardSceneFormat = format;

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be(expected);
        }

        [TestCase("{Scene PerformersFemale:, }", "Abigail Mac, Tera Patrick")]
        [TestCase("{Scene CleanPerformersFemaleAlias:, }", "Abby OMac, Tera Patrick")]
        public void should_apply_space_comma_delimiter_to_variants(string format, string expected)
        {
            _namingConfig.StandardSceneFormat = format;

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be(expected);
        }

        [Test]
        public void should_not_leave_trailing_space_when_suffix_follows_delimiter()
        {
            _scene.MovieMetadata.Value.Credits = _scene.MovieMetadata.Value.Credits
                .Where(c => c.Performer.Gender == Gender.Female)
                .ToList();

            _namingConfig.StandardSceneFormat = "{[Scene Performers:, ]}";

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be("[Abigail Mac, Tera Patrick]");
        }

        [Test]
        public void should_not_add_delimiter_for_single_performer()
        {
            _scene.MovieMetadata.Value.Credits = _scene.MovieMetadata.Value.Credits
                .Where(c => c.Performer.Gender == Gender.Male)
                .ToList();

            _namingConfig.StandardSceneFormat = "{Scene Performers:, }";

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be("John Holmes");
        }

        [TestCase("{Scene Performers:-30}", "Abigail Mac John Holmes Tera Patrick Zoe O'Wilde")]
        [TestCase("{Scene Performers:EN+DE}", "Abigail Mac John Holmes Tera Patrick Zoe O'Wilde")]
        public void should_ignore_unsupported_performer_modifiers(string format, string expected)
        {
            _namingConfig.StandardSceneFormat = format;

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be(expected);
        }

        [Test]
        public void should_apply_delimiter_in_scene_folder_format()
        {
            _namingConfig.SceneFolderFormat = "{Studio Title} [{Scene Performers:, }]";

            Subject.GetMovieFolder(_scene, _namingConfig)
                .Should().Be(Path.Combine("Pure Taboo [Abigail Mac, John Holmes, Tera Patrick, Zoe O'Wilde]"));
        }

        [Test]
        public void should_apply_delimiter_in_jav_format()
        {
            _namingConfig.StandardJavFormat = "{Scene Code} - {Scene Title} [{Scene Performers:, }]";

            Subject.BuildFileName(_jav, _movieFile, _namingConfig)
                .Should().Be("ABP-123 - Perfect Satisfaction [Abigail Mac, John Holmes, Tera Patrick, Zoe O'Wilde]");
        }

        [Test]
        public void should_not_change_custom_format_modifier()
        {
            var customFormats = new List<CustomFormat>
            {
                new CustomFormat { Name = "A", IncludeCustomFormatWhenRenaming = true },
                new CustomFormat { Name = "B", IncludeCustomFormatWhenRenaming = true },
                new CustomFormat { Name = "C", IncludeCustomFormatWhenRenaming = true }
            };

            _namingConfig.StandardSceneFormat = "{Custom Formats:A,B}";

            Subject.BuildFileName(_scene, _movieFile, _namingConfig, customFormats)
                .Should().Be("A B");
        }

        [Test]
        public void should_not_change_media_info_language_filter()
        {
            _movieFile.MediaInfo = new MediaInfoModel
            {
                VideoFormat = "h264",
                AudioFormat = "dts",
                AudioLanguages = new List<string> { "eng", "deu", "fra" },
                Subtitles = new List<string> { "eng", "deu" },
                SchemaRevision = 5
            };

            _namingConfig.StandardSceneFormat = "{MediaInfo Full:EN+DE}";

            Subject.BuildFileName(_scene, _movieFile, _namingConfig)
                .Should().Be("h264 DTS[EN+DE] [EN+DE]");
        }

        [Test]
        public void should_not_change_scene_title_truncation()
        {
            _scene.Title = "The Fantastic Life of Mr. Sisko";
            _namingConfig.SceneFolderFormat = "{Scene Title:-30}";

            Subject.GetMovieFolder(_scene, _namingConfig)
                .Should().Be("...Fantastic Life of Mr. Sisko");
        }
    }
}
