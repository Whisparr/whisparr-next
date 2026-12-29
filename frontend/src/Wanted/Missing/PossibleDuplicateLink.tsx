import React, { useCallback, useState } from 'react';
import { queryClient } from 'App/queryClient';
import Alert from 'Components/Alert';
import Icon from 'Components/Icon';
import Label from 'Components/Label';
import Button from 'Components/Link/Button';
import Link from 'Components/Link/Link';
import Popover from 'Components/Tooltip/Popover';
import useApiMutation from 'Helpers/Hooks/useApiMutation';
import { icons, kinds, sizes, tooltipPositions } from 'Helpers/Props';
import Movie from 'Movie/Movie';
import { useMoviesByIds } from 'Movie/useMovie';
import PossibleDuplicate from 'typings/PossibleDuplicate';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import styles from './PossibleDuplicateLink.module.css';

const matchTierKeys: Record<string, string> = {
  unknown: 'MatchTierUnknown',
  name: 'MatchTierName',
  confirmed: 'MatchTierConfirmed',
  hash: 'MatchTierHash',
  manual: 'MatchTierManual',
  conflict: 'MatchTierConflict',
};

interface DuplicateActionsProps {
  duplicate: PossibleDuplicate;
  isUnmonitoring: boolean;
  isDismissing: boolean;
  onUnmonitor(): void;
  onKeepBoth(duplicate: PossibleDuplicate): void;
}

function DuplicateActions({
  duplicate,
  isUnmonitoring,
  isDismissing,
  onUnmonitor,
  onKeepBoth,
}: Readonly<DuplicateActionsProps>) {
  const handleKeepBoth = useCallback(() => {
    onKeepBoth(duplicate);
  }, [duplicate, onKeepBoth]);

  return (
    <div className={styles.actions}>
      <Button
        kind={kinds.WARNING}
        isDisabled={isUnmonitoring}
        onPress={onUnmonitor}
      >
        {translate('UnmonitorScene')}
      </Button>

      <Button isDisabled={isDismissing} onPress={handleKeepBoth}>
        {translate('KeepBothMonitored')}
      </Button>
    </div>
  );
}

interface PossibleDuplicateContentProps {
  movieId: number;
  duplicates: PossibleDuplicate[];
  isUnmonitoring: boolean;
  isDismissing: boolean;
  onUnmonitor(): void;
  onKeepBoth(duplicate: PossibleDuplicate): void;
}

function PossibleDuplicateContent({
  movieId,
  duplicates,
  isUnmonitoring,
  isDismissing,
  onUnmonitor,
  onKeepBoth,
}: Readonly<PossibleDuplicateContentProps>) {
  const { movies } = useMoviesByIds([movieId]);
  const movie = movies.find((m) => m.id === movieId);

  const renderRow = (
    label: string | undefined,
    missing: string | undefined,
    library: React.ReactNode
  ) => (
    <>
      <div className={styles.field}>{label}</div>
      <div className={styles.value}>{missing || '-'}</div>
      <div className={styles.value}>{library || '-'}</div>
    </>
  );

  return (
    <div className={styles.content}>
      <Alert kind={kinds.INFO} className={styles.helpText}>
        {translate('PossibleDuplicateHelpText')}
      </Alert>

      {duplicates.map((duplicate) => {
        const matchTierKey = matchTierKeys[duplicate.matchTier];
        const evidence = [
          translate('FingerprintDistance', { distance: duplicate.distance }),
          translate('FingerprintSubmissions', {
            submissions: duplicate.submissions,
          }),
        ].filter(Boolean);

        return (
          <div key={duplicate.movieFileId} className={styles.entry}>
            <div className={styles.comparison}>
              <div />
              <div className={styles.header}>{translate('MissingScene')}</div>
              <div className={styles.header}>{translate('LibraryScene')}</div>

              {renderRow(
                translate('MovieTitle'),
                movie?.title,
                duplicate.libraryTitleSlug ? (
                  <Link
                    className={styles.titleLink}
                    to={`/movie/${duplicate.libraryTitleSlug}`}
                  >
                    {duplicate.libraryTitle}
                  </Link>
                ) : (
                  duplicate.libraryTitle
                )
              )}
              {renderRow(
                translate('Studio'),
                movie?.studioTitle,
                duplicate.libraryStudioTitle
              )}
              {renderRow(
                translate('ReleaseDate'),
                movie?.releaseDate?.slice(0, 10),
                duplicate.libraryReleaseDate?.slice(0, 10)
              )}
              {renderRow(
                translate('Runtime'),
                movie?.runtime ? `${movie.runtime} min` : '',
                duplicate.libraryRuntime
                  ? `${duplicate.libraryRuntime} min`
                  : ''
              )}
              {renderRow(
                translate('ForeignId'),
                movie?.foreignId,
                duplicate.libraryForeignId
              )}
              {renderRow(
                translate('TpdbId'),
                movie?.tpdbId,
                duplicate.libraryTpdbId
              )}
              {renderRow(
                translate('StashId'),
                movie?.stashId,
                duplicate.libraryStashId
              )}
              {renderRow(
                translate('Monitored'),
                movie?.monitored ? translate('Yes') : translate('No'),
                duplicate.libraryMonitored ? translate('Yes') : translate('No')
              )}
              {renderRow(
                translate('Quality'),
                '',
                duplicate.quality?.quality?.name
              )}
              {renderRow(
                translate('Size'),
                '',
                duplicate.size ? formatBytes(duplicate.size) : ''
              )}
              {renderRow(
                translate('MatchTier'),
                '',
                matchTierKey ? translate(matchTierKey) : ''
              )}
            </div>

            <div className={styles.evidence}>
              <span>{translate('FingerprintEvidence')}:</span>
              <Label size={sizes.SMALL}>{duplicate.algorithm}</Label>
              {evidence.map((item) => (
                <span key={item}>{item}</span>
              ))}
              {duplicate.candidateDuration == null ? null : (
                <span>
                  {translate('Runtime')}: {duplicate.candidateDuration}s
                </span>
              )}
            </div>

            <DuplicateActions
              duplicate={duplicate}
              isUnmonitoring={isUnmonitoring}
              isDismissing={isDismissing}
              onUnmonitor={onUnmonitor}
              onKeepBoth={onKeepBoth}
            />
          </div>
        );
      })}
    </div>
  );
}

