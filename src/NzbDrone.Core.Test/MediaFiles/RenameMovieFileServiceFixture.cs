using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.CustomFormats;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles
{
    [TestFixture]
    public class RenameMovieFileServiceFixture : CoreTest<RenameMovieFileService>
    {
        private Movie _movie;

        [SetUp]
        public void Setup()
        {
            _movie = new Movie
            {
                Id = 1,
                Path = @"C:\Test\Movies\Money Shot (2011)".AsOsAgnostic()
            };

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovies(It.IsAny<List<int>>()))
                  .Returns(new List<Movie> { _movie });

            // Renaming itself is the filename builder's job; the mock renames to a
            // different base name so previews are produced, and the service under
            // test only has to keep the two parts from collapsing onto one name.
            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFileName(It.IsAny<Movie>(), It.IsAny<MovieFile>(), It.IsAny<NamingConfig>(), It.IsAny<List<CustomFormat>>(), It.IsAny<bool>()))
                  .Returns("Money Shot (2011) [Remux-1080p]");
            Mocker.GetMock<IBuildFileNames>()
                  .Setup(s => s.BuildFilePath(It.IsAny<Movie>(), It.IsAny<string>(), It.IsAny<string>()))
                  .Returns<Movie, string, string>((m, name, ext) => Path.Combine(m.Path, name + ext));
            Mocker.GetMock<IBuildMoviePaths>()
                  .Setup(s => s.BuildPath(It.IsAny<Movie>(), It.IsAny<bool>()))
                  .Returns<Movie, bool>((m, _) => m.Path);
        }

        private static MovieFile GivenPart(string fileName)
        {
            return new MovieFile
            {
                Id = fileName.GetHashCode(),
                MovieId = 1,
                RelativePath = fileName
            };
        }

        [Test]
        public void should_keep_part_suffixes_distinct_when_renaming_a_stack()
        {
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile>
                  {
                      GivenPart("Money Shot (2011) - cd1.avi"),
                      GivenPart("Money Shot (2011) - cd2.avi")
                  });

            var previews = Subject.GetRenamePreviews(new List<int> { 1 });

            previews.Should().HaveCount(2);
            previews.Select(p => p.NewPath).Should().OnlyHaveUniqueItems();
            previews.Should().Contain(p => p.NewPath.EndsWith(" - cd1.avi"));
            previews.Should().Contain(p => p.NewPath.EndsWith(" - cd2.avi"));
        }

        [Test]
        public void should_not_add_a_part_suffix_when_renaming_without_one()
        {
            Mocker.GetMock<IMediaFileService>()
                  .Setup(s => s.GetFilesByMovies(It.IsAny<IEnumerable<int>>()))
                  .Returns(new List<MovieFile>
                  {
                      GivenPart("Money Shot (2011).avi")
                  });

            var singlePreview = Subject.GetRenamePreviews(new List<int> { 1 });

            var preview = singlePreview.Should().ContainSingle().Subject;
            preview.NewPath.Should().Be("Money Shot (2011) [Remux-1080p].avi");
        }
    }
}
