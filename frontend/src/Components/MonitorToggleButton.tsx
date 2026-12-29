import classNames from 'classnames';
import React, { SyntheticEvent, useCallback, useMemo } from 'react';
import SpinnerIconButton from 'Components/Link/SpinnerIconButton';
import { icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import styles from './MonitorToggleButton.module.css';

export interface MonitorToggleButtonProps {
  className?: string;
  monitored: boolean;
  partiallyMonitored?: boolean;
  moviesMonitored?: boolean;
  javMonitored?: boolean;
  type?: string;
  size?: number;
  isDisabled?: boolean;
  tooltip?: string;
  isSaving?: boolean;
  onPress: (
    value: MonitorTogglePressValue,
    options: { shiftKey: boolean }
  ) => unknown;
}

// `onPress` is handed an object only when `type` selects one of the two-state
// movie/scene toggles; every other caller, `javMonitor` included, gets a bare
// boolean.
export type MonitorTogglePressValue =
  boolean | { monitored: boolean; moviesMonitored: boolean };

export function getToggledMonitored(value: MonitorTogglePressValue) {
  return typeof value === 'boolean' ? value : value.monitored;
}

function getTooltip(
  monitored: boolean,
  partiallyMonitored: boolean,
  type?: string,
  isDisabled?: boolean,
  tooltip?: string
) {
  if (tooltip) return tooltip;
  if (isDisabled)
    return 'Cannot toggle monitored state when movie is unmonitored';

  if (partiallyMonitored && !type) {
    return translate('TogglePartiallyMonitoredToMonitored');
  }

  if (monitored) {
    const monitoredLabels: Record<string, string> = {
      movieMonitor: translate('ToggleMonitoredToUnmonitoredMovies'),
      sceneMonitor: translate('ToggleMonitoredToUnmonitoredScenes'),
      javMonitor: translate('ToggleMonitoredToUnmonitoredJav'),
    };
    return monitoredLabels[type ?? ''] ?? 'Monitored, click to unmonitor';
  }

  const unMonitoredLabels: Record<string, string> = {
    movieMonitor: translate('ToggleUnmonitoredToMonitoredMovies'),
    sceneMonitor: translate('ToggleUnmonitoredToMonitoredScenes'),
    javMonitor: translate('ToggleUnmonitoredToMonitoredJav'),
  };
  return (
    unMonitoredLabels[type ?? ''] ?? translate('ToggleUnmonitoredToMonitored')
  );
}

function MonitorToggleButton(props: Readonly<MonitorToggleButtonProps>) {
  const {
    className = styles.toggleButton,
    monitored,
    partiallyMonitored = false,
    moviesMonitored = false,
    javMonitored = false,
    type,
    isDisabled = false,
    tooltip,
    isSaving = false,
    size,
    onPress,
    ...otherProps
  } = props;

  let monitorType: 'movie' | 'scene' | undefined = undefined;

  switch (type) {
    case 'movieMonitor':
      monitorType = 'movie';
      break;
    case 'sceneMonitor':
      monitorType = 'scene';
      break;
    default:
      monitorType = undefined;
  }

  let monitoredValue = monitored;

  if (monitorType === 'movie') {
    monitoredValue = moviesMonitored;
  } else if (type === 'javMonitor') {
    monitoredValue = javMonitored;
  }

  let iconName = icons.UNMONITORED;

  // There is no unmonitored disc, so an unmonitored JAV toggle is the disc dimmed
  const isJav = type === 'javMonitor';

  if (isJav) {
    iconName = icons.DISC;
  } else if (monitorType) {
    const iconSet =
      monitorType === 'movie'
        ? { monitored: icons.FILM, unmonitored: icons.FILMUNMONITOR }
        : { monitored: icons.SCENE, unmonitored: icons.SCENEUNMONITOR };
    iconName = monitoredValue ? iconSet.monitored : iconSet.unmonitored;
  } else if (partiallyMonitored) {
    iconName = icons.PARTIALLY_MONITORED;
  } else if (monitoredValue) {
    iconName = icons.MONITORED;
  }

  const title = useMemo(
    () =>
      getTooltip(monitoredValue, partiallyMonitored, type, isDisabled, tooltip),
    [monitoredValue, partiallyMonitored, type, isDisabled, tooltip]
  );

  const handlePress = useCallback(
    (event: SyntheticEvent<HTMLLinkElement, MouseEvent>) => {
      const shiftKey = event.nativeEvent.shiftKey;

      if (type === 'movieMonitor') {
        onPress({ monitored, moviesMonitored: !moviesMonitored }, { shiftKey });
      } else if (type === 'sceneMonitor') {
        onPress({ monitored: !monitored, moviesMonitored }, { shiftKey });
      } else if (type === 'javMonitor') {
        onPress(!javMonitored, { shiftKey });
      } else {
        onPress(!monitored, { shiftKey });
      }
    },
    [monitored, moviesMonitored, javMonitored, type, onPress]
  );

  return (
    <SpinnerIconButton
      className={classNames(
        className,
        isDisabled && styles.isDisabled,
        isJav && !monitoredValue && styles.unmonitoredJav
      )}
      name={iconName}
      size={size}
      title={title}
      aria-label={title}
      isDisabled={isDisabled}
      isSpinning={isSaving}
      {...otherProps}
      onPress={handlePress}
    />
  );
}

export default MonitorToggleButton;
