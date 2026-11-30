using System;
using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Jobs;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.JobTests
{
    [TestFixture]
    public class SchedulerFixture : CoreTest<Scheduler>
    {
        private static ScheduledTask WindowedTask()
        {
            return new ScheduledTask
            {
                Id = 1,
                TypeName = typeof(RefreshMovieCommand).FullName,
                CustomInterval = 1440,
                LastExecution = DateTime.UtcNow.AddDays(-1),
                LastStartTime = DateTime.UtcNow.AddDays(-1),
                WindowStart = "01:00",
                WindowEnd = "06:00"
            };
        }

        private static CommandModel ScheduledCommand(int id, string name)
        {
            return new CommandModel
            {
                Id = id,
                Name = name,
                Status = CommandStatus.Started,
                StartedAt = DateTime.UtcNow,
                Trigger = CommandTrigger.Scheduled,
                Body = new RefreshMovieCommand(new List<int> { 1 })
            };
        }

        [Test]
        public void should_cancel_scheduled_command_running_outside_its_window()
        {
            var task = WindowedTask();
            var command = ScheduledCommand(7, "RefreshMovie");

            Mocker.GetMock<ITaskManager>().Setup(m => m.GetAll()).Returns(new List<ScheduledTask> { task });
            Mocker.GetMock<ITaskManager>().Setup(m => m.IsWithinRunWindow(It.IsAny<ScheduledTask>(), It.IsAny<DateTime>())).Returns(false);
            Mocker.GetMock<IManageCommandQueue>().Setup(m => m.All()).Returns(new List<CommandModel> { command });

            Subject.CancelOutOfWindowCommands();

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Cancel(7), Times.Once);
        }

        [Test]
        public void should_not_cancel_scheduled_command_inside_its_window()
        {
            var task = WindowedTask();
            var command = ScheduledCommand(7, "RefreshMovie");

            Mocker.GetMock<ITaskManager>().Setup(m => m.GetAll()).Returns(new List<ScheduledTask> { task });
            Mocker.GetMock<ITaskManager>().Setup(m => m.IsWithinRunWindow(It.IsAny<ScheduledTask>(), It.IsAny<DateTime>())).Returns(true);
            Mocker.GetMock<IManageCommandQueue>().Setup(m => m.All()).Returns(new List<CommandModel> { command });

            Subject.CancelOutOfWindowCommands();

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Cancel(It.IsAny<int>()), Times.Never);
        }

        [Test]
        public void should_not_cancel_manual_command_outside_window()
        {
            var task = WindowedTask();
            var command = ScheduledCommand(7, "RefreshMovie");
            command.Trigger = CommandTrigger.Manual;

            Mocker.GetMock<ITaskManager>().Setup(m => m.GetAll()).Returns(new List<ScheduledTask> { task });
            Mocker.GetMock<IManageCommandQueue>().Setup(m => m.All()).Returns(new List<CommandModel> { command });

            Subject.CancelOutOfWindowCommands();

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Cancel(It.IsAny<int>()), Times.Never);
        }

        [Test]
        public void should_ignore_commands_without_a_matching_windowed_task()
        {
            var command = ScheduledCommand(7, "RefreshMovie");

            Mocker.GetMock<ITaskManager>().Setup(m => m.GetAll()).Returns(new List<ScheduledTask>());
            Mocker.GetMock<IManageCommandQueue>().Setup(m => m.All()).Returns(new List<CommandModel> { command });

            Subject.CancelOutOfWindowCommands();

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Cancel(It.IsAny<int>()), Times.Never);
        }
    }
}
