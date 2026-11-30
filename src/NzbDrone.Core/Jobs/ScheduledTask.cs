using System;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Commands;

namespace NzbDrone.Core.Jobs
{
    public class ScheduledTask : ModelBase
    {
        public string TypeName { get; set; }
        public int Interval { get; set; }

        // User interval override in minutes. Null means the shipped default in Interval.
        public int? CustomInterval { get; set; }
        public DateTime LastExecution { get; set; }
        public DateTime LastStartTime { get; set; }
        public CommandPriority Priority { get; set; }

        // Optional run window (server local time, "HH:mm"). When both are set,
        // a due task only runs inside the window and otherwise waits for it to open.
        // Supports overnight windows (e.g. 22:00-06:00). Null/empty means any time.
        public string WindowStart { get; set; }
        public string WindowEnd { get; set; }

        public ScheduledTask()
        {
            Priority = CommandPriority.Low;
        }
    }
}
