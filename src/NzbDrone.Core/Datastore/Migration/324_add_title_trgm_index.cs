using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(324)]
    public class add_title_trgm_index : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Title filters use ILIKE with a parameterised wildcard pattern. A trigram
            // GIN index lets PostgreSQL serve contains/startswith/endswith on large
            // libraries via a bitmap index scan instead of a full table scan.
            // Best effort: installations without pg_trgm still work (just unindexed).
            IfDatabase(ProcessorIdConstants.PostgreSQL).Execute.Sql(@"
DO $$
BEGIN
    CREATE EXTENSION IF NOT EXISTS pg_trgm;
    CREATE INDEX IF NOT EXISTS ""IX_MovieMetadata_Title_Gin_Trgm"" ON ""MovieMetadata"" USING gin (""Title"" gin_trgm_ops);
EXCEPTION WHEN OTHERS THEN
    RAISE WARNING 'Skipping pg_trgm title index: %', SQLERRM;
END $$;");
        }
    }
}
