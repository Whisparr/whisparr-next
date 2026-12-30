using System.Collections.Generic;
using System.Linq;

namespace NzbDrone.Core.MediaFiles.MovieImport;

public interface IRejectedFileExtensionService
{
    ImportRejection GetRejection(IEnumerable<string> files);
}

public class RejectedFileExtensionService : IRejectedFileExtensionService
{
    public ImportRejection GetRejection(IEnumerable<string> files)
    {
        var rejections = files.Select(ImportFileSafety.CheckExtension)
                              .Where(rejection => rejection != null)
                              .ToList();

        return rejections.FirstOrDefault(r => r.Reason == ImportRejectionReason.DangerousFile) ??
               rejections.FirstOrDefault();
    }
}
