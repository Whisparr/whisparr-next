import React from 'react';
import Modal from 'Components/Modal/Modal';
import ScheduledTaskEditModalContent from './ScheduledTaskEditModalContent';

interface ScheduledTaskEditModalProps {
  id: number;
  name: string;
  interval: number;
  defaultInterval: number;
  startTime: string | null;
  windowStart: string | null;
  windowEnd: string | null;
  isConfigDrivenInterval: boolean;
  isOpen: boolean;
  onModalClose: () => void;
}

function ScheduledTaskEditModal({
  isOpen,
  onModalClose,
  ...otherProps
}: Readonly<ScheduledTaskEditModalProps>) {
  return (
    <Modal isOpen={isOpen} onModalClose={onModalClose}>
      <ScheduledTaskEditModalContent
        {...otherProps}
        onModalClose={onModalClose}
      />
    </Modal>
  );
}

export default ScheduledTaskEditModal;
