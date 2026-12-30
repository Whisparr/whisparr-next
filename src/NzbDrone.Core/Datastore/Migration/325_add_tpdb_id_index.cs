using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(325, TransactionBehavior.None)]
    public class add_tpdb_id_index : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Exact-id lookups by TpdbId previously scanned the whole MovieMetadata table,
            // since 011_add_tpdb added the column without an index. TransactionBehavior.None
            // lets PostgreSQL build the index CONCURRENTLY on large libraries.
            IfDatabase(ProcessorIdConstants.PostgreSQL).Execute.Sql(
                "CREATE INDEX CONCURRENTLY IF NOT EXISTS \"IX_MovieMetadata_TpdbId\" ON \"MovieMetadata\" (\"TpdbId\");");

            IfDatabase(ProcessorIdConstants.SQLite).Execute.Sql(
                "CREATE INDEX IF NOT EXISTS \"IX_MovieMetadata_TpdbId\" ON \"MovieMetadata\" (\"TpdbId\");");
        }
    }
}
