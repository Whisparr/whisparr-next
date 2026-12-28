using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(322)]
    public class remove_movieids_custom_filters : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // movieIds filter on history/blocklist/queue/wanted was replaced by a movieTitle string filter.
            // Existing saved custom filters containing movieIds clauses can no longer be applied.
            Execute.Sql("DELETE FROM \"CustomFilters\" WHERE \"Type\" IN ('history', 'blocklist', 'queue', 'wanted.missing', 'wanted.cutoffUnmet') AND \"Filters\" LIKE '%movieIds%'");
        }
    }
}
