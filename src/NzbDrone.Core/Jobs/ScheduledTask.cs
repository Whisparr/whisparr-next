using System;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Jobs
{
    public class ScheduledTask : ModelBase
    {
        public string TypeName { get; set; }
        public int Interval { get; set; }
        public DateTime LastExecution { get; set; }
        public DateTime LastStartTime { get; set; }
        public CommandPriority Priority { get; set; }

        // Optional daily start time (UTC, "HH:mm"). When set, the task runs
        // once daily at that time instead of Interval minutes after last run.
        // Null/empty means pure interval scheduling.
        public string StartTime { get; set; }

        // Optional run window (UTC, "HH:mm"). When both are set, a due task
        // only runs inside the window and otherwise waits for it to open.
        // Supports overnight windows (e.g. 22:00-06:00). Null/empty means any time.
        public string WindowStart { get; set; }
        public string WindowEnd { get; set; }

        public ScheduledTask()
        {
            Priority = CommandPriority.Low;
        }
    }
}
