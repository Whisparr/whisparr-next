using System.Collections.Generic;

namespace NzbDrone.Core.MediaFiles.MovieImport.Manual
{
    public class ManualImportScanResult
    {
        public List<ManualImportItem> Items { get; set; } = new List<ManualImportItem>();
        public string NextCursor { get; set; }
        public bool HasMore { get; set; }
        public bool Truncated { get; set; }
        public long ReturnedBytes { get; set; }
    }

    public class ManualImportTargetRoot
    {
        public string Path { get; set; }
        public string Disk { get; set; }
        public string Label { get; set; }
        public long? FreeSpace { get; set; }
    }

    public class ManualImportTargetDisk
    {
        public string Mount { get; set; }
        public string Label { get; set; }
        public long? FreeSpace { get; set; }
    }

    public class ManualImportTargets
    {
        public List<ManualImportTargetRoot> RootFolders { get; set; } = new List<ManualImportTargetRoot>();
        public List<ManualImportTargetDisk> Disks { get; set; } = new List<ManualImportTargetDisk>();
    }
}
