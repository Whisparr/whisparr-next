using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Datastore.Migration;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Datastore.Migration
{
    [TestFixture]
    public class Add_scene_progressFixture : MigrationTest<add_scene_progress>
    {
        [Test]
        public void should_backfill_progress_using_monitored_or_downloaded_scenes()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("Studios").Row(new
                {
                    ForeignId = "studio-foreign-id",
                    QualityProfileId = 1,
                    RootFolderPath = "/movies",
                    SearchOnAdd = false,
                    Title = "Existing Studio",
                    CleanTitle = "existingstudio",
                    Images = "[]",
                    Monitored = false,
                    MoviesMonitored = false,
                    Status = 0,
                    TmdbId = 0,
                    MovieCount = 0,
                    SceneCount = 1,
                    TotalMovieCount = 1,
                    TotalSceneCount = 3,
                    SizeOnDisk = 0,
                    Tags = "[]"
                });

                c.Insert.IntoTable("Performers").Row(new
                {
                    ForeignId = "performer-foreign-id",
                    QualityProfileId = 1,
                    RootFolderPath = "/movies",
                    SearchOnAdd = false,
                    Name = "Existing Performer",
                    CleanName = "existingperformer",
                    Gender = 0,
                    Status = 0,
                    SceneCount = 1,
                    TotalSceneCount = 3,
                    Tags = "[]"
                });

                c.Insert.IntoTable("MovieMetadata").Row(new
                {
                    ForeignId = "scene-monitored-missing",
                    MetadataSource = 2,
                    Images = "[]",
                    Title = "Monitored Missing",
                    OriginalLanguage = 1,
                    Status = 1,
                    Runtime = 0,
                    Recommendations = "[]",
                    ItemType = 1,
                    StudioForeignId = "studio-foreign-id",
                    PerformerForeignIds = "[\"performer-foreign-id\"]"
                });

                c.Insert.IntoTable("MovieMetadata").Row(new
                {
                    ForeignId = "scene-unmonitored-missing",
                    MetadataSource = 2,
                    Images = "[]",
                    Title = "Unmonitored Missing",
                    OriginalLanguage = 1,
                    Status = 1,
                    Runtime = 0,
                    Recommendations = "[]",
                    ItemType = 1,
                    StudioForeignId = "studio-foreign-id",
                    PerformerForeignIds = "[\"performer-foreign-id\"]"
                });

                c.Insert.IntoTable("MovieMetadata").Row(new
                {
                    ForeignId = "scene-unmonitored-downloaded",
                    MetadataSource = 2,
                    Images = "[]",
                    Title = "Unmonitored Downloaded",
                    OriginalLanguage = 1,
                    Status = 1,
                    Runtime = 0,
                    Recommendations = "[]",
                    ItemType = 1,
                    StudioForeignId = "studio-foreign-id",
                    PerformerForeignIds = "[\"performer-foreign-id\"]"
                });

                c.Insert.IntoTable("MovieMetadata").Row(new
                {
                    ForeignId = "movie-not-a-scene",
                    MetadataSource = 2,
                    Images = "[]",
                    Title = "Movie",
                    OriginalLanguage = 1,
                    Status = 1,
                    Runtime = 0,
                    Recommendations = "[]",
                    ItemType = 0,
                    StudioForeignId = "studio-foreign-id",
                    PerformerForeignIds = "[\"performer-foreign-id\"]"
                });

                c.Insert.IntoTable("MovieFiles").Row(new
                {
                    MovieId = 3,
                    Quality = "{}",
                    Size = 100L,
                    DateAdded = DateTime.UtcNow,
                    RelativePath = "scene.mp4"
                });

                c.Insert.IntoTable("Movies").Row(new
                {
                    Path = "/movies/1",
                    Monitored = true,
                    QualityProfileId = 1,
                    Added = DateTime.UtcNow,
                    MovieMetadataId = 1,
                    MovieFileId = 0
                });

                c.Insert.IntoTable("Movies").Row(new
                {
                    Path = "/movies/2",
                    Monitored = false,
                    QualityProfileId = 1,
                    Added = DateTime.UtcNow,
                    MovieMetadataId = 2,
                    MovieFileId = 0
                });

                c.Insert.IntoTable("Movies").Row(new
                {
                    Path = "/movies/3",
                    Monitored = false,
                    QualityProfileId = 1,
                    Added = DateTime.UtcNow,
                    MovieMetadataId = 3,
                    MovieFileId = 1
                });

                c.Insert.IntoTable("Movies").Row(new
                {
                    Path = "/movies/4",
                    Monitored = true,
                    QualityProfileId = 1,
                    Added = DateTime.UtcNow,
                    MovieMetadataId = 4,
                    MovieFileId = 0
                });
            });

            db.Query<Progress321>("SELECT \"SceneProgress\" FROM \"Studios\"").Single().SceneProgress.Should().Be(50);
            db.Query<Progress321>("SELECT \"SceneProgress\" FROM \"Performers\"").Single().SceneProgress.Should().Be(50);
        }

        [Test]
        public void should_backfill_100_when_no_scenes_are_monitored_or_downloaded()
        {
            var db = WithMigrationTestDb(c =>
            {
                c.Insert.IntoTable("Studios").Row(new
                {
                    ForeignId = "studio-foreign-id",
                    QualityProfileId = 1,
                    RootFolderPath = "/movies",
                    SearchOnAdd = false,
                    Title = "Empty Studio",
                    CleanTitle = "emptystudio",
                    Images = "[]",
                    Monitored = false,
                    MoviesMonitored = false,
                    Status = 0,
                    TmdbId = 0,
                    MovieCount = 0,
                    SceneCount = 0,
                    TotalMovieCount = 0,
                    TotalSceneCount = 0,
                    SizeOnDisk = 0,
                    Tags = "[]"
                });

                c.Insert.IntoTable("Performers").Row(new
                {
                    ForeignId = "performer-foreign-id",
                    QualityProfileId = 1,
                    RootFolderPath = "/movies",
                    SearchOnAdd = false,
                    Name = "Empty Performer",
                    CleanName = "emptyperformer",
                    Gender = 0,
                    Status = 0,
                    Tags = "[]"
                });
            });

            db.Query<Progress321>("SELECT \"SceneProgress\" FROM \"Studios\"").Single().SceneProgress.Should().Be(100);
            db.Query<Progress321>("SELECT \"SceneProgress\" FROM \"Performers\"").Single().SceneProgress.Should().Be(100);
        }

        public class Progress321
        {
            public double SceneProgress { get; set; }
        }
    }
}
