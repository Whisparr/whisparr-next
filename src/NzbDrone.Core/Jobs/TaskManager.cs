using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Core.Backup;
using NzbDrone.Core.Caching;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.Housekeeping;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Fingerprints.Commands;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Movies.Performers.Commands;
using NzbDrone.Core.Movies.Studios.Commands;
using NzbDrone.Core.Update.Commands;

namespace NzbDrone.Core.Jobs
{
    public interface ITaskManager
    {
        IList<ScheduledTask> GetPending();
        List<ScheduledTask> GetAll();
        DateTime GetNextExecution(Type type);
        DateTime GetNextExecution(ScheduledTask task);
        DateTime GetNextExecution(ScheduledTask task, DateTime nowUtc);
        DateTime GetNextExecution(ScheduledTask task, DateTime nowUtc, TimeZoneInfo zone);
        bool IsWithinRunWindow(ScheduledTask task, DateTime nowUtc);
        bool IsWithinRunWindow(ScheduledTask task, DateTime nowUtc, TimeZoneInfo zone);
        int GetEffectiveInterval(ScheduledTask task);
        int GetDefaultInterval(string typeName);
        bool IsConfigDrivenInterval(string typeName);
        ScheduledTask UpdateSchedule(int id, int interval, string windowStart, string windowEnd);
    }

    public class TaskManager : ITaskManager, IHandle<ApplicationStartedEvent>, IHandle<CommandExecutedEvent>
    {
        private readonly IScheduledTaskRepository _scheduledTaskRepository;
        private readonly IConfigService _configService;
        private readonly Logger _logger;
        private readonly ICached<ScheduledTask> _cache;

        public TaskManager(IScheduledTaskRepository scheduledTaskRepository, IConfigService configService, ICacheManager cacheManager, Logger logger)
        {
            _scheduledTaskRepository = scheduledTaskRepository;
            _configService = configService;
            _cache = cacheManager.GetCache<ScheduledTask>(GetType());
            _logger = logger;
        }

        public IList<ScheduledTask> GetPending()
        {
            var now = DateTime.UtcNow;
            var zone = TimeZoneInfo.Local;

            return _cache.Values
                         .Where(c => GetEffectiveInterval(c) > 0 && GetNextExecution(c, now, zone) <= now)
                         .ToList();
        }

        public List<ScheduledTask> GetAll()
        {
            return _cache.Values.ToList();
        }

        public DateTime GetNextExecution(Type type)
        {
            var scheduledTask = _cache.Find(type.FullName);

            return GetNextExecution(scheduledTask, DateTime.UtcNow, TimeZoneInfo.Local);
        }

        public DateTime GetNextExecution(ScheduledTask task)
        {
            return GetNextExecution(task, DateTime.UtcNow, TimeZoneInfo.Local);
        }

        public DateTime GetNextExecution(ScheduledTask task, DateTime nowUtc)
        {
            return GetNextExecution(task, nowUtc, TimeZoneInfo.Local);
        }

        public DateTime GetNextExecution(ScheduledTask task, DateTime nowUtc, TimeZoneInfo zone)
        {
            var interval = GetEffectiveInterval(task);

            if (interval <= 0)
            {
                return DateTime.MaxValue;
            }

            if (!TryParseWindow(task, out var windowStart, out var windowEnd))
            {
                return task.LastExecution.AddMinutes(interval);
            }

            // Windowed tasks count from when the run started, not when it finished,
            // so long or cancelled runs neither drift later each day nor skip a day.
            var basis = task.LastStartTime > DateTime.MinValue ? task.LastStartTime : task.LastExecution;
            var dueUtc = basis.AddMinutes(interval);

            if (dueUtc <= nowUtc)
            {
                // Overdue: run now if the window is open, else wait for it to open.
                return IsWithinWindow(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone), windowStart, windowEnd)
                    ? dueUtc
                    : NextWindowOpenUtc(nowUtc, windowStart, zone);
            }

            return IsWithinWindow(TimeZoneInfo.ConvertTimeFromUtc(dueUtc, zone), windowStart, windowEnd)
                ? dueUtc
                : NextWindowOpenUtc(dueUtc, windowStart, zone);
        }

