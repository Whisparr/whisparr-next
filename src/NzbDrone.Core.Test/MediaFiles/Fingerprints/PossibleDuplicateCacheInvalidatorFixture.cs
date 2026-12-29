using System.Collections.Generic;
using Moq;
using NUnit.Framework;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.MediaFiles.Fingerprints
{
    [TestFixture]
    public class PossibleDuplicateCacheInvalidatorFixture : CoreTest<PossibleDuplicateCacheInvalidator>
    {
        private static Movie MovieWithIds(int id, string foreignId, string tpdbId = null)
        {
            return new Movie
            {
                Id = id,
                MovieMetadata = new MovieMetadata
                {
                    ForeignId = foreignId,
                    TpdbId = tpdbId
                }
            };
        }

        private static MovieFile File(int id, int movieId)
        {
            return new MovieFile { Id = id, MovieId = movieId };
        }

        [Test]
        public void should_invalidate_on_file_deleted()
        {
            Subject.HandleAsync(new MovieFileDeletedEvent(File(10, 1), DeleteMediaFileReason.Manual));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.Invalidate(10, 1), Times.Once);
        }

        [Test]
        public void should_invalidate_only_replaced_old_files_on_import()
        {
            var oldFiles = new List<DeletedMovieFile>
            {
                new(File(10, 1), "/recycle/one"),
                new(File(11, 2), "/recycle/two")
            };

            Subject.HandleAsync(new MovieFileImportedEvent(null, File(20, 1), oldFiles, true, null));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.Invalidate(It.IsAny<int>(), It.IsAny<int>()), Times.Exactly(2));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.Invalidate(10, 1), Times.Once);

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.Invalidate(11, 2), Times.Once);
        }

        [Test]
        public void should_invalidate_library_movies_on_movies_deleted()
        {
            var deletedMovies = new List<Movie>
            {
                new() { Id = 1 },
                new() { Id = 2 }
            };

            Subject.HandleAsync(new MoviesDeletedEvent(deletedMovies, true, false));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.InvalidateLibraryMovie(1), Times.Once);

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.InvalidateLibraryMovie(2), Times.Once);
        }

        [Test]
        public void should_not_invalidate_on_movie_edit_when_metadata_ids_are_unchanged()
        {
            var old = MovieWithIds(3, "scene-c", "tpdb-c");
            var current = MovieWithIds(3, "scene-c", "tpdb-c");

            Subject.HandleAsync(new MovieEditedEvent(current, old));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.InvalidateMovie(It.IsAny<int>()), Times.Never);
        }

        [TestCase("scene-changed", "tpdb-c")]
        [TestCase("scene-c", "tpdb-changed")]
        public void should_invalidate_on_movie_edit_when_metadata_ids_change(string foreignId, string tpdbId)
        {
            var old = MovieWithIds(3, "scene-c", "tpdb-c");
            var current = MovieWithIds(3, foreignId, tpdbId);

            Subject.HandleAsync(new MovieEditedEvent(current, old));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.InvalidateMovie(3), Times.Once);
        }

        [Test]
        public void should_invalidate_on_movie_updated_from_refresh()
        {
            Subject.HandleAsync(new MovieUpdatedEvent(MovieWithIds(3, "scene-c")));

            Mocker.GetMock<IPossibleDuplicateService>()
                .Verify(s => s.InvalidateMovie(3), Times.Once);
        }
    }
}
