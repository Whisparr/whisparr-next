using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Specifications
{
    [TestFixture]
    public class NotMultiPartSpecificationFixture : CoreTest<NotMultiPartSpecification>
    {
        private LocalMovie _localMovie;

        [SetUp]
        public void Setup()
        {
            _localMovie = new LocalMovie
            {
                Path = @"C:\Test\Downloaded\somemovie.avi".AsOsAgnostic()
            };
        }

        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\x.men.2018.avi"
        })]
        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\Captain.Phillips.2013.MULTi.1080p.BluRay.x264-LOST\lost-captainphillips.2013.1080p.mkv"
        })]
        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\Harry.Potter.And.The.Deathly.Hallows.Part.1.2010.1080p.BluRay.x264-EbP\Harry.Potter.And.The.Deathly.Hallows.Part.1.2010.1080p.BluRay.x264-EbP.mkv"
        })]
        public void should_be_accepted_for_legitimate_files(object[] paths)
        {
            _localMovie.Path = paths.First().ToString().AsOsAgnostic();

            var filePaths = paths.Cast<string>().Select(x => x.AsOsAgnostic()).ToArray();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(_localMovie.Path.GetParentPath(), false))
                  .Returns(filePaths);

            Subject.IsSatisfiedBy(_localMovie, null).Accepted.Should().BeTrue();
        }

        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv",
            @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv"
        })]

        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\Bad Boys (2006) pt1.mkv",
            @"C:\Test\Downloaded\Bad Boys (2006) pt2.mkv"
        })]
        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\Bad Boys (2006) P1.mkv",
            @"C:\Test\Downloaded\Bad Boys (2006) P2.mkv"
        })]
        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\blah blah - cd 1.mvk",
            @"C:\Test\Downloaded\blah blah - cd 2.mvk"
        })]
        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\blah blah - dvd a.mvk",
            @"C:\Test\Downloaded\blah blah - dvd b.mvk"
        })]
        public void should_be_rejected_for_multi_part_files(object[] paths)
        {
            _localMovie.Path = paths.First().ToString().AsOsAgnostic();

            var filePaths = paths.Cast<string>().Select(x => x.AsOsAgnostic()).ToArray();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(_localMovie.Path.GetParentPath(), false))
                  .Returns(filePaths);

            Subject.IsSatisfiedBy(_localMovie, null).Accepted.Should().BeFalse();
        }

        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\blah blah - cd a.mvk",
            @"C:\Test\Downloaded\blah blah - cd 2.mvk"
        })]
        public void should_not_reject_if_multi_part_schemes_mixed(object[] paths)
        {
            _localMovie.Path = paths.First().ToString().AsOsAgnostic();

            var filePaths = paths.Cast<string>().Select(x => x.AsOsAgnostic()).ToArray();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(_localMovie.Path.GetParentPath(), false))
                  .Returns(filePaths);

            Subject.IsSatisfiedBy(_localMovie, null).Accepted.Should().BeTrue();
        }

        [TestCase(new object[]
        {
            @"C:\Test\Downloaded\blah blah - cd a.mvk",
            @"C:\Test\Downloaded\ping pong - cd b.mvk"
        })]
        public void should_not_reject_if_file_names_mixed(object[] paths)
        {
            _localMovie.Path = paths.First().ToString().AsOsAgnostic();

            var filePaths = paths.Cast<string>().Select(x => x.AsOsAgnostic()).ToArray();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(_localMovie.Path.GetParentPath(), false))
                  .Returns(filePaths);

            Subject.IsSatisfiedBy(_localMovie, null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_list_a_folder_once_for_a_batch_of_its_files()
        {
            var filePaths = new[] { @"C:\Test\Flat\a.mp4", @"C:\Test\Flat\b.mp4", @"C:\Test\Flat\c.mp4" }.Select(x => x.AsOsAgnostic()).ToArray();

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(filePaths[0].GetParentPath(), false))
                  .Returns(filePaths);

            foreach (var path in filePaths)
            {
                Subject.IsSatisfiedBy(new LocalMovie { Path = path }, null).Accepted.Should().BeTrue();
            }

            Mocker.GetMock<IDiskProvider>().Verify(v => v.GetFiles(It.IsAny<string>(), false), Times.Once());
        }

        [Test]
        public void should_reject_a_part_added_after_the_folder_was_listed()
        {
            var part1 = @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv".AsOsAgnostic();
            var part2 = @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv".AsOsAgnostic();

            Mocker.GetMock<IDiskProvider>()
                  .SetupSequence(s => s.GetFiles(part1.GetParentPath(), false))
                  .Returns(new[] { part1 })
                  .Returns(new[] { part1, part2 });

            Subject.IsSatisfiedBy(new LocalMovie { Path = part1 }, null).Accepted.Should().BeTrue();
            Subject.IsSatisfiedBy(new LocalMovie { Path = part2 }, null).Accepted.Should().BeFalse();
        }

        private LocalMovie GivenLocalMovie(ItemType itemType, string path)
        {
            var movie = new Movie
            {
                MovieMetadata = new MovieMetadata { ItemType = itemType }
            };

            return new LocalMovie
            {
                Path = path.AsOsAgnostic(),
                Movie = movie
            };
        }

        private void GivenMultiPartFolder(string first, string second)
        {
            var filePaths = new[] { first.AsOsAgnostic(), second.AsOsAgnostic() };

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFiles(filePaths[0].GetParentPath(), false))
                  .Returns(filePaths);
        }

        private void GivenAllowMultiFileMovies(bool allowed)
        {
            Mocker.GetMock<IConfigService>()
                  .SetupGet(s => s.AllowMultiFileMovies)
                  .Returns(allowed);
        }

        [Test]
        public void should_reject_multi_part_files_for_movies_when_disabled()
        {
            GivenAllowMultiFileMovies(false);
            var localMovie = GivenLocalMovie(ItemType.Movie, @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv");
            GivenMultiPartFolder(@"C:\Test\Downloaded\Bad Boys (2006) part1.mkv", @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv");

            Subject.IsSatisfiedBy(localMovie, null).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_accept_multi_part_files_for_movies_when_allowed()
        {
            GivenAllowMultiFileMovies(true);
            var localMovie = GivenLocalMovie(ItemType.Movie, @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv");
            GivenMultiPartFolder(@"C:\Test\Downloaded\Bad Boys (2006) part1.mkv", @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv");

            Subject.IsSatisfiedBy(localMovie, null).Accepted.Should().BeTrue();
        }

        [Test]
        public void should_reject_multi_part_files_for_scenes_even_when_allowed()
        {
            GivenAllowMultiFileMovies(true);
            var localMovie = GivenLocalMovie(ItemType.Scene, @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv");
            GivenMultiPartFolder(@"C:\Test\Downloaded\Bad Boys (2006) part1.mkv", @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv");

            Subject.IsSatisfiedBy(localMovie, null).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_reject_multi_part_files_for_jav_even_when_allowed()
        {
            GivenAllowMultiFileMovies(true);
            var localMovie = GivenLocalMovie(ItemType.Jav, @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv");
            GivenMultiPartFolder(@"C:\Test\Downloaded\Bad Boys (2006) part1.mkv", @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv");

            Subject.IsSatisfiedBy(localMovie, null).Accepted.Should().BeFalse();
        }

        [Test]
        public void should_reject_multi_part_files_when_movie_is_unknown_even_when_allowed()
        {
            GivenAllowMultiFileMovies(true);
            GivenMultiPartFolder(@"C:\Test\Downloaded\Bad Boys (2006) part1.mkv", @"C:\Test\Downloaded\Bad Boys (2006) part2.mkv");

            Subject.IsSatisfiedBy(new LocalMovie { Path = @"C:\Test\Downloaded\Bad Boys (2006) part1.mkv".AsOsAgnostic() }, null).Accepted.Should().BeFalse();
        }
    }
}
