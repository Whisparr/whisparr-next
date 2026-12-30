using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(325)]
    public class add_tpdb_id_index : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Exact-id lookups by TpdbId previously scanned the whole MovieMetadata table,
            // since 011_add_tpdb added the column without an index.
            Create.Index("IX_MovieMetadata_TpdbId")
                .OnTable("MovieMetadata")
                .OnColumn("TpdbId")
                .Ascending();
        }
    }
}
