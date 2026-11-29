import moment from 'moment';
import React, { useCallback, useMemo, useState } from 'react';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Button from 'Components/Link/Button';
import SpinnerErrorButton from 'Components/Link/SpinnerErrorButton';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes } from 'Helpers/Props';
import { InputChanged } from 'typings/inputs';
import { ValidationError } from 'typings/pending';
import translate from 'Utilities/String/translate';
import useUpdateScheduledTask from './useUpdateScheduledTask';

interface ScheduledTaskEditModalContentProps {
  id: number;
  name: string;
  interval: number;
  defaultInterval: number;
  startTime: string | null;
  windowStart: string | null;
  windowEnd: string | null;
  isConfigDrivenInterval: boolean;
  onModalClose: () => void;
}

type IntervalUnit = 'minutes' | 'hours' | 'days';

const UNIT_MINUTES: Record<IntervalUnit, number> = {
  minutes: 1,
  hours: 60,
  days: 1440,
};

function bestFitUnit(interval: number): IntervalUnit {
  if (interval > 0 && interval % 1440 === 0) {
    return 'days';
  }

  if (interval > 0 && interval % 60 === 0) {
    return 'hours';
  }

  return 'minutes';
}

function isValidTime(value: string) {
  return /^([01]\d|2[0-3]):[0-5]\d$/.test(value);
}

