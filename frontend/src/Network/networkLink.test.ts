import assert from 'node:assert/strict';
import { test } from 'node:test';
import { networkLink } from './networkLink.ts';

test('encodes spaces and reserved characters in the query param', () => {
  assert.equal(
    networkLink('Adult Time Originals'),
    '/network?name=Adult%20Time%20Originals'
  );
  assert.equal(networkLink('A/B #1?'), '/network?name=A%2FB%20%231%3F');
  assert.equal(networkLink('100% Studios'), '/network?name=100%25%20Studios');
});
