import React, { useCallback, useMemo, useState } from 'react';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import LoadingIndicator from 'Components/Loading/LoadingIndicator';
import Popover from 'Components/Tooltip/Popover';
import { icons, kinds, sizes, tooltipPositions } from 'Helpers/Props';
import Movie from 'Movie/Movie';
import { useMoviesByIds } from 'Movie/useMovie';
import translate from 'Utilities/String/translate';
import styles from './FingerprintCandidates.module.css';

interface PossibleMovieMatchItemProps {
  movie: Movie;
  isDisabled: boolean;
  onSelect(movie: Movie): void;
}

function PossibleMovieMatchItem({
  movie,
  isDisabled,
  onSelect,
}: Readonly<PossibleMovieMatchItemProps>) {
  const handleSelectPress = useCallback(() => {
    onSelect(movie);
  }, [movie, onSelect]);

  const itemTypeLabel = movie.itemType
    ? translate(
        movie.itemType.charAt(0).toUpperCase() + movie.itemType.slice(1)
      )
    : undefined;

  const details = [
    movie.studioTitle,
    movie.releaseDate?.slice(0, 10),
    itemTypeLabel,
  ]
    .filter(Boolean)
    .join(' - ');

  return (
    <li className={styles.candidate}>
      <div className={styles.info}>
        <div className={styles.title}>{movie.title}</div>

        {details ? <div className={styles.details}>{details}</div> : null}

        {movie.foreignId ? (
          <div className={styles.meta}>
            <Label size={sizes.SMALL}>{movie.foreignId}</Label>
          </div>
        ) : null}
      </div>

      <Button isDisabled={isDisabled} onPress={handleSelectPress}>
        {translate('SelectMovie')}
      </Button>
    </li>
  );
}

interface PossibleMovieMatchesProps {
  movieIds: number[];
  isDisabled: boolean;
  onMovieSelect(movie: Movie): void;
}

// Rendered only while the popover is open, so the candidate lookup happens on
// demand instead of once per row in the manual import listing.
function PossibleMovieMatchList({
  movieIds,
  isDisabled,
  onMovieSelect,
}: Readonly<PossibleMovieMatchesProps>) {
  const { movies, isFetching, error } = useMoviesByIds(movieIds);

  const sortedMovies = useMemo(() => {
    return [...movies]
      .filter((m) => movieIds.includes(m.id))
      .sort((a, b) => {
        const titleCompare = (a.title || '').localeCompare(b.title || '');

        if (titleCompare !== 0) {
          return titleCompare;
        }

        return (a.releaseDate || '').localeCompare(b.releaseDate || '');
      });
  }, [movies, movieIds]);

  if (error) {
    return <Alert kind={kinds.WARNING}>{translate('SearchFailedError')}</Alert>;
  }

  if (isFetching) {
    return <LoadingIndicator />;
  }

  return (
    <ul className={styles.list}>
      {sortedMovies.map((movie) => (
        <PossibleMovieMatchItem
          key={movie.id}
          movie={movie}
          isDisabled={isDisabled}
          onSelect={onMovieSelect}
        />
      ))}
    </ul>
  );
}

function PossibleMovieMatches({
  movieIds,
  isDisabled,
  onMovieSelect,
}: Readonly<PossibleMovieMatchesProps>) {
  const [isOpen, setIsOpen] = useState(false);

  const handleMovieSelect = useCallback(
    (movie: Movie) => {
      setIsOpen(false);
      onMovieSelect(movie);
    },
    [onMovieSelect]
  );

  const handleOpenChange = useCallback((open: boolean) => {
    setIsOpen(open);
  }, []);

  return (
    <Popover
      anchor={<Icon name={icons.INFO} kind={kinds.WARNING} />}
      accessibleLabel={translate('PossibleMatches')}
      contentRole="dialog"
      isOpen={isOpen}
      title={translate('PossibleMatches')}
      body={
        isOpen ? (
          <PossibleMovieMatchList
            movieIds={movieIds}
            isDisabled={isDisabled}
            onMovieSelect={handleMovieSelect}
          />
        ) : null
      }
      position={tooltipPositions.LEFT}
      canFlip={false}
      onOpenChange={handleOpenChange}
    />
  );
}

export default PossibleMovieMatches;
