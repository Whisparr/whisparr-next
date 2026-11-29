import moment from 'moment';
import React, { useCallback, useEffect, useRef, useState } from 'react';
import { CommandProgress } from 'Commands/Command';
import { useCancelCommand } from 'Commands/useCommands';
import Icon, { IconProps } from 'Components/Icon';
import IconButton from 'Components/Link/IconButton';
import ConfirmModal from 'Components/Modal/ConfirmModal';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import TableRow from 'Components/Table/TableRow';
import useModalOpenState from 'Helpers/Hooks/useModalOpenState';
import { icons, kinds } from 'Helpers/Props';
import { useUiSettingsValues } from 'Settings/UI/useUiSettings';
import formatDate from 'Utilities/Date/formatDate';
import formatDateTime from 'Utilities/Date/formatDateTime';
import formatTimeSpan from 'Utilities/Date/formatTimeSpan';
import titleCase from 'Utilities/String/titleCase';
import translate from 'Utilities/String/translate';
import QueuedTaskRowNameCell from './QueuedTaskRowNameCell';
import styles from './QueuedTaskRow.module.css';

function getStatusIconProps(
  status: string,
  message: string | undefined
): IconProps {
  const title = titleCase(status);

  switch (status) {
    case 'queued':
      return {
        name: icons.PENDING,
        title,
      };

    case 'started':
      return {
        name: icons.REFRESH,
        isSpinning: true,
        title,
      };

    case 'completed':
      return {
        name: icons.CHECK,
        kind: kinds.SUCCESS,
        title: message == null ? title : `${title}: ${message}`,
      };

    case 'failed':
      return {
        name: icons.FATAL,
        kind: kinds.DANGER,
        title: `${title}: ${message}`,
      };

    default:
      return {
        name: icons.UNKNOWN,
        title,
      };
  }
}

function getFormattedDates(
  queued: string,
  started: string | undefined,
  ended: string | undefined,
  showRelativeDates: boolean,
  shortDateFormat: string
) {
  if (showRelativeDates) {
    return {
      queuedAt: moment(queued).fromNow(),
      startedAt: started ? moment(started).fromNow() : '-',
      endedAt: ended ? moment(ended).fromNow() : '-',
    };
  }

  return {
    queuedAt: formatDate(queued, shortDateFormat),
    startedAt: started ? formatDate(started, shortDateFormat) : '-',
    endedAt: ended ? formatDate(ended, shortDateFormat) : '-',
  };
}

interface QueuedTimes {
  queuedAt: string;
  startedAt: string;
  endedAt: string;
}

export interface QueuedTaskRowProps {
  id: number;
  trigger: string;
  commandName: string;
  queued: string;
  started?: string;
  ended?: string;
  status: string;
  duration?: string;
  message?: string;
  clientUserAgent?: string;
  progress?: CommandProgress;
}

export default function QueuedTaskRow(props: Readonly<QueuedTaskRowProps>) {
  const {
    id,
    trigger,
    commandName,
    queued,
    started,
    ended,
    status,
    duration,
    message,
    clientUserAgent,
    progress,
  } = props;

  const { cancelCommand } = useCancelCommand(id);
  const {
    longDateFormat,
    shortDateFormat,
    showRelativeDates,
    timeFormat,
    timeZone,
  } = useUiSettingsValues();

  const updateTimeTimeoutId = useRef<ReturnType<typeof setTimeout> | null>(
    null
  );
  const [times, setTimes] = useState<QueuedTimes>(
    getFormattedDates(
      queued,
      started,
      ended,
      showRelativeDates,
      shortDateFormat
    )
  );

  const [
    isCancelConfirmModalOpen,
    openCancelConfirmModal,
    closeCancelConfirmModal,
  ] = useModalOpenState(false);

  const handleCancelPress = useCallback(() => {
    cancelCommand();
  }, [cancelCommand]);

  useEffect(() => {
    updateTimeTimeoutId.current = setTimeout(() => {
      setTimes(
        getFormattedDates(
          queued,
          started,
          ended,
          showRelativeDates,
          shortDateFormat
        )
      );
    }, 30000);

    return () => {
      if (updateTimeTimeoutId.current) {
        clearTimeout(updateTimeTimeoutId.current);
      }
    };
  }, [queued, started, ended, showRelativeDates, shortDateFormat, setTimes]);

  const { queuedAt, startedAt, endedAt } = times;
  const cancelLabel = translate('CancelTaskWithName', { name: commandName });

  let triggerIcon = icons.QUICK;

  if (trigger === 'manual') {
    triggerIcon = icons.INTERACTIVE;
  } else if (trigger === 'scheduled') {
    triggerIcon = icons.SCHEDULED;
  }

  return (
    <TableRow>
      <TableRowCell className={styles.trigger}>
        <span className={styles.triggerContent}>
          <Icon name={triggerIcon} title={titleCase(trigger)} />

          <Icon {...getStatusIconProps(status, message)} />
        </span>
      </TableRowCell>

      <QueuedTaskRowNameCell
        commandName={commandName}
        message={message}
        clientUserAgent={clientUserAgent}
        status={status}
        started={started}
        progress={progress}
      />

      <TableRowCell
        className={styles.queued}
        title={formatDateTime(queued, longDateFormat, timeFormat, { timeZone })}
      >
        {queuedAt}
      </TableRowCell>

      <TableRowCell
        className={styles.started}
        title={formatDateTime(started, longDateFormat, timeFormat, {
          timeZone,
        })}
      >
        {startedAt}
      </TableRowCell>

      <TableRowCell
        className={styles.ended}
        title={formatDateTime(ended, longDateFormat, timeFormat, { timeZone })}
      >
        {endedAt}
      </TableRowCell>

      <TableRowCell className={styles.duration}>
        {formatTimeSpan(duration)}
      </TableRowCell>

      <TableRowCell className={styles.actions}>
        {(status === 'queued' || status === 'started') && (
          <IconButton
            title={cancelLabel}
            aria-label={cancelLabel}
            name={icons.REMOVE}
            onPress={openCancelConfirmModal}
          />
        )}
      </TableRowCell>

      <ConfirmModal
        isOpen={isCancelConfirmModalOpen}
        kind={kinds.DANGER}
        title={cancelLabel}
        message={
          status === 'started'
            ? translate('CancelRunningTask')
            : translate('CancelPendingTask')
        }
        confirmLabel={translate('YesCancel')}
        cancelLabel={translate('NoLeaveIt')}
        onConfirm={handleCancelPress}
        onCancel={closeCancelConfirmModal}
      />
    </TableRow>
  );
}
