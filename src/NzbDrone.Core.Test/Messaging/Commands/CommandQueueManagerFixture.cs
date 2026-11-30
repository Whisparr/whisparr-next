using System;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandQueueManagerFixture : CoreTest<CommandQueueManager>
    {
        [Test]
        public void cancel_queued_command_should_remove_without_signalling()
        {
            Mocker.GetMock<ICommandRepository>().Setup(r => r.Insert(It.IsAny<CommandModel>())).Returns((CommandModel c) => c);

            var model = Subject.Push(new RefreshCollectionsCommand());

            Subject.Cancel(model.Id);

            Mocker.GetMock<ICommandCancellationService>().Verify(s => s.Cancel(It.IsAny<int>()), Times.Never);
            Subject.All().Should().BeEmpty();
        }

        [Test]
        public void cancel_started_command_should_signal_cancellation()
        {
            Mocker.GetMock<ICommandRepository>().Setup(r => r.Insert(It.IsAny<CommandModel>())).Returns((CommandModel c) => c);
            Mocker.GetMock<ICommandCancellationService>().Setup(s => s.Cancel(7)).Returns(true);

            var model = Subject.Push(new RefreshCollectionsCommand());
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
                Name = "RefreshCollections",
                Status = CommandStatus.Started,
                StartedAt = DateTime.UtcNow.AddMinutes(-5),
                Body = new RefreshCollectionsCommand()
            };

            Subject.CancelRunning(model, "Cancelled");

            Assert.That(model.Status, Is.EqualTo(CommandStatus.Cancelled));
            Assert.That(model.EndedAt, Is.Not.Null);
            Mocker.GetMock<ICommandRepository>().Verify(r => r.End(model), Times.Once);
        }
    }
}
