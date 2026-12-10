using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Specifications
{
    [TestFixture]
    public class MovieMultiPartHelperFixture
    {
        [TestCase("Bad Boys (2006) part1.mkv", true)]
        [TestCase("Bad Boys (2006) pt2.mkv", true)]
        [TestCase("blah blah - cd 1.mvk", true)]
        [TestCase("blah blah - dvd b.mvk", true)]
        [TestCase("somemovie.avi", false)]
        [TestCase("x.men.2018.avi", false)]
        public void should_detect_multi_part_paths(string path, bool expected)
        {
            MovieMultiPartHelper.IsMultiPartPath(path).Should().Be(expected);
        }

        [TestCase("Bad Boys (2006) part1.mkv", "part1")]
        [TestCase("Bad Boys (2006) - PT2.mkv", "pt2")]
        [TestCase("blah blah - cd 1.mvk", "cd 1")]
        [TestCase("jiggly-mshot-cd1.avi", "cd1")]
        public void should_extract_part_suffix(string path, string expected)
        {
            MovieMultiPartHelper.TryGetPartSuffix(path, out var suffix).Should().BeTrue();
            suffix.Should().Be(expected);
        }

        [Test]
        public void should_group_cd_parts_to_same_stack_key()
        {
            var key1 = MovieMultiPartHelper.GetStackKey("jiggly-mshot-cd1.avi");
            var key2 = MovieMultiPartHelper.GetStackKey("jiggly-mshot-cd2.avi");

            key1.Should().Be(key2);
        }

        [Test]
        public void should_not_group_different_movies()
        {
            var key1 = MovieMultiPartHelper.GetStackKey("blah blah - cd a.mvk");
            var key2 = MovieMultiPartHelper.GetStackKey("ping pong - cd b.mvk");

            key1.Should().NotBe(key2);
        }
    }
}
