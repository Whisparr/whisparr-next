using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Moq;
using NUnit.Framework;
using NzbDrone.Common;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Movies.Performers.Commands;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandExecutorFixture : CoreTest<CommandExecutor>
    {
        private void InvokeExecuteCommand<TCommand>(TCommand command, CommandModel model)
            where TCommand : Command
        {
            var method = typeof(CommandExecutor).GetMethod("ExecuteCommand", BindingFlags.NonPublic | BindingFlags.Instance);
            var generic = method.MakeGenericMethod(typeof(TCommand));
            generic.Invoke(Subject, new object[] { command, model });
        }

        private static CommandModel StartedModel(int id)
        {
            return new CommandModel
            {
                Id = id,
                Name = "RefreshPerformers",
                Status = CommandStatus.Started,
                StartedAt = DateTime.UtcNow,
                Body = new RefreshPerformersCommand(new List<int> { 1 })
                {
                    CancellationToken = new CancellationToken(true)
                }
            };
        }

        [Test]
        public void cancelled_command_should_be_marked_cancelled_not_failed()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var command = new RefreshPerformersCommand(new List<int> { 1 });
            var model = StartedModel(1);
            model.Body = command;

            Mocker.GetMock<IServiceFactory>()
                .Setup(s => s.Build(typeof(IExecute<RefreshPerformersCommand>)))
                .Returns(Mocker.GetMock<IExecute<RefreshPerformersCommand>>().Object);
            Mocker.GetMock<IExecute<RefreshPerformersCommand>>()
                .Setup(h => h.Execute(It.IsAny<RefreshPerformersCommand>()))
                .Throws(new OperationCanceledException());
            Mocker.GetMock<ICommandCancellationService>()
                .Setup(s => s.Register(1))
                .Returns(cts.Token);

            InvokeExecuteCommand(command, model);

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.CancelRunning(model, "Cancelled"), Times.Once);
            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Complete(It.IsAny<CommandModel>(), It.IsAny<string>()), Times.Never);
            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Fail(It.IsAny<CommandModel>(), It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        [Test]
        public void foreign_cancellation_should_fail_command()
        {
            var command = new RefreshPerformersCommand(new List<int> { 1 });
            var model = StartedModel(1);
            model.Body = command;

            Mocker.GetMock<IServiceFactory>()
                .Setup(s => s.Build(typeof(IExecute<RefreshPerformersCommand>)))
                .Returns(Mocker.GetMock<IExecute<RefreshPerformersCommand>>().Object);
            Mocker.GetMock<IExecute<RefreshPerformersCommand>>()
                .Setup(h => h.Execute(It.IsAny<RefreshPerformersCommand>()))
                .Throws(new OperationCanceledException());
            Mocker.GetMock<ICommandCancellationService>()
                .Setup(s => s.Register(1))
                .Returns(CancellationToken.None);

            // The generic catch rethrows, which reflection surfaces as a TargetInvocationException.
            Assert.Throws<TargetInvocationException>(() => InvokeExecuteCommand(command, model));

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.CancelRunning(It.IsAny<CommandModel>(), It.IsAny<string>()), Times.Never);
            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Fail(model, "Failed", It.IsAny<Exception>()), Times.Once);
        }
    }
}
