import assert from 'node:assert/strict';
import { test } from 'node:test';
import { networkPath } from './networkPath.ts';

test('encodes spaces and reserved path characters', () => {
  assert.equal(
    networkPath('Adult Time Originals'),
    '/network/Adult%20Time%20Originals'
  );
  assert.equal(networkPath('A/B #1?'), '/network/A%2FB%20%231%3F');
});
