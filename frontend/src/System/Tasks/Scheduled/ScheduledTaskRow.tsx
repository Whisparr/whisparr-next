import moment from 'moment';
import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  useCancelCommand,
  useCommand,
  useExecuteCommand,
} from 'Commands/useCommands';
import IconButton from 'Components/Link/IconButton';
import SpinnerIconButton from 'Components/Link/SpinnerIconButton';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import TableRow from 'Components/Table/TableRow';
import useModalOpenState from 'Helpers/Hooks/useModalOpenState';
import { icons, kinds } from 'Helpers/Props';
import { useUiSettingsValues } from 'Settings/UI/useUiSettings';
import { isCommandExecuting } from 'Utilities/Command';
import formatDate from 'Utilities/Date/formatDate';
import formatDateTime from 'Utilities/Date/formatDateTime';
import formatTimeSpan from 'Utilities/Date/formatTimeSpan';
import translate from 'Utilities/String/translate';
import ScheduledTaskEditModal from './ScheduledTaskEditModal';
import styles from './ScheduledTaskRow.module.css';

interface ScheduledTaskRowProps {
  id: number;
  taskName: string;
  name: string;
  interval: number;
  defaultInterval: number;
  startTime: string | null;
  windowStart: string | null;
  windowEnd: string | null;
  lastExecution: string;
  lastStartTime: string;
  lastDuration: string;
  nextExecution: string;
}

const CONFIG_DRIVEN_TASKS = new Set([
  'Backup',
  'RssSync',
  'RefreshMonitoredDownloads',
]);

function ScheduledTaskRow(props: Readonly<ScheduledTaskRowProps>) {
  const {
    id,
    taskName,
    name,
    interval,
    defaultInterval,
    startTime,
    windowStart,
    windowEnd,
    lastExecution,
    lastStartTime,
    lastDuration,
    nextExecution,
  } = props;

  const executeCommand = useExecuteCommand();

  const [isEditModalOpen, openEditModal, closeEditModal] =
    useModalOpenState(false);

  const [isStopConfirmModalOpen, openStopConfirmModal, closeStopConfirmModal] =
    useModalOpenState(false);

  const {
    showRelativeDates,
    longDateFormat,
    shortDateFormat,
    timeFormat,
    timeZone,
  } = useUiSettingsValues();
  const command = useCommand(taskName);
  const { cancelCommand } = useCancelCommand(command?.id ?? 0);

  const [time, setTime] = useState(Date.now());

  const isQueued = !!(command && command.status === 'queued');
  const isExecuting = isCommandExecuting(command);
  const isDisabled = interval === 0;
  const executeNow = !isDisabled && moment().isAfter(nextExecution);
  const hasNextExecutionTime = !isDisabled && !executeNow;
  const hasLastStartTime = moment(lastStartTime).isAfter('2010-01-01');

  const duration = useMemo(() => {
    return moment
      .duration(interval, 'minutes')
      .humanize()
      .replace(/^an?(?=\s)/, '1');
  }, [interval]);

  const { lastExecutionTime, nextExecutionTime } = useMemo(() => {
    const isDisabled = interval === 0;

    if (showRelativeDates && time) {
      return {
        lastExecutionTime: moment(lastExecution).fromNow(),
        nextExecutionTime: isDisabled ? '-' : moment(nextExecution).fromNow(),
      };
    }

    return {
      lastExecutionTime: formatDate(lastExecution, shortDateFormat),
      nextExecutionTime: isDisabled
        ? '-'
        : formatDate(nextExecution, shortDateFormat),
    };
  }, [
    time,
    interval,
    lastExecution,
    nextExecution,
    showRelativeDates,
    shortDateFormat,
  ]);

  const handleExecutePress = useCallback(() => {
    executeCommand({
      name: taskName,
    });
  }, [taskName, executeCommand]);

  const handleStopPress = useCallback(() => {
    cancelCommand();
    closeStopConfirmModal();
  }, [cancelCommand, closeStopConfirmModal]);

  useEffect(() => {
    const interval = setInterval(() => setTime(Date.now()), 1000);

    return () => {
      clearInterval(interval);
    };
  }, [setTime]);

  const runLabel = translate('RunTaskWithName', { name });
  const stopLabel = translate('StopTaskWithName', { name });
  const editLabel = translate('EditTaskWithName', { name });

  return (
    <TableRow>
      <TableRowCell>{name}</TableRowCell>
      <TableRowCell className={styles.interval}>
        {isDisabled ? 'disabled' : duration}
      </TableRowCell>

      <TableRowCell className={styles.lastExecution}>
        {startTime ?? '-'}
      </TableRowCell>

      <TableRowCell className={styles.lastExecution}>
        {windowStart && windowEnd ? `${windowStart} - ${windowEnd}` : '-'}
      </TableRowCell>

      <TableRowCell
        className={styles.lastExecution}
        title={formatDateTime(lastExecution, longDateFormat, timeFormat, {
          timeZone,
        })}
      >
        {lastExecutionTime}
      </TableRowCell>

      {hasLastStartTime ? (
        <TableRowCell className={styles.lastDuration} title={lastDuration}>
          {formatTimeSpan(lastDuration)}
        </TableRowCell>
      ) : (
        <TableRowCell className={styles.lastDuration}>-</TableRowCell>
      )}

      {isDisabled ? (
        <TableRowCell className={styles.nextExecution}>-</TableRowCell>
      ) : null}

      {executeNow && isQueued ? (
        <TableRowCell className={styles.nextExecution}>queued</TableRowCell>
      ) : null}

      {executeNow && !isQueued ? (
        <TableRowCell className={styles.nextExecution}>now</TableRowCell>
      ) : null}

      {hasNextExecutionTime ? (
        <TableRowCell
          className={styles.nextExecution}
          title={formatDateTime(nextExecution, longDateFormat, timeFormat, {
            includeSeconds: true,
            timeZone,
          })}
        >
          {nextExecutionTime}
        </TableRowCell>
      ) : null}

      <TableRowCell className={styles.actions}>
        <IconButton
          name={icons.EDIT}
          title={editLabel}
          aria-label={editLabel}
          onPress={openEditModal}
        />

        <SpinnerIconButton
          name={icons.REFRESH}
          spinningName={icons.REFRESH}
          title={runLabel}
          aria-label={runLabel}
          isSpinning={isExecuting}
          onPress={handleExecutePress}
        />

        {isExecuting && command ? (
          <IconButton
            name={icons.REMOVE}
            title={stopLabel}
            aria-label={stopLabel}
            onPress={openStopConfirmModal}
          />
        ) : null}
      </TableRowCell>

      <ConfirmModal
        isOpen={isStopConfirmModalOpen}
        kind={kinds.DANGER}
        title={stopLabel}
        message={translate('CancelRunningTask')}
        confirmLabel={translate('YesCancel')}
        cancelLabel={translate('NoLeaveIt')}
        onConfirm={handleStopPress}
        onCancel={closeStopConfirmModal}
      />

      <ScheduledTaskEditModal
        id={id}
        name={name}
        interval={interval}
        defaultInterval={defaultInterval}
        startTime={startTime}
        windowStart={windowStart}
        windowEnd={windowEnd}
        isConfigDrivenInterval={CONFIG_DRIVEN_TASKS.has(taskName)}
        isOpen={isEditModalOpen}
        onModalClose={closeEditModal}
      />
    </TableRow>
  );
}

export default ScheduledTaskRow;
