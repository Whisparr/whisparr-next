using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(327)]
    public class add_manual_import_outcomes : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            Create.TableForModel("ManualImportOutcomes")
                .WithColumn("CommandId").AsInt32().NotNullable().Indexed()
                .WithColumn("Path").AsString().NotNullable()
                .WithColumn("Status").AsInt32().NotNullable()
                .WithColumn("ReasonType").AsInt32().Nullable()
                .WithColumn("RejectionType").AsInt32().Nullable()
                .WithColumn("Reason").AsString().Nullable()
                .WithColumn("ExpectedRuntime").AsDouble().Nullable()
                .WithColumn("FoundRuntime").AsDouble().Nullable()
                .WithColumn("MovieFileId").AsInt32().Nullable()
                .WithColumn("UpdatedAt").AsDateTimeOffset().NotNullable();

            Create.UniqueConstraint("UX_ManualImportOutcomes_CommandId_Path")
                .OnTable("ManualImportOutcomes")
                .Columns("CommandId", "Path");
        }
    }
}
