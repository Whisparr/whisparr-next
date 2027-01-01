using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.MediaFiles
{
    public interface IRenameMovieFileService
    {
        List<RenameMovieFilePreview> GetRenamePreviews(List<int> movieIds);
        List<RenameMovieFilePreview> GetRenamePreviewsForPerformer(string performerForeignId);
        List<RenameMovieFilePreview> GetRenamePreviewsForStudio(string studioForeignId);
    }

    public class RenameMovieFileService : IRenameMovieFileService,
                                          IExecute<RenameFilesCommand>,
                                          IExecute<RenameMovieCommand>
    {
        private readonly IMovieService _movieService;
        private readonly IMediaFileService _mediaFileService;
        private readonly IMoveMovieFiles _movieFileMover;
        private readonly IConfigService _configService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IBuildFileNames _filenameBuilder;
        private readonly IDiskProvider _diskProvider;
        private readonly IBuildMoviePaths _buildMoviePaths;
        private readonly IRootFolderService _rootFolderService;
        private readonly ISceneFolderLayout _sceneFolderLayout;
        private readonly IDiskScanService _diskScanService;
        private readonly Logger _logger;

        public RenameMovieFileService(IMovieService movieService,
                                      IMediaFileService mediaFileService,
                                      IMoveMovieFiles movieFileMover,
                                      IEventAggregator eventAggregator,
                                      IBuildFileNames filenameBuilder,
                                      IDiskProvider diskProvider,
                                      IBuildMoviePaths buildMoviePaths,
                                      IRootFolderService rootFolderService,
                                      ISceneFolderLayout sceneFolderLayout,
                                      IConfigService configService,
                                      IDiskScanService diskScanService,
                                      Logger logger)
        {
            _sceneFolderLayout = sceneFolderLayout;
            _diskScanService = diskScanService;
            _movieService = movieService;
            _mediaFileService = mediaFileService;
            _movieFileMover = movieFileMover;
            _eventAggregator = eventAggregator;
            _filenameBuilder = filenameBuilder;
            _diskProvider = diskProvider;
            _buildMoviePaths = buildMoviePaths;
            _rootFolderService = rootFolderService;
            _configService = configService;
            _logger = logger;
        }

        public List<RenameMovieFilePreview> GetRenamePreviews(List<int> movieIds)
        {
            var movies = _movieService.GetMovies(movieIds);
            var movieFiles = _mediaFileService.GetFilesByMovies(movieIds).ToLookup(f => f.MovieId);

            return movies.SelectMany(movie =>
                {
                    var files = movieFiles[movie.Id].ToList();

                    return GetPreviews(movie, files);
                })
                .ToList();
        }

        public List<RenameMovieFilePreview> GetRenamePreviewsForPerformer(string performerForeignId)
        {
            return GetRenamePreviewsForMovies(_movieService.GetByPerformerForeignId(performerForeignId));
        }

        public List<RenameMovieFilePreview> GetRenamePreviewsForStudio(string studioForeignId)
        {
            return GetRenamePreviewsForMovies(_movieService.GetByStudioForeignId(studioForeignId));
        }

        public void Execute(RenameFilesCommand message)
        {
            // Files may span several titles when renaming from a performer or studio,
            // so each file is renamed against its own movie rather than message.MovieId
            var movieFiles = _mediaFileService.GetMovies(message.Files);
            var movies = movieFiles.Count == 0
                ? new Dictionary<int, Movie>()
                : _movieService.GetMovies(movieFiles.Select(f => f.MovieId).Distinct()).ToDictionary(m => m.Id);

            foreach (var group in movieFiles.GroupBy(f => f.MovieId))
            {
                if (!movies.TryGetValue(group.Key, out var movie))
                {
                    _logger.Warn("Movie {0} not found, skipping rename of {1} files", group.Key, group.Count());
                    continue;
                }

                var files = group.ToList();

                _logger.ProgressInfo("Renaming {0} files for {1}", files.Count, movie.Title);
                var renamedFiles = RenameFiles(files, movie);
                _logger.ProgressInfo("{0} selected movie files renamed for {1}", renamedFiles.Count, movie.Title);
            }

            _eventAggregator.PublishEvent(new RenameCompletedEvent());
        }

        public void Execute(RenameMovieCommand message)
        {
            _logger.Debug("Renaming movie files for selected movie");
            var moviesToRename = _movieService.GetMovies(message.MovieIds);

            foreach (var movie in moviesToRename)
            {
                var movieFiles = _mediaFileService.GetFilesByMovie(movie.Id);
                _logger.ProgressInfo("Renaming movie files for {0}", movie.Title);
                var renamedFiles = RenameFiles(movieFiles, movie);
                _logger.ProgressInfo("{0} movie files renamed for {1}", renamedFiles.Count, movie.Title);
            }

            _eventAggregator.PublishEvent(new RenameCompletedEvent());
        }

        private static HashSet<string> GetStackedKeys(IEnumerable<MovieFile> files)
        {
            return MovieMultiPartHelper.GetStackedKeys(files.Select(f => Path.GetFileName(f.RelativePath)));
        }

        private List<RenameMovieFilePreview> GetRenamePreviewsForMovies(List<Movie> movies)
        {
            // A performer with several credits on one title is returned once per credit
            var movieIds = movies.Select(m => m.Id).Distinct().ToList();

            if (movieIds.Count == 0)
            {
                return new List<RenameMovieFilePreview>();
            }

            return GetRenamePreviews(movieIds);
        }

        private IEnumerable<RenameMovieFilePreview> GetPreviews(Movie movie, List<MovieFile> files)
        {
            var stackedKeys = GetStackedKeys(files);

            var keepSuffix = _configService.AllowMultiFileMovies &&
                             movie.MovieMetadata?.Value?.ItemType == ItemType.Movie;

            foreach (var file in files)
            {
                var movieFilePath = Path.Combine(movie.Path, file.RelativePath);
                var path = _buildMoviePaths.BuildPath(movie, false);
                if (path != null)
                {
                    movie.Path = path;
                }

                var extension = Path.GetExtension(movieFilePath);
                var currentFileName = Path.GetFileName(file.RelativePath);
                var partSuffix = keepSuffix && stackedKeys.Contains(MovieMultiPartHelper.GetStackKey(currentFileName))
                    ? MovieMultiPartHelper.GetPartSuffixToken(currentFileName)
                    : null;
                var newName = _filenameBuilder.BuildFileName(movie, file, extension: extension, suffix: partSuffix);

                if (partSuffix != null)
                {
                    newName = MovieMultiPartHelper.WithPartSuffixToken(newName, partSuffix);
                }

                var newPath = _filenameBuilder.BuildFilePath(movie, newName, extension);

                if (!movieFilePath.PathEquals(newPath, StringComparison.Ordinal))
                {
                    var preview = new RenameMovieFilePreview
                    {
                        MovieId = movie.Id,
                        MovieFileId = file.Id,
                        ExistingPath = file.RelativePath,

                        NewPath = movie.Path.GetRelativePath(newPath)
                    };

                    if (!Path.GetDirectoryName(movieFilePath).PathEquals(Path.GetDirectoryName(newPath), StringComparison.Ordinal))
                    {
                        var rootFolder = _rootFolderService.GetBestRootFolderPath(movieFilePath);

                        if (rootFolder.IsNotNullOrWhiteSpace())
                        {
                            preview.ExistingRootRelativePath = rootFolder.GetRelativePath(movieFilePath);
                            preview.NewRootRelativePath = rootFolder.GetRelativePath(newPath);
                        }
                    }

                    yield return preview;
                }
            }
        }

        private List<RenamedMovieFile> RenameFiles(List<MovieFile> movieFiles, Movie movie)
        {
            var renamed = new List<RenamedMovieFile>();

            // Resolved from the stored names once, like the previews: each rename
            // updates the database, so re-reading it mid-loop would no longer see
            // the parts as one stack. All stored files are used so renaming a subset
            // of a stack still keeps its suffixes.
            var storedFiles = LoadStoredFiles(movie, movieFiles);
            var stackedKeys = GetStackedKeys(storedFiles);

            foreach (var movieFile in movieFiles)
            {
                var previousRelativePath = movieFile.RelativePath;
                var previousPath = Path.Combine(movie.Path, movieFile.RelativePath);

                try
                {
                    _logger.Debug("Renaming movie file: {0}", movieFile);

                    // Under the locks a scan takes, so a scan never lists the file moved while its row still has the
                    // old name, nor moves it within a scan step (#212). Events go out after: a handler may scan.
                    _diskScanService.RunLocked(movie, movie.Path, () =>
                    {
                        _movieFileMover.MoveMovieFile(movieFile, movie, true, stackedKeys);

                        var path = _buildMoviePaths.BuildPath(movie, false);
                        if (path != null)
                        {
                            movie.Path = path;
                        }

                        _mediaFileService.Update(movieFile);
                        _movieService.UpdateMovie(movie);
                    });

                    renamed.Add(new RenamedMovieFile
                    {
                        MovieFile = movieFile,
                        PreviousRelativePath = previousRelativePath,
                        PreviousPath = previousPath
                    });

                    _logger.Debug("Renamed movie file: {0}", movieFile);

                    _eventAggregator.PublishEvent(new MovieFileRenamedEvent(movie, movieFile, previousPath, previousRelativePath));
                }
                catch (FileAlreadyExistsException ex)
                {
                    _logger.Warn(ex, "File not renamed, there is already a file at the destination: {0}", ex.Filename);
                }
                catch (SameFilenameException ex)
                {
                    _logger.Debug(ex, "File not renamed, source and destination are the same: {0}", ex.Filename);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Failed to rename file: {0}", previousPath);
                }
            }

            if (renamed.Any())
            {
                // Sweeping empty subfolders would remove another item's (still empty) folder
                if (!_sceneFolderLayout.HoldsOtherItems(movie.Id, movie.Path))
                {
                    _diskProvider.RemoveEmptySubfolders(movie.Path);
                }

                _eventAggregator.PublishEvent(new MovieRenamedEvent(movie, renamed));

                // After the event, so the extras have left the old folders
                RemoveOldFolders(renamed, movie);
            }

            return renamed;
        }

        // The files being renamed are the fallback: when the stored names cannot be
        // loaded the rename still proceeds, but a subset rename may then miss stack
        // siblings and no longer match the preview. Failures are logged as warnings.
        private List<MovieFile> LoadStoredFiles(Movie movie, List<MovieFile> movieFiles)
        {
            try
            {
                var storedFiles = _mediaFileService.GetFilesByMovie(movie.Id);

                if (storedFiles == null || storedFiles.Count == 0)
                {
                    return movieFiles;
                }

                return storedFiles;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Unable to list tracked files for {0}, falling back to the files being renamed", movie);
                return movieFiles;
            }
        }

        private void RemoveOldFolders(List<RenamedMovieFile> renamed, Movie movie)
        {
            var oldFolders = renamed.Select(r => Path.GetDirectoryName(r.PreviousPath))
                                    .Where(f => f.IsNotNullOrWhiteSpace() && f.PathNotEquals(movie.Path))
                                    .Distinct(PathEqualityComparer.Instance)
                                    .ToList();

            foreach (var oldFolder in oldFolders)
            {
                if (!_diskProvider.FolderExists(oldFolder))
                {
                    continue;
                }

                try
                {
                    if (!_sceneFolderLayout.HoldsOtherItems(movie.Id, oldFolder))
                    {
                        _diskProvider.RemoveEmptySubfolders(oldFolder);
                    }

                    if (_diskProvider.FolderEmpty(oldFolder) && !_rootFolderService.IsRootFolder(oldFolder))
                    {
                        _diskProvider.DeleteFolder(oldFolder, false);
                    }
                    else
                    {
                        _logger.Info("Left {0} in place, it still holds files", oldFolder);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Unable to remove old folder {0}", oldFolder);
                }
            }
        }
    }
}
