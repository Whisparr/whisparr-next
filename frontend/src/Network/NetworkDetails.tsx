import React, { useCallback, useEffect, useRef, useState } from 'react';
import { useParams } from 'react-router-dom';
import Alert from 'Components/Alert';
import DetailsPosters from 'Components/DetailsPosters';
import FieldSet from 'Components/FieldSet';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import { type CommonPosterOptions } from 'Components/PosterOptionsForm';
import TablePager from 'Components/Table/TablePager';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { kinds } from 'Helpers/Props';
import Movie from 'Movie/Movie';
import { useJavAvailable } from 'Settings/MetadataSource/useMetadataSources';
import StudioIndexPosters from 'Studio/Index/Posters/StudioIndexPosters';
import Studio from 'Studio/Studio';
import translate from 'Utilities/String/translate';
import styles from './NetworkDetails.module.css';

type WorksType = 'scene' | 'movie' | 'jav';

interface StudioPagedResponse {
  totalRecords: number;
  records: Studio[];
}

interface WorksPagedResponse {
  totalRecords: number;
  records: Movie[];
}

const STUDIO_PAGE_SIZE = 25;
const WORKS_PAGE_SIZE = 24;

const posterOptions: CommonPosterOptions = {
  detailedProgressBar: false,
  showMonitored: true,
  showQualityProfile: false,
  showReleaseDate: true,
  showSearchAction: false,
  showTitle: true,
  size: 'medium',
};

function NetworkDetails() {
  const { networkName } = useParams() as { networkName: string };
  const scrollerRef = useRef<HTMLDivElement>(null);
  const [scrollContainer, setScrollContainer] = useState<Element | null>(null);
  const setBodyRef = useCallback((el: HTMLDivElement | null) => {
    scrollerRef.current = el;
    setScrollContainer(el);
  }, []);
  const javAvailable = useJavAvailable();

  const [worksType, setWorksType] = useState<WorksType>('scene');
  const [studioPage, setStudioPage] = useState(1);
  const [worksPage, setWorksPage] = useState(1);

  useEffect(() => {
    setStudioPage(1);
    setWorksPage(1);
    setWorksType('scene');
  }, [networkName]);

  const selectWorksType = useCallback((type: WorksType) => {
    setWorksType(type);
    setWorksPage(1);
  }, []);

  const handleSceneTabPress = useCallback(
    () => selectWorksType('scene'),
    [selectWorksType]
  );
  const handleMovieTabPress = useCallback(
    () => selectWorksType('movie'),
    [selectWorksType]
  );
  const handleJavTabPress = useCallback(
    () => selectWorksType('jav'),
    [selectWorksType]
  );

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

  const worksQuery = useApiQuery<WorksPagedResponse>({
    path: '/studio/network/works',
    queryParams: {
      network: networkName,
      itemType: worksType,
      page: worksPage,
      pageSize: WORKS_PAGE_SIZE,
    },
  });

  const studios = studiosQuery.data?.records ?? [];
  const studioTotal = studiosQuery.data?.totalRecords ?? 0;
  const studioPages = Math.max(1, Math.ceil(studioTotal / STUDIO_PAGE_SIZE));

  const works = worksQuery.data?.records ?? [];
  const worksTotal = worksQuery.data?.totalRecords ?? 0;
  const worksPages = Math.max(1, Math.ceil(worksTotal / WORKS_PAGE_SIZE));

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

  const handleFirstWorksPagePress = useCallback(() => setWorksPage(1), []);
  const handlePreviousWorksPagePress = useCallback(
    () => setWorksPage((current) => Math.max(1, current - 1)),
    []
  );
  const handleNextWorksPagePress = useCallback(
    () => setWorksPage((current) => Math.min(worksPages, current + 1)),
    [worksPages]
  );
  const handleLastWorksPagePress = useCallback(
    () => setWorksPage(worksPages),
    [worksPages]
  );

  return (
    <PageContent title={networkName}>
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
          <div className={styles.tabs}>
            <Button
              kind={worksType === 'scene' ? kinds.PRIMARY : kinds.DEFAULT}
              onPress={handleSceneTabPress}
            >
              {translate('Scenes')}
            </Button>
            <Button
              kind={worksType === 'movie' ? kinds.PRIMARY : kinds.DEFAULT}
              onPress={handleMovieTabPress}
            >
              {translate('Movies')}
            </Button>
            {javAvailable ? (
              <Button
                kind={worksType === 'jav' ? kinds.PRIMARY : kinds.DEFAULT}
                onPress={handleJavTabPress}
              >
                {translate('Jav')}
              </Button>
            ) : null}
          </div>

          {worksQuery.isFetching && works.length === 0 ? (
            <LoadingIndicator />
          ) : null}

          {worksQuery.error ? (
            <Alert kind={kinds.DANGER}>
              {translate('NetworkWorksLoadError')}
            </Alert>
          ) : null}

          {worksQuery.isFetched && works.length === 0 ? (
            <div className={styles.empty}>{translate('NoNetworkWorks')}</div>
          ) : null}

          {works.length > 0 ? (
            <div>
              <DetailsPosters
                items={works}
                posterOptions={posterOptions}
                scrollContainer={scrollContainer}
                sortKey="releaseDate"
              />
              <TablePager
                page={worksPage}
                totalRecords={worksTotal}
                totalPages={worksPages}
                isFetching={worksQuery.isFetching}
                onFirstPagePress={handleFirstWorksPagePress}
                onPreviousPagePress={handlePreviousWorksPagePress}
                onNextPagePress={handleNextWorksPagePress}
                onLastPagePress={handleLastWorksPagePress}
                onPageSelect={setWorksPage}
              />
            </div>
          ) : null}
        </FieldSet>
      </PageContentBody>
    </PageContent>
  );
}

export default NetworkDetails;
