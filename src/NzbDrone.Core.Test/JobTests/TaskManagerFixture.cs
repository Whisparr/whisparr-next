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

            var updated = Subject.UpdateSchedule(1, 720, "03:30");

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

            var updated = Subject.UpdateSchedule(1, 1440, "");

            Assert.That(updated.StartTime, Is.Null);
        }

        [Test]
        public void update_schedule_should_reject_out_of_range_interval()
        {
            Mocker.GetMock<IScheduledTaskRepository>().Setup(r => r.Get(1)).Returns(new ScheduledTask { Id = 1 });

            Assert.Throws<ArgumentOutOfRangeException>(() => Subject.UpdateSchedule(1, -1, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => Subject.UpdateSchedule(1, 43201, null));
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
