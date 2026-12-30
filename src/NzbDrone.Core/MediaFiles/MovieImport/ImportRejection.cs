using NzbDrone.Core.DecisionEngine;

namespace NzbDrone.Core.MediaFiles.MovieImport;

public class ImportRejection : Rejection<ImportRejectionReason>
{
    public ImportRejection(
        ImportRejectionReason reason,
        string message,
        RejectionType type = RejectionType.Permanent,
        double? expectedRuntime = null,
        double? foundRuntime = null)
        : base(reason, message, type)
    {
        ExpectedRuntime = expectedRuntime;
        FoundRuntime = foundRuntime;
    }

    public double? ExpectedRuntime { get; }

    public double? FoundRuntime { get; }
}
