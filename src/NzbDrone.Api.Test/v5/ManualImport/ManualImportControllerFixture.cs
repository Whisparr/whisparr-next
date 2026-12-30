using System.Collections.Generic;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.ManualImport;
using Whisparr.Http.REST;

namespace NzbDrone.Api.Test.v5.ManualImport
{
    [TestFixture]
    public class ManualImportControllerFixture : TestBase<ManualImportController>
    {
        [Test]
        public void get_outcomes_maps_status_counts_and_reason_type()
        {
            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Get(42))
                  .Returns(new CommandModel
                  {
                      Id = 42,
                      Status = CommandStatus.Completed,
                      Body = new ManualImportCommand
                      {
                          Files = new List<ManualImportFile>
                          {
                              new() { Path = "/a.mp4" },
                              new() { Path = "/b.mp4" },
                              new() { Path = "/c.mp4" },
                              new() { Path = "/c.mp4" }
                          }
                      }
                  });

            Mocker.GetMock<IManualImportOutcomeRepository>()
                  .Setup(s => s.GetByCommandId(42))
                  .Returns(new List<ManualImportOutcome>
                  {
                      new() { CommandId = 42, Path = "/a.mp4", Status = ManualImportOutcomeStatus.Imported, MovieFileId = 9 },
                      new() { CommandId = 42, Path = "/b.mp4", Status = ManualImportOutcomeStatus.Rejected, ReasonType = ImportRejectionReason.NotQualityUpgrade, Reason = "Not an upgrade", RejectionType = RejectionType.Permanent, ExpectedRuntime = 43, FoundRuntime = 28.25 },
                      new() { CommandId = 42, Path = "/c.mp4", Status = ManualImportOutcomeStatus.Failed, ReasonType = ImportRejectionReason.InvalidFilePath, Reason = "Missing" }
                  });

            var result = Subject.GetOutcomes(42);

            result.Status.Should().Be("completed");
            result.Total.Should().Be(3);
            result.Processed.Should().Be(3);
            result.Imported.Should().Be(1);
            result.Rejected.Should().Be(1);
            result.Failed.Should().Be(1);
            result.Files.Should().HaveCount(3);
            result.Files[1].ReasonType.Should().Be(ImportRejectionReason.NotQualityUpgrade);
            result.Files[1].Type.Should().Be(RejectionType.Permanent);
            result.Files[1].ExpectedRuntime.Should().Be(43);
            result.Files[1].FoundRuntime.Should().Be(28.25);
            result.Files[0].MovieFileId.Should().Be(9);
        }

        [Test]
        public void get_outcomes_requires_command_id()
        {
            Assert.Throws<BadRequestException>(() => Subject.GetOutcomes(0));
        }

        [Test]
        public void get_outcomes_handles_pruned_command()
        {
            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Get(99))
                  .Throws(new ModelNotFoundException(typeof(CommandModel), 99));
            Mocker.GetMock<IManualImportOutcomeRepository>()
                  .Setup(s => s.GetByCommandId(99))
                  .Returns(new List<ManualImportOutcome>
                  {
                      new() { CommandId = 99, Path = "/a.mp4", Status = ManualImportOutcomeStatus.Imported }
                  });

            var result = Subject.GetOutcomes(99);

            result.Status.Should().Be("unknown");
            result.Processed.Should().Be(1);
            result.Imported.Should().Be(1);
        }

        [Test]
        public void scan_returns_bounded_envelope()
        {
            Mocker.GetMock<IManualImportService>()
                  .Setup(s => s.ScanMediaFiles("/staged", null, null, true, 2, 700, "cursor"))
                  .Returns(new ManualImportScanResult
                  {
                      Items = new List<ManualImportItem> { new() { Path = "/staged/a.mp4" } },
                      NextCursor = "next",
                      HasMore = true,
                      Truncated = true,
                      ReturnedBytes = 1024
                  });

            var result = Subject.ScanMediaFiles("/staged", null, null, null, true, 2, 700, "cursor");

            result.Items.Should().ContainSingle();
            result.NextCursor.Should().Be("next");
            result.HasMore.Should().BeTrue();
            result.Truncated.Should().BeTrue();
            result.ReturnedBytes.Should().Be(1024);
        }

        [Test]
        public void scan_rejects_multiple_download_ids()
        {
            Assert.Throws<BadRequestException>(() => Subject.ScanMediaFiles(null, "a", new[] { "b" }, null, true, 10, 0, null));
        }

        [Test]
        public void get_targets_maps_root_folders_and_disks()
        {
            Mocker.GetMock<IManualImportService>()
                  .Setup(s => s.GetTargets())
                  .Returns(new ManualImportTargets
                  {
                      RootFolders = new List<ManualImportTargetRoot> { new() { Path = "/library", Disk = "/", Label = "sdb", FreeSpace = 100 } },
                      Disks = new List<ManualImportTargetDisk> { new() { Mount = "/", Label = "sdb", FreeSpace = 100 } }
                  });

            var result = Subject.GetTargets();

            result.RootFolders.Should().ContainSingle(r => r.Path == "/library" && r.Disk == "/" && r.Label == "sdb");
            result.Disks.Should().ContainSingle(d => d.Mount == "/" && d.Label == "sdb");
        }

        [Test]
        public void reprocess_passes_target_fields()
        {
            Mocker.GetMock<IManualImportService>()
                  .Setup(s => s.ReprocessItem("/staged/a.mp4", null, 7, null, null, null, 0, null, "/library", "/"))
                  .Returns(new ManualImportItem { Path = "/staged/a.mp4", TargetRootFolder = "/library", TargetDisk = "/" });

            var result = Subject.ReprocessItems(new List<ManualImportReprocessResource>
            {
                new() { Path = "/staged/a.mp4", MovieId = 7, TargetRootFolder = "/library", TargetDisk = "/" }
            });

            result.Should().ContainSingle();
            result[0].TargetRootFolder.Should().Be("/library");
            Mocker.GetMock<IManualImportService>()
                  .Verify(s => s.ReprocessItem("/staged/a.mp4", null, 7, null, null, null, 0, null, "/library", "/"), Times.Once());
        }
    }
}
