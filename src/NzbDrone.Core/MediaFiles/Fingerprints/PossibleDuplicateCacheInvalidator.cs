using System.Collections.Generic;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies.Events;

namespace NzbDrone.Core.MediaFiles.Fingerprints
{
    // Cache entries are derived from library files and a scene's metadata ids.
    // Invalidate only the affected rows; nothing here changes files or monitoring.
    public class PossibleDuplicateCacheInvalidator : IHandle<MovieFileAddedEvent>,
                                                     IHandle<MovieFileUpdatedEvent>,
                                                     IHandle<MovieFileDeletedEvent>,
                                                     IHandle<MovieFileImportedEvent>,
                                                     IHandle<MovieEditedEvent>
    {
        private readonly IPossibleDuplicateService _service;

        public PossibleDuplicateCacheInvalidator(IPossibleDuplicateService service)
        {
            _service = service;
        }

        public void Handle(MovieFileAddedEvent message)
        {
            InvalidateFile(message.MovieFile);
        }

        public void Handle(MovieFileUpdatedEvent message)
        {
            InvalidateFile(message.MovieFile);
        }

        public void Handle(MovieFileDeletedEvent message)
        {
            InvalidateFile(message.MovieFile);
        }

        public void Handle(MovieFileImportedEvent message)
        {
            if (message.ImportedMovie != null)
            {
                InvalidateFile(message.ImportedMovie);
            }

            foreach (var oldFile in message.OldFiles ?? new List<DeletedMovieFile>())
            {
                InvalidateFile(oldFile.MovieFile);
            }
        }

        public void Handle(MovieEditedEvent message)
        {
            _service.InvalidateMovie(message.Movie.Id);
        }

        private void InvalidateFile(MovieFile file)
        {
            if (file != null)
            {
                _service.Invalidate(file.Id, file.MovieId);
            }
        }
    }
}
