import ModelBase from 'App/ModelBase';
import Language from 'Language/Language';
import Movie from 'Movie/Movie';
import { QualityModel } from 'Quality/Quality';
import CustomFormat from 'typings/CustomFormat';
import FingerprintCandidate from 'typings/FingerprintCandidate';
import Rejection from 'typings/Rejection';

export interface InteractiveImportCommandOptions {
  path: string;
  folderName: string;
  movieId: number;
  releaseGroup?: string;
  quality: QualityModel;
  languages: Language[];
  indexerFlags: number;
  downloadId?: string;
  movieFileId?: number;
}

interface InteractiveImport extends ModelBase {
  path: string;
  relativePath: string;
  folderName: string;
  name: string;
  size: number;
  releaseGroup: string;
  quality: QualityModel;
  languages: Language[];
  movie?: Movie;
  qualityWeight: number;
  customFormats: CustomFormat[];
  customFormatScore: number;
  indexerFlags: number;
  rejections: Rejection[];
  fingerprintCandidates?: FingerprintCandidate[];
  possibleMovieIds?: number[];
  // The scene the file's hash contradicts; echoed on reprocess so an edit keeps the conflict.
  fingerprintConflictMovieId?: number | null;
  movieFileId?: number;
  downloadId?: string;
}

export default InteractiveImport;
