import assert from 'node:assert/strict';
import { test } from 'node:test';
import { getYearMonitoringStatus } from './yearMonitoringState.ts';

test('a year with no monitored items has the unmonitored state', () => {
  assert.deepEqual(
    getYearMonitoringStatus([{ monitored: false }, { monitored: false }]),
    {
      state: 'none',
      monitoredCount: 0,
      totalCount: 2,
      tooltipKey: 'YearMonitorClickToMonitorAll',
    }
  );
});

test('a year with one of two items monitored has the partially monitored state', () => {
  assert.deepEqual(
    getYearMonitoringStatus([{ monitored: true }, { monitored: false }]),
    {
      state: 'partial',
      monitoredCount: 1,
      totalCount: 2,
      tooltipKey: 'YearMonitorClickToMonitorAll',
    }
  );
});

test('file availability does not affect the monitoring state', () => {
  const worksWithFiles = [
    { monitored: true, sizeOnDisk: 100, movieFileId: 1 },
    { monitored: false, sizeOnDisk: 200, movieFileId: 2 },
  ];

  const expected = {
    state: 'partial',
    monitoredCount: 1,
    totalCount: 2,
    tooltipKey: 'YearMonitorClickToMonitorAll',
  };

  assert.deepEqual(getYearMonitoringStatus(worksWithFiles), expected);
  assert.deepEqual(
    getYearMonitoringStatus(
      worksWithFiles.map((work) => ({
        ...work,
        sizeOnDisk: 0,
        movieFileId: null,
      }))
    ),
    expected
  );
});

test('a year with all items monitored has the fully monitored state', () => {
  assert.deepEqual(
    getYearMonitoringStatus([{ monitored: true }, { monitored: true }]),
    {
      state: 'all',
      monitoredCount: 2,
      totalCount: 2,
      tooltipKey: 'YearMonitorClickToUnmonitorAll',
    }
  );
});

test('an empty year is not treated as fully monitored', () => {
  assert.deepEqual(getYearMonitoringStatus([]), {
    state: 'none',
    monitoredCount: 0,
    totalCount: 0,
    tooltipKey: 'YearMonitorClickToMonitorAll',
  });
});
