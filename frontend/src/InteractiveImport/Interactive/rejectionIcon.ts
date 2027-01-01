import type { IconKind, IconName } from '../../Components/Icon.tsx';
import * as icons from '../../Helpers/Props/icons.ts';
import * as kinds from '../../Helpers/Props/kinds.ts';
import {
  type default as Rejection,
  RejectionReason,
  RejectionType,
} from '../../typings/Rejection.ts';

export interface RejectionIcon {
  name: IconName;
  kind: IconKind;
}

type RejectionSeverity = 'info' | 'warning' | 'danger';

// Manual import rejections are advisory (the row stays importable if checked),
// so the icon communicates severity; the popover text gives the specific reason.
const SEVERITY_BY_REASON: Partial<Record<RejectionReason, RejectionSeverity>> =
  {
    [RejectionReason.MovieAlreadyImported]: 'info',

    [RejectionReason.NotQualityUpgrade]: 'warning',
    [RejectionReason.NotRevisionUpgrade]: 'warning',
    [RejectionReason.NotCustomFormatUpgrade]: 'warning',
    [RejectionReason.NotCustomFormatUpgradeAfterRename]: 'warning',
    [RejectionReason.Sample]: 'warning',
    [RejectionReason.SampleIndeterminate]: 'warning',
    [RejectionReason.UnknownMovie]: 'warning',
    [RejectionReason.InvalidMovie]: 'warning',
    [RejectionReason.MovieNotFoundInRelease]: 'warning',
    [RejectionReason.FingerprintConflict]: 'warning',
    [RejectionReason.FileLocked]: 'warning',
    [RejectionReason.Unpacking]: 'warning',
    [RejectionReason.MinimumFreeSpace]: 'warning',

    [RejectionReason.DangerousFile]: 'danger',
    [RejectionReason.ExecutableFile]: 'danger',
    [RejectionReason.ArchiveFile]: 'danger',
    [RejectionReason.InvalidFilePath]: 'danger',
    [RejectionReason.UnsupportedExtension]: 'danger',
    [RejectionReason.MovieFolder]: 'danger',
    [RejectionReason.MultiPartMovie]: 'danger',
    [RejectionReason.NoAudio]: 'danger',
    [RejectionReason.UnableToParse]: 'danger',
    [RejectionReason.Error]: 'danger',
    [RejectionReason.DecisionError]: 'danger',
    [RejectionReason.RuntimeMismatch]: 'danger',
    [RejectionReason.CorruptFile]: 'danger',
  };

const SEVERITY_ICON: Record<RejectionSeverity, RejectionIcon> = {
  info: { name: icons.INFO, kind: kinds.INFO },
  warning: { name: icons.WARNING, kind: kinds.WARNING },
  danger: { name: icons.DANGER, kind: kinds.DANGER },
};

const TEMPORARY_ICON: RejectionIcon = {
  name: icons.PENDING,
  kind: kinds.WARNING,
};

const SEVERITY_RANK: Record<RejectionSeverity, number> = {
  info: 1,
  warning: 2,
  danger: 3,
};

function getRejectionSeverity(rejection: Rejection): RejectionSeverity {
  if (rejection.type === RejectionType.Temporary) {
    return 'warning';
  }

  const severity = rejection.reasonType
    ? SEVERITY_BY_REASON[rejection.reasonType]
    : undefined;

  return severity ?? 'danger';
}

export function getRejectionIcon(rejection: Rejection): RejectionIcon {
  if (rejection.type === RejectionType.Temporary) {
    return TEMPORARY_ICON;
  }

  return SEVERITY_ICON[getRejectionSeverity(rejection)];
}

export function getRejectionsIcon(rejections: Rejection[]): RejectionIcon {
  if (!rejections.length) {
    return SEVERITY_ICON.danger;
  }

  const worst = rejections.reduce<RejectionSeverity>((severity, rejection) => {
    const candidate = getRejectionSeverity(rejection);

    return SEVERITY_RANK[candidate] > SEVERITY_RANK[severity]
      ? candidate
      : severity;
  }, 'info');

  return SEVERITY_ICON[worst];
}