function ScheduledTaskEditModalContent({
  id,
  name,
  interval: initialInterval,
  defaultInterval,
  startTime: initialStartTime,
  windowStart: initialWindowStart,
  windowEnd: initialWindowEnd,
  isConfigDrivenInterval,
  onModalClose,
}: Readonly<ScheduledTaskEditModalContentProps>) {
  const [amount, setAmount] = useState(() =>
    Math.floor(initialInterval / UNIT_MINUTES[bestFitUnit(initialInterval)])
  );
  const [unit, setUnit] = useState<IntervalUnit>(() =>
    bestFitUnit(initialInterval)
  );
  const [startTime, setStartTime] = useState(initialStartTime ?? '');
  const [windowStart, setWindowStart] = useState(initialWindowStart ?? '');
  const [windowEnd, setWindowEnd] = useState(initialWindowEnd ?? '');

  const { mutate, isPending, error } = useUpdateScheduledTask();

  const interval = amount * UNIT_MINUTES[unit];

  const unitOptions = useMemo(() => {
    return [
      { key: 'minutes', value: translate('Minutes') },
      { key: 'hours', value: translate('Hours') },
      { key: 'days', value: translate('Days') },
    ];
  }, []);

  const maxAmount = useMemo(() => {
    return (
      { minutes: 43200, hours: 720, days: 30 } as Record<IntervalUnit, number>
    )[unit];
  }, [unit]);

  const defaultIntervalText = useMemo(() => {
    return moment
      .duration(defaultInterval, 'minutes')
      .humanize()
      .replace(/^an?(?=\s)/, '1');
  }, [defaultInterval]);

  const handleInputChange = useCallback(
    ({ name: fieldName, value }: InputChanged) => {
      if (fieldName === 'interval') {
        setAmount(Number(value ?? 0));
      } else if (fieldName === 'intervalUnit') {
        const newUnit = value as IntervalUnit;
        setAmount(
          Math.round((amount * UNIT_MINUTES[unit]) / UNIT_MINUTES[newUnit])
        );
        setUnit(newUnit);
      } else if (fieldName === 'startTime') {
        setStartTime(String(value ?? ''));
      } else if (fieldName === 'windowStart') {
        setWindowStart(String(value ?? ''));
      } else if (fieldName === 'windowEnd') {
        setWindowEnd(String(value ?? ''));
      }
    },
    [amount, unit]
  );

  const handleResetPress = useCallback(() => {
    if (!isConfigDrivenInterval) {
      const resetUnit = bestFitUnit(defaultInterval);
      setUnit(resetUnit);
      setAmount(Math.floor(defaultInterval / UNIT_MINUTES[resetUnit]));
    }

    setStartTime('');
    setWindowStart('');
    setWindowEnd('');
  }, [defaultInterval, isConfigDrivenInterval]);

  const validationErrors = useMemo(() => {
    const errors: ValidationError[] = [];

    if (!Number.isFinite(amount) || interval < 0 || interval > 43200) {
      errors.push({
        isWarning: false,
        propertyName: 'interval',
        errorMessage: translate('TaskIntervalValidationError'),
        severity: 'error',
      });
    }

    if (startTime && !isValidTime(startTime)) {
      errors.push({
        isWarning: false,
        propertyName: 'startTime',
        errorMessage: translate('TaskStartTimeValidationError'),
        severity: 'error',
      });
    }

    const windowStartTrimmed = windowStart.trim();
    const windowEndTrimmed = windowEnd.trim();

    if (windowStartTrimmed || windowEndTrimmed) {
      if (
        !isValidTime(windowStartTrimmed) ||
        !isValidTime(windowEndTrimmed) ||
        windowStartTrimmed === windowEndTrimmed
      ) {
        errors.push({
          isWarning: false,
          propertyName: 'windowStart',
          errorMessage: translate('TaskRunWindowValidationError'),
          severity: 'error',
        });
      }
    }

    return errors;
  }, [amount, interval, startTime, windowStart, windowEnd]);

  const handleSavePress = useCallback(() => {
    if (validationErrors.length > 0) {
      return;
    }

    mutate(
      {
        id,
        interval,
        startTime: startTime.trim() === '' ? null : startTime.trim(),
        windowStart: windowStart.trim() === '' ? null : windowStart.trim(),
        windowEnd: windowEnd.trim() === '' ? null : windowEnd.trim(),
      },
      {
        onSuccess: () => onModalClose(),
      }
    );
  }, [
    id,
    interval,
    startTime,
    windowStart,
    windowEnd,
    mutate,
    onModalClose,
    validationErrors.length,
  ]);

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{translate('EditTaskWithName', { name })}</ModalHeader>

      <ModalBody>
        <Form validationErrors={validationErrors}>
          <FormGroup>
            <FormLabel>{translate('Interval')}</FormLabel>

            <FormInputGroup
              type={inputTypes.NUMBER}
              name="interval"
              helpText={`${translate('TaskIntervalHelpText')} ${translate('Default')}: ${defaultIntervalText}.`}
              helpTextWarning={
                isConfigDrivenInterval
                  ? translate('TaskIntervalManagedInSettingsHelpText')
                  : undefined
              }
              value={amount}
              min={0}
              max={maxAmount}
              readOnly={isConfigDrivenInterval}
              onChange={handleInputChange}
            />

            <FormInputGroup
              type={inputTypes.SELECT}
              name="intervalUnit"
              value={unit}
              values={unitOptions}
              isDisabled={isConfigDrivenInterval}
              onChange={handleInputChange}
            />
          </FormGroup>

          <FormGroup>
            <FormLabel>{translate('StartTimeUtc')}</FormLabel>

            <FormInputGroup
              type={inputTypes.TEXT}
              name="startTime"
              helpText={translate('TaskStartTimeHelpText')}
              value={startTime}
              onChange={handleInputChange}
            />
          </FormGroup>

          <FormGroup>
            <FormLabel>{translate('WindowStart')}</FormLabel>

            <FormInputGroup
              type={inputTypes.TEXT}
              name="windowStart"
              helpText={translate('TaskRunWindowHelpText')}
              value={windowStart}
              onChange={handleInputChange}
            />
          </FormGroup>

          <FormGroup>
            <FormLabel>{translate('WindowEnd')}</FormLabel>

            <FormInputGroup
              type={inputTypes.TEXT}
              name="windowEnd"
              value={windowEnd}
              onChange={handleInputChange}
            />
          </FormGroup>
        </Form>
      </ModalBody>

      <ModalFooter>
        <Button onPress={handleResetPress}>{translate('Reset')}</Button>

        <Button onPress={onModalClose}>{translate('Cancel')}</Button>

        <SpinnerErrorButton
          isSpinning={isPending}
          isDisabled={validationErrors.length > 0}
          error={error}
          onPress={handleSavePress}
        >
          {translate('Save')}
        </SpinnerErrorButton>
      </ModalFooter>
    </ModalContent>
  );
}

export default ScheduledTaskEditModalContent;
