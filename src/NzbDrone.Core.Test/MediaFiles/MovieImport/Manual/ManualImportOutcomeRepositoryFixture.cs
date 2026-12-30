using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Manual
{
    [TestFixture]
    public class ManualImportOutcomeRepositoryFixture : DbTest<ManualImportOutcomeRepository, ManualImportOutcome>
    {
        [Test]
        public void should_upsert_outcomes_by_command_and_path_and_prune_by_command()
        {
            var first = new ManualImportOutcome
            {
                CommandId = 11,
                Path = "/staged/a.mp4",
                Status = ManualImportOutcomeStatus.Rejected,
                ReasonType = ImportRejectionReason.NotQualityUpgrade,
                Reason = "Not an upgrade",
                UpdatedAt = DateTime.UtcNow
            };

            Subject.Save(first);
            first.Id.Should().BeGreaterThan(0);

            var second = new ManualImportOutcome
            {
                CommandId = 11,
                Path = "/staged/b.mp4",
                Status = ManualImportOutcomeStatus.Imported,
                MovieFileId = 42,
                UpdatedAt = DateTime.UtcNow
            };

            Subject.Save(second);

            var otherCommand = new ManualImportOutcome
            {
                CommandId = 12,
                Path = "/staged/a.mp4",
                Status = ManualImportOutcomeStatus.Failed,
                ReasonType = ImportRejectionReason.InvalidFilePath,
                Reason = "Missing",
                UpdatedAt = DateTime.UtcNow
            };

            Subject.Save(otherCommand);

            Subject.GetByCommandId(11).Should().HaveCount(2);
            Subject.GetByCommandId(12).Should().ContainSingle();

            first.Status = ManualImportOutcomeStatus.Imported;
            first.ReasonType = null;
            first.Reason = null;
            Subject.Save(first);

            var updated = Subject.GetByCommandId(11).Single(o => o.Path == first.Path);
            updated.Status.Should().Be(ManualImportOutcomeStatus.Imported);
            updated.ReasonType.Should().BeNull();

            Subject.DeleteForCommands(new[] { 11 });

            Subject.GetByCommandId(11).Should().BeEmpty();
            Subject.GetByCommandId(12).Should().ContainSingle();
        }
    }
}
