import ModelBase from 'App/ModelBase';

interface Task extends ModelBase {
  name: string;
  taskName: string;
  interval: number;
  defaultInterval: number;
  isConfigDrivenInterval: boolean;
  timeZone: string;
  windowStart: string | null;
  windowEnd: string | null;
  lastExecution: string;
  lastStartTime: string;
  nextExecution: string;
  lastDuration: string;
}

export default Task;
