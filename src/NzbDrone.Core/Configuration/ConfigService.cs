using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NLog;
using NzbDrone.Common.EnsureThat;
using NzbDrone.Common.Http.Proxy;
using NzbDrone.Core.Configuration.Events;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Security;

namespace NzbDrone.Core.Configuration
{
    public enum ConfigKey
    {
        DownloadedMoviesFolder
    }

    public class ConfigService : IConfigService
    {
        private const string SceneSourceKey = "WhisparrSceneMetadataSource";
        private const string MovieSourceKey = "WhisparrMovieMetadataSource";
        private const string SourcesLockedKey = "MetadataSourcesLocked";

        private static readonly HashSet<string> LockedSourceKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            SceneSourceKey,
            MovieSourceKey,
            SourcesLockedKey
        };

        private readonly IConfigRepository _repository;
        private readonly IEventAggregator _eventAggregator;
        private readonly Logger _logger;
        private static Dictionary<string, string> _cache;

        public ConfigService(IConfigRepository repository, IEventAggregator eventAggregator, Logger logger)
        {
            _repository = repository;
            _eventAggregator = eventAggregator;
            _logger = logger;
            _cache = new Dictionary<string, string>();
        }

        private Dictionary<string, object> AllWithDefaults()
        {
            var dict = new Dictionary<string, object>(StringComparer.InvariantCultureIgnoreCase);

            var type = GetType();
            var properties = type.GetProperties();

            foreach (var propertyInfo in properties)
            {
                var value = propertyInfo.GetValue(this, null);
                dict.Add(propertyInfo.Name, value);
            }

            return dict;
        }

        public void SaveConfigDictionary(Dictionary<string, object> configValues)
        {
            var allWithDefaults = AllWithDefaults();
            var hasUpdated = false;

            // The metadata sources are chosen once through the metadata source service, never through general config saves.
            var droppedKeys = configValues.Keys.Where(k => LockedSourceKeys.Contains(k)).ToList();

            if (droppedKeys.Any())
            {
                _logger.Debug("Ignoring metadata source keys in config save: {0}", string.Join(", ", droppedKeys));
                configValues = configValues.Where(c => !LockedSourceKeys.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value);
            }

            foreach (var configValue in configValues)
            {
                allWithDefaults.TryGetValue(configValue.Key, out var currentValue);
                if (currentValue == null || configValue.Value == null)
                {
                    continue;
                }

                var equal = configValue.Value.ToString().Equals(currentValue.ToString());

                if (!equal)
                {
                    hasUpdated = true;
                    SetValue(configValue.Key, configValue.Value.ToString());
                }
            }

            if (hasUpdated)
            {
                _eventAggregator.PublishEvent(new ConfigSavedEvent());
            }
        }

        public bool IsDefined(string key)
        {
            return _repository.Get(key.ToLower()) != null;
        }

        public bool AutoUnmonitorPreviouslyDownloadedMovies
        {
            get { return GetValueBoolean("AutoUnmonitorPreviouslyDownloadedMovies"); }
            set { SetValue("AutoUnmonitorPreviouslyDownloadedMovies", value); }
        }

        public bool AllowMultiFileMovies
        {
            get { return GetValueBoolean("AllowMultiFileMovies", false); }

            set { SetValue("AllowMultiFileMovies", value); }
        }

        public int Retention
        {
            get { return GetValueInt("Retention", 0); }
            set { SetValue("Retention", value); }
        }

        public string RecycleBin
        {
            get { return GetValue("RecycleBin", string.Empty); }
            set { SetValue("RecycleBin", value); }
        }

        public int RecycleBinCleanupDays
        {
            get { return GetValueInt("RecycleBinCleanupDays", 7); }
            set { SetValue("RecycleBinCleanupDays", value); }
        }

        public int RssSyncInterval
        {
            get { return GetValueInt("RssSyncInterval", 30); }

            set { SetValue("RssSyncInterval", value); }
        }

        public int AvailabilityDelay
        {
            get { return GetValueInt("AvailabilityDelay", 0); }
            set { SetValue("AvailabilityDelay", value); }
        }

