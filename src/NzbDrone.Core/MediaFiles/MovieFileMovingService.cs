using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.EnsureThat;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.MovieImport;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.RootFolders;

namespace NzbDrone.Core.MediaFiles
{
    public interface IMoveMovieFiles
    {
        MovieFile MoveMovieFile(MovieFile movieFile, Movie movie, bool renameFolder = false, IReadOnlyCollection<string> stackedKeys = null);
        MovieFile MoveMovieFile(MovieFile movieFile, LocalMovie localMovie);
        MovieFile CopyMovieFile(MovieFile movieFile, LocalMovie localMovie);
    }

    public class MovieFileMovingService : IMoveMovieFiles
    {
        private readonly IUpdateMovieFileService _updateMovieFileService;
        private readonly IBuildFileNames _buildFileNames;
        private readonly IBuildMoviePaths _buildMoviePaths;
        private readonly IBuildFileNames _filenameBuilder;
        private readonly IDiskTransferService _diskTransferService;
        private readonly IDiskProvider _diskProvider;
        private readonly IMediaFileAttributeService _mediaFileAttributeService;
        private readonly IImportScript _scriptImportDecider;
        private readonly IRootFolderService _rootFolderService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IConfigService _configService;
        private readonly IMediaFileService _mediaFileService;
        private readonly Logger _logger;

        public MovieFileMovingService(IUpdateMovieFileService updateMovieFileService,
                                IBuildFileNames buildFileNames,
                                IBuildMoviePaths buildMoviePaths,
                                IBuildFileNames filenameBuilder,
                                IDiskTransferService diskTransferService,
                                IDiskProvider diskProvider,
                                IMediaFileAttributeService mediaFileAttributeService,
                                IImportScript scriptImportDecider,
                                IRootFolderService rootFolderService,
                                IEventAggregator eventAggregator,
                                IConfigService configService,
                                IMediaFileService mediaFileService,
                                Logger logger)
        {
            _updateMovieFileService = updateMovieFileService;
            _buildFileNames = buildFileNames;
            _buildMoviePaths = buildMoviePaths;
            _filenameBuilder = filenameBuilder;
            _diskTransferService = diskTransferService;
            _diskProvider = diskProvider;
            _mediaFileAttributeService = mediaFileAttributeService;
            _scriptImportDecider = scriptImportDecider;
            _rootFolderService = rootFolderService;
            _eventAggregator = eventAggregator;
            _configService = configService;
            _mediaFileService = mediaFileService;
            _logger = logger;
        }

        public MovieFile MoveMovieFile(MovieFile movieFile, Movie movie, bool renameFolder = false, IReadOnlyCollection<string> stackedKeys = null)
        {
            var newFileName = _buildFileNames.BuildFileName(movie, movieFile);
            newFileName = PreservePartSuffix(movieFile, movie, newFileName, stackedKeys);
            var path = movie.Path;
            if (renameFolder)
            {
                // Get the new path
                path = _buildMoviePaths.BuildPath(movie, false);
            }

            var filePath = _buildFileNames.BuildFilePath(path, newFileName, Path.GetExtension(movieFile.RelativePath));

            EnsureMovieFolder(movieFile, movie, filePath);

            _logger.Debug("Renaming movie file: {0} to {1}", movieFile, filePath);

            return TransferFile(movieFile, movie, filePath, TransferMode.Move, renameFolder: renameFolder);
        }

        public MovieFile MoveMovieFile(MovieFile movieFile, LocalMovie localMovie)
        {
            var destinationMoviePath = GetDestinationMoviePath(localMovie);

            // Recalculate the movie Path, unless this import targets a different root:
            // Movie is shared across pending items, so a per-item override must never mutate it.
            if (!localMovie.Movie.HasFile && localMovie.TargetRootFolderPath.IsNullOrWhiteSpace())
            {
                localMovie.Movie.Path = _buildMoviePaths.BuildPath(localMovie.Movie, false);
                destinationMoviePath = localMovie.Movie.Path;
            }

            var newFileName = _buildFileNames.BuildFileName(localMovie.Movie, movieFile, null, localMovie.CustomFormats);
            newFileName = AppendPartSuffixForStack(localMovie, newFileName);
            var hasTargetOverride = localMovie.TargetRootFolderPath.IsNotNullOrWhiteSpace();
            var filePath = hasTargetOverride
                ? _buildFileNames.BuildFilePath(destinationMoviePath, newFileName, Path.GetExtension(localMovie.Path))
                : _buildFileNames.BuildFilePath(localMovie.Movie, newFileName, Path.GetExtension(localMovie.Path));

            EnsureMovieFolder(movieFile, localMovie, destinationMoviePath, filePath);

            _logger.Debug("Moving movie file: {0} to {1}", movieFile.Path, filePath);

            return TransferFile(movieFile, localMovie.Movie, filePath, TransferMode.Move, localMovie, destinationPath: hasTargetOverride ? destinationMoviePath : null);
        }

