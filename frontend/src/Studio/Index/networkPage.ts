import { resetPage } from '../../Helpers/Hooks/usePage.ts';

// Studios and a network mount separate index instances, so a per-instance ref
// cannot detect a switch between them. Track the last viewed network at module
// scope and reset the network page only when the network changes, leaving it
// intact on remounts so browser back returns to the same page.
export function createNetworkPageTracker() {
  let lastNetwork: string | undefined = undefined;

  return (network: string | undefined) => {
    if (network && network !== lastNetwork) {
      lastNetwork = network;
      resetPage('networkIndex');
    }
  };
}