        public string ListSyncLevel
        {
            get { return GetValue("ListSyncLevel", "disabled"); }
            set { SetValue("ListSyncLevel", value); }
        }

        public string ImportExclusions
        {
            get { return GetValue("ImportExclusions", string.Empty); }
            set { SetValue("ImportExclusions", value); }
        }

        public bool SearchStudioCode
        {
            get { return GetValueBoolean("SearchStudioCode"); }
            set { SetValue("SearchStudioCode", value); }
        }

        public bool SearchTitleOnly
        {
            get { return GetValueBoolean("SearchTitleOnly"); }
            set { SetValue("SearchTitleOnly", value); }
        }

        public bool SearchTitleDate
        {
            get { return GetValueBoolean("SearchTitleDate"); }
            set { SetValue("SearchTitleDate", value); }
        }

        public bool SearchStudioDate
        {
            get { return GetValueBoolean("SearchStudioDate", true); }
            set { SetValue("SearchStudioDate", value); }
        }

        public bool SearchStudioTitle
        {
            get { return GetValueBoolean("SearchStudioTitle"); }
            set { SetValue("SearchStudioTitle", value); }
        }

        public SearchDateFormatType SearchDateFormat
        {
            get { return GetValueEnum("SearchDateFormat", SearchDateFormatType.YYMMDD); }
            set { SetValue("SearchDateFormat", value); }
        }

        public SearchStudioFormatType SearchStudioFormat
        {
            get { return GetValueEnum("SearchStudioFormat", SearchStudioFormatType.CLEAN); }
            set { SetValue("SearchStudioFormat", value); }
        }

        public int MaximumSize
        {
            get { return GetValueInt("MaximumSize", 0); }
            set { SetValue("MaximumSize", value); }
        }

        public int MinimumAge
        {
            get { return GetValueInt("MinimumAge", 0); }

            set { SetValue("MinimumAge", value); }
        }

        public ProperDownloadTypes DownloadPropersAndRepacks
        {
            get { return GetValueEnum("DownloadPropersAndRepacks", ProperDownloadTypes.PreferAndUpgrade); }

            set { SetValue("DownloadPropersAndRepacks", value); }
        }

        public bool EnableCompletedDownloadHandling
        {
            get { return GetValueBoolean("EnableCompletedDownloadHandling", true); }

            set { SetValue("EnableCompletedDownloadHandling", value); }
        }

        public bool PreferIndexerFlags
        {
            get { return GetValueBoolean("PreferIndexerFlags", false); }

            set { SetValue("PreferIndexerFlags", value); }
        }

        public bool AllowHardcodedSubs
        {
            get { return GetValueBoolean("AllowHardcodedSubs", false); }

            set { SetValue("AllowHardcodedSubs", value); }
        }

        public string WhitelistedHardcodedSubs
        {
            get { return GetValue("WhitelistedHardcodedSubs", ""); }

            set { SetValue("WhitelistedHardcodedSubs", value); }
        }

        public bool AutoRedownloadFailed
        {
            get { return GetValueBoolean("AutoRedownloadFailed", true); }

            set { SetValue("AutoRedownloadFailed", value); }
        }

        public bool AutoRedownloadFailedFromInteractiveSearch
        {
            get { return GetValueBoolean("AutoRedownloadFailedFromInteractiveSearch", true); }

            set { SetValue("AutoRedownloadFailedFromInteractiveSearch", value); }
        }

        public bool CreateEmptyMovieFolders
        {
            get { return GetValueBoolean("CreateEmptyMovieFolders", false); }

            set { SetValue("CreateEmptyMovieFolders", value); }
        }

        public bool DeleteEmptyFolders
        {
            get { return GetValueBoolean("DeleteEmptyFolders", false); }

            set { SetValue("DeleteEmptyFolders", value); }
        }

        public FileDateType FileDate
        {
            get { return GetValueEnum("FileDate", FileDateType.None); }

            set { SetValue("FileDate", value); }
        }

        public string DownloadClientWorkingFolders
        {
            get { return GetValue("DownloadClientWorkingFolders", "_UNPACK_|_FAILED_"); }
            set { SetValue("DownloadClientWorkingFolders", value); }
        }

