using System.Collections.Generic;
using System.Linq;
using NzbDrone.Common.EnsureThat;

namespace NzbDrone.Core.MediaFiles.MovieImport
{
    public class ImportResult
    {
        public ImportDecision ImportDecision { get; private set; }
        public List<string> Errors { get; private set; }
        public List<ImportRejection> Rejections { get; private set; } = new List<ImportRejection>();

        public ImportResultType Result
        {
            get
            {
                if (Errors.Any())
                {
                    if (ImportDecision.Approved)
                    {
                        return ImportResultType.Skipped;
                    }

                    return ImportResultType.Rejected;
                }

                return ImportResultType.Imported;
            }
        }

        public ImportResult(ImportDecision importDecision, params string[] errors)
        {
            Ensure.That(importDecision, () => importDecision).IsNotNull();

            ImportDecision = importDecision;
            Errors = errors.ToList();
        }

        public ImportResult(ImportDecision importDecision, IEnumerable<ImportRejection> rejections, params string[] errors)
            : this(importDecision, errors)
        {
            Rejections = rejections?.ToList() ?? new List<ImportRejection>();
        }

        public static ImportResult Failure(ImportDecision importDecision, ImportRejectionReason reason, params string[] errors)
        {
            return new ImportResult(importDecision,
                new[] { new ImportRejection(reason, errors.FirstOrDefault() ?? "Failed to import movie") },
                errors);
        }
    }
}
