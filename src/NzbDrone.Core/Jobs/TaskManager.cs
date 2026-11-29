using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using NzbDrone.Common.Cache;
using NzbDrone.Core.Backup;
using NzbDrone.Core.Caching;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Configuration.Events;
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
        DateTime GetNextExecution(ScheduledTask task, DateTime now);
        bool IsWithinRunWindow(ScheduledTask task, DateTime now);
        int GetDefaultInterval(string typeName);
        ScheduledTask UpdateSchedule(int id, int interval, string startTime, string windowStart, string windowEnd);
    }

    public class TaskManager : ITaskManager, IHandle<ApplicationStartedEvent>, IHandle<CommandExecutedEvent>, IHandleAsync<ConfigSavedEvent>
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

            return _cache.Values
                         .Where(c => c.Interval > 0 && GetNextExecution(c, now) <= now)
                         .ToList();
        }

        public List<ScheduledTask> GetAll()
        {
            return _cache.Values.ToList();
        }

        public DateTime GetNextExecution(Type type)
        {
            var scheduledTask = _cache.Find(type.FullName);

            return GetNextExecution(scheduledTask, DateTime.UtcNow);
        }

        public DateTime GetNextExecution(ScheduledTask task)
        {
            return GetNextExecution(task, DateTime.UtcNow);
        }

        public DateTime GetNextExecution(ScheduledTask task, DateTime now)
        {
            if (task.Interval <= 0)
            {
                return DateTime.MaxValue;
            }

            DateTime due;

            if (!string.IsNullOrWhiteSpace(task.StartTime) && TimeSpan.TryParse(task.StartTime, out var pinnedTime))
            {
                // Pinned daily time (UTC): next occurrence strictly after LastExecution.
                // Interval is ignored in this mode so long-running tasks don't drift
                // out of their off-peak slot. Interval <= 0 still disables the task.
                due = task.LastExecution.Date.Add(pinnedTime);

                if (due <= task.LastExecution)
                {
                    due = due.AddDays(1);
                }
            }
            else
            {
                due = task.LastExecution.AddMinutes(task.Interval);
            }

            if (string.IsNullOrWhiteSpace(task.WindowStart) || string.IsNullOrWhiteSpace(task.WindowEnd))
            {
                return due;
            }

            if (!TimeSpan.TryParse(task.WindowStart, out var windowStart) ||
                !TimeSpan.TryParse(task.WindowEnd, out var windowEnd) ||
                windowStart == windowEnd)
            {
                return due;
            }

            if (due <= now)
            {
                // Overdue: run now if the window is open, else wait for it to open.
                return IsWithinWindow(now, windowStart, windowEnd) ? due : NextWindowOpen(now, windowStart);
            }

            return IsWithinWindow(due, windowStart, windowEnd) ? due : NextWindowOpen(due, windowStart);
        }

        private static bool IsWithinWindow(DateTime moment, TimeSpan windowStart, TimeSpan windowEnd)
        {
            var timeOfDay = moment.TimeOfDay;

            if (windowEnd > windowStart)
            {
                return timeOfDay >= windowStart && timeOfDay < windowEnd;
            }

            // Overnight window, e.g. 22:00-06:00.
            return timeOfDay >= windowStart || timeOfDay < windowEnd;
        }

        private static DateTime NextWindowOpen(DateTime moment, TimeSpan windowStart)
        {
            var candidate = moment.Date.Add(windowStart);

            if (candidate <= moment)
            {
                candidate = candidate.AddDays(1);
            }

            return candidate;
        }

        public bool IsWithinRunWindow(ScheduledTask task, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(task.WindowStart) || string.IsNullOrWhiteSpace(task.WindowEnd))
            {
                return true;
            }

            if (!TimeSpan.TryParse(task.WindowStart, out var windowStart) ||
                !TimeSpan.TryParse(task.WindowEnd, out var windowEnd) ||
                windowStart == windowEnd)
            {
                return true;
            }

            return IsWithinWindow(now, windowStart, windowEnd);
        }

        public int GetDefaultInterval(string typeName)
        {
            return BuildDefaultTasks().SingleOrDefault(t => t.TypeName == typeName)?.Interval ?? 1440;
        }

        public ScheduledTask UpdateSchedule(int id, int interval, string startTime, string windowStart, string windowEnd)
        {
            if (interval < 0 || interval > 43200)
            {
                throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be between 0 and 43200 minutes (0 disables the task).");
            }

            var normalizedStartTime = NormalizeStartTime(startTime);
            var normalizedWindow = NormalizeWindow(windowStart, windowEnd);

            var task = _scheduledTaskRepository.Get(id);

            if (task == null)
            {
                throw new KeyNotFoundException($"Scheduled task {id} not found.");
            }

            if (IsConfigDrivenInterval(task.TypeName) && interval != task.Interval)
            {
                throw new InvalidOperationException("Interval for this task is managed via Settings (Backup/RSS/Refresh Monitored Downloads). Only Start Time and Run Window can be changed here.");
            }

            if (task.TypeName == typeof(RssSyncCommand).FullName && interval > 0 && interval < 10)
            {
                throw new ArgumentOutOfRangeException(nameof(interval), "RSS Sync interval must be 0 (disabled) or at least 10 minutes.");
            }

            task.Interval = interval;
            task.StartTime = normalizedStartTime;
            task.WindowStart = normalizedWindow.Start;
            task.WindowEnd = normalizedWindow.End;

            _scheduledTaskRepository.Update(task);

            var cached = _cache.Find(task.TypeName);

            if (cached != null)
            {
                cached.Interval = task.Interval;
                cached.StartTime = task.StartTime;
                cached.WindowStart = task.WindowStart;
                cached.WindowEnd = task.WindowEnd;
            }
            else
            {
                _cache.Set(task.TypeName, task);
            }

            return task;
        }

        public static string NormalizeStartTime(string startTime)
        {
            if (string.IsNullOrWhiteSpace(startTime))
            {
                return null;
            }

            var trimmed = startTime.Trim();

            if (!TimeSpan.TryParse(trimmed, out var parsed))
            {
                throw new ArgumentException("Start Time must be in HH:mm format (UTC, 00:00-23:59).", nameof(startTime));
            }

            if (parsed < TimeSpan.Zero || parsed >= TimeSpan.FromDays(1))
            {
                throw new ArgumentOutOfRangeException(nameof(startTime), "Start Time must be between 00:00 and 23:59 UTC.");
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

            var start = NormalizeStartTime(windowStart);
            var end = NormalizeStartTime(windowEnd);

            if (start == end)
            {
                throw new ArgumentException("Run window start and end must differ.", nameof(windowEnd));
            }

            return (start, end);
        }

        private static bool IsConfigDrivenInterval(string typeName)
        {
            return typeName == typeof(BackupCommand).FullName ||
                   typeName == typeof(RssSyncCommand).FullName ||
                   typeName == typeof(RefreshMonitoredDownloadsCommand).FullName;
        }

        private List<ScheduledTask> BuildDefaultTasks()
        {
            return new List<ScheduledTask>
                {
                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(MessagingCleanupCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(ClearExpiredCacheCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 6 * 60,
                        TypeName = typeof(ApplicationCheckUpdateCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 6 * 60,
                        TypeName = typeof(CheckHealthCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(RefreshMovieCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(RefreshPerformersCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(RefreshStudiosCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(HousekeepingCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(CleanUpRecycleBinCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 24 * 60,
                        TypeName = typeof(RefreshCollectionsCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = GetBackupInterval(),
                        TypeName = typeof(BackupCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = GetRssSyncInterval(),
                        TypeName = typeof(RssSyncCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 5,
                        TypeName = typeof(ImportListSyncCommand).FullName
                    },

                    new ScheduledTask
                    {
                        Interval = 30,
                        TypeName = typeof(GenerateOsHashesCommand).FullName,
                        Priority = CommandPriority.Low
                    },

                    new ScheduledTask
                    {
                        Interval = 60,
                        TypeName = typeof(GenerateVideoHashesCommand).FullName,
                        Priority = CommandPriority.Low
                    },

                    new ScheduledTask
                    {
                        Interval = GetRefreshMonitoredInterval(),
                        TypeName = typeof(RefreshMonitoredDownloadsCommand).FullName,
                        Priority = CommandPriority.High
                    }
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
                    // Backup/RSS/Refresh Monitored intervals are owned by Settings.
                    currentDefinition.Interval = defaultTask.Interval;
                }

                // Otherwise preserve the user's custom Interval/StartTime/Window.
                // Normalize any legacy free-form time values. Invalid stored
                // windows are dropped rather than crashing startup.
                currentDefinition.StartTime = NormalizeStartTime(currentDefinition.StartTime);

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

        public void HandleAsync(ConfigSavedEvent message)
        {
            var rss = _scheduledTaskRepository.GetDefinition(typeof(RssSyncCommand));
            rss.Interval = GetRssSyncInterval();

            var backup = _scheduledTaskRepository.GetDefinition(typeof(BackupCommand));
            backup.Interval = GetBackupInterval();

            var refreshMonitoredDownloads = _scheduledTaskRepository.GetDefinition(typeof(RefreshMonitoredDownloadsCommand));
            refreshMonitoredDownloads.Interval = GetRefreshMonitoredInterval();

            _scheduledTaskRepository.UpdateMany(new List<ScheduledTask> { rss, refreshMonitoredDownloads, backup });

            _cache.Find(rss.TypeName).Interval = rss.Interval;
            _cache.Find(backup.TypeName).Interval = backup.Interval;
            _cache.Find(refreshMonitoredDownloads.TypeName).Interval = refreshMonitoredDownloads.Interval;
        }
    }
}
