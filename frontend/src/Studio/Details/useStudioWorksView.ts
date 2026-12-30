import { useCallback, useEffect, useMemo, useState } from 'react';
import { type PosterOptionChange } from 'Components/PosterOptionsForm';
import Movie from 'Movie/Movie';
import {
  setStudioDetailsPosterOption,
  setStudioDetailsView,
  useStudioDetailsOption,
} from './studioDetailsOptionsStore';
import {
  setStudioScenesExpanded,
  toggleStudioScenesExpanded,
  useStudioScenesOption,
} from './studioScenesOptionsStore';
import { buildStudioWorksData } from './useStudioDetails';

export function useStudioWorksView(allWorks: readonly Movie[]) {
  const worksView = useStudioDetailsOption('view');
  const posterOptions = useStudioDetailsOption('posterOptions');
  const expandedState = useStudioScenesOption('expandedState');
  const [isPosterOptionsModalOpen, setIsPosterOptionsModalOpen] =
    useState(false);

  const {
    allExpanded,
    expandIcon,
    initialExpandedState,
    runningYears,
    worksByYear,
    years,
  } = useMemo(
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

  return {
    worksView,
    posterOptions,
    expandedState,
    isPosterOptionsModalOpen,
    allExpanded,
    expandIcon,
    isPopulated,
    posterWorks,
    runningYears,
    worksByYear,
    handleWorksViewSelect,
    handlePosterOptionsPress,
    handlePosterOptionsModalClose,
    handlePosterOptionChange,
    handleExpandAllPress,
    handleYearExpandPress,
  };
}
