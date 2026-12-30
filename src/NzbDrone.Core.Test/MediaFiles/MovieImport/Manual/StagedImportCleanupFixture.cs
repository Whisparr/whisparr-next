using System;
using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Housekeeping.Housekeepers;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Manual
{
    [TestFixture]
    public class StagedImportCleanupFixture : CoreTest<StagedImportCleanupHandler>
    {
        private string _rootPath;
        private string _stagingRoot;
        private string _batchDir;
        private string _stagedFile;

        [SetUp]
        public void SetUp()
        {
            _rootPath = @"C:\Media".AsOsAgnostic();
            _stagingRoot = Path.Combine(_rootPath, StagedImportPaths.StagingFolderName);
            _batchDir = Path.Combine(_stagingRoot, "11111111111111111111111111111111");
            _stagedFile = Path.Combine(_batchDir, "scene.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(_batchDir)).Returns(true);
        }

        [Test]
        public void should_clean_staged_batch_after_manual_import_command_executes()
        {
            var command = new CommandModel
            {
                Id = 5,
                Body = new ManualImportCommand
                {
                    Files = new List<ManualImportFile> { new() { Path = _stagedFile, MovieId = 7 } }
                }
            };

            Subject.HandleAsync(new CommandExecutedEvent(command));

            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(_batchDir, true), Times.Once());
        }

        [Test]
        public void should_not_delete_non_staged_files_on_command_execution()
        {
            var command = new CommandModel
            {
                Id = 5,
                Body = new ManualImportCommand
                {
                    Files = new List<ManualImportFile> { new() { Path = Path.Combine(_rootPath, "scene.mp4"), MovieId = 7 } }
                }
            };

            Subject.HandleAsync(new CommandExecutedEvent(command));

            Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(It.IsAny<string>(), true), Times.Never());
        }

        [Test]
        public void should_only_recognize_staging_directories_owned_by_the_flow()
        {
            var root = Path.Combine(_rootPath, StagedImportPaths.StagingFolderName, "11111111111111111111111111111111");

            StagedImportPaths.GetStagingRoot(Path.Combine(root, "scene.mp4")).Should().Be(root);
            StagedImportPaths.GetStagingRoot(Path.Combine(_rootPath, "scene.mp4")).Should().BeNull();
            StagedImportPaths.GetStagingRoot(Path.Combine(_rootPath, StagedImportPaths.StagingFolderName, "not-a-guid", "scene.mp4")).Should().BeNull();
            StagedImportPaths.GetStagingRoot(null).Should().BeNull();
        }

        [Test]
        public void should_clean_stale_staged_batches_only()
        {
            var temp = Directory.CreateTempSubdirectory("staged-import-cleanup-");

            try
            {
                var stagingRoot = Path.Combine(temp.FullName, StagedImportPaths.StagingFolderName);
                var staleDir = Directory.CreateDirectory(Path.Combine(stagingRoot, "11111111111111111111111111111111"));
                var freshDir = Directory.CreateDirectory(Path.Combine(stagingRoot, "22222222222222222222222222222222"));
                Directory.SetLastWriteTimeUtc(staleDir.FullName, DateTime.UtcNow.AddDays(-2));
                Directory.SetLastWriteTimeUtc(freshDir.FullName, DateTime.UtcNow);

                Mocker.GetMock<IRootFolderService>()
                      .Setup(s => s.All())
                      .Returns(new List<RootFolder> { new() { Id = 1, Path = temp.FullName } });
                Mocker.GetMock<IDiskProvider>()
                      .Setup(s => s.FolderExists(stagingRoot))
                      .Returns(true);
                Mocker.GetMock<IDiskProvider>()
                      .Setup(s => s.GetDirectoryInfos(stagingRoot))
                      .Returns(new List<DirectoryInfo> { new(staleDir.FullName), new(freshDir.FullName) });

                var housekeeper = new CleanupStaleStagedImports(Mocker.Resolve<IDiskProvider>(), Mocker.Resolve<IRootFolderService>(), Mocker.Resolve<NLog.Logger>());
                housekeeper.Clean();

                Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(staleDir.FullName, true), Times.Once());
                Mocker.GetMock<IDiskProvider>().Verify(s => s.DeleteFolder(freshDir.FullName, true), Times.Never());
            }
            finally
            {
                temp.Delete(true);
            }
        }
    }
}
