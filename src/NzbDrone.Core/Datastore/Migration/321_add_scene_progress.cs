using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;
using NzbDrone.Core.Movies;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(321)]
    public class add_scene_progress : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Alter.Table("Studios")
                .AddColumn("SceneProgress").AsDouble().WithDefaultValue(0);

            Alter.Table("Performers")
                .AddColumn("SceneProgress").AsDouble().WithDefaultValue(0);

            var sceneType = (int)ItemType.Scene;

            IfDatabase(ProcessorIdConstants.SQLite).Execute.Sql($@"
                UPDATE ""Studios"" SET ""SceneProgress"" = COALESCE((
                    SELECT CASE
                        WHEN COALESCE(SUM(CASE WHEN m.""Monitored"" = 1 OR m.""MovieFileId"" > 0 THEN 1 ELSE 0 END), 0) = 0 THEN 100.0
                        ELSE SUM(CASE WHEN m.""MovieFileId"" > 0 THEN 1 ELSE 0 END) * 100.0
                             / SUM(CASE WHEN m.""Monitored"" = 1 OR m.""MovieFileId"" > 0 THEN 1 ELSE 0 END)
                    END
                    FROM ""Movies"" m
                    INNER JOIN ""MovieMetadata"" mm ON m.""MovieMetadataId"" = mm.""Id""
                    WHERE mm.""ItemType"" = {sceneType} AND mm.""StudioForeignId"" = ""Studios"".""ForeignId""
                ), 100.0);

                CREATE TEMP TABLE ""SceneProgress321"" AS
                    SELECT p.""value"" AS ""PerformerForeignId"",
                           SUM(CASE WHEN m.""MovieFileId"" > 0 THEN 1 ELSE 0 END) AS ""Downloaded"",
                           SUM(CASE WHEN m.""Monitored"" = 1 OR m.""MovieFileId"" > 0 THEN 1 ELSE 0 END) AS ""Wanted""
                    FROM ""Movies"" m
                    INNER JOIN ""MovieMetadata"" mm ON m.""MovieMetadataId"" = mm.""Id""
                    CROSS JOIN json_each(COALESCE(mm.""PerformerForeignIds"", '[]')) AS p
                    WHERE mm.""ItemType"" = {sceneType}
                    GROUP BY p.""value"";

                CREATE INDEX temp.""IX_SceneProgress321"" ON ""SceneProgress321"" (""PerformerForeignId"");

                UPDATE ""Performers"" SET ""SceneProgress"" = COALESCE((
                    SELECT CASE WHEN ""Wanted"" = 0 THEN 100.0 ELSE ""Downloaded"" * 100.0 / ""Wanted"" END
                    FROM ""SceneProgress321"" WHERE ""PerformerForeignId"" = ""Performers"".""ForeignId""), 100.0);

                DROP TABLE ""SceneProgress321"";");

            IfDatabase(ProcessorIdConstants.PostgreSQL).Execute.Sql($@"
                UPDATE ""Studios"" SET ""SceneProgress"" = COALESCE((
                    SELECT CASE
                        WHEN COALESCE(SUM(CASE WHEN m.""Monitored"" = true OR m.""MovieFileId"" > 0 THEN 1 ELSE 0 END), 0) = 0 THEN 100.0
                        ELSE SUM(CASE WHEN m.""MovieFileId"" > 0 THEN 1 ELSE 0 END) * 100.0
                             / SUM(CASE WHEN m.""Monitored"" = true OR m.""MovieFileId"" > 0 THEN 1 ELSE 0 END)
                    END
                    FROM ""Movies"" m
                    INNER JOIN ""MovieMetadata"" mm ON m.""MovieMetadataId"" = mm.""Id""
                    WHERE mm.""ItemType"" = {sceneType} AND mm.""StudioForeignId"" = ""Studios"".""ForeignId""
                ), 100.0);

                UPDATE ""Performers"" SET ""SceneProgress"" = 100.0;

                UPDATE ""Performers"" SET ""SceneProgress"" =
                    CASE WHEN a.""Wanted"" = 0 THEN 100.0 ELSE a.""Downloaded"" * 100.0 / a.""Wanted"" END
                FROM (
                    SELECT p.""value"" AS ""PerformerForeignId"",
                           SUM(CASE WHEN m.""MovieFileId"" > 0 THEN 1 ELSE 0 END) AS ""Downloaded"",
                           SUM(CASE WHEN m.""Monitored"" = true OR m.""MovieFileId"" > 0 THEN 1 ELSE 0 END) AS ""Wanted""
                    FROM ""Movies"" m
                    INNER JOIN ""MovieMetadata"" mm ON m.""MovieMetadataId"" = mm.""Id""
                    CROSS JOIN json_array_elements_text(COALESCE(mm.""PerformerForeignIds"", '[]')::json) AS p(""value"")
                    WHERE mm.""ItemType"" = {sceneType}
                    GROUP BY p.""value""
                ) a
                WHERE a.""PerformerForeignId"" = ""Performers"".""ForeignId"";");
        }
    }
}
