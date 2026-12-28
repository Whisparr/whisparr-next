using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.MediaFiles.MovieImport;
using Whisparr.Api.V5.ManualImport;

namespace NzbDrone.Api.Test.v5.ManualImport
{
    [TestFixture]
    public class ImportRejectionResourceMapperFixture
    {
        [Test]
        public void should_map_reason_type_along_with_message_and_type()
        {
            var rejection = new ImportRejection(
                ImportRejectionReason.NotQualityUpgrade,
                "Not an upgrade for existing movie file. Existing quality: WEBDL-1080p. New Quality Bluray-576p.",
                RejectionType.Permanent);

            var resource = rejection.ToResource();

            resource.Reason.Should().Be(rejection.Message);
            resource.ReasonType.Should().Be(ImportRejectionReason.NotQualityUpgrade);
            resource.Type.Should().Be(RejectionType.Permanent);
        }

        [Test]
        public void should_return_null_for_null_rejection()
        {
            ((ImportRejection)null).ToResource().Should().BeNull();
        }
    }
}
