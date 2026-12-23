import PropTypes from 'prop-types';
import React from 'react';
import Modal from 'Components/Modal/Modal';
import Movie from 'Movie/Movie';
import { MovieLookupResult } from '../useAddNewMovie';
import AddNewMovieModalContent from './AddNewMovieModalContent';

interface AddNewMovieModalProps {
  isOpen: boolean;
  item: MovieLookupResult;
  onAdded?: (movie: Movie) => void;
  onModalClose: () => void;
}

function AddNewMovieModal(props: AddNewMovieModalProps) {
  const { isOpen, item, onAdded, onModalClose } = props;

  return (
    <Modal isOpen={isOpen} onModalClose={onModalClose}>
      <AddNewMovieModalContent
        item={item}
        onAdded={onAdded}
        onModalClose={onModalClose}
      />
    </Modal>
  );
}

AddNewMovieModal.propTypes = {
  isOpen: PropTypes.bool.isRequired,
  item: PropTypes.object.isRequired,
  onAdded: PropTypes.func,
  onModalClose: PropTypes.func.isRequired,
};

export default AddNewMovieModal;
