import assert from 'node:assert/strict';
import { test } from 'node:test';
import formatDurationSeconds from './formatDurationSeconds.ts';

test('formats durations under an hour as minutes and seconds', () => {
  assert.equal(formatDurationSeconds(1500), '25:00');
  assert.equal(formatDurationSeconds(944.4), '15:44');
  assert.equal(formatDurationSeconds(5), '0:05');
});

test('formats durations of an hour or more with hours', () => {
  assert.equal(formatDurationSeconds(3600), '1:00:00');
  assert.equal(formatDurationSeconds(7325), '2:02:05');
});
