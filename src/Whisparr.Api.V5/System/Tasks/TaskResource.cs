using System;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.System.Tasks
{
    public class TaskResource : RestResource
    {
        public string Name { get; set; }
        public string TaskName { get; set; }
        public int Interval { get; set; }
        public int DefaultInterval { get; set; }

        /// <summary>
        /// Optional daily start time (UTC, "HH:mm"). Null means interval scheduling.
        /// </summary>
        public string StartTime { get; set; }

        /// <summary>
        /// Optional run window (UTC, "HH:mm"). Both or neither. Null means any time.
        /// </summary>
        public string WindowStart { get; set; }
        public string WindowEnd { get; set; }
        public DateTime LastExecution { get; set; }
        public DateTime LastStartTime { get; set; }
        public DateTime NextExecution { get; set; }

        public TimeSpan LastDuration => LastExecution - LastStartTime;
    }
}
