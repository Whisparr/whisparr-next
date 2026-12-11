
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Extras.Metadata;
using NzbDrone.Core.Extras.Metadata.Consumers.Xbmc;
using NzbDrone.Core.Extras.Metadata.Files;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Extras.Metadata.Consumers.Xbmc
{
    [TestFixture]
    public class MovieMetadataFixture : CoreTest<XbmcMetadata>
    {
        private Movie _movie;
        private MovieFile _movieFile;

        [SetUp]
        public void Setup()
        {
            Subject.Definition = new MetadataDefinition
            {
                Settings = new XbmcMetadataSettings { MovieMetadata = true }
            };

            // Shaped like a movie loaded from the database: Studio is never persisted, only StudioTitle is
            _movie = new Movie
            {
                Path = @"C:\Test\Scenes\Bratty Sis\Stepsis Has A New Fetish (2026)".AsOsAgnostic(),
                MovieMetadata = new MovieMetadata
                {
                    Title = "Stepsis Has A New Fetish",
                    StudioTitle = "Bratty Sis",
                    Studio = null
                }
            };

            _movieFile = new MovieFile
            {
                RelativePath = "Bratty Sis - Stepsis Has A New Fetish (2026).mkv"
            };

            Mocker.GetMock<ICreditService>()
                  .Setup(s => s.GetAllCreditsForMovieMetadata(It.IsAny<int>()))
                  .Returns(new List<Credit>());
        }

        [Test]
        public void should_write_studio_title_when_studio_resource_is_not_loaded()
        {
            GetStudioElement().Value.Should().Be("Bratty Sis");
        }

        [Test]
        public void should_write_empty_studio_when_movie_has_no_studio()
        {
            _movie.MovieMetadata.Value.StudioTitle = null;

            GetStudioElement().Value.Should().BeEmpty();
        }

        [TestCase("en-US")]
        [TestCase("de-DE")]
        public void should_write_framerate_with_invariant_decimal_separator(string culture)
        {
            var originalCulture = Thread.CurrentThread.CurrentCulture;

            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);

                _movieFile.MediaInfo = new MediaInfoModel
                {
                    Width = 1920,
                    Height = 1080,
                    VideoFps = 29.97m
                };

                var result = Subject.MovieMetadata(_movie, _movieFile);

                XDocument.Parse(result.Contents).Root
                         .Element("fileinfo").Element("streamdetails").Element("video").Element("framerate")
                         .Value.Should().Be("29.97");
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [TestCase(Movies.MetadataSource.TpdbScene, "https://theporndb.net/scenes/6c1d4e2a-9b8f-4c3d-a2e1-7f0b5d9c8e41", "stashdb.org")]
        [TestCase(Movies.MetadataSource.Stash, "https://stashdb.org/scenes/6c1d4e2a-9b8f-4c3d-a2e1-7f0b5d9c8e41", "theporndb.net")]
        public void should_link_tpdb_scene_in_nfo(Movies.MetadataSource source, string expectedUrl, string otherHost)
        {
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieMetadata = true, MovieMetadataURL = true };

            _movie.MovieMetadata.Value.ItemType = ItemType.Scene;
            _movie.MovieMetadata.Value.MetadataSource = source;
            _movie.MovieMetadata.Value.ForeignId = "6c1d4e2a-9b8f-4c3d-a2e1-7f0b5d9c8e41";
            _movie.MovieMetadata.Value.StashId = null;

            var result = Subject.MovieMetadata(_movie, _movieFile);

            result.Contents.Should().Contain(expectedUrl);
            result.Contents.Should().NotContain(otherHost);
        }

        [Test]
        public void should_write_per_file_nfo_in_shared_folder_even_with_use_movie_nfo()
        {
            GivenSharedFolder();
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieMetadata = true, UseMovieNfo = true };

            var result = Subject.MovieMetadata(_movie, _movieFile);

            result.RelativePath.Should().Be("Bratty Sis - Stepsis Has A New Fetish (2026).nfo");
            XDocument.Parse(result.Contents).Root.Name.LocalName.Should().Be("movie");
        }

        [Test]
        public void should_write_movie_nfo_in_exclusive_folder_with_use_movie_nfo()
        {
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieMetadata = true, UseMovieNfo = true };

            var result = Subject.MovieMetadata(_movie, _movieFile);

            result.RelativePath.Should().Be("movie.nfo");
        }

        [Test]
        public void should_write_per_file_images_in_shared_folder()
        {
            GivenSharedFolder();
            GivenImages();

            var images = Subject.MovieImages(_movie, _movieFile);

            images.Select(i => i.RelativePath).Should().BeEquivalentTo(
                "Bratty Sis - Stepsis Has A New Fetish (2026)-poster.jpg",
                "Bratty Sis - Stepsis Has A New Fetish (2026)-fanart.jpg");
        }

        [Test]
        public void should_write_no_images_in_shared_folder_without_a_file()
        {
            GivenSharedFolder();
            GivenImages();

            Subject.MovieImages(_movie, null).Should().BeEmpty();
        }

        [Test]
        public void should_write_folder_level_images_in_exclusive_folder()
        {
            GivenImages();

            var images = Subject.MovieImages(_movie, _movieFile);

            images.Select(i => i.RelativePath).Should().BeEquivalentTo("poster.jpg", "fanart.jpg");
        }

        [Test]
        public void should_write_poster_from_fanart_for_scene_without_poster()
        {
            GivenImages(ItemType.Scene, MediaCoverTypes.Fanart);

            var images = Subject.MovieImages(_movie, _movieFile);

            images.Select(i => i.RelativePath).Should().BeEquivalentTo("fanart.jpg", "poster.jpg");
            images.Select(i => i.Url).Should().OnlyContain(u => u == "/covers/fanart.jpg");
        }

        [Test]
        public void should_write_fanart_from_poster_for_jav_without_fanart()
        {
            GivenImages(ItemType.Jav, MediaCoverTypes.Poster);

            var images = Subject.MovieImages(_movie, _movieFile);

            images.Select(i => i.RelativePath).Should().BeEquivalentTo("poster.jpg", "fanart.jpg");
            images.Select(i => i.Url).Should().OnlyContain(u => u == "/covers/poster.jpg");
        }

        [Test]
        public void should_name_fallback_images_per_file_in_shared_folder()
        {
            GivenSharedFolder();
            GivenImages(ItemType.Scene, MediaCoverTypes.Fanart);

            Subject.MovieImages(_movie, _movieFile).Select(i => i.RelativePath).Should().BeEquivalentTo(
                "Bratty Sis - Stepsis Has A New Fetish (2026)-poster.jpg",
                "Bratty Sis - Stepsis Has A New Fetish (2026)-fanart.jpg");
        }

        [Test]
        public void should_not_write_fanart_as_poster_for_movie()
        {
            GivenImages(ItemType.Movie, MediaCoverTypes.Fanart);

            Subject.MovieImages(_movie, _movieFile).Select(i => i.RelativePath).Should().BeEquivalentTo("fanart.jpg");
        }

        [Test]
        public void should_not_write_poster_as_fanart_for_scene()
        {
            GivenImages(ItemType.Scene, MediaCoverTypes.Poster);

            Subject.MovieImages(_movie, _movieFile).Select(i => i.RelativePath).Should().BeEquivalentTo("poster.jpg");
        }

        [Test]
        public void should_use_fanart_as_poster_thumb_in_nfo_for_scene_without_poster()
        {
            GivenImages(ItemType.Scene, MediaCoverTypes.Fanart);

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            root.Elements("thumb").Where(e => (string)e.Attribute("aspect") == "poster").Select(e => e.Value)
                .Should().BeEquivalentTo("http://remote/fanart.jpg");
            root.Element("fanart").Elements("thumb").Select(e => e.Value).Should().BeEquivalentTo("http://remote/fanart.jpg");
        }

        [Test]
        public void should_use_poster_as_fanart_in_nfo_for_jav_without_fanart()
        {
            GivenImages(ItemType.Jav, MediaCoverTypes.Poster);

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            root.Elements("thumb").Where(e => (string)e.Attribute("aspect") == "poster").Select(e => e.Value)
                .Should().BeEquivalentTo("http://remote/poster.jpg");
            root.Element("fanart").Elements("thumb").Select(e => e.Value).Should().BeEquivalentTo("http://remote/poster.jpg");
        }

        [Test]
        public void should_not_use_fanart_as_poster_in_nfo_for_movie()
        {
            GivenImages(ItemType.Movie, MediaCoverTypes.Fanart);

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            root.Elements("thumb").Where(e => (string)e.Attribute("aspect") == "poster").Should().BeEmpty();
        }

        [Test]
        public void should_rename_per_file_image_with_its_video()
        {
            GivenSharedFolder();

            var metadataFile = new MetadataFile
            {
                MovieFileId = 7,
                Type = MetadataType.MovieImage,
                RelativePath = "Old Name-poster.jpg"
            };

            var path = Subject.GetFilenameAfterMove(_movie, _movieFile, metadataFile);

            path.Should().Be(Path.Combine(_movie.Path, "Bratty Sis - Stepsis Has A New Fetish (2026)-poster.jpg"));
        }

        [Test]
        public void should_move_tracked_movie_nfo_to_per_file_nfo_in_shared_folder()
        {
            GivenSharedFolder();
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieMetadata = true, UseMovieNfo = true };

            var metadataFile = new MetadataFile { Type = MetadataType.MovieMetadata, RelativePath = "movie.nfo" };

            var path = Subject.GetFilenameAfterMove(_movie, _movieFile, metadataFile);

            path.Should().Be(Path.Combine(_movie.Path, "Bratty Sis - Stepsis Has A New Fetish (2026).nfo"));
        }

        [TestCase(Movies.MetadataSource.Tmdb, ItemType.Movie, "tmdb", "123456")]
        [TestCase(Movies.MetadataSource.TpdbMovie, ItemType.Movie, "tpdb", "550e8400-e29b-41d4-a716-446655440000")]
        [TestCase(Movies.MetadataSource.TpdbScene, ItemType.Scene, "tpdb", "550e8400-e29b-41d4-a716-446655440000")]
        [TestCase(Movies.MetadataSource.TpdbJav, ItemType.Jav, "tpdb", "550e8400-e29b-41d4-a716-446655440000")]
        [TestCase(Movies.MetadataSource.Stash, ItemType.Scene, "stashdb", "781b9520-99af-42c8-b037-63bc40c40d91")]
        public void should_write_default_uniqueid_for_metadata_source(Movies.MetadataSource source, ItemType itemType, string expectedType, string expectedId)
        {
            var metadata = _movie.MovieMetadata.Value;

            metadata.MetadataSource = source;
            metadata.ItemType = itemType;
            metadata.TmdbId = 123456;
            metadata.TpdbId = "550e8400-e29b-41d4-a716-446655440000";
            metadata.StashId = "781b9520-99af-42c8-b037-63bc40c40d91";
            metadata.ImdbId = "tt1234567";

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            root.Element("id").Value.Should().Be(expectedId);

            var defaultIds = root.Elements("uniqueid")
                                 .Where(e => (string)e.Attribute("default") == "true")
                                 .ToList();

            defaultIds.Should().ContainSingle();
            defaultIds.Single().Attribute("type").Value.Should().Be(expectedType);
            defaultIds.Single().Value.Should().Be(expectedId);

            root.Elements("uniqueid")
                .Select(e => (string)e.Attribute("type"))
                .Should().BeEquivalentTo("tmdb", "tpdb", "stashdb", "imdb");
        }

        [Test]
        public void should_not_write_tmdb_uniqueid_when_tmdb_id_is_zero()
        {
            var metadata = _movie.MovieMetadata.Value;

            metadata.MetadataSource = Movies.MetadataSource.TpdbJav;
            metadata.ItemType = ItemType.Jav;
            metadata.TmdbId = 0;
            metadata.TpdbId = "550e8400-e29b-41d4-a716-446655440000";

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            root.Elements("uniqueid")
                .Where(e => (string)e.Attribute("type") == "tmdb")
                .Should().BeEmpty();

            root.Element("id").Value.Should().Be(metadata.TpdbId);

            root.Elements("uniqueid")
                .Single(e => (string)e.Attribute("type") == "tpdb")
                .Attribute("default").Value.Should().Be("true");
        }

        [Test]
        public void should_preserve_tmdb_uniqueid_for_tpdb_movie()
        {
            var metadata = _movie.MovieMetadata.Value;

            metadata.MetadataSource = Movies.MetadataSource.TpdbMovie;
            metadata.ItemType = ItemType.Movie;
            metadata.TmdbId = 123456;
            metadata.TpdbId = "550e8400-e29b-41d4-a716-446655440000";

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            var tmdbId = root.Elements("uniqueid")
                             .Single(e => (string)e.Attribute("type") == "tmdb");

            tmdbId.Value.Should().Be("123456");
            tmdbId.Attribute("default").Should().BeNull();

            root.Element("id").Value.Should().Be(metadata.TpdbId);
        }

        [Test]
        public void should_not_write_zero_or_empty_identifiers()
        {
            var metadata = _movie.MovieMetadata.Value;

            metadata.MetadataSource = Movies.MetadataSource.Tmdb;
            metadata.TmdbId = 0;
            metadata.TpdbId = null;
            metadata.StashId = null;
            metadata.ImdbId = null;

            var root = XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;

            root.Element("id").Should().BeNull();
            root.Elements("uniqueid").Should().BeEmpty();
        }

        [TestCase(Movies.MetadataSource.TpdbScene)]
        [TestCase(Movies.MetadataSource.Stash)]
        public void should_not_write_tmdb_url_when_tmdb_id_is_zero(Movies.MetadataSource source)
        {
            Subject.Definition.Settings = new XbmcMetadataSettings
            {
                MovieMetadata = true,
                MovieMetadataURL = true
            };

            var metadata = _movie.MovieMetadata.Value;

            metadata.MetadataSource = source;
            metadata.ItemType = ItemType.Scene;
            metadata.TmdbId = 0;
            metadata.ForeignId = "550e8400-e29b-41d4-a716-446655440000";

            var result = Subject.MovieMetadata(_movie, _movieFile);

            result.Contents.Should().NotContain("themoviedb.org");
        }

        [Test]
        public void should_write_tmdb_url_when_tmdb_id_is_valid()
        {
            Subject.Definition.Settings = new XbmcMetadataSettings
            {
                MovieMetadata = true,
                MovieMetadataURL = true
            };

            _movie.MovieMetadata.Value.MetadataSource = Movies.MetadataSource.Tmdb;
            _movie.MovieMetadata.Value.TmdbId = 123456;

            var result = Subject.MovieMetadata(_movie, _movieFile);

            result.Contents.Should().Contain("https://www.themoviedb.org/movie/123456");
        }

        private void GivenSharedFolder()
        {
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.IsShared(It.IsAny<Movie>()))
                  .Returns(true);
        }

        private void GivenImages()
        {
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieImages = true };

            _movie.MovieMetadata.Value.Images = new List<MediaCover.MediaCover>
            {
                new() { CoverType = MediaCoverTypes.Poster },
                new() { CoverType = MediaCoverTypes.Fanart }
            };

            Mocker.GetMock<IMapCoversToLocal>()
                  .Setup(s => s.GetMovieCoverPath(It.IsAny<int>(), It.IsAny<MediaCoverTypes>()))
                  .Returns<int, MediaCoverTypes, int?>((_, type, _) => $"/covers/{type.ToString().ToLowerInvariant()}.jpg");
        }

        private void GivenImages(ItemType itemType, params MediaCoverTypes[] coverTypes)
        {
            GivenImages();

            _movie.MovieMetadata.Value.ItemType = itemType;
            _movie.MovieMetadata.Value.Images = coverTypes
                .Select(t => new MediaCover.MediaCover { CoverType = t, RemoteUrl = $"http://remote/{t.ToString().ToLowerInvariant()}.jpg" })
                .ToList();
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieImages = true, MovieMetadata = true };
        }

        private XElement GetStudioElement()
        {
            var result = Subject.MovieMetadata(_movie, _movieFile);

            return XDocument.Parse(result.Contents).Root.Element("studio");
        }
    }
}
