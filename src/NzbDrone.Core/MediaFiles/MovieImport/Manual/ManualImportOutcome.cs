using System;
using System.Linq;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.DecisionEngine;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public enum ManualImportOutcomeStatus
    {
        Imported = 0,
        Rejected = 1,
        Skipped = 2,
        Failed = 3
    }

    public class ManualImportOutcome : ModelBase
    {
        public int CommandId { get; set; }
        public string Path { get; set; }
        public ManualImportOutcomeStatus Status { get; set; }
        public ImportRejectionReason? ReasonType { get; set; }
        public RejectionType? RejectionType { get; set; }
        public string Reason { get; set; }
        public double? ExpectedRuntime { get; set; }
        public double? FoundRuntime { get; set; }
        public int? MovieFileId { get; set; }
        public DateTime UpdatedAt { get; set; }

        public static ManualImportOutcome FromResult(int commandId, string path, ImportResult result)
        {
            var firstRejection = result.Rejections.FirstOrDefault() ?? result.ImportDecision.Rejections.FirstOrDefault();

            return new ManualImportOutcome
            {
                CommandId = commandId,
                Path = path,
                Status = result.Result switch
                {
                    ImportResultType.Imported => ManualImportOutcomeStatus.Imported,
                    ImportResultType.Rejected => ManualImportOutcomeStatus.Rejected,

                    // An approved decision that failed during transfer carries a synthetic rejection
                    // (ImportResult.Result remains Skipped for legacy callers).
                    _ when result.Rejections.Count > 0 => ManualImportOutcomeStatus.Rejected,
                    _ => ManualImportOutcomeStatus.Skipped
                },
                ReasonType = firstRejection?.Reason,
                RejectionType = firstRejection?.Type,
                Reason = result.Errors.FirstOrDefault() ?? firstRejection?.Message,
                ExpectedRuntime = firstRejection?.ExpectedRuntime,
                FoundRuntime = firstRejection?.FoundRuntime,
                UpdatedAt = DateTime.UtcNow
            };
        }

        public static ManualImportOutcome FromFailure(int commandId, string path, ImportRejectionReason reasonType, string reason)
        {
            return new ManualImportOutcome
            {
                CommandId = commandId,
                Path = path,
                Status = ManualImportOutcomeStatus.Failed,
                ReasonType = reasonType,
                RejectionType = DecisionEngine.RejectionType.Permanent,
                Reason = reason,
                UpdatedAt = DateTime.UtcNow
            };
        }
    }
}
