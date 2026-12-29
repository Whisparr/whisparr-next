using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.TorrentRss;
using NzbDrone.Core.Indexers.Torznab;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.IndexerTests
{
    [TestFixture]
    public class DefaultFailDownloadsFixture : CoreTest
    {
        [Test]
        public void should_leave_archives_opt_in_on_torrent_indexers()
        {
            Mocker.Resolve<Torznab>().DefaultFailDownloads.Should().NotContain(FailDownloads.Archives);
            Mocker.Resolve<TorrentRssIndexer>().DefaultFailDownloads.Should().NotContain(FailDownloads.Archives);
        }
    }
}
