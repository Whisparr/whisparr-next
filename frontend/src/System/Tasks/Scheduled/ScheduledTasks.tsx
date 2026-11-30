import React from 'react';
import FieldSet from 'Components/FieldSet';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import translate from 'Utilities/String/translate';
import useTasks from '../useTasks';
import ScheduledTaskRow from './ScheduledTaskRow';

function ScheduledTasks() {
  const { data, isFetched, isLoading } = useTasks();

  const timeZone = data.length > 0 ? data[0].timeZone : '';

  const columns: Column[] = [
    {
      name: 'name',
      label: () => translate('Name'),
      isVisible: true,
    },
    {
      name: 'interval',
      label: () => translate('Interval'),
      isVisible: true,
    },
    {
      name: 'runWindow',
      label: () =>
        timeZone
          ? `${translate('RunWindow')} (${timeZone})`
          : translate('RunWindow'),
      isVisible: true,
    },
    {
      name: 'lastExecution',
      label: () => translate('LastExecution'),
      isVisible: true,
    },
    {
      name: 'lastDuration',
      label: () => translate('LastDuration'),
      isVisible: true,
    },
    {
      name: 'nextExecution',
      label: () => translate('NextExecution'),
      isVisible: true,
    },
    {
      name: 'actions',
      label: '',
      isVisible: true,
    },
  ];

  return (
    <FieldSet legend={translate('Scheduled')}>
      {isLoading && <LoadingIndicator />}

      {isFetched && (
        <Table columns={columns}>
          <TableBody>
            {data.map((item) => {
              return <ScheduledTaskRow key={item.id} {...item} />;
            })}
          </TableBody>
        </Table>
      )}
    </FieldSet>
  );
}

export default ScheduledTasks;
