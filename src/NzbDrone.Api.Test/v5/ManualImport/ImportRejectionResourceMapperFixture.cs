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
        public void should_map_expected_and_found_runtime_for_runtime_mismatch()
        {
            var rejection = new ImportRejection(
                ImportRejectionReason.RuntimeMismatch,
                "Runtime of 43 expected but 42.98 Found",
                RejectionType.Permanent,
                43,
                42.98);

            var resource = rejection.ToResource();

            resource.Reason.Should().Be(rejection.Message);
            resource.ReasonType.Should().Be(ImportRejectionReason.RuntimeMismatch);
            resource.Type.Should().Be(RejectionType.Permanent);
            resource.ExpectedRuntime.Should().Be(43);
            resource.FoundRuntime.Should().Be(42.98);
        }

        [Test]
        public void should_leave_runtime_fields_null_for_corrupt_file_rejection()
        {
            var rejection = new ImportRejection(
                ImportRejectionReason.CorruptFile,
                "Corrupt file detected as Media Information was not able to be extracted.");

            var resource = rejection.ToResource();

            resource.Reason.Should().Be(rejection.Message);
            resource.ReasonType.Should().Be(ImportRejectionReason.CorruptFile);
            resource.ExpectedRuntime.Should().BeNull();
            resource.FoundRuntime.Should().BeNull();
        }

        [Test]
        public void should_return_null_for_null_rejection()
        {
            ((ImportRejection)null).ToResource().Should().BeNull();
        }
    }
}