        public MovieFile CopyMovieFile(MovieFile movieFile, LocalMovie localMovie)
        {
            var destinationMoviePath = GetDestinationMoviePath(localMovie);

            // Recalculate the movie Path, unless this import targets a different root:
            // Movie is shared across pending items, so a per-item override must never mutate it.
            if (!localMovie.Movie.HasFile && localMovie.TargetRootFolderPath.IsNullOrWhiteSpace())
            {
                localMovie.Movie.Path = _buildMoviePaths.BuildPath(localMovie.Movie, false);
                destinationMoviePath = localMovie.Movie.Path;
            }

            var newFileName = _buildFileNames.BuildFileName(localMovie.Movie, movieFile, null, localMovie.CustomFormats);
            newFileName = AppendPartSuffixForStack(localMovie, newFileName);
            var hasTargetOverride = localMovie.TargetRootFolderPath.IsNotNullOrWhiteSpace();
            var filePath = hasTargetOverride
                ? _buildFileNames.BuildFilePath(destinationMoviePath, newFileName, Path.GetExtension(localMovie.Path))
                : _buildFileNames.BuildFilePath(localMovie.Movie, newFileName, Path.GetExtension(localMovie.Path));

            EnsureMovieFolder(movieFile, localMovie, destinationMoviePath, filePath);

            if (_configService.CopyUsingHardlinks)
            {
                _logger.Debug("Attempting to hardlink movie file: {0} to {1}", movieFile.Path, filePath);
                return TransferFile(movieFile, localMovie.Movie, filePath, TransferMode.HardLinkOrCopy, localMovie, destinationPath: hasTargetOverride ? destinationMoviePath : null);
            }

            _logger.Debug("Copying movie file: {0} to {1}", movieFile.Path, filePath);
            return TransferFile(movieFile, localMovie.Movie, filePath, TransferMode.Copy, localMovie, destinationPath: hasTargetOverride ? destinationMoviePath : null);
        }

        private string GetDestinationMoviePath(LocalMovie localMovie)
        {
            var targetRoot = localMovie.TargetRootFolderPath;

            if (targetRoot.IsNullOrWhiteSpace())
            {
                return localMovie.Movie.Path;
            }

            var currentRoot = _rootFolderService.GetBestRootFolderPath(localMovie.Movie.Path);
            var relativeFolder = currentRoot.IsNotNullOrWhiteSpace() && currentRoot.IsParentPath(localMovie.Movie.Path)
                ? currentRoot.GetRelativePath(localMovie.Movie.Path)
                : _filenameBuilder.GetMovieFolder(localMovie.Movie);

            return Path.Combine(targetRoot, relativeFolder);
        }

        private MovieFile TransferFile(MovieFile movieFile, Movie movie, string destinationFilePath, TransferMode mode, LocalMovie localMovie = null, bool renameFolder = false, string destinationPath = null)
        {
            Ensure.That(movieFile, () => movieFile).IsNotNull();
            Ensure.That(movie, () => movie).IsNotNull();
            Ensure.That(destinationFilePath, () => destinationFilePath).IsValidPath(PathValidationType.CurrentOs);

            var movieFilePath = movieFile.Path ?? Path.Combine(movie.Path, movieFile.RelativePath);

            if (!_diskProvider.FileExists(movieFilePath))
            {
                throw new FileNotFoundException("Movie file path does not exist", movieFilePath);
            }

            if (movieFilePath == destinationFilePath)
            {
                throw new SameFilenameException("File not moved, source and destination are the same", movieFilePath);
            }

            // Only a folder rename moves the file out of movie.Path; imports keep the existing folder
            // (or the per-item target root when one was requested).
            var relativeToPath = destinationPath ?? (renameFolder ? _buildMoviePaths.BuildPath(movie, false) : movie.Path);
            if (string.IsNullOrEmpty(relativeToPath))
            {
                relativeToPath = movie.Path;
            }

            movieFile.RelativePath = relativeToPath.GetRelativePath(destinationFilePath);

            if (localMovie is not null)
            {
                localMovie.FileNameBeforeRename = movieFile.RelativePath;
            }

            if (localMovie is not null && _scriptImportDecider.TryImport(movieFilePath, destinationFilePath, localMovie, movieFile, mode) is var scriptImportDecision && scriptImportDecision != ScriptImportDecision.DeferMove)
            {
                if (scriptImportDecision == ScriptImportDecision.RenameRequested)
                {
                    try
                    {
                        MoveMovieFile(movieFile, movie);
                    }
                    catch (SameFilenameException)
                    {
                        _logger.Debug("No rename was required. File already exists at destination.");
                    }
                }
            }
            else
            {
                _diskTransferService.TransferFile(movieFilePath, destinationFilePath, mode);
            }

            _updateMovieFileService.ChangeFileDateForFile(movieFile, movie);

            try
            {
                _mediaFileAttributeService.SetFolderLastWriteTime(relativeToPath, movieFile.DateAdded);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Unable to set last write time");
            }

            _mediaFileAttributeService.SetFilePermissions(destinationFilePath);

            return movieFile;
        }

