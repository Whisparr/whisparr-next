import React, { useCallback, useEffect, useMemo, useState } from 'react';
import AddNewMovieModal from 'AddMovie/AddNewMovie/AddNewMovie/AddNewMovieModal';
import { MovieLookupResult } from 'AddMovie/AddNewMovie/useAddNewMovie';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import Popover from 'Components/Tooltip/Popover';
import useApiQuery from 'Helpers/Hooks/useApiQuery';
import { icons, kinds, sizes, tooltipPositions } from 'Helpers/Props';
import Movie from 'Movie/Movie';
import { useMoviesByIds } from 'Movie/useMovie';
import FingerprintCandidate from 'typings/FingerprintCandidate';
import formatDurationSeconds from 'Utilities/Date/formatDurationSeconds';
import translate from 'Utilities/String/translate';
import styles from './FingerprintCandidates.module.css';

interface FingerprintCandidateItemProps {
  candidate: FingerprintCandidate;
  movie?: Movie;
  isUseDisabled: boolean;
  isAddDisabled: boolean;
  onUsePress(movie: Movie): void;
  onAddPress(candidate: FingerprintCandidate): void;
}

function FingerprintCandidateItem({
  candidate,
  movie,
  isUseDisabled,
  isAddDisabled,
  onUsePress,
  onAddPress,
}: Readonly<FingerprintCandidateItemProps>) {
  const handleUsePress = useCallback(() => {
    if (movie) {
      onUsePress(movie);
    }
  }, [movie, onUsePress]);

  const handleAddPress = useCallback(() => {
    onAddPress(candidate);
  }, [candidate, onAddPress]);

  const details = [candidate.studioTitle, candidate.releaseDate?.slice(0, 10)]
    .filter(Boolean)
    .join(' - ');

  return (
    <li className={styles.candidate}>
      <div className={styles.info}>
        <div className={styles.title}>
          {candidate.title ?? candidate.sceneId}
        </div>

        {details ? <div className={styles.details}>{details}</div> : null}

        <div className={styles.meta}>
          <Label size={sizes.SMALL}>{candidate.algorithm}</Label>
          <span>
            {translate('FingerprintDistance', {
              distance: candidate.distance,
            })}
          </span>
          <span>
            {translate('FingerprintSubmissions', {
              submissions: candidate.submissions,
            })}
          </span>
          {candidate.duration == null ? null : (
            <span>
              {translate('FingerprintDuration', {
                duration: formatDurationSeconds(candidate.duration),
              })}
            </span>
          )}
        </div>
      </div>

      {candidate.movieId == null ? (
        <div className={styles.actions}>
          <Label kind={kinds.WARNING}>{translate('NotInLibrary')}</Label>
          <Button
            isDisabled={isUseDisabled || isAddDisabled}
            onPress={handleAddPress}
          >
            {translate('AddAndUseScene')}
          </Button>
        </div>
      ) : (
        <Button isDisabled={!movie || isUseDisabled} onPress={handleUsePress}>
          {translate('UseScene')}
        </Button>
      )}
    </li>
  );
}

interface FingerprintCandidatesProps {
  candidates: FingerprintCandidate[];
  isUseDisabled: boolean;
  onMovieSelect(movie: Movie): void;
}

interface FingerprintCandidateListProps extends FingerprintCandidatesProps {
  libraryIds: number[];
  addError?: string;
  isAddDisabled: boolean;
  onAddPress(candidate: FingerprintCandidate): void;
}

// Rendered only while the popover is open, so the library lookup for the
// in-library candidates happens on demand rather than once per row.
function FingerprintCandidateList({
  candidates,
  libraryIds,
  isUseDisabled,
  isAddDisabled,
  addError,
  onMovieSelect,
  onAddPress,
}: Readonly<FingerprintCandidateListProps>) {
  const { movies } = useMoviesByIds(libraryIds);

  return (
    <>
      {addError ? <Alert kind={kinds.WARNING}>{addError}</Alert> : null}

      <ul className={styles.list}>
        {candidates.map((candidate) => (
          <FingerprintCandidateItem
            key={`${candidate.algorithm}-${candidate.sceneId}`}
            candidate={candidate}
            movie={movies.find((m) => m.id === candidate.movieId)}
            isUseDisabled={isUseDisabled}
            isAddDisabled={isAddDisabled}
            onUsePress={onMovieSelect}
            onAddPress={onAddPress}
          />
        ))}
      </ul>
    </>
  );
}

