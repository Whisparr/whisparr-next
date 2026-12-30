using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Localization;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Aggregation;
using NzbDrone.Core.MediaFiles.MovieImport.Manual;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.ProgressMessaging;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.MediaFiles.MovieImport.Manual
{
    [TestFixture]
    public class ManualImportObservableFixture : CoreTest<ManualImportService>
    {
        private static readonly string Folder = @"C:\Test\Staged".AsOsAgnostic();
        private static readonly string TargetRoot = @"C:\Test\Library".AsOsAgnostic();
        private static readonly string TargetMount = @"C:\Test".AsOsAgnostic();

        private readonly List<ManualImportOutcome> _savedOutcomes = new List<ManualImportOutcome>();

        [SetUp]
        public void Setup()
        {
            _savedOutcomes.Clear();

            Mocker.GetMock<IManualImportOutcomeRepository>()
                  .Setup(s => s.Save(It.IsAny<ManualImportOutcome>()))
                  .Callback<ManualImportOutcome>(o => _savedOutcomes.Add(o));

            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
                  .Returns<string, Dictionary<string, object>>((phrase, tokens) => $"{phrase}: {string.Join(", ", tokens.Values)}");

            Mocker.GetMock<IMovieService>()
                  .Setup(s => s.GetMovie(It.IsAny<int>()))
                  .Returns(GivenMovie());
            Mocker.GetMock<ISceneFolderLayout>()
                  .Setup(s => s.GetItemsInFolder(It.IsAny<string>()))
                  .Returns(new List<MoviePathEntry>());

            ProgressMessageContext.CommandModel = new CommandModel
            {
                Id = 42,
                Body = new ManualImportCommand()
            };
        }

        [TearDown]
        public void TearDown()
        {
            ProgressMessageContext.CommandModel = null;
        }

        [Test]
        public void execute_records_imported_and_rejected_outcomes_with_reason_type()
        {
            var movie = GivenMovie();
            var a = Path.Combine(Folder, "a.mp4");
            var b = Path.Combine(Folder, "b.mp4");
            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) =>
                      Path.GetFileName(d[0].LocalMovie.Path) == "a.mp4"
                          ? new List<ImportResult> { new ImportResult(d[0]) }
                          : new List<ImportResult>
                          {
                              new ImportResult(d[0],
                                  new[] { new ImportRejection(ImportRejectionReason.NotQualityUpgrade, "Not an upgrade", expectedRuntime: 43, foundRuntime: 28.25) },
                                  "Not an upgrade")
                          });

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Auto,
                Files = new List<ManualImportFile>
                {
                    new() { Path = a, MovieId = movie.Id },
                    new() { Path = b, MovieId = movie.Id }
                }
            });

            _savedOutcomes.Should().HaveCount(2);
            _savedOutcomes.Single(o => o.Path == a).Status.Should().Be(ManualImportOutcomeStatus.Imported);
            _savedOutcomes.Single(o => o.Path == b).Should().BeEquivalentTo(new
            {
                Status = ManualImportOutcomeStatus.Rejected,
                ReasonType = ImportRejectionReason.NotQualityUpgrade,
                Reason = "Not an upgrade",
                ExpectedRuntime = 43,
                FoundRuntime = 28.25
            });
            Mocker.GetMock<IReportCommandProgress>().Verify(s => s.Report("Importing", 2, 2, 100), Times.Once());
        }

        [Test]
        public void execute_records_failure_for_missing_file_and_invalid_target_root()
        {
            var movie = GivenMovie();
            var missing = Path.Combine(Folder, "missing.mp4");
            var invalid = Path.Combine(Folder, "invalid.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(invalid)).Returns(true);
            Mocker.GetMock<IRootFolderService>().Setup(s => s.All()).Returns(new List<RootFolder>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = missing, MovieId = movie.Id },
                    new() { Path = invalid, MovieId = movie.Id, TargetRootFolder = TargetRoot }
                }
            });

            _savedOutcomes.Should().HaveCount(2);
            _savedOutcomes.Single(o => o.Path == missing).Should().BeEquivalentTo(new
            {
                Status = ManualImportOutcomeStatus.Failed,
                ReasonType = ImportRejectionReason.InvalidFilePath
            });
            _savedOutcomes.Single(o => o.Path == invalid).Should().BeEquivalentTo(new
            {
                Status = ManualImportOutcomeStatus.Failed,
                ReasonType = ImportRejectionReason.InvalidFilePath
            });

            Mocker.GetMock<IImportApprovedMovie>()
                  .Verify(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()), Times.Never());
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public void execute_resolves_target_disk_to_configured_root_without_mutating_movie()
        {
            var movie = GivenMovie();
            var path = Path.Combine(Folder, "a.mp4");
            List<ImportDecision> decisions = null;

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(path)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetMount(TargetRoot))
                  .Returns(GivenMount(TargetMount));
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new() { Path = TargetRoot } });
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) => decisions = d)
                  .Returns(new List<ImportResult>());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = path, MovieId = movie.Id, TargetDisk = TargetMount }
                }
            });

            decisions.Should().ContainSingle();
            decisions[0].LocalMovie.TargetRootFolderPath.Should().Be(TargetRoot);
            movie.Path.Should().Be(Folder);
        }

        [Test]
        public void execute_rejects_ambiguous_target_disk()
        {
            var movie = GivenMovie();
            var path = Path.Combine(Folder, "a.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(path)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetMount(It.IsAny<string>()))
                  .Returns(GivenMount(TargetMount));
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new() { Path = TargetRoot }, new() { Path = Folder } });

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = path, MovieId = movie.Id, TargetDisk = TargetMount }
                }
            });

            _savedOutcomes.Should().ContainSingle();
            _savedOutcomes[0].Status.Should().Be(ManualImportOutcomeStatus.Failed);
            _savedOutcomes[0].ReasonType.Should().Be(ImportRejectionReason.InvalidFilePath);
            _savedOutcomes[0].Reason.Should().Contain("ManualImportTargetDiskAmbiguous");
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void scan_returns_bounded_keyset_pages_in_ordinal_path_order()
        {
            GivenScannableFiles("c.mp4", "a.mp4", "b.mp4");

            var first = Subject.ScanMediaFiles(Folder, null, null, true, 2, 0, null);

            first.Items.Select(i => Path.GetFileName(i.Path)).Should().Equal("a.mp4", "b.mp4");
            first.HasMore.Should().BeTrue();
            first.Truncated.Should().BeTrue();
            first.NextCursor.Should().NotBeNullOrWhiteSpace();

            var cursor = ManualImportScanCursor.Decode(first.NextCursor, Folder);
            cursor.LastPath.Should().Be(Path.Combine(Folder, "b.mp4"));

            var second = Subject.ScanMediaFiles(Folder, null, null, true, 2, 0, first.NextCursor);

            second.Items.Select(i => Path.GetFileName(i.Path)).Should().Equal("c.mp4");
            second.HasMore.Should().BeFalse();
            second.NextCursor.Should().BeNull();
        }

        [Test]
        public void scan_respects_max_size_budget_and_always_returns_one_file()
        {
            GivenScannableFiles("a.mp4", "b.mp4", "c.mp4");
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFileSize(It.IsAny<string>()))
                  .Returns(600L * 1024 * 1024);

            var page = Subject.ScanMediaFiles(Folder, null, null, true, 10, 700, null);

            page.Items.Should().ContainSingle();
            page.ReturnedBytes.Should().Be(600L * 1024 * 1024);
            page.HasMore.Should().BeTrue();
        }

        [Test]
        public void scan_rejects_cursor_from_another_folder()
        {
            GivenScannableFiles("a.mp4");
            var cursor = ManualImportScanCursor.Encode(@"C:\Test\Other".AsOsAgnostic(), Path.Combine(Folder, "a.mp4"));

            Assert.Throws<BadRequestException>(() => Subject.ScanMediaFiles(Folder, null, null, true, 10, 0, cursor));
        }

        [Test]
        public void execute_rejects_target_root_and_disk_mismatch()
        {
            var movie = GivenMovie();
            var path = Path.Combine(Folder, "a.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(path)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetMount(TargetRoot)).Returns(GivenMount(TargetMount));
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new() { Path = TargetRoot } });

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = path, MovieId = movie.Id, TargetRootFolder = TargetRoot, TargetDisk = @"C:\Other".AsOsAgnostic() }
                }
            });

            _savedOutcomes.Should().ContainSingle();
            _savedOutcomes[0].Status.Should().Be(ManualImportOutcomeStatus.Failed);
            _savedOutcomes[0].ReasonType.Should().Be(ImportRejectionReason.InvalidFilePath);
            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void get_targets_uses_mount_volume_label_for_nested_root()
        {
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new() { Path = TargetRoot } });
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetMount(TargetRoot))
                  .Returns(Mock.Of<IMount>(m => m.RootDirectory == TargetMount && m.VolumeLabel == "sdb"));

            var targets = Subject.GetTargets();

            targets.RootFolders.Should().ContainSingle(r => r.Label == "sdb");
            targets.Disks.Should().ContainSingle(d => d.Label == "sdb");
        }

        [Test]
        public void get_targets_reports_root_folders_and_distinct_disks()
        {
            Mocker.GetMock<IRootFolderService>()
                  .Setup(s => s.All())
                  .Returns(new List<RootFolder> { new() { Path = TargetRoot }, new() { Path = Folder } });
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetMount(It.IsAny<string>()))
                  .Returns(GivenMount(TargetMount));
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetAvailableSpace(It.IsAny<string>()))
                  .Returns(1024L);

            var targets = Subject.GetTargets();

            targets.RootFolders.Should().HaveCount(2);
            targets.Disks.Should().ContainSingle();
            targets.Disks[0].Mount.Should().Be(TargetMount);
            targets.RootFolders[0].FreeSpace.Should().Be(1024L);
        }

        [Test]
        public void execute_persists_updated_movie_path_after_target_root_import()
        {
            var movie = GivenMovie();
            var path = Path.Combine(Folder, "a.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(path)).Returns(true);
            Mocker.GetMock<IRootFolderService>().Setup(s => s.All()).Returns(new List<RootFolder> { new() { Path = TargetRoot } });
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Callback<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) =>
                  {
                      d[0].LocalMovie.Movie.Path = Path.Combine(TargetRoot, "Scene");
                      d[0].LocalMovie.Movie.RootFolderPath = TargetRoot;
                  })
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) =>
                      d.Select(x => new ImportResult(x)).ToList());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = path, MovieId = movie.Id, TargetRootFolder = TargetRoot }
                }
            });

            Mocker.GetMock<IMovieService>()
                  .Verify(s => s.UpdateMovie(It.Is<Movie>(m =>
                      m.Path == Path.Combine(TargetRoot, "Scene") && m.RootFolderPath == TargetRoot)),
                      Times.Once());
        }

        [Test]
        public void execute_rejects_conflicting_target_roots_for_one_movie()
        {
            var movie = GivenMovie();
            var a = Path.Combine(Folder, "a.mp4");
            var b = Path.Combine(Folder, "b.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IRootFolderService>().Setup(s => s.All()).Returns(new List<RootFolder>
            {
                new() { Path = TargetRoot },
                new() { Path = Folder }
            });
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = a, MovieId = movie.Id, TargetRootFolder = TargetRoot },
                    new() { Path = b, MovieId = movie.Id, TargetRootFolder = Folder }
                }
            });

            _savedOutcomes.Should().HaveCount(2);
            _savedOutcomes.Should().OnlyContain(o => o.Status == ManualImportOutcomeStatus.Failed && o.ReasonType == ImportRejectionReason.InvalidFilePath);
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public void execute_records_one_outcome_for_duplicate_input_paths()
        {
            var movie = GivenMovie();
            var path = Path.Combine(Folder, "a.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Returns<List<ImportDecision>, bool, DownloadClientItem, ImportMode>((d, _, _, _) =>
                      d.Select(x => new ImportResult(x)).ToList());

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = path, MovieId = movie.Id },
                    new() { Path = path, MovieId = movie.Id }
                }
            });

            _savedOutcomes.Should().ContainSingle();
            Mocker.GetMock<IReportCommandProgress>().Verify(s => s.Report("Importing", 1, 1, 100), Times.Once());
        }

        [Test]
        public void execute_records_failure_when_import_batch_throws()
        {
            var movie = GivenMovie();
            var a = Path.Combine(Folder, "a.mp4");
            var b = Path.Combine(Folder, "b.mp4");

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FileExists(It.IsAny<string>())).Returns(true);
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
            Mocker.GetMock<IImportApprovedMovie>()
                  .Setup(s => s.Import(It.IsAny<List<ImportDecision>>(), It.IsAny<bool>(), It.IsAny<DownloadClientItem>(), It.IsAny<ImportMode>()))
                  .Throws(new IOException("disk vanished"));

            Subject.Execute(new ManualImportCommand
            {
                ImportMode = ImportMode.Move,
                Files = new List<ManualImportFile>
                {
                    new() { Path = a, MovieId = movie.Id },
                    new() { Path = b, MovieId = movie.Id }
                }
            });

            _savedOutcomes.Should().HaveCount(2);
            _savedOutcomes.Should().OnlyContain(o => o.Status == ManualImportOutcomeStatus.Failed && o.ReasonType == ImportRejectionReason.Error);
            Mocker.GetMock<IReportCommandProgress>().Verify(s => s.Report("Importing", 2, 2, 100), Times.Once());
            ExceptionVerification.ExpectedWarns(2);
        }

        [Test]
        public void scan_returns_empty_page_when_all_file_sizes_fail()
        {
            GivenScannableFiles("a.mp4");
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.GetFileSize(It.IsAny<string>()))
                  .Throws(new IOException("unreadable"));

            var page = Subject.ScanMediaFiles(Folder, null, null, true, 10, 0, null);

            page.Items.Should().BeEmpty();
            page.HasMore.Should().BeFalse();
            page.NextCursor.Should().BeNull();
        }

        private static Movie GivenMovie()
        {
            return new Movie { Id = 7, Path = Folder };
        }

        private static IMount GivenMount(string rootDirectory)
        {
            return Mock.Of<IMount>(m => m.RootDirectory == rootDirectory);
        }

        private void GivenScannableFiles(params string[] names)
        {
            var files = names.Select(n => Path.Combine(Folder, n)).OrderBy(f => f, StringComparer.Ordinal).ToArray();

            Mocker.GetMock<IDiskProvider>().Setup(s => s.FolderExists(Folder)).Returns(true);
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetDirectories(Folder)).Returns(Array.Empty<string>());
            Mocker.GetMock<IDiskProvider>().Setup(s => s.GetFileSize(It.IsAny<string>())).Returns(1024L);
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.FilterPaths(Folder, It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()))
                  .Returns<string, IEnumerable<string>, bool>((_, paths, _) => paths.ToList());
            Mocker.GetMock<IDiskScanService>()
                  .Setup(s => s.GetVideoFiles(Folder, false))
                  .Returns(files);
            Mocker.GetMock<IParsingService>().Setup(s => s.GetMovie(It.IsAny<string>())).Returns((Movie)null);
            Mocker.GetMock<IMakeImportDecision>()
                  .Setup(s => s.GetImportDecisions(It.IsAny<List<string>>(), It.IsAny<Movie>(), It.IsAny<DownloadClientItem>(), It.IsAny<ParsedMovieInfo>(), It.IsAny<bool>(), It.IsAny<bool>()))
                  .Returns(new List<ImportDecision>());
            Mocker.GetMock<IAggregationService>()
                  .Setup(s => s.Augment(It.IsAny<LocalMovie>(), It.IsAny<DownloadClientItem>()))
                  .Returns<LocalMovie, DownloadClientItem>((lm, _) => lm);
        }
    }
}
