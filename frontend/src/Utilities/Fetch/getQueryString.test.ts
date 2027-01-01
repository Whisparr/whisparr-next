import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { PropertyFilter } from 'Filters/Filter';
import getQueryString from './getQueryString.ts';

test('array-valued string filters carry their operator', () => {
  const result = getQueryString({
    filters: [
      {
        key: 'movieTitle',
        value: ['Taboo', 'Affair'],
        type: 'notContains',
      },
    ],
  });

  assert.equal(
    result,
    '?movieTitle=Taboo&movieTitle=Affair&movieTitleOp=notContains'
  );
});

test('scalar filters carry their operator', () => {
  const result = getQueryString({
    filters: [{ key: 'eventType', value: '9', type: 'equal' }],
  });

  assert.equal(result, '?eventType=9&eventTypeOp=equal');
});

test('filters without a type do not emit an operator', () => {
  const result = getQueryString({
    filters: [{ key: 'movieTitle', value: ['Taboo'] } as PropertyFilter],
  });

  assert.equal(result, '?movieTitle=Taboo');
});

test('plain array params do not gain an operator', () => {
  const result = getQueryString({ movieIds: [1, 2] });

  assert.equal(result, '?movieIds=1&movieIds=2');
});

test('multiple filters keep each operator paired with its key', () => {
  const result = getQueryString({
    filters: [
      { key: 'movieTitle', value: ['Taboo'], type: 'startsWith' },
      { key: 'protocols', value: [1, 2], type: 'equal' },
    ],
  });

  assert.equal(
    result,
    '?movieTitle=Taboo&movieTitleOp=startsWith&protocols=1&protocols=2&protocolsOp=equal'
  );
});
