using NzbDrone.Core.Annotations;

namespace NzbDrone.Core.Indexers;

public enum FailDownloads
{
    [FieldOption(Label = "Executables")]
    Executables = 0,

    [FieldOption(Label = "Potentially Dangerous")]
    PotentiallyDangerous = 1,

    // Keep clear of Sonarr's FailDownloads values (0-2), which are persisted as ints
    // in indexer settings and may be ported later (2 = UserDefinedExtensions).
    [FieldOption(Label = "Archives")]
    Archives = 100
}
