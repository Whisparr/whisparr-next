using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.ImportLists.ImportExclusions;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.ImportListTests
{
    [TestFixture]
    public class ImportListExclusionRepositoryFixture : DbTest<ImportListListExclusionRepository, ImportListExclusion>
    {
        [Test]
        public void should_match_network_exclusion_by_name_ignoring_case_and_type()
        {
            Subject.Insert(new ImportListExclusion { ForeignId = "Adult Time", MovieTitle = "Adult Time", Type = ImportExclusionType.Network });
            Subject.Insert(new ImportListExclusion { ForeignId = "Other Studio", MovieTitle = "Other Studio", Type = ImportExclusionType.Studio });

            Subject.IsExcludedByName("adult time", ImportExclusionType.Network).Should().BeTrue();
            Subject.IsExcludedByName("ADULT TIME", ImportExclusionType.Network).Should().BeTrue();
            Subject.IsExcludedByName("Adult Time", ImportExclusionType.Studio).Should().BeFalse();
            Subject.IsExcludedByName("Other Studio", ImportExclusionType.Network).Should().BeFalse();
            Subject.IsExcludedByName("Unknown", ImportExclusionType.Network).Should().BeFalse();
        }
    }
}
