using System;
using System.Collections.Generic;
using System.Linq;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Cache;
using NzbDrone.Core.Jobs;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.RootFolders.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.JobTests
{
    [TestFixture]
    public class TaskManagerFixture : CoreTest<TaskManager>
    {
        [Test]
        public void should_not_schedule_finding_matches_for_unmapped_files()
        {
            var scheduled = new List<string>();

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.All()).Returns(new List<ScheduledTask>());
            Mocker.GetMock<IScheduledTaskRepository>()
                  .Setup(r => r.Upsert(It.IsAny<ScheduledTask>()))
                  .Callback((ScheduledTask t) => scheduled.Add(t.TypeName))
                  .Returns((ScheduledTask t) => t);

            Subject.Handle(new ApplicationStartedEvent());

            Assert.That(scheduled, Is.Not.Empty);
            Assert.That(scheduled, Does.Not.Contain(typeof(FindUnmappedFileMatchesCommand).FullName));
        }

        [Test]
        public void get_next_execution_should_use_interval_when_no_start_time()
        {
            var lastExecution = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution };

            var next = Subject.GetNextExecution(task, lastExecution.AddHours(2));

            Assert.That(next, Is.EqualTo(lastExecution.AddMinutes(60)));
        }

        [Test]
        public void get_next_execution_should_pin_to_daily_start_time()
        {
            // Last ran yesterday at 02:05, pinned to 02:00 -> next run today at 02:00.
            var lastExecution = new DateTime(2026, 11, 27, 2, 5, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 1440, LastExecution = lastExecution, StartTime = "02:00" };

            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc));

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 28, 2, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_not_drift_after_long_running_task()
        {
            // 14h task started at 02:00 completes at 16:00 -> next run stays pinned to 02:00 next day.
            var lastExecution = new DateTime(2026, 11, 28, 16, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 1440, LastExecution = lastExecution, StartTime = "02:00" };

            var next = Subject.GetNextExecution(task, lastExecution);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 29, 2, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_run_same_day_when_start_time_still_ahead()
        {
            var lastExecution = new DateTime(2026, 11, 27, 1, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 1440, LastExecution = lastExecution, StartTime = "02:00" };

            var next = Subject.GetNextExecution(task, lastExecution);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 27, 2, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_fall_back_to_interval_for_invalid_start_time()
        {
            var lastExecution = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution, StartTime = "not-a-time" };

            var next = Subject.GetNextExecution(task, lastExecution.AddHours(2));

            Assert.That(next, Is.EqualTo(lastExecution.AddMinutes(60)));
        }

        [Test]
        public void normalize_start_time_should_return_null_for_empty()
        {
            Assert.That(TaskManager.NormalizeStartTime(null), Is.Null);
            Assert.That(TaskManager.NormalizeStartTime(""), Is.Null);
            Assert.That(TaskManager.NormalizeStartTime("   "), Is.Null);
        }

        [Test]
        public void normalize_start_time_should_normalize_valid_time()
        {
            Assert.That(TaskManager.NormalizeStartTime("2:00"), Is.EqualTo("02:00"));
            Assert.That(TaskManager.NormalizeStartTime(" 23:59 "), Is.EqualTo("23:59"));
        }

        [Test]
        public void normalize_start_time_should_reject_invalid_time()
        {
            Assert.Throws<ArgumentException>(() => TaskManager.NormalizeStartTime("25:00"));
            Assert.Throws<ArgumentException>(() => TaskManager.NormalizeStartTime("nope"));
        }

        [Test]
        public void update_schedule_should_persist_interval_and_start_time()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var task = new ScheduledTask
            {
                Id = 1,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                Interval = 1440,
                LastExecution = DateTime.UtcNow
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(task);
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Update(It.IsAny<ScheduledTask>())).Returns((ScheduledTask t) => t);

            var updated = Subject.UpdateSchedule(1, 720, "03:30", null, null);

            Assert.That(updated.Interval, Is.EqualTo(720));
            Assert.That(updated.StartTime, Is.EqualTo("03:30"));
            Mocker.GetMock<IScheduledTaskRepository>().Verify(r => r.Update(It.Is<ScheduledTask>(t => t.Interval == 720 && t.StartTime == "03:30")), Times.Once);
        }

        [Test]
        public void update_schedule_should_clear_start_time_when_empty()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var task = new ScheduledTask
            {
                Id = 1,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                Interval = 1440,
                StartTime = "02:00",
                LastExecution = DateTime.UtcNow
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(task);
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Update(It.IsAny<ScheduledTask>())).Returns((ScheduledTask t) => t);

            var updated = Subject.UpdateSchedule(1, 1440, "", null, null);

            Assert.That(updated.StartTime, Is.Null);
        }

        [Test]
        public void update_schedule_should_reject_out_of_range_interval()
        {
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(new ScheduledTask { Id = 1 });

            Assert.Throws<ArgumentOutOfRangeException>(() => Subject.UpdateSchedule(1, -1, null, null, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => Subject.UpdateSchedule(1, 43201, null, null, null));
        }

        [Test]
        public void get_next_execution_should_wait_for_window_to_open()
        {
            // Due at 10:00, window 01:00-06:00 already passed today -> tomorrow 01:00.
            var lastExecution = new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution, WindowStart = "01:00", WindowEnd = "06:00" };

            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 10, 5, 0, DateTimeKind.Utc));

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_run_when_due_inside_window()
        {
            var lastExecution = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution, WindowStart = "01:00", WindowEnd = "06:00" };

            // Due 02:00, now 03:00 inside window -> pending at due time.
            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 3, 0, 0, DateTimeKind.Utc));

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 28, 2, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_support_overnight_window()
        {
            var lastExecution = new DateTime(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution, WindowStart = "22:00", WindowEnd = "06:00" };

            // Due 21:00, now 21:30 outside window -> waits for 22:00 today.
            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 21, 30, 0, DateTimeKind.Utc));

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 28, 22, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_run_inside_overnight_window()
        {
            var lastExecution = new DateTime(2026, 11, 28, 22, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution, WindowStart = "22:00", WindowEnd = "06:00" };

            // Due 23:00, now 02:00 next day (inside overnight window) -> pending at due time.
            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 29, 2, 0, 0, DateTimeKind.Utc));

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 28, 23, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_ignore_invalid_window()
        {
            var lastExecution = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { Interval = 60, LastExecution = lastExecution, WindowStart = "06:00", WindowEnd = "06:00" };

            var next = Subject.GetNextExecution(task, lastExecution.AddHours(2));

            Assert.That(next, Is.EqualTo(lastExecution.AddMinutes(60)));
        }

        [Test]
        public void get_default_interval_should_return_shipped_values()
        {
            Assert.That(Subject.GetDefaultInterval(typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName), Is.EqualTo(1440));
            Assert.That(Subject.GetDefaultInterval(typeof(NzbDrone.Core.ImportLists.ImportListSyncCommand).FullName), Is.EqualTo(5));
            Assert.That(Subject.GetDefaultInterval(typeof(NzbDrone.Core.MediaFiles.Fingerprints.Commands.GenerateVideoHashesCommand).FullName), Is.EqualTo(60));
            Assert.That(Subject.GetDefaultInterval("Unknown.Type"), Is.EqualTo(1440));
        }

        [Test]
        public void get_default_interval_should_follow_config_for_managed_tasks()
        {
            Mocker.GetMock<NzbDrone.Core.Configuration.IConfigService>().Setup(s => s.BackupInterval).Returns(7);
            Mocker.GetMock<NzbDrone.Core.Configuration.IConfigService>().Setup(s => s.RssSyncInterval).Returns(15);
            Mocker.GetMock<NzbDrone.Core.Configuration.IConfigService>().Setup(s => s.CheckForFinishedDownloadInterval).Returns(2);

            Assert.That(Subject.GetDefaultInterval(typeof(NzbDrone.Core.Backup.BackupCommand).FullName), Is.EqualTo(10080));
            Assert.That(Subject.GetDefaultInterval(typeof(NzbDrone.Core.Indexers.RssSyncCommand).FullName), Is.EqualTo(15));
            Assert.That(Subject.GetDefaultInterval(typeof(NzbDrone.Core.Download.RefreshMonitoredDownloadsCommand).FullName), Is.EqualTo(2));
        }

        [Test]
        public void update_schedule_should_persist_run_window()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var task = new ScheduledTask
            {
                Id = 1,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                Interval = 1440,
                LastExecution = DateTime.UtcNow
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(task);
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Update(It.IsAny<ScheduledTask>())).Returns((ScheduledTask t) => t);

            var updated = Subject.UpdateSchedule(1, 1440, null, "1:00", "6:00");

            Assert.That(updated.WindowStart, Is.EqualTo("01:00"));
            Assert.That(updated.WindowEnd, Is.EqualTo("06:00"));
        }

        [Test]
        public void update_schedule_should_reject_partial_or_equal_window()
        {
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(new ScheduledTask { Id = 1, TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName, Interval = 1440 });

            Assert.Throws<ArgumentException>(() => Subject.UpdateSchedule(1, 1440, null, "01:00", null));
            Assert.Throws<ArgumentException>(() => Subject.UpdateSchedule(1, 1440, null, "02:00", "02:00"));
        }

        [Test]
        public void is_within_run_window_should_return_true_when_no_window()
        {
            var task = new ScheduledTask { WindowStart = null, WindowEnd = null };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc)), Is.True);
        }

        [Test]
        public void is_within_run_window_should_check_daytime_window()
        {
            var task = new ScheduledTask { WindowStart = "01:00", WindowEnd = "06:00" };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 3, 0, 0, DateTimeKind.Utc)), Is.True);
            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 7, 0, 0, DateTimeKind.Utc)), Is.False);
        }

        [Test]
        public void is_within_run_window_should_check_overnight_window()
        {
            var task = new ScheduledTask { WindowStart = "22:00", WindowEnd = "06:00" };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 23, 0, 0, DateTimeKind.Utc)), Is.True);
            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 29, 3, 0, 0, DateTimeKind.Utc)), Is.True);
            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc)), Is.False);
        }

        [Test]
        public void is_within_run_window_should_return_true_for_invalid_window()
        {
            var task = new ScheduledTask { WindowStart = "06:00", WindowEnd = "06:00" };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc)), Is.True);
        }

        [Test]
        public void startup_should_preserve_custom_interval_and_start_time()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var existing = new ScheduledTask
            {
                Id = 7,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                Interval = 720,
                StartTime = "03:30",
                LastExecution = new DateTime(2026, 11, 27, 3, 30, 0, DateTimeKind.Utc)
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.All()).Returns(new List<ScheduledTask> { existing });

            var upserted = new List<ScheduledTask>();
            Mocker.GetMock<IScheduledTaskRepository>()
                  .Setup(r => r.Upsert(It.IsAny<ScheduledTask>()))
                  .Callback((ScheduledTask t) => upserted.Add(t))
                  .Returns((ScheduledTask t) => t);

            Subject.Handle(new ApplicationStartedEvent());

            var preserved = upserted.Single(t => t.TypeName == existing.TypeName);
            Assert.That(preserved.Interval, Is.EqualTo(720));
            Assert.That(preserved.StartTime, Is.EqualTo("03:30"));
        }
    }
}