        public int CheckForFinishedDownloadInterval
        {
            get { return GetValueInt("CheckForFinishedDownloadInterval", 1); }

            set { SetValue("CheckForFinishedDownloadInterval", value); }
        }

        public int DownloadClientHistoryLimit
        {
            get { return GetValueInt("DownloadClientHistoryLimit", 60); }

            set { SetValue("DownloadClientHistoryLimit", value); }
        }

        // TODO: Rename to 'Skip Free Space Check'
        public bool SkipFreeSpaceCheckWhenGrabbing
        {
            get { return GetValueBoolean("SkipFreeSpaceCheckWhenGrabbing", false); }

            set { SetValue("SkipFreeSpaceCheckWhenGrabbing", value); }
        }

        public bool SkipFreeSpaceCheckWhenImporting
        {
            get { return GetValueBoolean("SkipFreeSpaceCheckWhenImporting", false); }

            set { SetValue("SkipFreeSpaceCheckWhenImporting", value); }
        }

        public int MinimumFreeSpaceWhenImporting
        {
            get { return GetValueInt("MinimumFreeSpaceWhenImporting", 100); }

            set { SetValue("MinimumFreeSpaceWhenImporting", value); }
        }

        public bool CopyUsingHardlinks
        {
            get { return GetValueBoolean("CopyUsingHardlinks", true); }

            set { SetValue("CopyUsingHardlinks", value); }
        }

        public bool EnableMediaInfo
        {
            get { return GetValueBoolean("EnableMediaInfo", true); }

            set { SetValue("EnableMediaInfo", value); }
        }

        public bool EnablePerceptualHashing
        {
            get { return GetValueBoolean("EnablePerceptualHashing", true); }

            set { SetValue("EnablePerceptualHashing", value); }
        }

        public bool UseScriptImport
        {
            get { return GetValueBoolean("UseScriptImport", false); }

            set { SetValue("UseScriptImport", value); }
        }

        public string ScriptImportPath
        {
            get { return GetValue("ScriptImportPath"); }

            set { SetValue("ScriptImportPath", value); }
        }

        public bool ImportExtraFiles
        {
            get { return GetValueBoolean("ImportExtraFiles", false); }

            set { SetValue("ImportExtraFiles", value); }
        }

        public string ExtraFileExtensions
        {
            get { return GetValue("ExtraFileExtensions", "srt"); }

            set { SetValue("ExtraFileExtensions", value); }
        }

        public bool AutoRenameFolders
        {
            get { return GetValueBoolean("AutoRenameFolders", false); }

            set { SetValue("AutoRenameFolders", value); }
        }

        public RescanAfterRefreshType RescanAfterRefresh
        {
            get { return GetValueEnum("RescanAfterRefresh", RescanAfterRefreshType.AfterManual); }

            set { SetValue("RescanAfterRefresh", value); }
        }

        public bool WhisparrMonitorNewItems
        {
            get { return GetValueBoolean("WhisparrMonitorNewItems", true); }

            set { SetValue("WhisparrMonitorNewItems", value); }
        }

        public bool SetPermissionsLinux
        {
            get { return GetValueBoolean("SetPermissionsLinux", false); }

            set { SetValue("SetPermissionsLinux", value); }
        }

        public string ChmodFolder
        {
            get { return GetValue("ChmodFolder", "755"); }

            set { SetValue("ChmodFolder", value); }
        }

        public string ChownGroup
        {
            get { return GetValue("ChownGroup", ""); }

            set { SetValue("ChownGroup", value); }
        }

