import React, {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
} from 'react';
import { useParams } from 'react-router-dom';
import Alert from 'Components/Alert';
import DetailsPosterOptionsModal from 'Components/DetailsPosterOptionsModal';
import DetailsPosters from 'Components/DetailsPosters';
import FieldSet from 'Components/FieldSet';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import TablePager from 'Components/Table/TablePager';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { kinds } from 'Helpers/Props';
import Movie from 'Movie/Movie';
import StudioWorksList from 'Studio/Details/StudioWorksList';
import StudioWorksViewToolbar from 'Studio/Details/StudioWorksViewToolbar';
import { useStudioWorksView } from 'Studio/Details/useStudioWorksView';
import StudioIndexPosters from 'Studio/Index/Posters/StudioIndexPosters';
import Studio from 'Studio/Studio';
import translate from 'Utilities/String/translate';
import styles from './NetworkDetails.module.css';

interface StudioPagedResponse {
  totalRecords: number;
  records: Studio[];
}

const STUDIO_PAGE_SIZE = 25;

function NetworkDetails() {
  const { networkName } = useParams() as { networkName: string };
  const scrollerRef = useRef<HTMLDivElement>(null);
  const [scrollContainer, setScrollContainer] = useState<Element | null>(null);
  const setBodyRef = useCallback((el: HTMLDivElement | null) => {
    scrollerRef.current = el;
    setScrollContainer(el);
  }, []);

  const [studioPage, setStudioPage] = useState(1);

  useEffect(() => {
    setStudioPage(1);
  }, [networkName]);

  const studiosQuery = useApiQuery<StudioPagedResponse>({
    path: '/studio/paged',
    method: 'POST',
    body: {
      page: studioPage,
      pageSize: STUDIO_PAGE_SIZE,
      sortKey: 'sortTitle',
      sortDirection: 'ascending',
      filters: [{ key: 'network', type: 'equal', value: networkName }],
    },
  });

  const worksQuery = useApiQuery<Movie[]>({
    path: '/studio/network/works',
    queryParams: { network: networkName },
  });

  const studios = studiosQuery.data?.records ?? [];
  const studioTotal = studiosQuery.data?.totalRecords ?? 0;
  const studioPages = Math.max(1, Math.ceil(studioTotal / STUDIO_PAGE_SIZE));

  const allWorks = useMemo(() => worksQuery.data ?? [], [worksQuery.data]);
  const {
    worksView,
    posterOptions,
    expandedState,
    isPosterOptionsModalOpen,
    allExpanded,
    expandIcon,
    isPopulated,
    posterWorks,
    worksByYear,
    handleWorksViewSelect,
    handlePosterOptionsPress,
    handlePosterOptionsModalClose,
    handlePosterOptionChange,
    handleExpandAllPress,
    handleYearExpandPress,
  } = useStudioWorksView(allWorks);

  const handleFirstStudioPagePress = useCallback(() => setStudioPage(1), []);
  const handlePreviousStudioPagePress = useCallback(
    () => setStudioPage((current) => Math.max(1, current - 1)),
    []
  );
  const handleNextStudioPagePress = useCallback(
    () => setStudioPage((current) => Math.min(studioPages, current + 1)),
    [studioPages]
  );
  const handleLastStudioPagePress = useCallback(
    () => setStudioPage(studioPages),
    [studioPages]
  );

  return (
    <PageContent title={networkName}>
      <PageToolbar>
        <StudioWorksViewToolbar
          worksView={worksView}
          allExpanded={allExpanded}
          expandIcon={expandIcon}
          onWorksViewSelect={handleWorksViewSelect}
          onPosterOptionsPress={handlePosterOptionsPress}
          onExpandAllPress={handleExpandAllPress}
        />
      </PageToolbar>

      <PageContentBody ref={setBodyRef}>
        <div className={styles.header}>
          <div className={styles.titleGroup}>
            <h1 className={styles.title}>{networkName}</h1>
            <span>
              {translate('NetworkStudioCount', { count: studioTotal })}
            </span>
          </div>
          <Link to="/networks">{translate('Networks')}</Link>
        </div>

        <FieldSet legend={translate('Studios')}>
          {studiosQuery.isFetching && studios.length === 0 ? (
            <LoadingIndicator />
          ) : null}

          {studiosQuery.error ? (
            <Alert kind={kinds.DANGER}>
              {translate('NetworkStudiosLoadError')}
            </Alert>
          ) : null}

          {studiosQuery.isFetched && studios.length === 0 ? (
            <div className={styles.empty}>{translate('NoNetworkStudios')}</div>
          ) : null}

          {studios.length > 0 ? (
            <div>
              <StudioIndexPosters
                items={studios}
                scrollerRef={scrollerRef}
                isSmallScreen={false}
                isSelectMode={false}
                sortKey="sortTitle"
              />
              <TablePager
                page={studioPage}
                totalRecords={studioTotal}
                totalPages={studioPages}
                isFetching={studiosQuery.isFetching}
                onFirstPagePress={handleFirstStudioPagePress}
                onPreviousPagePress={handlePreviousStudioPagePress}
                onNextPagePress={handleNextStudioPagePress}
                onLastPagePress={handleLastStudioPagePress}
                onPageSelect={setStudioPage}
              />
            </div>
          ) : null}
        </FieldSet>

        <FieldSet legend={translate('Works')}>
          {worksQuery.isFetching && !isPopulated ? <LoadingIndicator /> : null}

          {worksQuery.error ? (
            <Alert kind={kinds.DANGER}>
              {translate('NetworkWorksLoadError')}
            </Alert>
          ) : null}

          {!worksQuery.isFetching &&
          worksQuery.isFetched &&
          !isPopulated &&
          !worksQuery.error ? (
            <div className={styles.empty}>{translate('NoNetworkWorks')}</div>
          ) : null}

          {isPopulated && worksView === 'table' ? (
            <StudioWorksList
              worksByYear={worksByYear}
              expandedState={expandedState}
              scrollContainer={scrollContainer}
              onExpandPress={handleYearExpandPress}
            />
          ) : null}

          {isPopulated && worksView === 'posters' ? (
            <DetailsPosters
              items={posterWorks}
              posterOptions={posterOptions}
              scrollContainer={scrollContainer}
              sortKey="releaseDate"
            />
          ) : null}
        </FieldSet>

        <DetailsPosterOptionsModal
          isOpen={isPosterOptionsModalOpen}
          posterOptions={posterOptions}
          onModalClose={handlePosterOptionsModalClose}
          onPosterOptionChange={handlePosterOptionChange}
        />
      </PageContentBody>
    </PageContent>
  );
}

export default NetworkDetails;
