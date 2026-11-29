using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.TPL;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using Timer = System.Timers.Timer;

namespace NzbDrone.Core.Jobs
{
    public class Scheduler :
        IHandle<ApplicationStartedEvent>,
        IHandle<ApplicationShutdownRequested>
    {
        private readonly ITaskManager _taskManager;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly Logger _logger;

        // Per instance, not static: an in-process restart builds a new container, and a shared
        // timer would keep firing the previous container's scheduler alongside the new one.
        private readonly Timer _timer = new();
        private CancellationTokenSource _cancellationTokenSource;

        public Scheduler(ITaskManager taskManager, IManageCommandQueue commandQueueManager, Logger logger)
        {
            _taskManager = taskManager;
            _commandQueueManager = commandQueueManager;
            _logger = logger;
        }

        private void ExecuteCommands()
        {
            try
            {
                _timer.Enabled = false;

                var tasks = _taskManager.GetPending().ToList();

                _logger.Trace("Pending Tasks: {0}", tasks.Count);

                foreach (var task in tasks)
                {
                    _commandQueueManager.Push(task.TypeName, task.LastExecution, task.LastStartTime, task.Priority, CommandTrigger.Scheduled);
                }

                CancelOutOfWindowCommands();
            }
            finally
            {
                if (!_cancellationTokenSource.IsCancellationRequested)
                {
                    _timer.Enabled = true;
                }
            }
        }

        private void CancelOutOfWindowCommands()
        {
            try
            {
                var now = DateTime.UtcNow;
                var windowedTasks = _taskManager.GetAll()
                    .Where(t => !string.IsNullOrWhiteSpace(t.WindowStart) && !string.IsNullOrWhiteSpace(t.WindowEnd))
                    .ToList();

                if (!windowedTasks.Any())
                {
                    return;
                }

                var running = _commandQueueManager.All()
                    .Where(c => c.Status == CommandStatus.Started && c.Trigger == CommandTrigger.Scheduled)
                    .ToList();

                foreach (var command in running)
                {
                    var task = windowedTasks.FirstOrDefault(t => t.TypeName.EndsWith("." + command.Name + "Command", StringComparison.Ordinal));

                    if (task == null || _taskManager.IsWithinRunWindow(task, now))
                    {
                        continue;
                    }

                    _logger.Info("Run window closed for {0}, stopping it cleanly", command.Name);

                    try
                    {
                        _commandQueueManager.Cancel(command.Id);
                    }
                    catch (Exception ex)
                    {
                        _logger.Debug(ex, "Could not cancel out-of-window task {0}", command.Name);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Error while checking run windows");
            }
        }

        public void Handle(ApplicationStartedEvent message)
        {
            _cancellationTokenSource = new CancellationTokenSource();
            _timer.Interval = 1000 * 30;
            _timer.Elapsed += (o, args) => Task.Factory.StartNew(ExecuteCommands, _cancellationTokenSource.Token)
                .LogExceptions();

            _timer.Start();
        }

        public void Handle(ApplicationShutdownRequested message)
        {
            _logger.Info("Shutting down scheduler");

            // Null when setup mode stopped the app before it ever started.
            _cancellationTokenSource?.Cancel(true);
            _timer.Stop();
        }
    }
}
