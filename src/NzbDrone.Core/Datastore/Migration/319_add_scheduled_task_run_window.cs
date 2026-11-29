using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(319)]
    public class add_scheduled_task_run_window : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Optional run window (UTC, "HH:mm"). Both or neither.
            Alter.Table("ScheduledTasks").AddColumn("WindowStart").AsString().Nullable();
            Alter.Table("ScheduledTasks").AddColumn("WindowEnd").AsString().Nullable();
        }
    }
}