        public static bool IsWithinWindow(DateTime localTime, TimeSpan windowStart, TimeSpan windowEnd)
        {
            var timeOfDay = localTime.TimeOfDay;

            if (windowEnd > windowStart)
            {
                return timeOfDay >= windowStart && timeOfDay < windowEnd;
            }

            // Overnight window, e.g. 22:00-06:00.
            return timeOfDay >= windowStart || timeOfDay < windowEnd;
        }

        public static DateTime NextWindowOpenUtc(DateTime afterUtc, TimeSpan windowStart, TimeZoneInfo zone)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(afterUtc, zone);
            var candidate = local.Date.Add(windowStart);

            if (candidate <= local)
            {
                candidate = candidate.AddDays(1);
            }

            return ToZoneUtc(candidate, zone);
        }

        public static DateTime ToZoneUtc(DateTime localTime, TimeZoneInfo zone)
        {
            var unspecified = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
            var guard = 0;

            // Spring forward: the wall time may not exist. Run at the next valid minute.
            while (zone.IsInvalidTime(unspecified) && guard++ < 240)
            {
                unspecified = unspecified.AddMinutes(1);
            }

            return TimeZoneInfo.ConvertTimeToUtc(unspecified, zone);
        }

        public static bool TryParseWindow(ScheduledTask task, out TimeSpan windowStart, out TimeSpan windowEnd)
        {
            windowStart = default;
            windowEnd = default;

            if (string.IsNullOrWhiteSpace(task.WindowStart) || string.IsNullOrWhiteSpace(task.WindowEnd))
            {
                return false;
            }

            if (!TimeSpan.TryParse(task.WindowStart, out windowStart) ||
                !TimeSpan.TryParse(task.WindowEnd, out windowEnd) ||
                windowStart == windowEnd ||
                windowStart < TimeSpan.Zero || windowStart >= TimeSpan.FromDays(1) ||
                windowEnd < TimeSpan.Zero || windowEnd >= TimeSpan.FromDays(1))
            {
                return false;
            }

            return true;
        }

        public bool IsWithinRunWindow(ScheduledTask task, DateTime nowUtc)
        {
            return IsWithinRunWindow(task, nowUtc, TimeZoneInfo.Local);
        }

        public bool IsWithinRunWindow(ScheduledTask task, DateTime nowUtc, TimeZoneInfo zone)
        {
            if (!TryParseWindow(task, out var windowStart, out var windowEnd))
            {
                return true;
            }

            return IsWithinWindow(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone), windowStart, windowEnd);
        }

        public int GetEffectiveInterval(ScheduledTask task)
        {
            return task.CustomInterval ?? GetDefaultInterval(task.TypeName);
        }

        public int GetDefaultInterval(string typeName)
        {
            if (typeName == typeof(BackupCommand).FullName)
            {
                return GetBackupInterval();
            }

            if (typeName == typeof(RssSyncCommand).FullName)
            {
                return GetRssSyncInterval();
            }

            if (typeName == typeof(RefreshMonitoredDownloadsCommand).FullName)
            {
                return GetRefreshMonitoredInterval();
            }

            if (typeName == typeof(GenerateOsHashesCommand).FullName)
            {
                return 30;
            }

            if (typeName == typeof(GenerateVideoHashesCommand).FullName)
            {
                return 60;
            }

            if (typeName == typeof(ApplicationCheckUpdateCommand).FullName ||
                typeName == typeof(CheckHealthCommand).FullName)
            {
                return 6 * 60;
            }

            if (typeName == typeof(MessagingCleanupCommand).FullName ||
                typeName == typeof(ClearExpiredCacheCommand).FullName ||
                typeName == typeof(ImportListSyncCommand).FullName)
            {
                return 5;
            }

            // Daily tasks (Refresh Movie/Performers/Studios/Collections, Housekeeping,
            // Clean Up Recycle Bin) and anything unknown.
            return 24 * 60;
        }

        public bool IsConfigDrivenInterval(string typeName)
        {
            return typeName == typeof(BackupCommand).FullName ||
                   typeName == typeof(RssSyncCommand).FullName ||
                   typeName == typeof(RefreshMonitoredDownloadsCommand).FullName;
        }

        public ScheduledTask UpdateSchedule(int id, int interval, string windowStart, string windowEnd)
        {
            if (interval < 0 || interval > 43200)
            {
                throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be between 0 and 43200 minutes (0 disables the task).");
            }

            var normalizedWindow = NormalizeWindow(windowStart, windowEnd);

            var task = _scheduledTaskRepository.Get(id);

            if (task == null)
            {
                throw new KeyNotFoundException($"Scheduled task {id} not found.");
            }

            if (IsConfigDrivenInterval(task.TypeName) && interval != GetEffectiveInterval(task))
            {
                throw new InvalidOperationException("Interval for this task is managed via Settings (Backup/RSS/Refresh Monitored Downloads). Only the Run Window can be changed here.");
            }

            if (task.TypeName == typeof(RssSyncCommand).FullName && interval > 0 && interval < 10)
            {
                throw new ArgumentOutOfRangeException(nameof(interval), "RSS Sync interval must be 0 (disabled) or at least 10 minutes.");
            }

            // An explicit override is only stored when it differs from the shipped
            // default, so future default changes still reach uncustomised installs.
            var shippedDefault = GetDefaultInterval(task.TypeName);
            task.CustomInterval = interval == shippedDefault ? null : interval;
            task.WindowStart = normalizedWindow.Start;
            task.WindowEnd = normalizedWindow.End;

            _scheduledTaskRepository.Update(task);

            var cached = _cache.Find(task.TypeName);

            if (cached != null)
            {
                cached.CustomInterval = task.CustomInterval;
                cached.WindowStart = task.WindowStart;
                cached.WindowEnd = task.WindowEnd;
            }
            else
            {
                _cache.Set(task.TypeName, task);
            }

            return task;
        }

        private static string NormalizeTimeOfDay(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var trimmed = value.Trim();

            if (!TimeSpan.TryParse(trimmed, out var parsed))
            {
                throw new ArgumentException("Time must be in HH:mm format (00:00-23:59).", paramName);
            }

            if (parsed < TimeSpan.Zero || parsed >= TimeSpan.FromDays(1))
            {
                throw new ArgumentOutOfRangeException(paramName, "Time must be between 00:00 and 23:59.");
            }

            return $"{(int)parsed.TotalHours:D2}:{parsed.Minutes:D2}";
        }

        private static (string Start, string End) NormalizeWindow(string windowStart, string windowEnd)
        {
            if (string.IsNullOrWhiteSpace(windowStart) && string.IsNullOrWhiteSpace(windowEnd))
            {
                return (null, null);
            }

            if (string.IsNullOrWhiteSpace(windowStart) || string.IsNullOrWhiteSpace(windowEnd))
            {
                throw new ArgumentException("Run window needs both a start and an end time, or neither.", nameof(windowStart));
            }

            var start = NormalizeTimeOfDay(windowStart, nameof(windowStart));
            var end = NormalizeTimeOfDay(windowEnd, nameof(windowEnd));

            if (start == end)
            {
                throw new ArgumentException("Run window start and end must differ.", nameof(windowEnd));
            }

            return (start, end);
        }

        private static List<ScheduledTask> BuildDefaultTasks()
        {
            ScheduledTask Task(string typeName, CommandPriority priority = CommandPriority.Low)
            {
                return new ScheduledTask { TypeName = typeName, Priority = priority };
            }

            return new List<ScheduledTask>
                {
                    Task(typeof(MessagingCleanupCommand).FullName),
                    Task(typeof(ClearExpiredCacheCommand).FullName),
                    Task(typeof(ApplicationCheckUpdateCommand).FullName),
                    Task(typeof(CheckHealthCommand).FullName),
                    Task(typeof(RefreshMovieCommand).FullName),
                    Task(typeof(RefreshPerformersCommand).FullName),
                    Task(typeof(RefreshStudiosCommand).FullName),
                    Task(typeof(HousekeepingCommand).FullName),
                    Task(typeof(CleanUpRecycleBinCommand).FullName),
                    Task(typeof(RefreshCollectionsCommand).FullName),
                    Task(typeof(BackupCommand).FullName),
                    Task(typeof(RssSyncCommand).FullName),
                    Task(typeof(ImportListSyncCommand).FullName),
                    Task(typeof(GenerateOsHashesCommand).FullName),
                    Task(typeof(GenerateVideoHashesCommand).FullName),
                    Task(typeof(RefreshMonitoredDownloadsCommand).FullName, CommandPriority.High)
                };
        }

        public void Handle(ApplicationStartedEvent message)
        {
            var defaultTasks = BuildDefaultTasks();

            var currentTasks = _scheduledTaskRepository.All().ToList();

            _logger.Trace("Initializing jobs. Available: {0} Existing: {1}", defaultTasks.Count, currentTasks.Count);

            foreach (var job in currentTasks)
            {
                if (!defaultTasks.Any(c => c.TypeName == job.TypeName))
                {
                    _logger.Trace("Removing job from database '{0}'", job.TypeName);
                    _scheduledTaskRepository.Delete(job.Id);
                }
            }

            foreach (var defaultTask in defaultTasks)
            {
                var currentDefinition = currentTasks.SingleOrDefault(c => c.TypeName == defaultTask.TypeName);

                if (currentDefinition == null)
                {
                    currentDefinition = defaultTask;
                    currentDefinition.LastExecution = DateTime.UtcNow;
                }
                else if (IsConfigDrivenInterval(currentDefinition.TypeName))
                {
                    // Backup/RSS/Refresh Monitored intervals are owned by Settings,
                    // so any stored override is dropped.
                    currentDefinition.CustomInterval = null;
                }

                // Otherwise the user's custom interval override is preserved, and a
                // future default change still reaches installs without an override.

                // Normalize any legacy free-form time values. Invalid stored
                // windows are dropped rather than crashing startup.
                try
                {
                    var normalizedWindow = NormalizeWindow(currentDefinition.WindowStart, currentDefinition.WindowEnd);
                    currentDefinition.WindowStart = normalizedWindow.Start;
                    currentDefinition.WindowEnd = normalizedWindow.End;
                }
                catch (ArgumentException)
                {
                    currentDefinition.WindowStart = null;
                    currentDefinition.WindowEnd = null;
                }

                currentDefinition.Priority = defaultTask.Priority;

                _cache.Set(currentDefinition.TypeName, currentDefinition);
                _scheduledTaskRepository.Upsert(currentDefinition);
            }
        }

        public void Handle(CommandExecutedEvent message)
        {
            var scheduledTask = _scheduledTaskRepository.All().SingleOrDefault(c => c.TypeName == message.Command.Body.GetType().FullName);

            if (scheduledTask != null && message.Command.Body.UpdateScheduledTask)
            {
                _logger.Trace("Updating last run time for: {0}", scheduledTask.TypeName);

                var lastExecution = DateTime.UtcNow;

                _scheduledTaskRepository.SetLastExecutionTime(scheduledTask.Id, lastExecution, message.Command.StartedAt.Value);
                _cache.Find(scheduledTask.TypeName).LastExecution = lastExecution;
                _cache.Find(scheduledTask.TypeName).LastStartTime = message.Command.StartedAt.Value;
            }
        }

        private int GetBackupInterval()
        {
            var intervalDays = _configService.BackupInterval;

            if (intervalDays < 1)
            {
                intervalDays = 1;
            }

            if (intervalDays > 7)
            {
                intervalDays = 7;
            }

            return intervalDays * 60 * 24;
        }

        private int GetRssSyncInterval()
        {
            var interval = _configService.RssSyncInterval;

            if (interval > 0 && interval < 10)
            {
                return 10;
            }

            if (interval < 0)
            {
                return 0;
            }

            return interval;
        }

        private int GetRefreshMonitoredInterval()
        {
            var interval = _configService.CheckForFinishedDownloadInterval;

            if (interval < 1)
            {
                return 1;
            }

            return interval;
        }
    }
}
