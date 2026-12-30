using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Qualities;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.Config
{
    public class MediaManagementConfigResource : RestResource
    {
        public bool AllowMultiFileMovies { get; set; }
        public bool AutoUnmonitorPreviouslyDownloadedMovies { get; set; }
        public string RecycleBin { get; set; }
        public int RecycleBinCleanupDays { get; set; }
        public ProperDownloadTypes DownloadPropersAndRepacks { get; set; }
        public bool CreateEmptyMovieFolders { get; set; }
        public bool DeleteEmptyFolders { get; set; }
        public FileDateType FileDate { get; set; }
        public RescanAfterRefreshType RescanAfterRefresh { get; set; }
        public bool AutoRenameFolders { get; set; }
        public bool PathsDefaultStatic { get; set; }

        public bool SetPermissionsLinux { get; set; }
        public string ChmodFolder { get; set; }
        public string ChownGroup { get; set; }

        public bool SkipFreeSpaceCheckWhenGrabbing { get; set; }
        public bool SkipFreeSpaceCheckWhenImporting { get; set; }
        public int MinimumFreeSpaceWhenImporting { get; set; }
        public bool CopyUsingHardlinks { get; set; }
        public bool UseScriptImport { get; set; }
        public string ScriptImportPath { get; set; }
        public bool ImportExtraFiles { get; set; }
        public string ExtraFileExtensions { get; set; }
        public bool EnableMediaInfo { get; set; }
        public bool EnablePerceptualHashing { get; set; }
        public int WhisparrFolderLimit { get; set; }
        public int ManualImportScanPageSize { get; set; }
        public int ManualImportScanMaxSizeMb { get; set; }
        public bool DefaultDownloadMovieCovers { get; set; }
        public bool DefaultDownloadSceneCovers { get; set; }
        public bool DefaultDownloadJavCovers { get; set; }
        public bool DefaultDownloadStudioCovers { get; set; }
        public bool DefaultDownloadPerformerCovers { get; set; }
    }

    public static class MediaManagementConfigResourceMapper
    {
        public static MediaManagementConfigResource ToResource(IConfigService model)
        {
            return new MediaManagementConfigResource
            {
                AllowMultiFileMovies = model.AllowMultiFileMovies,
                AutoUnmonitorPreviouslyDownloadedMovies = model.AutoUnmonitorPreviouslyDownloadedMovies,
                RecycleBin = model.RecycleBin,
                RecycleBinCleanupDays = model.RecycleBinCleanupDays,
                DownloadPropersAndRepacks = model.DownloadPropersAndRepacks,
                CreateEmptyMovieFolders = model.CreateEmptyMovieFolders,
                DeleteEmptyFolders = model.DeleteEmptyFolders,
                FileDate = model.FileDate,
                RescanAfterRefresh = model.RescanAfterRefresh,
                AutoRenameFolders = model.AutoRenameFolders,

                SetPermissionsLinux = model.SetPermissionsLinux,
                ChmodFolder = model.ChmodFolder,
                ChownGroup = model.ChownGroup,

                SkipFreeSpaceCheckWhenGrabbing = model.SkipFreeSpaceCheckWhenGrabbing,
                SkipFreeSpaceCheckWhenImporting = model.SkipFreeSpaceCheckWhenImporting,
                MinimumFreeSpaceWhenImporting = model.MinimumFreeSpaceWhenImporting,

                CopyUsingHardlinks = model.CopyUsingHardlinks,
                UseScriptImport = model.UseScriptImport,
                ScriptImportPath = model.ScriptImportPath,
                ImportExtraFiles = model.ImportExtraFiles,
                ExtraFileExtensions = model.ExtraFileExtensions,
                EnableMediaInfo = model.EnableMediaInfo,
                EnablePerceptualHashing = model.EnablePerceptualHashing,
                WhisparrFolderLimit = model.WhisparrFolderLimit,
                ManualImportScanPageSize = model.ManualImportScanPageSize,
                ManualImportScanMaxSizeMb = model.ManualImportScanMaxSizeMb,
                DefaultDownloadMovieCovers = model.DefaultDownloadMovieCovers,
                DefaultDownloadSceneCovers = model.DefaultDownloadSceneCovers,
                DefaultDownloadJavCovers = model.DefaultDownloadJavCovers,
                DefaultDownloadStudioCovers = model.DefaultDownloadStudioCovers,
                DefaultDownloadPerformerCovers = model.DefaultDownloadPerformerCovers
            };
        }
    }
}