function FingerprintCandidates({
  candidates,
  isUseDisabled,
  onMovieSelect,
}: Readonly<FingerprintCandidatesProps>) {
  const [isOpen, setIsOpen] = useState(false);
  const [addCandidate, setAddCandidate] = useState<FingerprintCandidate | null>(
    null
  );

  // The candidate already carries the term that resolves straight to it, so the
  // add modal is fed by the same lookup the Add New pages use.
  const {
    data: lookupResults,
    isFetching: isLookupFetching,
    error: lookupError,
  } = useApiQuery<MovieLookupResult[]>({
    path: '/movie/lookup',
    queryParams: { term: addCandidate?.lookupTerm ?? '' },
    queryOptions: {
      enabled: !!addCandidate?.lookupTerm,

      // The hook keeps the previous key's data as a placeholder by default,
      // which would show the last match (and keep its modal open) after the
      // candidate changed or was cleared.
      placeholderData: undefined,
    },
  });

  const lookup = lookupResults?.[0];

  // The add modal opens once the lookup resolves; the popover would sit on top
  // of it, so it closes at the same moment.
  useEffect(() => {
    if (lookup) {
      setIsOpen(false);
    }
  }, [lookup]);

  const handleMovieSelect = useCallback(
    (movie: Movie) => {
      setIsOpen(false);
      onMovieSelect(movie);
    },
    [onMovieSelect]
  );

  const handleAddPress = useCallback((candidate: FingerprintCandidate) => {
    setAddCandidate(candidate);
  }, []);

  const handleAddModalClose = useCallback(() => {
    setAddCandidate(null);
  }, []);

  const handleAdded = useCallback(
    (movie: Movie) => {
      setAddCandidate(null);
      setIsOpen(false);
      onMovieSelect(movie);
    },
    [onMovieSelect]
  );

  const handleOpenChange = useCallback(
    (open: boolean) => {
      setIsOpen(open);

      // Closing it ourselves once the lookup resolved must keep the add modal;
      // a user dismissing the popover mid-lookup cancels it.
      if (!open && !lookup) {
        setAddCandidate(null);
      }
    },
    [lookup]
  );

  const addError = useMemo(() => {
    if (!addCandidate) {
      return undefined;
    }

    if (lookupError) {
      return translate('SearchFailedError');
    }

    if (!isLookupFetching && lookupResults && !lookup) {
      return translate('NoResultsFound');
    }

    return undefined;
  }, [addCandidate, isLookupFetching, lookup, lookupResults, lookupError]);

  const libraryIds = useMemo(
    () =>
      candidates
        .map((c) => c.movieId)
        .filter((movieId): movieId is number => movieId != null),
    [candidates]
  );

  return (
    <>
      <Popover
        anchor={<Icon name={icons.SEARCH} kind={kinds.INFO} />}
        accessibleLabel={translate('FingerprintCandidates')}
        contentRole="dialog"
        isOpen={isOpen}
        title={translate('FingerprintCandidates')}
        body={
          <FingerprintCandidateList
            candidates={candidates}
            libraryIds={libraryIds}
            isUseDisabled={isUseDisabled}
            isAddDisabled={isLookupFetching}
            addError={addError}
            onMovieSelect={handleMovieSelect}
            onAddPress={handleAddPress}
          />
        }
        position={tooltipPositions.LEFT}
        canFlip={false}
        onOpenChange={handleOpenChange}
      />

      {addCandidate && lookup ? (
        <AddNewMovieModal
          isOpen={true}
          item={lookup}
          onAdded={handleAdded}
          onModalClose={handleAddModalClose}
        />
      ) : null}
    </>
  );
}

export default FingerprintCandidates;
