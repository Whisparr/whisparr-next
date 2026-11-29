import useApiMutation from 'Helpers/Hooks/useApiMutation';
import Task from 'typings/Task';

interface UpdateTaskPayload {
  id: number;
  interval: number;
  startTime: string | null;
  windowStart: string | null;
  windowEnd: string | null;
}

const useUpdateScheduledTask = () => {
  return useApiMutation<Task, UpdateTaskPayload>({
    method: 'PUT',
    path: ({ id }) => `/system/task/${id}`,
    body: ({ id, interval, startTime, windowStart, windowEnd }) => ({
      id,
      interval,
      startTime,
      windowStart,
      windowEnd,
    }),
  });
};

export default useUpdateScheduledTask;
