using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class Add_possible_duplicate_matchesFixture : MigrationTest<add_possible_duplicate_matches>
    {
        [Test]
        public void should_add_candidate_columns_to_movie_files()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("MovieFiles").Row(new
                {
                    MovieId = 1,
                    Quality = "{}",
                    Size = 100L,
                    DateAdded = DateTime.UtcNow,
                    RelativePath = "scene.mp4"
                });
            });

            var files = db.Query<MovieFile325>("SELECT \"FingerprintCandidates\", \"FingerprintCandidatesCheckedAt\" FROM \"MovieFiles\"");

            files.Should().HaveCount(1);
            var file = files.Single();
            file.FingerprintCandidates.Should().BeNull();
            file.FingerprintCandidatesCheckedAt.Should().BeNull();
        }

        [Test]
        public void should_add_possible_duplicate_columns_to_movies()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("Movies").Row(new
                {
                    Path = "/movies/1",
                    Monitored = true,
                    QualityProfileId = 1,
                    Added = DateTime.UtcNow,
                    MovieMetadataId = 1,
                    MovieFileId = 0
                });
            });

            var movies = db.Query<Movie325>("SELECT \"PossibleDuplicates\", \"PossibleDuplicatesCheckedAt\" FROM \"Movies\"");

            movies.Should().HaveCount(1);
            var movie = movies.Single();
            movie.PossibleDuplicates.Should().BeNull();
            movie.PossibleDuplicatesCheckedAt.Should().BeNull();
        }
    }

    public class MovieFile325
    {
        public string FingerprintCandidates { get; set; }
        public DateTime? FingerprintCandidatesCheckedAt { get; set; }
    }

    public class Movie325
    {
        public string PossibleDuplicates { get; set; }
        public DateTime? PossibleDuplicatesCheckedAt { get; set; }
    }
}
