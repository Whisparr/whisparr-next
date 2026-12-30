export enum RejectionType {
  Permanent = 'permanent',
  Temporary = 'temporary',
}

export enum RejectionReason {
  Unknown = 'unknown',
  FileLocked = 'fileLocked',
  UnknownMovie = 'unknownMovie',
  DangerousFile = 'dangerousFile',
  ExecutableFile = 'executableFile',
  ArchiveFile = 'archiveFile',
  MovieFolder = 'movieFolder',
  InvalidFilePath = 'invalidFilePath',
  UnsupportedExtension = 'unsupportedExtension',
  InvalidMovie = 'invalidMovie',
  UnableToParse = 'unableToParse',
  Error = 'error',
  DecisionError = 'decisionError',
  MovieAlreadyImported = 'movieAlreadyImported',
  MinimumFreeSpace = 'minimumFreeSpace',
  NoAudio = 'noAudio',
  MovieNotFoundInRelease = 'movieNotFoundInRelease',
  Sample = 'sample',
  SampleIndeterminate = 'sampleIndeterminate',
  Unpacking = 'unpacking',
  MultiPartMovie = 'multiPartMovie',
  NotQualityUpgrade = 'notQualityUpgrade',
  NotRevisionUpgrade = 'notRevisionUpgrade',
  NotCustomFormatUpgrade = 'notCustomFormatUpgrade',
  NotCustomFormatUpgradeAfterRename = 'notCustomFormatUpgradeAfterRename',
  FingerprintConflict = 'fingerprintConflict',
  RuntimeMismatch = 'runtimeMismatch',
  CorruptFile = 'corruptFile',
}

interface Rejection {
  reason: string;
  reasonType?: RejectionReason;
  type: RejectionType;
  expectedRuntime?: number;
  foundRuntime?: number;
}

export default Rejection;
