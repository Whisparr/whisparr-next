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
import MenuContent from 'Components/Menu/MenuContent';
import ViewMenu from 'Components/Menu/ViewMenu';
import ViewMenuItem from 'Components/Menu/ViewMenuItem';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import PageToolbar from 'Components/Page/Toolbar/PageToolbar';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import PageToolbarSeparator from 'Components/Page/Toolbar/PageToolbarSeparator';
import { type PosterOptionChange } from 'Components/PosterOptionsForm';
import TablePager from 'Components/Table/TablePager';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { align, icons, kinds } from 'Helpers/Props';
import Movie from 'Movie/Movie';
import {
  setStudioDetailsPosterOption,
  setStudioDetailsView,
  useStudioDetailsOption,
} from 'Studio/Details/studioDetailsOptionsStore';
import {
  setStudioScenesExpanded,
  toggleStudioScenesExpanded,
  useStudioScenesOption,
} from 'Studio/Details/studioScenesOptionsStore';
import StudioWorksList from 'Studio/Details/StudioWorksList';
import { buildStudioWorksData } from 'Studio/Details/useStudioDetails';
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
  const [isPosterOptionsModalOpen, setIsPosterOptionsModalOpen] =
    useState(false);

  useEffect(() => {
    setStudioPage(1);
  }, [networkName]);

  const worksView = useStudioDetailsOption('view');
  const posterOptions = useStudioDetailsOption('posterOptions');
  const expandedState = useStudioScenesOption('expandedState');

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
  const { allExpanded, expandIcon, initialExpandedState, worksByYear, years } =
    useMemo(
      () => buildStudioWorksData(allWorks, expandedState),
      [allWorks, expandedState]
    );

  const isPopulated = worksByYear.length > 0;
  const posterWorks = useMemo(
    () => worksByYear.flatMap((entry) => entry.works),
    [worksByYear]
  );

  useEffect(() => {
    if (!allWorks.length) {
      return;
    }

    if (
      JSON.stringify(initialExpandedState) !== JSON.stringify(expandedState)
    ) {
      setStudioScenesExpanded(initialExpandedState);
    }
  }, [allWorks.length, expandedState, initialExpandedState]);

  const handleWorksViewSelect = useCallback((view: string) => {
    setStudioDetailsView(view);
  }, []);

  const handlePosterOptionsPress = useCallback(() => {
    setIsPosterOptionsModalOpen(true);
  }, []);

  const handlePosterOptionsModalClose = useCallback(() => {
    setIsPosterOptionsModalOpen(false);
  }, []);

  const handlePosterOptionChange = useCallback(
    ({ name, value }: PosterOptionChange) => {
      setStudioDetailsPosterOption({ [name]: value });
    },
    []
  );

  const handleExpandAllPress = useCallback(() => {
    const newExpandedState: Record<number, boolean> = {};
    years.forEach((year) => {
      newExpandedState[year] = !allExpanded;
    });
    setStudioScenesExpanded(newExpandedState);
  }, [allExpanded, years]);

  const handleYearExpandPress = useCallback(
    (year: number, expand: boolean) => {
      if (expand !== !!expandedState[year]) {
        toggleStudioScenesExpanded(year);
      }
    },
    [expandedState]
  );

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
        <PageToolbarSection alignContent="right">
          {worksView === 'posters' ? (
            <>
              <PageToolbarButton
                label={translate('Options')}
                iconName={icons.POSTER}
                onPress={handlePosterOptionsPress}
              />
              <PageToolbarSeparator />
            </>
          ) : null}
          <ViewMenu alignMenu={align.RIGHT}>
            <MenuContent>
              <ViewMenuItem
                name="table"
                selectedView={worksView}
                onPress={handleWorksViewSelect}
              >
                {translate('Table')}
              </ViewMenuItem>
              <ViewMenuItem
                name="posters"
                selectedView={worksView}
                onPress={handleWorksViewSelect}
              >
                {translate('Posters')}
              </ViewMenuItem>
            </MenuContent>
          </ViewMenu>
          {worksView === 'table' ? (
            <PageToolbarButton
              label={allExpanded ? 'Collapse All' : 'Expand All'}
              iconName={expandIcon}
              onPress={handleExpandAllPress}
            />
          ) : null}
        </PageToolbarSection>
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
