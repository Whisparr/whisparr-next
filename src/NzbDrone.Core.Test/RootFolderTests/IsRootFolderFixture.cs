using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.RootFolderTests
{
    [TestFixture]
    public class IsRootFolderFixture : CoreTest<RootFolderService>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderExists(It.IsAny<string>()))
                  .Returns(true);

            Mocker.GetMock<IDiskProvider>()
                  .Setup(s => s.FolderWritable(It.IsAny<string>()))
                  .Returns(true);
        }

        [Test]
        public void should_reuse_root_paths_until_a_root_folder_is_removed()
        {
            var rootPath = @"C:\media".AsOsAgnostic();
            var roots = new List<RootFolder> { new RootFolder { Path = rootPath } };
            var repository = Mocker.GetMock<IRootFolderRepository>();
            repository.Setup(s => s.All()).Returns(() => roots.ToList());
            repository.Setup(s => s.Delete(1)).Callback(() => roots.Clear());

            Subject.IsRootFolder(rootPath).Should().BeTrue();
            Subject.IsRootFolder(Path.Combine(rootPath, "scene")).Should().BeFalse();

            Subject.Remove(1);

            Subject.IsRootFolder(rootPath).Should().BeFalse();
            repository.Verify(s => s.All(), Times.Exactly(2));
        }

        [Test]
        public void should_reuse_root_paths_until_a_root_folder_is_added()
        {
            var rootPath = @"C:\media".AsOsAgnostic();
            var roots = new List<RootFolder>();
            var repository = Mocker.GetMock<IRootFolderRepository>();
            repository.Setup(s => s.All()).Returns(() => roots.ToList());
            repository.Setup(s => s.Insert(It.IsAny<RootFolder>())).Callback<RootFolder>(r => roots.Add(r));

            Subject.IsRootFolder(rootPath).Should().BeFalse();
            Subject.IsRootFolder(Path.Combine(rootPath, "scene")).Should().BeFalse();

            Subject.Add(new RootFolder { Path = rootPath });

            Subject.IsRootFolder(rootPath).Should().BeTrue();
            repository.Verify(s => s.All(), Times.Exactly(3));
        }
    }
}
