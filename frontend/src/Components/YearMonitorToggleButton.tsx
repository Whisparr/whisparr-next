import React from 'react';
import MonitorToggleButton, {
  MonitorToggleButtonProps,
} from 'Components/MonitorToggleButton';
import translate from 'Utilities/String/translate';
import { getYearMonitoringStatus } from './yearMonitoringState';

interface YearMonitorToggleButtonProps {
  className?: string;
  works: ReadonlyArray<{ monitored: boolean }>;
  onPress: MonitorToggleButtonProps['onPress'];
}

function YearMonitorToggleButton({
  className,
  works,
  onPress,
}: Readonly<YearMonitorToggleButtonProps>) {
  const { state, monitoredCount, totalCount, tooltipKey } =
    getYearMonitoringStatus(works);
  const tooltip = translate(tooltipKey, {
    monitored: monitoredCount,
    total: totalCount,
  });

  return (
    <MonitorToggleButton
      className={className}
      monitored={state === 'all'}
      partiallyMonitored={state === 'partial'}
      tooltip={tooltip}
      size={24}
      isSaving={false}
      onPress={onPress}
    />
  );
}

export default YearMonitorToggleButton;
