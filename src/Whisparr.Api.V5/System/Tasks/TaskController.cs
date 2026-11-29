using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Datastore.Events;
using NzbDrone.Core.Jobs;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.SignalR;
using Whisparr.Http;
using Whisparr.Http.REST;
using Whisparr.Http.REST.Attributes;

namespace Whisparr.Api.V5.System.Tasks
{
    [V5ApiController("system/task")]
    public class TaskController : RestControllerWithSignalR<TaskResource, ScheduledTask>, IHandle<CommandExecutedEvent>
    {
        private readonly ITaskManager _taskManager;

        public TaskController(ITaskManager taskManager, IBroadcastSignalRMessage broadcastSignalRMessage)
            : base(broadcastSignalRMessage)
        {
            _taskManager = taskManager;
        }

        [HttpGet]
        public List<TaskResource> GetAll()
        {
            return _taskManager.GetAll()
                               .Select(ConvertToResource)
                               .OrderBy(t => t.Name)
                               .ToList();
        }

        protected override TaskResource GetResourceById(int id)
        {
            var task = _taskManager.GetAll()
                               .SingleOrDefault(t => t.Id == id);

            if (task == null)
            {
                return null;
            }

            return ConvertToResource(task);
        }

        private TaskResource ConvertToResource(ScheduledTask scheduledTask)
        {
            var taskName = scheduledTask.TypeName.Split('.').Last().Replace("Command", "");

            var nextExecution = scheduledTask.Interval <= 0
                ? DateTime.MaxValue
                : _taskManager.GetNextExecution(scheduledTask);

            return new TaskResource
            {
                Id = scheduledTask.Id,
                Name = taskName.SplitCamelCase(),
                TaskName = taskName,
                Interval = scheduledTask.Interval,
                DefaultInterval = _taskManager.GetDefaultInterval(scheduledTask.TypeName),
                StartTime = scheduledTask.StartTime,
                WindowStart = scheduledTask.WindowStart,
                WindowEnd = scheduledTask.WindowEnd,
                LastExecution = scheduledTask.LastExecution,
                LastStartTime = scheduledTask.LastStartTime,
                NextExecution = nextExecution
            };
        }

        [RestPutById]
        [Consumes("application/json")]
        public ActionResult<TaskResource> UpdateSchedule([FromBody] TaskResource resource)
        {
            if (resource.Interval < 0 || resource.Interval > 43200)
            {
                throw new BadRequestException("Interval must be between 0 and 43200 minutes (0 disables the task).");
            }

            try
            {
                var updated = _taskManager.UpdateSchedule(resource.Id, resource.Interval, resource.StartTime, resource.WindowStart, resource.WindowEnd);

                BroadcastResourceChange(ModelAction.Updated, updated.Id);

                return Accepted(updated.Id);
            }
            catch (KeyNotFoundException)
            {
                return NotFound();
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new BadRequestException(ex.Message);
            }
            catch (ArgumentException ex)
            {
                throw new BadRequestException(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                throw new BadRequestException(ex.Message);
            }
        }

        [NonAction]
        public void Handle(CommandExecutedEvent message)
        {
            BroadcastResourceChange(ModelAction.Sync);
        }
    }
}