interface PossibleDuplicateLinkProps {
  movieId: number;
  duplicates: PossibleDuplicate[];
}

function PossibleDuplicateLink({
  movieId,
  duplicates,
}: Readonly<PossibleDuplicateLinkProps>) {
  const [isOpen, setIsOpen] = useState(false);

  const { mutate: unmonitorMovie, isPending: isUnmonitoring } = useApiMutation<
    Movie,
    { id: number; monitored: boolean }
  >({
    method: 'PATCH',
    path: ({ id }) => `/movie/${id}`,
    mutationOptions: {
      onSuccess: () => {
        setIsOpen(false);
        queryClient.invalidateQueries({ queryKey: ['/wanted/missing'] });
      },
    },
  });

  const handleUnmonitor = useCallback(() => {
    unmonitorMovie({ id: movieId, monitored: false });
  }, [movieId, unmonitorMovie]);

  const { mutate: dismissDuplicate, isPending: isDismissing } = useApiMutation<
    Movie,
    { movieId: number; libraryMovieId: number; movieFileId: number }
  >({
    method: 'POST',
    path: '/wanted/missing/possible-duplicates/dismiss',
    mutationOptions: {
      onSuccess: () => {
        setIsOpen(false);
        queryClient.invalidateQueries({ queryKey: ['/wanted/missing'] });
      },
    },
  });

  const handleKeepBoth = useCallback(
    (duplicate: PossibleDuplicate) => {
      dismissDuplicate({
        movieId,
        libraryMovieId: duplicate.libraryMovieId,
        movieFileId: duplicate.movieFileId,
      });
    },
    [dismissDuplicate, movieId]
  );

  if (duplicates.length === 0) {
    return null;
  }

  return (
    <Popover
      anchor={
        <Link className={styles.anchor}>
          <Icon name={icons.WARNING} kind={kinds.WARNING} />
          {translate('PossibleDuplicate')}
        </Link>
      }
      accessibleLabel={translate('PossibleDuplicate')}
      contentRole="dialog"
      isOpen={isOpen}
      title={translate('PossibleDuplicate')}
      body={
        isOpen ? (
          <PossibleDuplicateContent
            movieId={movieId}
            duplicates={duplicates}
            isUnmonitoring={isUnmonitoring}
            isDismissing={isDismissing}
            onUnmonitor={handleUnmonitor}
            onKeepBoth={handleKeepBoth}
          />
        ) : null
      }
      position={tooltipPositions.BOTTOM}
      onOpenChange={setIsOpen}
    />
  );
}

export default PossibleDuplicateLink;
