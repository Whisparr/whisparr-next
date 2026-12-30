using System.Collections.Generic;
using FizzWare.NBuilder;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Download
{
    [TestFixture]
    public class RejectedImportServiceFixture : CoreTest<RejectedImportService>
    {
        private TrackedDownload _trackedDownload;

        [SetUp]
        public void Setup()
        {
            _trackedDownload = Builder<TrackedDownload>.CreateNew()
                                                      .With(c => c.State = TrackedDownloadState.ImportPending)
                                                      .With(c => c.DownloadItem = Builder<DownloadClientItem>.CreateNew()
                                                          .With(d => d.Title = "Droned.1998")
                                                          .Build())
                                                      .With(c => c.RemoteMovie = new RemoteMovie
                                                      {
                                                          Release = new ReleaseInfo { IndexerId = 1 }
                                                      })
                                                      .Build();
        }

        private void GivenFailDownloads(params FailDownloads[] failDownloads)
        {
            Mocker.GetMock<ICachedIndexerSettingsProvider>()
                  .Setup(s => s.GetSettings(1))
                  .Returns(new CachedIndexerSettings { FailDownloads = new HashSet<FailDownloads>(failDownloads) });
        }

        private ImportResult ResultFor(ImportRejectionReason reason)
        {
            return new ImportResult(new ImportDecision(new LocalMovie(), new ImportRejection(reason, "Rejected")), "Rejected");
        }

        [Test]
        public void should_fail_download_for_archive_when_archives_selected()
        {
            GivenFailDownloads(FailDownloads.Archives);

            Subject.Process(_trackedDownload, ResultFor(ImportRejectionReason.ArchiveFile)).Should().BeTrue();

            _trackedDownload.State.Should().Be(TrackedDownloadState.FailedPending);
        }

        [Test]
        public void should_warn_for_archive_when_archives_not_selected()
        {
            GivenFailDownloads(FailDownloads.Executables, FailDownloads.PotentiallyDangerous);

            Subject.Process(_trackedDownload, ResultFor(ImportRejectionReason.ArchiveFile)).Should().BeTrue();

            _trackedDownload.State.Should().NotBe(TrackedDownloadState.FailedPending);
            _trackedDownload.Status.Should().Be(TrackedDownloadStatus.Warning);
        }

        [Test]
        public void should_fail_download_for_dangerous_file_when_potentially_dangerous_selected()
        {
            GivenFailDownloads(FailDownloads.PotentiallyDangerous);

            Subject.Process(_trackedDownload, ResultFor(ImportRejectionReason.DangerousFile)).Should().BeTrue();

            _trackedDownload.State.Should().Be(TrackedDownloadState.FailedPending);
        }
    }
}
