import useApiMutation from 'Helpers/Hooks/useApiMutation';
import Task from 'typings/Task';

interface UpdateTaskPayload {
  id: number;
  interval: number;
  startTime: string | null;
}

const useUpdateScheduledTask = () => {
  return useApiMutation<Task, UpdateTaskPayload>({
    method: 'PUT',
    path: ({ id }) => `/system/task/${id}`,
    body: ({ id, interval, startTime }) => ({
      id,
      interval,
      startTime,
    }),
  });
};

export default useUpdateScheduledTask;
