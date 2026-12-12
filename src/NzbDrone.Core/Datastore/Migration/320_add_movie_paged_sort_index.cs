using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(320)]
    public class add_movie_paged_sort_index : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Serves a sortTitle sort combined with an ItemType filter, the most common
            // index-page case. The single-column ItemType indexes from 024 cover other
            // sort keys; this composite lets that sort scan in order instead of sorting.
            Create.Index("IX_MovieMetadata_ItemType_SortTitle_ReleaseDate_StudioTitle")
                .OnTable("MovieMetadata")
                .OnColumn("ItemType").Ascending()
                .OnColumn("SortTitle").Ascending()
                .OnColumn("ReleaseDate").Ascending()
                .OnColumn("StudioTitle").Ascending();
        }
    }
}
