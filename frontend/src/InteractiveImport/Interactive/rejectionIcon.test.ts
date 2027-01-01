import assert from 'node:assert/strict';
import { test } from 'node:test';
import * as icons from '../../Helpers/Props/icons.ts';
import * as kinds from '../../Helpers/Props/kinds.ts';
import {
  type default as Rejection,
  RejectionReason,
  RejectionType,
} from '../../typings/Rejection.ts';
import { getRejectionIcon, getRejectionsIcon } from './rejectionIcon.ts';

const rejection = (
  reasonType?: RejectionReason,
  type: RejectionType = RejectionType.Permanent
): Rejection => ({
  reason: 'message',
  reasonType,
  type,
});

test('downgrades and matching problems use the standard warning icon', () => {
  const warning = { name: icons.WARNING, kind: kinds.WARNING };

  assert.deepEqual(
    getRejectionIcon(rejection(RejectionReason.NotQualityUpgrade)),
    warning
  );
  assert.deepEqual(
    getRejectionIcon(rejection(RejectionReason.Sample)),
    warning
  );
  assert.deepEqual(
    getRejectionIcon(rejection(RejectionReason.FingerprintConflict)),
    warning
  );
  assert.deepEqual(
    getRejectionIcon(rejection(RejectionReason.UnknownMovie)),
    warning
  );
});

test('already imported is informational and unsafe files or errors are danger', () => {
  assert.deepEqual(
    getRejectionIcon(rejection(RejectionReason.MovieAlreadyImported)),
    { name: icons.INFO, kind: kinds.INFO }
  );
  assert.deepEqual(getRejectionIcon(rejection(RejectionReason.DangerousFile)), {
    name: icons.DANGER,
    kind: kinds.DANGER,
  });
  assert.deepEqual(getRejectionIcon(rejection(RejectionReason.Error)), {
    name: icons.DANGER,
    kind: kinds.DANGER,
  });
  assert.deepEqual(getRejectionIcon(rejection(RejectionReason.UnableToParse)), {
    name: icons.DANGER,
    kind: kinds.DANGER,
  });
  assert.deepEqual(
    getRejectionIcon(rejection(RejectionReason.RuntimeMismatch)),
    { name: icons.DANGER, kind: kinds.DANGER }
  );
  assert.deepEqual(getRejectionIcon(rejection(RejectionReason.CorruptFile)), {
    name: icons.DANGER,
    kind: kinds.DANGER,
  });
});

test('temporary rejections keep the clock on the popover line', () => {
  assert.deepEqual(
    getRejectionIcon(
      rejection(RejectionReason.FileLocked, RejectionType.Temporary)
    ),
    { name: icons.PENDING, kind: kinds.WARNING }
  );
  assert.deepEqual(
    getRejectionIcon(rejection(undefined, RejectionType.Temporary)),
    { name: icons.PENDING, kind: kinds.WARNING }
  );
});

test('unknown permanent rejections fall back to danger', () => {
  assert.deepEqual(
    getRejectionIcon(rejection(undefined, RejectionType.Permanent)),
    { name: icons.DANGER, kind: kinds.DANGER }
  );
});

test('the row anchor shows the most severe standard icon', () => {
  const warning = { name: icons.WARNING, kind: kinds.WARNING };
  const danger = { name: icons.DANGER, kind: kinds.DANGER };

  assert.deepEqual(
    getRejectionsIcon([
      rejection(RejectionReason.MovieAlreadyImported),
      rejection(RejectionReason.NotQualityUpgrade),
    ]),
    warning
  );
  assert.deepEqual(
    getRejectionsIcon([
      rejection(RejectionReason.NotQualityUpgrade),
      rejection(RejectionReason.DangerousFile),
    ]),
    danger
  );
  assert.deepEqual(
    getRejectionsIcon([
      rejection(RejectionReason.FileLocked, RejectionType.Temporary),
    ]),
    warning
  );
  assert.deepEqual(getRejectionsIcon([]), danger);
});
