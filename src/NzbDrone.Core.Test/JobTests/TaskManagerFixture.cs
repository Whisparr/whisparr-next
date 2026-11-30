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
        private static TimeZoneInfo FixedZone(int offsetHours)
        {
            return TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(offsetHours), "Test", "Test");
        }

        private static TimeZoneInfo EasternLikeZone()
        {
            // UTC-5 with US-style DST: spring forward 02:00 -> 03:00 on the second Sunday of March.
            var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                new DateTime(2000, 1, 1),
                new DateTime(2100, 1, 1),
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday));

            return TimeZoneInfo.CreateCustomTimeZone("Eastern-like", TimeSpan.FromHours(-5), "Eastern-like", "EST", "EDT", new[] { rule });
        }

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
        public void get_next_execution_should_use_interval_when_no_window()
        {
            var lastExecution = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { CustomInterval = 60, LastExecution = lastExecution };

            var next = Subject.GetNextExecution(task, lastExecution.AddHours(2), TimeZoneInfo.Utc);

            Assert.That(next, Is.EqualTo(lastExecution.AddMinutes(60)));
        }

        [Test]
        public void get_effective_interval_should_prefer_override_over_default()
        {
            var task = new ScheduledTask
            {
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                CustomInterval = 720
            };

            Assert.That(Subject.GetEffectiveInterval(task), Is.EqualTo(720));
        }

        [Test]
        public void get_effective_interval_should_fall_back_to_default_when_no_override()
        {
            var task = new ScheduledTask
            {
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                CustomInterval = null
            };

            Assert.That(Subject.GetEffectiveInterval(task), Is.EqualTo(1440));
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
        public void update_schedule_should_store_override_when_different_from_default()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var task = new ScheduledTask
            {
                Id = 1,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                CustomInterval = null,
                LastExecution = DateTime.UtcNow
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(task);
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Update(It.IsAny<ScheduledTask>())).Returns((ScheduledTask t) => t);

            var updated = Subject.UpdateSchedule(1, 720, "01:00", "06:00");

            Assert.That(updated.CustomInterval, Is.EqualTo(720));
            Assert.That(updated.WindowStart, Is.EqualTo("01:00"));
            Assert.That(updated.WindowEnd, Is.EqualTo("06:00"));
        }

        [Test]
        public void update_schedule_should_clear_override_when_equal_to_default()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var task = new ScheduledTask
            {
                Id = 1,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                CustomInterval = 720,
                LastExecution = DateTime.UtcNow
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(task);
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Update(It.IsAny<ScheduledTask>())).Returns((ScheduledTask t) => t);

            var updated = Subject.UpdateSchedule(1, 1440, null, null);

            Assert.That(updated.CustomInterval, Is.Null);
            Assert.That(updated.WindowStart, Is.Null);
            Assert.That(updated.WindowEnd, Is.Null);
        }

        [Test]
        public void update_schedule_should_reject_out_of_range_interval()
        {
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(new ScheduledTask { Id = 1 });

            Assert.Throws<ArgumentOutOfRangeException>(() => Subject.UpdateSchedule(1, -1, null, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => Subject.UpdateSchedule(1, 43201, null, null));
        }

        [Test]
        public void update_schedule_should_reject_partial_or_equal_window()
        {
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(new ScheduledTask { Id = 1, TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName, CustomInterval = 1440 });

            Assert.Throws<ArgumentException>(() => Subject.UpdateSchedule(1, 1440, "01:00", null));
            Assert.Throws<ArgumentException>(() => Subject.UpdateSchedule(1, 1440, "02:00", "02:00"));
        }

        [Test]
        public void get_next_execution_should_wait_for_window_to_open()
        {
            // Due at 10:00 UTC, window 09:00-11:00 local (UTC+2) already passed today -> tomorrow 09:00 local.
            var zone = FixedZone(2);
            var lastExecution = new DateTime(2026, 11, 28, 7, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { CustomInterval = 60, LastExecution = lastExecution, LastStartTime = lastExecution, WindowStart = "09:00", WindowEnd = "11:00" };

            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 10, 5, 0, DateTimeKind.Utc), zone);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 29, 7, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_run_when_due_inside_window()
        {
            var zone = FixedZone(2);
            var lastExecution = new DateTime(2026, 11, 28, 7, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { CustomInterval = 60, LastExecution = lastExecution, LastStartTime = lastExecution, WindowStart = "09:00", WindowEnd = "11:00" };

            // Due 08:00 UTC (10:00 local), now 08:30 UTC (10:30 local, inside window) -> pending at due time.
            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 8, 30, 0, DateTimeKind.Utc), zone);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_support_overnight_window()
        {
            var zone = TimeZoneInfo.Utc;
            var lastExecution = new DateTime(2026, 11, 28, 20, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { CustomInterval = 60, LastExecution = lastExecution, LastStartTime = lastExecution, WindowStart = "22:00", WindowEnd = "06:00" };

            // Due 21:00, now 21:30 outside window -> waits for 22:00 today.
            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 21, 30, 0, DateTimeKind.Utc), zone);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 28, 22, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_count_from_start_not_completion()
        {
            // Run started 01:00, finished 04:30, interval 1440 -> next run 01:00 next day, not 04:30.
            var task = new ScheduledTask
            {
                CustomInterval = 1440,
                LastExecution = new DateTime(2026, 11, 28, 4, 30, 0, DateTimeKind.Utc),
                LastStartTime = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc),
                WindowStart = "01:00",
                WindowEnd = "06:00"
            };

            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 4, 30, 0, DateTimeKind.Utc), TimeZoneInfo.Utc);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_not_skip_a_day_when_stopped_at_window_close()
        {
            // Run started 01:00, stopped at window close 06:00:10 -> next run next day 01:00, not the day after.
            var task = new ScheduledTask
            {
                CustomInterval = 1440,
                LastExecution = new DateTime(2026, 11, 28, 6, 0, 10, DateTimeKind.Utc),
                LastStartTime = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc),
                WindowStart = "01:00",
                WindowEnd = "06:00"
            };

            var next = Subject.GetNextExecution(task, new DateTime(2026, 11, 28, 6, 0, 10, DateTimeKind.Utc), TimeZoneInfo.Utc);

            Assert.That(next, Is.EqualTo(new DateTime(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void get_next_execution_should_ignore_invalid_window()
        {
            var lastExecution = new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);
            var task = new ScheduledTask { CustomInterval = 60, LastExecution = lastExecution, LastStartTime = lastExecution, WindowStart = "06:00", WindowEnd = "06:00" };

            var next = Subject.GetNextExecution(task, lastExecution.AddHours(2), TimeZoneInfo.Utc);

            Assert.That(next, Is.EqualTo(lastExecution.AddMinutes(60)));
        }

        [Test]
        public void get_next_execution_should_handle_spring_forward_gap()
        {
            // Window opens at 02:00 local, which does not exist on 2026-03-08 in this zone (springs to 03:00).
            var zone = EasternLikeZone();
            var task = new ScheduledTask
            {
                CustomInterval = 60,
                LastExecution = new DateTime(2026, 3, 8, 5, 30, 0, DateTimeKind.Utc),
                LastStartTime = new DateTime(2026, 3, 8, 5, 30, 0, DateTimeKind.Utc),
                WindowStart = "02:00",
                WindowEnd = "06:00"
            };

            DateTime next = default;
            Assert.DoesNotThrow(() => next = Subject.GetNextExecution(task, new DateTime(2026, 3, 8, 6, 0, 0, DateTimeKind.Utc), zone));

            // 02:00 does not exist -> next valid minute is 03:00 EDT == 07:00 UTC.
            Assert.That(next, Is.EqualTo(new DateTime(2026, 3, 8, 7, 0, 0, DateTimeKind.Utc)));
        }

        [Test]
        public void is_within_run_window_should_return_true_when_no_window()
        {
            var task = new ScheduledTask { WindowStart = null, WindowEnd = null };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Utc), Is.True);
        }

        [Test]
        public void is_within_run_window_should_check_daytime_window_in_zone()
        {
            // 09:30 UTC == 04:30 in UTC-5, inside 01:00-06:00.
            var zone = FixedZone(-5);
            var task = new ScheduledTask { WindowStart = "01:00", WindowEnd = "06:00" };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 9, 30, 0, DateTimeKind.Utc), zone), Is.True);
            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc), zone), Is.False);
        }

        [Test]
        public void is_within_run_window_should_check_overnight_window_in_zone()
        {
            var zone = FixedZone(-5);
            var task = new ScheduledTask { WindowStart = "22:00", WindowEnd = "06:00" };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 29, 4, 0, 0, DateTimeKind.Utc), zone), Is.True);
            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 17, 0, 0, DateTimeKind.Utc), zone), Is.False);
        }

        [Test]
        public void is_within_run_window_should_return_true_for_invalid_window()
        {
            var task = new ScheduledTask { WindowStart = "06:00", WindowEnd = "06:00" };

            Assert.That(Subject.IsWithinRunWindow(task, new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Utc), Is.True);
        }

        [Test]
        public void startup_should_preserve_custom_interval_and_window()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var existing = new ScheduledTask
            {
                Id = 7,
                TypeName = typeof(NzbDrone.Core.Movies.Commands.RefreshMovieCommand).FullName,
                CustomInterval = 720,
                WindowStart = "01:00",
                WindowEnd = "06:00",
                LastExecution = new DateTime(2026, 11, 27, 1, 0, 0, DateTimeKind.Utc)
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.All()).Returns(new List<ScheduledTask> { existing });

            var upserted = new List<ScheduledTask>();
            Mocker.GetMock<IScheduledTaskRepository>()
                  .Setup(r => r.Upsert(It.IsAny<ScheduledTask>()))
                  .Callback((ScheduledTask t) => upserted.Add(t))
                  .Returns((ScheduledTask t) => t);

            Subject.Handle(new ApplicationStartedEvent());

            var preserved = upserted.Single(t => t.TypeName == existing.TypeName);
            Assert.That(preserved.CustomInterval, Is.EqualTo(720));
            Assert.That(preserved.WindowStart, Is.EqualTo("01:00"));
            Assert.That(preserved.WindowEnd, Is.EqualTo("06:00"));
        }

        [Test]
        public void startup_should_drop_overrides_for_config_driven_tasks()
        {
            Mocker.SetConstant<ICacheManager>(new CacheManager());

            var existing = new ScheduledTask
            {
                Id = 7,
                TypeName = typeof(NzbDrone.Core.Indexers.RssSyncCommand).FullName,
                CustomInterval = 42,
                LastExecution = new DateTime(2026, 11, 27, 1, 0, 0, DateTimeKind.Utc)
            };

            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.All()).Returns(new List<ScheduledTask> { existing });

            ScheduledTask upserted = null;
            Mocker.GetMock<IScheduledTaskRepository>()
                  .Setup(r => r.Upsert(It.IsAny<ScheduledTask>()))
                  .Callback((ScheduledTask t) =>
                  {
                      if (t.TypeName == existing.TypeName)
                      {
                          upserted = t;
                      }
                  })
                  .Returns((ScheduledTask t) => t);

            Subject.Handle(new ApplicationStartedEvent());

            Assert.That(upserted, Is.Not.Null);
            Assert.That(upserted.CustomInterval, Is.Null);
        }
    }
}
