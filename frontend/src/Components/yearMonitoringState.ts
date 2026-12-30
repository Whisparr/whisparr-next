export type YearMonitoringState = 'none' | 'partial' | 'all';

export type YearMonitorTooltipKey =
  'YearMonitorClickToMonitorAll' | 'YearMonitorClickToUnmonitorAll';

export interface YearMonitoringStatus {
  state: YearMonitoringState;
  monitoredCount: number;
  totalCount: number;
  tooltipKey: YearMonitorTooltipKey;
}

export function getYearMonitoringStatus(
  works: ReadonlyArray<{ monitored: boolean }>
): YearMonitoringStatus {
  const totalCount = works.length;
  const monitoredCount = works.filter((work) => work.monitored).length;
  const allMonitored = totalCount > 0 && monitoredCount === totalCount;
  let state: YearMonitoringState = 'none';

  if (allMonitored) {
    state = 'all';
  } else if (monitoredCount > 0) {
    state = 'partial';
  }

  return {
    state,
    monitoredCount,
    totalCount,
    tooltipKey: allMonitored
      ? 'YearMonitorClickToUnmonitorAll'
      : 'YearMonitorClickToMonitorAll',
  };
}
