import { QueryClient } from '@tanstack/react-query';

export function invalidateNetworkQueries(queryClient: QueryClient) {
  queryClient.invalidateQueries({ queryKey: ['/studio/networks'] });
  queryClient.invalidateQueries({ queryKey: ['/studio/network/works'] });
}
