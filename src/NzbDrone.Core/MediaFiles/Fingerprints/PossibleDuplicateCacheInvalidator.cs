using System;
using System.Collections.Generic;
using System.Linq;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Events;

namespace NzbDrone.Core.MediaFiles.Fingerprints
{
    // Cache entries are derived from library files and a scene's metadata ids.
    // Invalidate only the affected rows in SQL; nothing here changes files or monitoring.
    public class PossibleDuplicateCacheInvalidator : IHandleAsync<MovieFileDeletedEvent>,
                                                     IHandleAsync<MovieFileImportedEvent>,
                                                     IHandleAsync<MoviesDeletedEvent>,
                                                     IHandleAsync<MovieEditedEvent>,
                                                     IHandleAsync<MovieUpdatedEvent>
    {
        private readonly IPossibleDuplicateService _service;

        public PossibleDuplicateCacheInvalidator(IPossibleDuplicateService service)
        {
            _service = service;
        }

        public void HandleAsync(MovieFileDeletedEvent message)
        {
            if (message.MovieFile != null)
            {
                _service.Invalidate(message.MovieFile.Id, message.MovieFile.MovieId);
            }
        }

        public void HandleAsync(MovieFileImportedEvent message)
        {
            // The new file has no cached candidates yet, and a rehash is caught by
            // HashedFileModifiedAt; only replaced files can invalidate existing matches.
            foreach (var file in (message.OldFiles ?? new List<DeletedMovieFile>())
                         .Select(oldFile => oldFile.MovieFile)
                         .Where(file => file != null))
            {
                _service.Invalidate(file.Id, file.MovieId);
            }
        }

        public void HandleAsync(MoviesDeletedEvent message)
        {
            foreach (var movie in message.Movies ?? new List<Movie>())
            {
                _service.InvalidateLibraryMovie(movie.Id);
            }
        }

        public void HandleAsync(MovieEditedEvent message)
        {
            var old = message.OldMovie?.MovieMetadata?.Value;
            var current = message.Movie?.MovieMetadata?.Value;

            if (old != null && current != null &&
                (!string.Equals(old.ForeignId, current.ForeignId, StringComparison.OrdinalIgnoreCase) ||
                 !string.Equals(old.TpdbId, current.TpdbId, StringComparison.OrdinalIgnoreCase)))
            {
                _service.InvalidateMovie(message.Movie.Id);
            }
        }

        public void HandleAsync(MovieUpdatedEvent message)
        {
            // RefreshMovieService publishes MovieUpdatedEvent after MovieMetadataService.Upsert.
            if (message.Movie != null)
            {
                _service.InvalidateMovie(message.Movie.Id);
            }
        }
    }
}
