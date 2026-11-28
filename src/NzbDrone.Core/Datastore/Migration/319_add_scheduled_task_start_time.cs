using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(319)]
    public class add_scheduled_task_start_time : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Optional daily start time (UTC, "HH:mm"). Null = interval scheduling.
            Alter.Table("ScheduledTasks").AddColumn("StartTime").AsString().Nullable();
        }
    }
}
