import assert from 'node:assert/strict';
import { test } from 'node:test';
import { getPage, resetPage, setPage } from '../../Helpers/Hooks/usePage.ts';
import { createNetworkPageTracker } from './networkPage.ts';

test('switching to a different network after a remount resets its page', () => {
  resetPage('studioIndex');
  resetPage('networkIndex');
  setPage('studioIndex', 5);
  setPage('networkIndex', 2);

  // One module-level tracker survives index unmounts.
  const track = createNetworkPageTracker();
  track('Naughty America');
  assert.equal(getPage('networkIndex'), 1);
  assert.equal(getPage('studioIndex'), 5);

  setPage('networkIndex', 3);

  // A separate index instance mounts for the next network.
  track('Team Skeet');
  assert.equal(getPage('networkIndex'), 1);
  assert.equal(getPage('studioIndex'), 5);
});

test('remounting the same network preserves its page', () => {
  resetPage('networkIndex');
  const track = createNetworkPageTracker();
  track('Naughty America');
  setPage('networkIndex', 4);

  track('Naughty America');
  assert.equal(getPage('networkIndex'), 4);
});

test('visiting Studios leaves the network page intact, then switching resets it', () => {
  resetPage('networkIndex');
  const track = createNetworkPageTracker();
  track('Naughty America');
  setPage('networkIndex', 2);

  // The Studios index mounts with no network and must not reset the network page.
  track(undefined);
  assert.equal(getPage('networkIndex'), 2);

  track('Team Skeet');
  assert.equal(getPage('networkIndex'), 1);
});