        private void EnsureMovieFolder(MovieFile movieFile, LocalMovie localMovie, string destinationMoviePath, string filePath)
        {
            EnsureMovieFolder(movieFile, localMovie.Movie, filePath, destinationMoviePath);
        }

        // Adds a part suffix for a newly imported stack member. Gated on the setting,
        // the movie type, a file-name match (never the whole source path, which
        // over-matches folder names like ".../whisparr/..."), and a real sibling
        // part in the same folder.
        private string AppendPartSuffixForStack(LocalMovie localMovie, string newFileName)
        {
            if (!_configService.AllowMultiFileMovies ||
                localMovie?.Movie?.MovieMetadata?.Value?.ItemType != ItemType.Movie ||
                string.IsNullOrWhiteSpace(localMovie?.Path))
            {
                return newFileName;
            }

            var fileName = Path.GetFileName(localMovie.Path);

            if (!MovieMultiPartHelper.TryGetPartSuffix(fileName, out _))
            {
                return newFileName;
            }

            string folder;
            try
            {
                folder = localMovie.Path.GetParentPath();
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to determine parent folder for {0}", localMovie.Path);
                return newFileName;
            }

            string[] siblings;
            try
            {
                siblings = _diskProvider.GetFiles(folder, false).ToArray();
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Unable to list folder {0} for multi-part check", folder);
                return newFileName;
            }

            if (!MovieMultiPartHelper.IsStackedFile(siblings, localMovie.Path))
            {
                return newFileName;
            }

            return MovieMultiPartHelper.WithPreservedPartSuffix(fileName, newFileName);
        }

        // Keeps an existing part suffix when renaming, so the parts of a stack
        // never collapse onto one name. Only applies with the setting on, to movies,
        // and when another tracked file shares the same stripped base; plain files
        // (including lookalikes like "s1.mp4") pass through untouched.
        // A caller that resolved the stacks from the original names passes them in,
        // so a rename in progress does not have to re-read the updated database.
        private string PreservePartSuffix(MovieFile movieFile, Movie movie, string newFileName, IReadOnlyCollection<string> stackedKeys = null)
        {
            if (!_configService.AllowMultiFileMovies ||
                movie?.MovieMetadata?.Value?.ItemType != ItemType.Movie)
            {
                return newFileName;
            }

            var currentName = Path.GetFileName(movieFile?.RelativePath) ??
                              Path.GetFileName(movieFile?.Path) ??
                              string.Empty;

            if (stackedKeys != null)
            {
                if (!stackedKeys.Contains(MovieMultiPartHelper.GetStackKey(currentName)))
                {
                    return newFileName;
                }
            }
            else
            {
                var siblings = Array.Empty<string>();

                try
                {
                    siblings = _mediaFileService.GetFilesByMovie(movie.Id)
                                                .Select(f => Path.GetFileName(f.RelativePath))
                                                .ToArray();
                }
                catch (Exception ex)
                {
                    _logger.Debug(ex, "Unable to list tracked files for {0}", movie);
                }

                if (!MovieMultiPartHelper.IsStackedFile(siblings, currentName))
                {
                    return newFileName;
                }
            }

            return MovieMultiPartHelper.WithPreservedPartSuffix(currentName, newFileName);
        }

        private void EnsureMovieFolder(MovieFile movieFile, Movie movie, string filePath, string destinationMoviePath = null)
        {
            var movieFileFolder = Path.GetDirectoryName(filePath);
            var movieFolder = destinationMoviePath ?? movie.Path;
            var rootFolder = _rootFolderService.GetBestRootFolderPath(movieFolder);

            if (rootFolder.IsNullOrWhiteSpace())
            {
                throw new RootFolderNotFoundException($"Root folder was not found, '{movieFolder}' is not a subdirectory of a defined root folder.");
            }

            if (!_diskProvider.FolderExists(rootFolder))
            {
                throw new RootFolderNotFoundException($"Root folder '{rootFolder}' was not found.");
            }

            var changed = false;
            var newEvent = new MovieFolderCreatedEvent(movie, movieFile);

            if (!_diskProvider.FolderExists(movieFolder))
            {
                CreateFolder(movieFolder);
                newEvent.MovieFolder = movieFolder;
                changed = true;
            }

            if (movieFolder != movieFileFolder && !_diskProvider.FolderExists(movieFileFolder))
            {
                CreateFolder(movieFileFolder);
                newEvent.MovieFileFolder = movieFileFolder;
                changed = true;
            }

            if (changed)
            {
                _eventAggregator.PublishEvent(newEvent);
            }
        }

        private void CreateFolder(string directoryName)
        {
            Ensure.That(directoryName, () => directoryName).IsNotNullOrWhiteSpace();

            var parentFolder = new OsPath(directoryName).Directory.FullPath;
            if (!_diskProvider.FolderExists(parentFolder))
            {
                CreateFolder(parentFolder);
            }

            try
            {
                _diskProvider.CreateFolder(directoryName);
            }
            catch (IOException ex)
            {
                _logger.Error(ex, "Unable to create directory: {0}", directoryName);
            }

            _mediaFileAttributeService.SetFolderPermissions(directoryName);
        }
    }
}
