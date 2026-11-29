using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(319)]
    public class add_scheduled_task_timeslot : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Optional daily start time (UTC, "HH:mm"). Null = interval scheduling.
            Alter.Table("ScheduledTasks").AddColumn("StartTime").AsString().Nullable();

            // Optional run window (UTC, "HH:mm"). Both or neither.
            Alter.Table("ScheduledTasks").AddColumn("WindowStart").AsString().Nullable();
            Alter.Table("ScheduledTasks").AddColumn("WindowEnd").AsString().Nullable();
        }
    }
}
