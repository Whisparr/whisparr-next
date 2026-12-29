import { MatchTier } from 'MovieFile/MovieFile';
import { QualityModel } from 'Quality/Quality';

export interface PossibleDuplicate {
  libraryMovieId: number;
  libraryTitle: string;
  libraryTitleSlug: string;
  libraryStudioTitle: string;
  libraryReleaseDate: string;
  libraryRuntime: number;
  libraryForeignId: string;
  libraryTpdbId: string;
  libraryStashId: string;
  libraryMonitored: boolean;

  movieFileId: number;
  quality: QualityModel;
  size: number;
  matchTier: MatchTier;

  algorithm: string;
  distance: number;
  submissions: number;
  candidateDuration?: number;
  fileDurationSeconds?: number;
}

export default PossibleDuplicate;
