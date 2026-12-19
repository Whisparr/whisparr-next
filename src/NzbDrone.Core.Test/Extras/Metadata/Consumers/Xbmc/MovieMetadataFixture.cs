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
        private const string TpdbId = "6c1d4e2a-9b8f-4c3d-a2e1-7f0b5d9c8e41";
        private const string StashId = "781b9520-99af-42c8-b037-63bc40c40d91";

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

        [Test]
        public void should_use_first_screenshot_as_thumb_when_multiple_screenshots_exist()
        {
            GivenImages(ItemType.Scene, MediaCoverTypes.Screenshot, MediaCoverTypes.Screenshot);
            _movie.MovieMetadata.Value.Images[0].RemoteUrl = "http://remote/first-screenshot.jpg";
            _movie.MovieMetadata.Value.Images[1].RemoteUrl = "http://remote/second-screenshot.jpg";

            var root = GetNfoRoot();

            root.Elements("thumb").Select(e => e.Value).Should().Equal("http://remote/first-screenshot.jpg");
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

        [TestCase(Movies.MetadataSource.Tmdb, "tmdb", "603")]
        [TestCase(Movies.MetadataSource.TpdbMovie, "tpdb", TpdbId)]
        [TestCase(Movies.MetadataSource.TpdbScene, "tpdb", TpdbId)]
        [TestCase(Movies.MetadataSource.TpdbJav, "tpdb", TpdbId)]
        [TestCase(Movies.MetadataSource.Stash, "stashdb", StashId)]
        public void should_default_to_the_metadata_source_id(Movies.MetadataSource source, string expectedType, string expectedId)
        {
            GivenIds(source, 603, TpdbId, StashId, "tt0133093");

            var root = GetNfoRoot();

            root.Element("id").Value.Should().Be(expectedId);
            root.Elements("uniqueid").Should().ContainSingle(e => (string)e.Attribute("default") == "true")
                .Which.Should().Match<XElement>(e => (string)e.Attribute("type") == expectedType && e.Value == expectedId);
            root.Elements("uniqueid").Select(e => (string)e.Attribute("type"))
                .Should().Equal("tmdb", "tpdb", "stashdb", "imdb");
        }

        [TestCase(Movies.MetadataSource.TpdbScene)]
        [TestCase(Movies.MetadataSource.TpdbJav)]
        [TestCase(Movies.MetadataSource.Stash)]
        public void should_not_write_tmdb_id_zero(Movies.MetadataSource source)
        {
            GivenIds(source, 0, TpdbId, StashId, null);

            var root = GetNfoRoot();

            root.Element("id").Value.Should().NotBe("0");
            root.Elements("uniqueid").Should().NotContain(e => (string)e.Attribute("type") == "tmdb");
        }

        [Test]
        public void should_fall_back_to_another_id_when_the_source_id_is_missing()
        {
            GivenIds(Movies.MetadataSource.Tmdb, 0, null, null, "tt0133093");

            var root = GetNfoRoot();

            root.Element("id").Value.Should().Be("tt0133093");
            root.Elements("uniqueid").Should().ContainSingle()
                .Which.Attribute("default").Value.Should().Be("true");
        }

        [Test]
        public void should_write_no_ids_when_the_item_has_none()
        {
            GivenIds(Movies.MetadataSource.Tmdb, 0, null, null, null);

            var root = GetNfoRoot();

            root.Element("id").Should().BeNull();
            root.Elements("uniqueid").Should().BeEmpty();
        }

        [TestCase(0, false)]
        [TestCase(603, true)]
        public void should_write_tmdb_url_only_for_a_real_tmdb_id(int tmdbId, bool expected)
        {
            Subject.Definition.Settings = new XbmcMetadataSettings { MovieMetadata = true, MovieMetadataURL = true };
            GivenIds(Movies.MetadataSource.TpdbScene, tmdbId, TpdbId, null, null);

            var result = Subject.MovieMetadata(_movie, _movieFile);

            result.Contents.Contains("themoviedb.org").Should().Be(expected);
        }

        private void GivenIds(Movies.MetadataSource source, int tmdbId, string tpdbId, string stashId, string imdbId)
        {
            var metadata = _movie.MovieMetadata.Value;

            metadata.MetadataSource = source;
            metadata.TmdbId = tmdbId;
            metadata.TpdbId = tpdbId;
            metadata.StashId = stashId;
            metadata.ImdbId = imdbId;
        }

        private XElement GetNfoRoot()
        {
            return XDocument.Parse(Subject.MovieMetadata(_movie, _movieFile).Contents).Root;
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
