using FluentAssertions;
using NUnit.Framework;
using Whisparr.Api.V5.Movies.Helpers;

namespace NzbDrone.Api.Test.v5.Movies
{
    [TestFixture]
    public class MovieCursorFixture
    {
        [TestCase(1)]
        [TestCase(243642)]
        [TestCase(int.MaxValue)]
        public void should_round_trip(int id)
        {
            var cursor = MovieCursor.Encode(id);

            MovieCursor.TryDecode(cursor, out var decoded).Should().BeTrue();
            decoded.Should().Be(id);
        }

        [TestCase(null)]
        [TestCase("")]
        public void should_treat_missing_cursor_as_first_page(string cursor)
        {
            MovieCursor.TryDecode(cursor, out var decoded).Should().BeTrue();
            decoded.Should().Be(0);
        }

        [TestCase(" ")]
        [TestCase("not-base64!")]
        [TestCase("bm9waXBl")]
        [TestCase("MA==")]
        [TestCase("LTE=")]
        [TestCase("MTIzPQ==")]
        [TestCase("MQ=")]
        public void should_reject_invalid_cursor(string cursor)
        {
            MovieCursor.TryDecode(cursor, out var decoded).Should().BeFalse();
            decoded.Should().Be(0);
        }
    }
}
