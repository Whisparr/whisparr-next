using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(319)]
    public class add_scheduled_task_run_window : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // User interval override in minutes. Null means the shipped default.
            Alter.Table("ScheduledTasks").AddColumn("CustomInterval").AsInt32().Nullable();

            // Optional run window (server local time, "HH:mm"). Both or neither.
            Alter.Table("ScheduledTasks").AddColumn("WindowStart").AsString().Nullable();
            Alter.Table("ScheduledTasks").AddColumn("WindowEnd").AsString().Nullable();

            // Replaced by CustomInterval plus the shipped defaults.
            Delete.Column("Interval").FromTable("ScheduledTasks");
        }
    }
}
