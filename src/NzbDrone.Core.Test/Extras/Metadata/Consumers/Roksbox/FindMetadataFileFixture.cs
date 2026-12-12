using System.Collections.Generic;
using System.IO;
using FizzWare.NBuilder;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Extras.Metadata;
using NzbDrone.Core.Extras.Metadata.Consumers.Roksbox;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Extras.Metadata.Consumers.Roksbox
{
    [TestFixture]
    public class FindMetadataFileFixture : CoreTest<RoksboxMetadata>
    {
        private Movie _movie;

        [SetUp]
        public void Setup()
        {
            _movie = Builder<Movie>.CreateNew()
                                     .With(s => s.Path = @"C:\Test\Movies\The.Movie.2011".AsOsAgnostic())
                                     .Build();
        }

        private void GivenXmlRootElement(string path, string rootElement)
        {
            Mocker.GetMock<IReadMetadataXmlRoot>()
                  .Setup(s => s.GetRootElementName(path))
                  .Returns(rootElement);
        }

        [Test]
        public void should_return_null_if_filename_is_not_handled()
        {
            var path = Path.Combine(_movie.Path, "file.jpg");

            Subject.FindMetadataFile(_movie, path).Should().BeNull();
        }

        [TestCase(".jpg", MetadataType.MovieImage)]
        public void should_return_metadata_for_movie_if_valid_file_for_movie(string extension, MetadataType type)
        {
            var path = Path.Combine(_movie.Path, "the.movie.2011" + extension);

            Subject.FindMetadataFile(_movie, path).Type.Should().Be(type);
        }

        [Test]
        public void should_return_movie_metadata_for_roksbox_xml()
        {
            var path = Path.Combine(_movie.Path, "the.movie.2011.xml");

            GivenXmlRootElement(path, "video");

            Subject.FindMetadataFile(_movie, path).Type.Should().Be(MetadataType.MovieMetadata);
        }

        [TestCase("Chapters")]
        [TestCase("details")]
        [TestCase(null)]
        public void should_return_null_for_xml_that_is_not_roksbox_metadata(string rootElement)
        {
            var path = Path.Combine(_movie.Path, "the.movie.2011_chapters.xml");

            GivenXmlRootElement(path, rootElement);

            Subject.FindMetadataFile(_movie, path).Should().BeNull();
        }

        [TestCase(".xml")]
        [TestCase(".jpg")]
        public void should_return_null_if_not_valid_file_for_movie(string extension)
        {
            var path = Path.Combine(_movie.Path, "the.movie.here" + extension);

            Subject.FindMetadataFile(_movie, path).Should().BeNull();
        }

        [Test]
        public void should_not_return_metadata_if_image_file_is_a_thumb()
        {
            var path = Path.Combine(_movie.Path, "the.movie.2011-thumb.jpg");

            Subject.FindMetadataFile(_movie, path).Should().BeNull();
        }

        [Test]
        public void should_return_movie_image_for_per_file_jpg_in_shared_folder()
        {
            GivenSharedFolderWithOwnFile();

            var path = Path.Combine(_movie.Path, "the.movie.2011.jpg");

            Subject.FindMetadataFile(_movie, path).Type.Should().Be(MetadataType.MovieImage);
        }

        [Test]
        public void shared_folder_does_not_claim_sibling_scene_jpg()
        {
            GivenSharedFolderWithOwnFile();

            var path = Path.Combine(_movie.Path, "the.movie.2012.jpg");

            Subject.FindMetadataFile(_movie, path).Should().BeNull();
        }

        private void GivenSharedFolderWithOwnFile()
        {
            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsShared(It.IsAny<Movie>())).Returns(true);
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovie(It.IsAny<int>()))
                  .Returns(new List<MovieFile> { new() { RelativePath = "the.movie.2011.mkv" } });
        }

        [Test]
        public void should_not_claim_other_consumers_image_in_shared_folder()
        {
            Mocker.GetMock<ISceneFolderLayout>().Setup(s => s.IsShared(It.IsAny<Movie>())).Returns(true);

            var path = Path.Combine(_movie.Path, "the.movie.2011-poster.jpg");

            Subject.FindMetadataFile(_movie, path).Should().BeNull();
        }

        [Test]
        public void should_return_movie_image_for_folder_jpg_in_movie_folder()
        {
            var path = Path.Combine(_movie.Path, new DirectoryInfo(_movie.Path).Name + ".jpg");

            Subject.FindMetadataFile(_movie, path).Type.Should().Be(MetadataType.MovieImage);
        }
    }
}
