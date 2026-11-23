using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Moq;
using NUnit.Framework;
using NzbDrone.Common;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies.Performers.Commands;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.Messaging.Commands
{
    [TestFixture]
    public class CommandExecutorFixture : TestBase<CommandExecutor>
    {
        private CommandQueue _commandQueue;
        private Mock<IExecute<CommandA>> _executorA;
        private Mock<IExecute<CommandB>> _executorB;

        [SetUp]
        public void Setup()
        {
            _executorA = new Mock<IExecute<CommandA>>();
            _executorB = new Mock<IExecute<CommandB>>();

            Mocker.GetMock<IServiceFactory>()
                  .Setup(c => c.Build(typeof(IExecute<CommandA>)))
                  .Returns(_executorA.Object);

            Mocker.GetMock<IServiceFactory>()
                  .Setup(c => c.Build(typeof(IExecute<CommandB>)))
                  .Returns(_executorB.Object);
        }

        [TearDown]
        public void TearDown()
        {
            Subject.Handle(new ApplicationShutdownRequested());

            // Give the threads a bit of time to shut down.
            Thread.Sleep(10);
        }

        private void GivenCommandQueue()
        {
            _commandQueue = new CommandQueue();

            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Queue(It.IsAny<CancellationToken>()))
                  .Returns(_commandQueue.GetConsumingEnumerable);
        }

        private void QueueAndWaitForExecution(CommandModel commandModel, bool waitPublish = false)
        {
            var waitEventComplete = new ManualResetEventSlim();
            var waitEventPublish = new ManualResetEventSlim();

            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Complete(It.Is<CommandModel>(c => c == commandModel), It.IsAny<string>()))
                  .Callback(() => waitEventComplete.Set());

            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Fail(It.Is<CommandModel>(c => c == commandModel), It.IsAny<string>(), It.IsAny<Exception>()))
                  .Callback(() => waitEventComplete.Set());

            Mocker.GetMock<IEventAggregator>()
                  .Setup(s => s.PublishEvent<CommandExecutedEvent>(It.IsAny<CommandExecutedEvent>()))
                  .Callback(() => waitEventPublish.Set());

            _commandQueue.Add(commandModel);

            if (!waitEventComplete.Wait(15000))
            {
                Assert.Fail("Command did not Complete/Fail within 15 sec");
            }

            if (waitPublish && !waitEventPublish.Wait(500))
            {
                Assert.Fail("Command did not Publish within 500 msec");
            }
        }

        [Test]
        public void should_start_executor_threads()
        {
            Subject.Handle(new ApplicationStartedEvent());

            Mocker.GetMock<IManageCommandQueue>()
                  .Verify(v => v.Queue(It.IsAny<CancellationToken>()), Times.AtLeastOnce());
        }

        [Test]
        public void should_keep_executing_after_previous_executor_shuts_down()
        {
            _commandQueue = new CommandQueue();

            Mocker.GetMock<IManageCommandQueue>()
                  .Setup(s => s.Queue(It.IsAny<CancellationToken>()))
                  .Returns<CancellationToken>(token => _commandQueue.GetConsumingEnumerable(token));

            var commandA = new CommandA();
            var commandModel = new CommandModel
            {
                Body = commandA
            };

            var restarted = new CommandExecutor(Mocker.GetMock<IServiceFactory>().Object,
                                                Mocker.GetMock<IManageCommandQueue>().Object,
                                                Mocker.GetMock<ICommandCancellationService>().Object,
                                                Mocker.GetMock<IEventAggregator>().Object,
                                                TestLogger);

            Subject.Handle(new ApplicationStartedEvent());
            restarted.Handle(new ApplicationStartedEvent());
            Subject.Handle(new ApplicationShutdownRequested());

            try
            {
                QueueAndWaitForExecution(commandModel);

                _executorA.Verify(c => c.Execute(commandA), Times.Once());
            }
            finally
            {
                restarted.Handle(new ApplicationShutdownRequested());
            }
        }

        [Test]
        public void should_execute_on_executor()
        {
            GivenCommandQueue();
            var commandA = new CommandA();
            var commandModel = new CommandModel
            {
                Body = commandA
            };

            Subject.Handle(new ApplicationStartedEvent());

            QueueAndWaitForExecution(commandModel);

            _executorA.Verify(c => c.Execute(commandA), Times.Once());
        }

        [Test]
        public void should_not_execute_on_incompatible_executor()
        {
            GivenCommandQueue();
            var commandA = new CommandA();
            var commandModel = new CommandModel
            {
                Body = commandA
            };

            Subject.Handle(new ApplicationStartedEvent());

            QueueAndWaitForExecution(commandModel);

            _executorA.Verify(c => c.Execute(commandA), Times.Once());
            _executorB.Verify(c => c.Execute(It.IsAny<CommandB>()), Times.Never());
        }

        [Test]
        public void broken_executor_should_publish_executed_event()
        {
            GivenCommandQueue();
            var commandA = new CommandA();
            var commandModel = new CommandModel
            {
                Body = commandA
            };

            _executorA.Setup(s => s.Execute(It.IsAny<CommandA>()))
                      .Throws(new NotImplementedException());

            Subject.Handle(new ApplicationStartedEvent());

            QueueAndWaitForExecution(commandModel, true);

            VerifyEventPublished<CommandExecutedEvent>();

            ExceptionVerification.WaitForErrors(1, 500);
        }

        [Test]
        public void should_publish_executed_event_on_success()
        {
            GivenCommandQueue();
            var commandA = new CommandA();
            var commandModel = new CommandModel
            {
                Body = commandA
            };

            Subject.Handle(new ApplicationStartedEvent());

            QueueAndWaitForExecution(commandModel, true);

            VerifyEventPublished<CommandExecutedEvent>();
        }

        [Test]
        public void should_use_completion_message()
        {
            GivenCommandQueue();
            var commandA = new CommandA();
            var commandModel = new CommandModel
            {
                Body = commandA
            };

            Subject.Handle(new ApplicationStartedEvent());

            QueueAndWaitForExecution(commandModel);

            Mocker.GetMock<IManageCommandQueue>()
                  .Verify(s => s.Complete(It.Is<CommandModel>(c => c == commandModel), commandA.CompletionMessage), Times.Once());
        }

        [Test]
        public void should_use_last_progress_message_if_completion_message_is_null()
        {
            GivenCommandQueue();
            var commandB = new CommandB();
            var commandModel = new CommandModel
            {
                Body = commandB,
                Message = "Do work"
            };

            Subject.Handle(new ApplicationStartedEvent());

            QueueAndWaitForExecution(commandModel);

            Mocker.GetMock<IManageCommandQueue>()
                  .Verify(s => s.Complete(It.Is<CommandModel>(c => c == commandModel), commandModel.Message), Times.Once());
        }

        [Test]
        public void cancelled_command_should_be_marked_cancelled_not_failed()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var command = new RefreshPerformersCommand(new List<int> { 1 }) { CancellationToken = cts.Token };
            var commandModel = new CommandModel
            {
                Id = 1,
                Name = "RefreshPerformers",
                Status = CommandStatus.Started,
                StartedAt = DateTime.UtcNow,
                Body = command
            };

            Mocker.GetMock<IServiceFactory>()
                  .Setup(s => s.Build(typeof(IExecute<RefreshPerformersCommand>)))
                  .Returns(Mocker.GetMock<IExecute<RefreshPerformersCommand>>().Object);
            Mocker.GetMock<IExecute<RefreshPerformersCommand>>()
                  .Setup(h => h.Execute(It.IsAny<RefreshPerformersCommand>()))
                  .Throws(new OperationCanceledException());
            Mocker.GetMock<ICommandCancellationService>()
                  .Setup(s => s.Register(1))
                  .Returns(cts.Token);

            InvokeExecuteCommand(command, commandModel);

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.CancelRunning(commandModel, "Cancelled"), Times.Once);
            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Complete(It.IsAny<CommandModel>(), It.IsAny<string>()), Times.Never);
            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Fail(It.IsAny<CommandModel>(), It.IsAny<string>(), It.IsAny<Exception>()), Times.Never);
        }

        [Test]
        public void foreign_cancellation_should_fail_command()
        {
            var command = new RefreshPerformersCommand(new List<int> { 1 }) { CancellationToken = CancellationToken.None };
            var commandModel = new CommandModel
            {
                Id = 1,
                Name = "RefreshPerformers",
                Status = CommandStatus.Started,
                StartedAt = DateTime.UtcNow,
                Body = command
            };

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
            Assert.Throws<TargetInvocationException>(() => InvokeExecuteCommand(command, commandModel));

            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.CancelRunning(It.IsAny<CommandModel>(), It.IsAny<string>()), Times.Never);
            Mocker.GetMock<IManageCommandQueue>().Verify(m => m.Fail(commandModel, "Failed", It.IsAny<Exception>()), Times.Once);
        }

        private void InvokeExecuteCommand<TCommand>(TCommand command, CommandModel commandModel)
            where TCommand : Command
        {
            var method = typeof(CommandExecutor).GetMethod("ExecuteCommand", BindingFlags.NonPublic | BindingFlags.Instance);
            var generic = method.MakeGenericMethod(typeof(TCommand));
            generic.Invoke(Subject, new object[] { command, commandModel });
        }
    }

    public class CommandA : Command
    {
        public CommandA(int id = 0)
        {
        }
    }

    public class CommandB : Command
    {
        public override string CompletionMessage => null;
    }
}
