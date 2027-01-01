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
        [TestCase("Stacked Movie P1.mkv", true)]
        [TestCase("Movie.p2.mkv", true)]
        [TestCase("Clip1.mkv", true)]
        [TestCase("MovieP1.mkv", true)]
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
        [TestCase("Stacked Movie P1.mkv", "p1")]
        [TestCase("Movie.p02.mkv", "p02")]
        [TestCase("Clip1.mkv", "p1")]
        [TestCase("MovieP1.mkv", "p1")]
        [TestCase("blah blah - cd 1.mvk", "cd1")]
        [TestCase("jiggly-mshot-cd1.avi", "cd1")]
        [TestCase("Money.Shot.2011.DVD9.cd1.avi", "cd1")]
        [TestCase("Money.Shot.2011.DVD9.cd2.avi", "cd2")]
        [TestCase("Movie.2011.DVD5.CD1.avi", "cd1")]
        [TestCase("Movie.2020.1080p60.WEB.part1.mkv", "part1")]
        [TestCase("Movie.2020.1080p60.WEB.part2.mkv", "part2")]
        [TestCase("Movie.Disc.1.Part.1.mkv", "part1")]
        [TestCase("Movie.Disc.1.Part.2.mkv", "part2")]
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

        [Test]
        public void should_not_treat_single_files_as_stacked()
        {
            // The bare regex matches these, so only a real sibling counts.
            var whisparr = new[] { @"/downloads/Complete/whisparr/Some.Movie.2011.1080p.mkv" };
            var top10 = new[] { "Top.10.Babes.mkv" };
            var ordinary = new[] { "somemovie.avi" };
            var stepdad = new[] { "Brazzers - 2024-01-05 - Stepdad Caught Me.mp4" };
            var stabbin = new[] { "Captain Stabbin.mkv" };
            var deep2 = new[] { "Deep 2.mkv" };
            var webdl = new[] { "Some.Movie.2020.1080p60.WEB.mkv" };

            MovieMultiPartHelper.IsStackedFile(whisparr, whisparr[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(top10, top10[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(ordinary, ordinary[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(stepdad, stepdad[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(stabbin, stabbin[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(deep2, deep2[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(webdl, webdl[0]).Should().BeFalse();
        }

        [Test]
        public void should_treat_matching_parts_as_stacked()
        {
            var files = new[]
            {
                "jiggly-mshot-cd1.avi",
                "jiggly-mshot-cd2.avi"
            };

            MovieMultiPartHelper.IsStackedFile(files, files[0]).Should().BeTrue();
            MovieMultiPartHelper.IsStackedFile(files, files[1]).Should().BeTrue();
        }

        [Test]
        public void should_treat_parts_with_earlier_matching_tokens_as_stacked_with_distinct_suffixes()
        {
            var dvd9 = new[] { "Money.Shot.2011.DVD9.cd1.avi", "Money.Shot.2011.DVD9.cd2.avi" };
            var dvd5 = new[] { "Movie.2011.DVD5.CD1.avi", "Movie.2011.DVD5.CD2.avi" };
            var p60 = new[] { "Movie.2020.1080p60.WEB.part1.mkv", "Movie.2020.1080p60.WEB.part2.mkv" };
            var disc = new[] { "Movie.Disc.1.Part.1.mkv", "Movie.Disc.1.Part.2.mkv" };

            foreach (var files in new[] { dvd9, dvd5, p60, disc })
            {
                MovieMultiPartHelper.IsStackedFile(files, files[0]).Should().BeTrue();
                MovieMultiPartHelper.IsStackedFile(files, files[1]).Should().BeTrue();
                MovieMultiPartHelper.TryGetPartSuffix(files[0], out var first).Should().BeTrue();
                MovieMultiPartHelper.TryGetPartSuffix(files[1], out var second).Should().BeTrue();
                first.Should().NotBe(second);
            }
        }

        [TestCase("Movie.2011.CD1.DVD5.avi", "Movie.2011.CD2.DVD5.avi")]
        [TestCase("Movie.CD1.NTSC.DVD9-GRP.iso", "Movie.CD2.NTSC.DVD9-GRP.iso")]
        [TestCase("Movie.Part1.2160p60.WEB.mkv", "Movie.Part2.2160p60.WEB.mkv")]
        [TestCase("Movie.Part.1.1080p.WEB-DL.H264-GRP1.mkv", "Movie.Part.2.1080p.WEB-DL.H264-GRP1.mkv")]
        [TestCase("Movie.P1.mkv", "Movie.pt1.mkv")]
        public void should_not_treat_trailing_token_collisions_as_stacked(string first, string second)
        {
            var files = new[] { first, second };

            MovieMultiPartHelper.HasDistinctPartSuffixes(files).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(files, files[0]).Should().BeFalse();
            MovieMultiPartHelper.IsStackedFile(files, files[1]).Should().BeFalse();
        }

        [Test]
        public void should_return_only_stacked_keys_with_distinct_suffixes()
        {
            var files = new[]
            {
                "Money Shot (2011) - cd1.avi",
                "Money Shot (2011) - cd2.avi",
                "Some.Movie.2011.1080p.mkv",
                "Movie.2011.CD1.DVD5.avi",
                "Movie.2011.CD2.DVD5.avi"
            };

            var keys = MovieMultiPartHelper.GetStackedKeys(files);

            keys.Should().BeEquivalentTo(new[] { MovieMultiPartHelper.GetStackKey(files[0]) });
        }

        [Test]
        public void should_treat_unmarked_first_part_as_stacked_when_siblings_differ()
        {
            var files = new[] { "Bad Boys (2006).mkv", "Bad Boys (2006) part2.mkv" };

            MovieMultiPartHelper.HasDistinctPartSuffixes(files).Should().BeTrue();
            MovieMultiPartHelper.IsStackedFile(files, files[0]).Should().BeTrue();
            MovieMultiPartHelper.IsStackedFile(files, files[1]).Should().BeTrue();
        }

        [TestCase("Stacked Movie P1.mkv", " - pt1")]
        [TestCase("Movie.p02.mkv", " - pt02")]
        [TestCase("Bad Boys (2006) pt2.mkv", " - pt2")]
        [TestCase("Bad Boys (2006) part1.mkv", " - part1")]
        [TestCase("jiggly-mshot-cd1.avi", " - cd1")]
        [TestCase("blah blah - dvd b.mvk", " - dvdb")]
        [TestCase("s1.mp4", null)]
        public void should_build_part_suffix_token(string currentName, string expected)
        {
            MovieMultiPartHelper.GetPartSuffixToken(currentName).Should().Be(expected);
        }

        [TestCase("jiggly-mshot-cd1.avi", "Money Shot (2011) [Unknown]", "Money Shot (2011) [Unknown] - cd1")]
        [TestCase("Movie - cd1.mkv", "Movie", "Movie - cd1")]
        [TestCase("somemovie.avi", "Movie Title (2011)", "Movie Title (2011)")]
        [TestCase("Money Shot (2011) [Unknown] - cd1.mkv", "Money Shot (2011) [Unknown] - cd1", "Money Shot (2011) [Unknown] - cd1")]
        [TestCase("Stacked Movie P1.mkv", "Stacked Movie (2011)", "Stacked Movie (2011) - pt1")]
        [TestCase("Stacked Movie - pt1.mkv", "Stacked Movie (2011) - pt1", "Stacked Movie (2011) - pt1")]
        [TestCase("Stacked Movie P1.mkv", "Stacked Movie P1", "Stacked Movie P1")]
        [TestCase("Stacked Movie P1.mkv", "Stacked Movie (2011) - P1", "Stacked Movie (2011) - P1")]
        [TestCase("Stacked Movie P1.mkv", "Stacked Movie (2011) - p2", "Stacked Movie (2011) - p2 - pt1")]
        [TestCase("Clip1.mkv", "Clip1", "Clip1")]
        [TestCase("Clip1.mkv", "Clip2", "Clip2 - pt1")]
        [TestCase("MovieP1.mkv", "MovieP1", "MovieP1")]
        [TestCase("s1.mp4", "Buffy - 2020", "Buffy - 2020")]
        public void should_preserve_part_suffix_when_renaming(string currentName, string newName, string expected)
        {
            MovieMultiPartHelper.WithPreservedPartSuffix(currentName, newName).Should().Be(expected);
        }
    }
}
