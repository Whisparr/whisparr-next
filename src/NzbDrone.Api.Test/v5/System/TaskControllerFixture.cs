using System;
using System.Collections.Generic;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Jobs;
using NzbDrone.Test.Common;
using Whisparr.Api.V5.System.Tasks;
using Whisparr.Http.REST;

namespace NzbDrone.Api.Test.v5.System
{
    [TestFixture]
    public class TaskControllerFixture : TestBase<TaskController>
    {
        private ScheduledTask ScheduledTask()
        {
            return new ScheduledTask
            {
                Id = 10,
                TypeName = "NzbDrone.Core.Movies.Commands.RefreshMovieCommand",
                CustomInterval = 720,
                LastExecution = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc),
                LastStartTime = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc),
                WindowStart = "01:00",
                WindowEnd = "06:00"
            };
        }

        private void GivenTask()
        {
            Mocker.GetMock<ITaskManager>().Setup(m => m.GetAll()).Returns(new List<ScheduledTask> { ScheduledTask() });
            Mocker.GetMock<ITaskManager>().Setup(m => m.GetEffectiveInterval(It.IsAny<ScheduledTask>())).Returns(720);
            Mocker.GetMock<ITaskManager>().Setup(m => m.GetDefaultInterval(It.IsAny<string>())).Returns(1440);
            Mocker.GetMock<ITaskManager>().Setup(m => m.IsConfigDrivenInterval(It.IsAny<string>())).Returns(false);
            Mocker.GetMock<ITaskManager>()
                .Setup(m => m.GetNextExecution(It.IsAny<ScheduledTask>()))
                .Returns(new DateTime(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc));
        }

        [Test]
        public void get_should_map_schedule_fields()
        {
            GivenTask();

            var resource = Subject.GetAll().Should().ContainSingle().Subject;

            resource.Interval.Should().Be(720);
            resource.DefaultInterval.Should().Be(1440);
            resource.IsConfigDrivenInterval.Should().BeFalse();
            resource.TimeZoneId.Should().Be(TimeZoneInfo.Local.Id);
            resource.WindowStart.Should().Be("01:00");
            resource.WindowEnd.Should().Be("06:00");
        }

        [Test]
        public void put_should_update_schedule()
        {
            GivenTask();

            Mocker.GetMock<ITaskManager>()
                .Setup(m => m.UpdateSchedule(10, 60, "01:00", "06:00"))
                .Returns(ScheduledTask());

            var result = Subject.UpdateSchedule(new TaskResource { Id = 10, Interval = 60, WindowStart = "01:00", WindowEnd = "06:00" });

            Mocker.GetMock<ITaskManager>().Verify(m => m.UpdateSchedule(10, 60, "01:00", "06:00"), Times.Once);
            result.Result.Should().BeOfType<AcceptedAtActionResult>();
        }

        [Test]
        public void put_unknown_task_should_return_not_found()
        {
            Mocker.GetMock<ITaskManager>()
                .Setup(m => m.UpdateSchedule(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new KeyNotFoundException());

            var result = Subject.UpdateSchedule(new TaskResource { Id = 99, Interval = 60 });

            result.Result.Should().BeOfType<NotFoundResult>();
        }

        [Test]
        public void put_invalid_interval_should_throw_bad_request()
        {
            Mocker.GetMock<ITaskManager>()
                .Setup(m => m.UpdateSchedule(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new ArgumentOutOfRangeException(nameof(TaskResource.Interval)));

            Assert.Throws<BadRequestException>(() => Subject.UpdateSchedule(new TaskResource { Id = 10, Interval = -1 }));
        }

        [Test]
        public void put_partial_window_should_throw_bad_request()
        {
            Mocker.GetMock<ITaskManager>()
                .Setup(m => m.UpdateSchedule(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>()))
                .Throws(new ArgumentException("Run window needs both a start and an end time, or neither."));

            Assert.Throws<BadRequestException>(() => Subject.UpdateSchedule(new TaskResource { Id = 10, Interval = 60, WindowStart = "01:00" }));
        }
    }
}
