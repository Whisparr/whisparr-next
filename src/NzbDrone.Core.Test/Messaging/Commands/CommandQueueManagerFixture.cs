using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.ProgressMessaging;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandQueueManagerFixture : CoreTest<CommandQueueManager>
    {
        [SetUp]
        public void Setup()
        {
            var id = 0;
            var commands = new List<CommandModel>();

            Mocker.GetMock<ICommandRepository>()
                  .Setup(s => s.Insert(It.IsAny<CommandModel>()))
                  .Returns<CommandModel>(c =>
                  {
                      c.Id = id + 1;
                      commands.Add(c);
                      id++;

                      return c;
                  });

            Mocker.GetMock<ICommandRepository>()
                  .Setup(s => s.Get(It.IsAny<int>()))
                  .Returns<int>(c =>
                  {
                      return commands.SingleOrDefault(e => e.Id == c);
                  });
        }

        [Test]
        public void should_set_progress_and_publish_update()
        {
            var command = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());
            var progress = new CommandProgress { Phase = "Linking files", Done = 1, Total = 10, Percent = 10 };

            Subject.SetProgress(command, progress);

            command.Progress.Should().BeEquivalentTo(progress);

            Mocker.GetMock<IEventAggregator>()
                  .Verify(v => v.PublishEvent(It.Is<CommandUpdatedEvent>(e => e.Command == command)), Times.Once());
        }

        [TestCase(double.NaN, 0)]
        [TestCase(150, 100)]
        [TestCase(-5, 0)]
        public void should_normalize_percent_when_setting_progress(double percent, double expected)
        {
            var command = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());

            Subject.SetProgress(command, new CommandProgress { Phase = "Linking files", Done = 1, Total = 10, Percent = percent });

            command.Progress.Percent.Should().Be(expected);
        }

        [Test]
        public void should_not_remove_commands_for_five_minutes_after_they_end()
        {
            var command = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());

            // Start the command to mimic CommandQueue's behaviour
            command.StartedAt = DateTime.Now;
            command.Status = CommandStatus.Started;

            Subject.Start(command);
            Subject.Complete(command, "All done");
            Subject.CleanCommands();

            Subject.Get(command.Id).Should().NotBeNull();

            Mocker.GetMock<ICommandRepository>()
                  .Verify(v => v.Get(It.IsAny<int>()), Times.Never());
        }

        [Test]
        public void cancel_queued_command_should_remove_without_signalling()
        {
            var model = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());

            Subject.Cancel(model.Id);

            Subject.All().Should().BeEmpty();
            Mocker.GetMock<ICommandCancellationService>().Verify(s => s.Cancel(It.IsAny<int>()), Times.Never);
        }

        [Test]
        public void cancel_started_command_should_signal_cancellation()
        {
            Mocker.GetMock<ICommandCancellationService>().Setup(s => s.Cancel(7)).Returns(true);

            var model = Subject.Push<RefreshMonitoredDownloadsCommand>(new RefreshMonitoredDownloadsCommand());
            model.Id = 7;
            model.Status = CommandStatus.Started;
            model.StartedAt = DateTime.UtcNow;

            Subject.Cancel(7);

            Mocker.GetMock<ICommandCancellationService>().Verify(s => s.Cancel(7), Times.Once);
        }

        [Test]
        public void cancel_unknown_command_should_throw()
        {
            Assert.Throws<NzbDroneClientException>(() => Subject.Cancel(99));
        }

        [Test]
        public void cancel_running_should_mark_command_cancelled()
        {
            var model = new CommandModel
            {
                Id = 7,
                Name = "RefreshMonitoredDownloads",
                Status = CommandStatus.Started,
                StartedAt = DateTime.UtcNow.AddMinutes(-5),
                Body = new RefreshMonitoredDownloadsCommand()
            };

            Subject.CancelRunning(model, "Cancelled");

            model.Status.Should().Be(CommandStatus.Cancelled);
            model.EndedAt.Should().NotBeNull();
            Mocker.GetMock<ICommandRepository>().Verify(r => r.End(model), Times.Once);
        }
    }
}
