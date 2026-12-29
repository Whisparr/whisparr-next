using System.IO;
using NzbDrone.Common.Disk;
using NzbDrone.Core.MediaFiles.MovieImport;

namespace NzbDrone.Core.MediaFiles
{
    public static class ImportFileSafety
    {
        public static ImportRejection CheckExtension(string path)
        {
            var extension = FileExtensions.GetEffectiveExtension(path);

            if (FileExtensions.IsDangerousFile(path))
            {
                return new ImportRejection(ImportRejectionReason.DangerousFile, $"Caution: Found potentially dangerous file with extension: {extension}");
            }

            if (FileExtensions.IsExecutableFile(path))
            {
                return new ImportRejection(ImportRejectionReason.ExecutableFile, $"Caution: Found executable file with extension: '{extension}'");
            }

            return null;
        }

        public static ImportRejection Check(IDiskProvider diskProvider, string path)
        {
            var rejection = CheckExtension(path);

            if (rejection != null)
            {
                return rejection;
            }

            var signature = FileTypeInspector.DetectDangerousSignature(diskProvider, path);

            if (signature != null)
            {
                return new ImportRejection(ImportRejectionReason.DangerousFile, $"Caution: Found {signature} content in {Path.GetFileName(path)} despite a media extension");
            }

            return null;
        }
    }
}
