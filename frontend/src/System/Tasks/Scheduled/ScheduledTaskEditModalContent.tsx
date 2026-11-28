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
  startTime: string | null;
  isConfigDrivenInterval: boolean;
  onModalClose: () => void;
}

function isValidStartTime(value: string) {
  if (!value) {
    return true;
  }

  return /^([01]\d|2[0-3]):[0-5]\d$/.test(value);
}

function ScheduledTaskEditModalContent({
  id,
  name,
  interval: initialInterval,
  startTime: initialStartTime,
  isConfigDrivenInterval,
  onModalClose,
}: Readonly<ScheduledTaskEditModalContentProps>) {
  const [interval, setInterval] = useState(initialInterval);
  const [startTime, setStartTime] = useState(initialStartTime ?? '');

  const { mutate, isPending, error } = useUpdateScheduledTask();

  const handleInputChange = useCallback(
    ({ name: fieldName, value }: InputChanged) => {
      if (fieldName === 'interval') {
        setInterval(Number(value));
      } else if (fieldName === 'startTime') {
        setStartTime(String(value ?? ''));
      }
    },
    []
  );

  const validationErrors = useMemo(() => {
    const errors: ValidationError[] = [];

    if (!Number.isFinite(interval) || interval < 0 || interval > 43200) {
      errors.push({
        isWarning: false,
        propertyName: 'interval',
        errorMessage: translate('TaskIntervalValidationError'),
        severity: 'error',
      });
    }

    if (startTime && !isValidStartTime(startTime)) {
      errors.push({
        isWarning: false,
        propertyName: 'startTime',
        errorMessage: translate('TaskStartTimeValidationError'),
        severity: 'error',
      });
    }

    return errors;
  }, [interval, startTime]);

  const handleSavePress = useCallback(() => {
    if (validationErrors.length > 0) {
      return;
    }

    mutate(
      {
        id,
        interval,
        startTime: startTime.trim() === '' ? null : startTime.trim(),
      },
      {
        onSuccess: () => onModalClose(),
      }
    );
  }, [id, interval, startTime, mutate, onModalClose, validationErrors.length]);

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>{translate('EditTaskWithName', { name })}</ModalHeader>

      <ModalBody>
        <Form validationErrors={validationErrors}>
          <FormGroup>
            <FormLabel>{translate('IntervalMinutes')}</FormLabel>

            <FormInputGroup
              type={inputTypes.NUMBER}
              name="interval"
              helpText={translate('TaskIntervalHelpText')}
              helpTextWarning={
                isConfigDrivenInterval
                  ? translate('TaskIntervalManagedInSettingsHelpText')
                  : undefined
              }
              value={interval}
              min={0}
              max={43200}
              readOnly={isConfigDrivenInterval}
              onChange={handleInputChange}
            />
          </FormGroup>

          <FormGroup>
            <FormLabel>{translate('StartTimeUtc')}</FormLabel>

            <FormInputGroup
              type={inputTypes.TEXT}
              name="startTime"
              placeholder="02:00"
              helpText={translate('TaskStartTimeHelpText')}
              value={startTime}
              onChange={handleInputChange}
            />
          </FormGroup>
        </Form>
      </ModalBody>

      <ModalFooter>
        <Button onPress={onModalClose}>{translate('Cancel')}</Button>

        <SpinnerErrorButton
          isSpinning={isPending}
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
