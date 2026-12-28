using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(323)]
    public class add_tag_json_gin_indexes : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Tag filters match JSON int arrays with @> on PostgreSQL. The expression
            // index matches WhereBuilderPostgres.ParseJsonIntListContains exactly so
            // tag-filtered paged queries on large libraries use a bitmap index scan.
            IfDatabase(ProcessorIdConstants.PostgreSQL).Execute.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_Movies_Tags_Gin\" ON \"Movies\" USING gin ((COALESCE(NULLIF(\"Tags\", 'null'), '[]')::jsonb))");
            IfDatabase(ProcessorIdConstants.PostgreSQL).Execute.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_Performers_Tags_Gin\" ON \"Performers\" USING gin ((COALESCE(NULLIF(\"Tags\", 'null'), '[]')::jsonb))");
            IfDatabase(ProcessorIdConstants.PostgreSQL).Execute.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_Studios_Tags_Gin\" ON \"Studios\" USING gin ((COALESCE(NULLIF(\"Tags\", 'null'), '[]')::jsonb))");
        }
    }
}
