import React from 'react';
import Alert from 'Components/Alert';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import Column from 'Components/Table/Column';
import Table from 'Components/Table/Table';
import TableBody from 'Components/Table/TableBody';
import TableRow from 'Components/Table/TableRow';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import { networkPath } from './networkPath';

interface StudioNetwork {
  name: string;
  studioCount: number;
}

const COLUMNS: Column[] = [
  {
    name: 'name',
    label: () => translate('Network'),
    isVisible: true,
    isSortable: false,
  },
  {
    name: 'studioCount',
    label: () => translate('Studios'),
    isVisible: true,
    isSortable: false,
  },
];

function Networks() {
  const {
    data: networks = [],
    isFetching,
    isFetched,
    error,
  } = useApiQuery<StudioNetwork[]>({ path: '/studio/networks' });

  return (
    <PageContent title={translate('Networks')}>
      <PageContentBody>
        {isFetching && !isFetched ? <LoadingIndicator /> : null}

        {error ? (
          <Alert kind={kinds.DANGER}>{translate('NetworksLoadError')}</Alert>
        ) : null}

        {isFetched && !error && networks.length === 0 ? (
          <Alert kind={kinds.INFO}>{translate('NoNetworks')}</Alert>
        ) : null}

        {networks.length > 0 ? (
          <Table columns={COLUMNS} canModifyColumns={false}>
            <TableBody>
              {networks.map((network) => (
                <TableRow key={network.name}>
                  <TableRowCell>
                    <Link to={networkPath(network.name)}>{network.name}</Link>
                  </TableRowCell>
                  <TableRowCell>{network.studioCount}</TableRowCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        ) : null}
      </PageContentBody>
    </PageContent>
  );
}

export default Networks;