        public int FirstDayOfWeek
        {
            get { return GetValueInt("FirstDayOfWeek", (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek); }

            set { SetValue("FirstDayOfWeek", value); }
        }

        public string CalendarWeekColumnHeader
        {
            get { return GetValue("CalendarWeekColumnHeader", "ddd M/D"); }

            set { SetValue("CalendarWeekColumnHeader", value); }
        }

        public MovieRuntimeFormatType MovieRuntimeFormat
        {
            get { return GetValueEnum("MovieRuntimeFormat", MovieRuntimeFormatType.HoursMinutes); }

            set { SetValue("MovieRuntimeFormat", value); }
        }

        public string ShortDateFormat
        {
            get { return GetValue("ShortDateFormat", "MMM D YYYY"); }

            set { SetValue("ShortDateFormat", value); }
        }

        public string LongDateFormat
        {
            get { return GetValue("LongDateFormat", "dddd, MMMM D YYYY"); }

            set { SetValue("LongDateFormat", value); }
        }

        public string TimeFormat
        {
            get { return GetValue("TimeFormat", "h(:mm)a"); }

            set { SetValue("TimeFormat", value); }
        }

        public string TimeZone
        {
            get { return GetValue("TimeZone", ""); }

            set { SetValue("TimeZone", value); }
        }

        public bool ShowRelativeDates
        {
            get { return GetValueBoolean("ShowRelativeDates", true); }

            set { SetValue("ShowRelativeDates", value); }
        }

        public bool EnableColorImpairedMode
        {
            get { return GetValueBoolean("EnableColorImpairedMode", false); }

            set { SetValue("EnableColorImpairedMode", value); }
        }

        public int UILanguage
        {
            get { return GetValueInt("UILanguage", (int)Language.English); }

            set { SetValue("UILanguage", value); }
        }

        public bool CleanupMetadataImages
        {
            get { return GetValueBoolean("CleanupMetadataImages", true); }

            set { SetValue("CleanupMetadataImages", value); }
        }

        public bool DefaultDownloadMovieCovers
        {
            get { return GetValueBoolean("DefaultDownloadMovieCovers", true); }

            set { SetValue("DefaultDownloadMovieCovers", value); }
        }

        public bool DefaultDownloadSceneCovers
        {
            get { return GetValueBoolean("DefaultDownloadSceneCovers", true); }

            set { SetValue("DefaultDownloadSceneCovers", value); }
        }

        public bool DefaultDownloadJavCovers
        {
            get { return GetValueBoolean("DefaultDownloadJavCovers", true); }

            set { SetValue("DefaultDownloadJavCovers", value); }
        }

        public bool DefaultDownloadStudioCovers
        {
            get { return GetValueBoolean("DefaultDownloadStudioCovers", true); }

            set { SetValue("DefaultDownloadStudioCovers", value); }
        }

        public bool DefaultDownloadPerformerCovers
        {
            get { return GetValueBoolean("DefaultDownloadPerformerCovers", true); }

            set { SetValue("DefaultDownloadPerformerCovers", value); }
        }

        public string PlexClientIdentifier => GetValue("PlexClientIdentifier", Guid.NewGuid().ToString(), true);

        public string RijndaelPassphrase => GetValue("RijndaelPassphrase", Guid.NewGuid().ToString(), true);

        public string HmacPassphrase => GetValue("HmacPassphrase", Guid.NewGuid().ToString(), true);

        public string RijndaelSalt => GetValue("RijndaelSalt", Guid.NewGuid().ToString(), true);

        public string HmacSalt => GetValue("HmacSalt", Guid.NewGuid().ToString(), true);

        public bool ProxyEnabled => GetValueBoolean("ProxyEnabled", false);

        public ProxyType ProxyType => GetValueEnum<ProxyType>("ProxyType", ProxyType.Http);

        public string ProxyHostname => GetValue("ProxyHostname", string.Empty);

        public int ProxyPort => GetValueInt("ProxyPort", 8080);

        public string ProxyUsername => GetValue("ProxyUsername", string.Empty);

        public string ProxyPassword => GetValue("ProxyPassword", string.Empty);

        public string ProxyBypassFilter => GetValue("ProxyBypassFilter", string.Empty);

        public bool ProxyBypassLocalAddresses => GetValueBoolean("ProxyBypassLocalAddresses", true);

        public string BackupFolder => GetValue("BackupFolder", "Backups");

        public int BackupInterval => GetValueInt("BackupInterval", 7);

        public int BackupRetention => GetValueInt("BackupRetention", 28);

        public CertificateValidationType CertificateValidation =>
            GetValueEnum("CertificateValidation", CertificateValidationType.Enabled);

        public string ApplicationUrl => GetValue("ApplicationUrl", string.Empty);

        public bool TrustCgnatIpAddresses
        {
            get { return GetValueBoolean("TrustCgnatIpAddresses", false); }
            set { SetValue("TrustCgnatIpAddresses", value); }
        }

        public string WhisparrAlwaysExcludeCollectionsTag
        {
            get { return GetValue("WhisparrAlwaysExcludeCollectionsTag", ""); }
            set { SetValue("WhisparrAlwaysExcludeCollectionsTag", value); }
        }

        public string WhisparrAlwaysExcludePerformersTag
        {
            get { return GetValue("WhisparrAlwaysExcludePerformersTag", ""); }
            set { SetValue("WhisparrAlwaysExcludePerformersTag", value); }
        }

        public string WhisparrAlwaysExcludePerformersAfterTag
        {
            get { return GetValue("WhisparrAlwaysExcludePerformersAfterTag", ""); }
            set { SetValue("WhisparrAlwaysExcludePerformersAfterTag", value); }
        }

        public string WhisparrAlwaysExcludeStudiosTag
        {
            get { return GetValue("WhisparrAlwaysExcludeStudiosTag", ""); }
            set { SetValue("WhisparrAlwaysExcludeStudiosTag", value); }
        }

        public string WhisparrAlwaysExcludeStudiosAfterTag
        {
            get { return GetValue("WhisparrAlwaysExcludeStudiosAfterTag", ""); }
            set { SetValue("WhisparrAlwaysExcludeStudiosAfterTag", value); }
        }

        public string WhisparrAlwaysExcludeTagsTag
        {
            get { return GetValue("WhisparrAlwaysExcludeTagsTag", ""); }
            set { SetValue("WhisparrAlwaysExcludeTagsTag", value); }
        }

        public bool WhisparrAutoMatchOnDate
        {
            get { return GetValueBoolean("WhisparrAutoMatchOnDate", true); }

            set { SetValue("WhisparrAutoMatchOnDate", value); }
        }

        public bool WhisparrCacheExclusionAPI
        {
            get { return GetValueBoolean("WhisparrCacheExclusionAPI", false); }
            set { SetValue("WhisparrCacheExclusionAPI", value); }
        }

        public bool WhisparrCacheMovieAPI
        {
            get { return GetValueBoolean("WhisparrCacheMovieAPI", false); }

            set { SetValue("WhisparrCacheMovieAPI", value); }
        }

        public bool WhisparrCachePerformerAPI
        {
            get { return GetValueBoolean("WhisparrCachePerformerAPI", false); }

            set { SetValue("WhisparrCachePerformerAPI", value); }
        }

        public bool WhisparrCacheStudioAPI
        {
            get { return GetValueBoolean("WhisparrCacheStudioAPI", false); }

            set { SetValue("WhisparrCacheStudioAPI", value); }
        }

        public bool WhisparrCorruptFileDetection
        {
            get { return GetValueBoolean("WhisparrCorruptFileDetection", false); }

            set { SetValue("WhisparrCorruptFileDetection", value); }
        }

        public int WhisparrFuzzyTitleMatchingThreshold
        {
            get { return GetValueInt("WhisparrFuzzyTitleMatchingThreshold", 80); }
            set { SetValue("WhisparrFuzzyTitleMatchingThreshold", value); }
        }

        public bool WhisparrValidateRuntime
        {
            get { return GetValueBoolean("WhisparrValidateRuntime", false); }

            set { SetValue("WhisparrValidateRuntime", value); }
        }

        // Movies get a wider default to cover credits; scenes and JAV are short and exact.
        // The legacy single limit seeds the defaults so an upgraded Eros/v5 install keeps its tolerance.
        public int WhisparrValidateRuntimeMovieLimit
        {
            get { return GetValueInt("WhisparrValidateRuntimeMovieLimit", Math.Max(10, WhisparrValidateRuntimeLimit)); }

            set { SetValue("WhisparrValidateRuntimeMovieLimit", value); }
        }

        public int WhisparrValidateRuntimeSceneLimit
        {
            get { return GetValueInt("WhisparrValidateRuntimeSceneLimit", WhisparrValidateRuntimeLimit); }

            set { SetValue("WhisparrValidateRuntimeSceneLimit", value); }
        }

        public int WhisparrValidateRuntimeJavLimit
        {
            get { return GetValueInt("WhisparrValidateRuntimeJavLimit", WhisparrValidateRuntimeLimit); }

            set { SetValue("WhisparrValidateRuntimeJavLimit", value); }
        }

        // Legacy single limit, still exposed by the frozen V3 host config API.
        // Imports use the per-type limits above.
        public int WhisparrValidateRuntimeLimit
        {
            get { return GetValueInt("WhisparrValidateRuntimeLimit", 1); }

            set { SetValue("WhisparrValidateRuntimeLimit", value); }
        }

        public int WhisparrFolderLimit
        {
            get { return GetValueInt("WhisparrFolderLimit", 100); }

            set { SetValue("WhisparrFolderLimit", value); }
        }

        public int ManualImportScanPageSize
        {
            get { return GetValueInt("ManualImportScanPageSize", 100); }

            set { SetValue("ManualImportScanPageSize", value); }
        }

        public int ManualImportScanMaxSizeMb
        {
            get { return GetValueInt("ManualImportScanMaxSizeMb", 0); }

            set { SetValue("ManualImportScanMaxSizeMb", value); }
        }

        public MovieMetadataType WhisparrMovieMetadataSource
        {
            get { return GetValueEnum(MovieSourceKey, MovieMetadataType.TMDB); }

            set { SetValue(MovieSourceKey, value); }
        }

        public SceneMetadataType WhisparrSceneMetadataSource => GetValueEnum(SceneSourceKey, SceneMetadataType.StashDb);

        public bool MetadataSourcesLocked => GetValueBoolean(SourcesLockedKey);

        public void LockMetadataSources(SceneMetadataType scene, MovieMetadataType movie)
        {
            SetValue(SceneSourceKey, scene);
            SetValue(MovieSourceKey, movie);
            SetValue(SourcesLockedKey, true);
        }

        private string GetValue(string key)
        {
            return GetValue(key, string.Empty);
        }

        private bool GetValueBoolean(string key, bool defaultValue = false)
        {
            return Convert.ToBoolean(GetValue(key, defaultValue));
        }

        private int GetValueInt(string key, int defaultValue = 0)
        {
            return Convert.ToInt32(GetValue(key, defaultValue));
        }

        private T GetValueEnum<T>(string key, T defaultValue)
        {
            return (T)Enum.Parse(typeof(T), GetValue(key, defaultValue), true);
        }

        public string GetValue(string key, object defaultValue, bool persist = false)
        {
            key = key.ToLowerInvariant();
            Ensure.That(key, () => key).IsNotNullOrWhiteSpace();

            EnsureCache();

            if (_cache.TryGetValue(key, out var dbValue) && dbValue != null && !string.IsNullOrEmpty(dbValue))
            {
                return dbValue;
            }

            _logger.Trace("Using default config value for '{0}' defaultValue:'{1}'", key, defaultValue);

            if (persist)
            {
                SetValue(key, defaultValue.ToString());
            }

            return defaultValue.ToString();
        }

        private void SetValue(string key, bool value)
        {
            SetValue(key, value.ToString());
        }

        private void SetValue(string key, int value)
        {
            SetValue(key, value.ToString());
        }

        private void SetValue(string key, Enum value)
        {
            SetValue(key, value.ToString().ToLower());
        }

        private void SetValue(string key, string value)
        {
            key = key.ToLowerInvariant();

            _logger.Trace("Writing Setting to database. Key:'{0}' Value:'{1}'", key, value);
            _repository.Upsert(key, value);

            ClearCache();
        }

        private void EnsureCache()
        {
            lock (_cache)
            {
                if (!_cache.Any())
                {
                    var all = _repository.All();
                    _cache = all.ToDictionary(c => c.Key.ToLower(), c => c.Value);
                }
            }
        }

        private static void ClearCache()
        {
            lock (_cache)
            {
                _cache = new Dictionary<string, string>();
            }
        }
    }
}
