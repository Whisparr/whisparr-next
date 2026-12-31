import { create } from 'zustand';

// Current page per server-side paged view. Kept out of the option stores
// because it is deliberately not persisted -- a page number is meaningless
// across sessions -- but kept in memory so browser back returns to it.
interface PageStore {
  blocklist: number;
  cutoffUnmet: number;
  events: number;
  history: number;
  importListExclusion: number;
  javIndex: number;
  missing: number;
  movieIndex: number;
  networkIndex: number;
  performerIndex: number;
  queue: number;
  sceneIndex: number;
  studioIndex: number;
  unmappedFiles: number;
}

const pageStore = create<PageStore>(() => ({
  blocklist: 1,
  cutoffUnmet: 1,
  events: 1,
  history: 1,
  importListExclusion: 1,
  javIndex: 1,
  missing: 1,
  movieIndex: 1,
  networkIndex: 1,
  performerIndex: 1,
  queue: 1,
  sceneIndex: 1,
  studioIndex: 1,
  unmappedFiles: 1,
}));

export const getPage = (kind: keyof PageStore) => pageStore.getState()[kind];

export const setPage = (kind: keyof PageStore, page: number) => {
  pageStore.setState({ [kind]: page });
};

const usePage = (kind: keyof PageStore) => {
  return {
    page: pageStore((state) => state[kind]),
    goToPage: (page: number) => setPage(kind, page),
  };
};

export default usePage;

export const resetPage = (kind: keyof PageStore) => {
  pageStore.setState({ [kind]: 1 });
};
