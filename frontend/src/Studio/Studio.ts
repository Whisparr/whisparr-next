import ModelBase from 'App/ModelBase';

export type CoverType = 'poster' | 'fanart' | 'screenshot' | 'clearlogo';

export interface Image {
  coverType: CoverType;
  url: string;
  remoteUrl: string;
}
export type StudioVisibility = 'visible' | 'hidden';

interface Studio extends ModelBase {
  id: number;
  foreignId: string;
  tmdbId: number;
  tpdbId: string;
  title: string;
  afterDate?: string | null;
  aliases: string[];
  hasJav: boolean;
  hasMovies: boolean;
  hasScenes: boolean;
  javCount: number;
  javMonitored: boolean;
  totalJavCount: number;
  images: Image[];
  monitored: boolean;
  visibility: StudioVisibility;
  downloadCovers: boolean;
  whisparrMonitorNewItems: boolean;
  movieCount: number;
  moviesMonitored: boolean;
  network: string;
  qualityProfileId: number;
  rootFolderPath: string;
  sceneCount: number;
  sceneProgress: number;
  searchOnAdd: boolean;
  searchTitle?: string;
  sizeOnDisk: number;
  sortTitle: string;
  tags: number[];
  totalMovieCount: number;
  totalSceneCount: number;
  website: string;
}

export default Studio;
