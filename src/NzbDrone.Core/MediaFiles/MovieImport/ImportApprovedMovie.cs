using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Download;
using NzbDrone.Core.Extras;
using NzbDrone.Core.History;
using NzbDrone.Core.MediaFiles.Commands;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.MediaFiles.MovieImport.Specifications;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Qualities;

namespace NzbDrone.Core.MediaFiles.MovieImport
{
    public interface IImportApprovedMovie
    {
        List<ImportResult> Import(List<ImportDecision> decisions, bool newDownload, DownloadClientItem downloadClientItem = null, ImportMode importMode = ImportMode.Auto);
    }

    public class ImportApprovedMovie : IImportApprovedMovie
    {
        private const string ImportFailedLogMessage = "Couldn't import movie {0}";

        private readonly IUpgradeMediaFiles _movieFileUpgrader;
        private readonly IMediaFileService _mediaFileService;
        private readonly IExtraService _extraService;
        private readonly IExistingExtraFiles _existingExtraFiles;
        private readonly IDiskProvider _diskProvider;
        private readonly IVideoHashService _videoHashService;
        private readonly IHistoryService _historyService;
        private readonly IEventAggregator _eventAggregator;
        private readonly IManageCommandQueue _commandQueueManager;
        private readonly IMovieService _movieService;
        private readonly IConfigService _configService;
        private readonly Logger _logger;

        public ImportApprovedMovie(IUpgradeMediaFiles movieFileUpgrader,
                                   IMediaFileService mediaFileService,
                                   IExtraService extraService,
                                   IExistingExtraFiles existingExtraFiles,
                                   IDiskProvider diskProvider,
                                   IVideoHashService videoHashService,
                                   IHistoryService historyService,
                                   IEventAggregator eventAggregator,
                                   IManageCommandQueue commandQueueManager,
                                   IMovieService movieService,
                                   IConfigService configService,
                                   Logger logger)
        {
            _movieFileUpgrader = movieFileUpgrader;
            _mediaFileService = mediaFileService;
            _extraService = extraService;
            _existingExtraFiles = existingExtraFiles;
            _diskProvider = diskProvider;
            _videoHashService = videoHashService;
            _historyService = historyService;
            _eventAggregator = eventAggregator;
            _commandQueueManager = commandQueueManager;
            _movieService = movieService;
            _configService = configService;
            _logger = logger;
        }

        // Only for a log line, so a file whose movie is gone must not fail the import
        private string DescribeMovie(int movieId)
        {
            try
            {
                return _movieService.GetMovie(movieId).ToString();
            }
            catch (ModelNotFoundException)
            {
                return $"movie {movieId}";
            }
        }

        private static ImportDecision ValidateDecision(ImportDecision decision, IDiskProvider diskProvider)
        {
            if (!decision.Approved)
            {
                return decision;
            }

            // Final gate for every import path (automatic, manual, script and API-driven):
            // never move a file into the library if its name or contents are not media.
            var rejection = ImportFileSafety.Check(diskProvider, decision.LocalMovie.Path);

            return rejection == null ? decision : new ImportDecision(decision.LocalMovie, rejection);
        }

        public List<ImportResult> Import(List<ImportDecision> decisions, bool newDownload, DownloadClientItem downloadClientItem = null, ImportMode importMode = ImportMode.Auto)
        {
            _logger.Debug("Decisions: {0}", decisions.Count);

            decisions = decisions.Select(d => ValidateDecision(d, _diskProvider)).ToList();

            // I added a null op for the rare case that the quality is null. TODO: find out why that would even happen in the first place.
            var qualifiedImports = decisions
                .Where(decision => decision.Approved)
                .GroupBy(decision => (decision.LocalMovie.Movie.Id, TargetRoot: decision.LocalMovie.TargetRootFolderPath ?? string.Empty))
                .SelectMany(group => group
                    .OrderByDescending(decision => decision.LocalMovie.Quality ?? new QualityModel { Quality = Quality.Unknown }, new QualityModelComparer(group.First().LocalMovie.Movie.QualityProfile))
                    .ThenByDescending(decision => decision.LocalMovie.Size))
                .ToList();

            var importResults = new List<ImportResult>();
            var clearedMultiFileMovies = new HashSet<(int MovieId, string TargetRoot)>();

            // Stacks are groups of approved decisions sharing one stripped base name.
            // Anything else (singletons, two separate encodes) keeps the old one-file path.
            var stackedKeys = decisions.Where(decision => decision.Approved)
                                       .GroupBy(decision => (MovieId: decision.LocalMovie.Movie.Id, TargetRoot: decision.LocalMovie.TargetRootFolderPath ?? string.Empty, StackKey: MovieMultiPartHelper.GetStackKey(decision.LocalMovie.Path)))
                                       .Where(group => group.Count() > 1 && MovieMultiPartHelper.HasDistinctPartSuffixes(group.Select(decision => decision.LocalMovie.Path)))
                                       .Select(group => group.Key)
                                       .ToHashSet();

            foreach (var importDecision in qualifiedImports.OrderByDescending(e => e.LocalMovie.Size))
            {
                var localMovie = importDecision.LocalMovie;
                var oldFiles = new List<DeletedMovieFile>();
                var multiFileAllowed = IsMultiFileAllowed(localMovie, stackedKeys);

                try
                {
                    // check if already imported. Multi-file movies may import several
                    // files for the same movie; everything else stays one-file-per-movie.
                    var alreadyImported = importResults.Select(r => r.ImportDecision.LocalMovie)
                        .Any(m => m.Movie.Id == localMovie.Movie.Id &&
                                  string.Equals(m.TargetRootFolderPath ?? string.Empty, localMovie.TargetRootFolderPath ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
                                  (string.Equals(m.Path, localMovie.Path, StringComparison.OrdinalIgnoreCase) ||
                                   !multiFileAllowed));

                    if (alreadyImported)
                    {
                        importResults.Add(new ImportResult(importDecision, "Movie has already been imported"));
                        continue;
                    }

                    var movieFile = localMovie.ToMovieFile();
                    movieFile.Size = _diskProvider.GetFileSize(localMovie.Path);

                    if (localMovie.OsHash.IsNotNullOrWhiteSpace())
                    {
                        // The decision maker already hashed the source
                        movieFile.OsHash = localMovie.OsHash;
                        movieFile.HashedFileModifiedAt = localMovie.HashedFileModifiedAt;
                    }
                    else
                    {
                        // Hash the source, before any move/copy; a hashing problem never fails the import
                        var (osHash, hashedAt) = _videoHashService.ComputeOsHashStamp(_diskProvider, localMovie.Path, _logger);
                        movieFile.OsHash = osHash;
                        movieFile.HashedFileModifiedAt = hashedAt;
                    }

                    movieFile.MatchTier = localMovie.MatchTier;

                    if (downloadClientItem?.DownloadId.IsNotNullOrWhiteSpace() == true)
                    {
                        var grabHistory = _historyService.FindByDownloadId(downloadClientItem.DownloadId)
                            .OrderByDescending(h => h.Date)
                            .FirstOrDefault(h => h.EventType == MovieHistoryEventType.Grabbed);

                        if (Enum.TryParse(grabHistory?.Data.GetValueOrDefault("indexerFlags"), true, out IndexerFlags flags))
                        {
                            movieFile.IndexerFlags = flags;
                        }
                    }

                    bool copyOnly;
                    switch (importMode)
                    {
                        default:
                        case ImportMode.Auto:
                            copyOnly = downloadClientItem is { CanMoveFiles: false };
                            break;
                        case ImportMode.Move:
                            copyOnly = false;
                            break;
                        case ImportMode.Copy:
                            copyOnly = true;
                            break;
                    }

                    if (newDownload)
                    {
                        if (downloadClientItem is { OutputPath.IsEmpty: false })
                        {
                            var outputDirectory = downloadClientItem.OutputPath.Directory.ToString();

                            if (outputDirectory.IsParentPath(localMovie.Path))
                            {
                                movieFile.OriginalFilePath = outputDirectory.GetRelativePath(localMovie.Path);
                            }
                        }

                        // A multi-file stack replaces the whole set at once. Clear all
                        // tracked files upfront so per-file moves don't delete the
                        // sibling part that was just imported in this same batch.
                        // OldFiles is assigned before moving: the script importer
                        // reads it while the move runs.
                        var clearedKey = (localMovie.Movie.Id, localMovie.TargetRootFolderPath ?? string.Empty);

                        if (multiFileAllowed && !clearedMultiFileMovies.Contains(clearedKey))
                        {
                            oldFiles = _movieFileUpgrader.ClearExistingMovieFiles(localMovie.Movie);
                            clearedMultiFileMovies.Add(clearedKey);
                            localMovie.OldFiles = oldFiles;
                            oldFiles.AddRange(_movieFileUpgrader.MoveNewMovieFile(movieFile, localMovie, copyOnly).OldFiles);
                        }
                        else if (multiFileAllowed)
                        {
                            localMovie.OldFiles = oldFiles;
                            oldFiles.AddRange(_movieFileUpgrader.MoveNewMovieFile(movieFile, localMovie, copyOnly).OldFiles);
                        }
                        else
                        {
                            oldFiles = _movieFileUpgrader.UpgradeMovieFile(movieFile, localMovie, copyOnly).OldFiles;
                        }
                    }
                    else
                    {
                        // Delete existing files from the DB mapped to this path
                        var previousFiles = _mediaFileService.GetFilesWithRelativePath(localMovie.Movie.Id, movieFile.RelativePath);

                        foreach (var previousFile in previousFiles)
                        {
                            _mediaFileService.Delete(previousFile, DeleteMediaFileReason.ManualOverride);
                        }
                    }

                    movieFile = _mediaFileService.Add(movieFile);
                    importResults.Add(new ImportResult(importDecision));

                    localMovie.Movie.MovieFile = movieFile;

                    if (newDownload)
                    {
                        if (localMovie.ScriptImported)
                        {
                            _existingExtraFiles.ImportExtraFiles(localMovie.Movie, localMovie.PossibleExtraFiles, localMovie.FileNameBeforeRename);

                            if (localMovie.FileNameBeforeRename != movieFile.RelativePath)
                            {
                                _extraService.MoveFilesAfterRename(localMovie.Movie, new RenamedMovieFile
                                {
                                    MovieFile = movieFile,
                                    PreviousRelativePath = localMovie.FileNameBeforeRename,
                                    PreviousPath = Path.Combine(localMovie.Movie.Path, localMovie.FileNameBeforeRename)
                                });
                            }
                        }

                        if (!localMovie.ScriptImported || localMovie.ShouldImportExtras)
                        {
                            _extraService.ImportMovie(localMovie, movieFile, copyOnly);
                        }
                    }

                    _eventAggregator.PublishEvent(new MovieFileImportedEvent(localMovie, movieFile, oldFiles, newDownload, downloadClientItem));
                }
                catch (RootFolderNotFoundException e)
                {
                    _logger.Warn(e, ImportFailedLogMessage, localMovie);
                    _eventAggregator.PublishEvent(new MovieImportFailedEvent(e, localMovie, newDownload, downloadClientItem));

                    importResults.Add(ImportResult.Failure(importDecision, ImportRejectionReason.Error, "Failed to import movie, Root folder missing."));
                }
                catch (DestinationAlreadyExistsException e)
                {
                    _logger.Warn(e, ImportFailedLogMessage, localMovie);
                    importResults.Add(ImportResult.Failure(importDecision, ImportRejectionReason.MovieAlreadyImported, "Failed to import movie, Destination already exists."));

                    // A rescan can link an untracked file at the destination, never one a scene already tracks. The download is
                    // retried every check, and in a shared folder each rescan reads the whole folder, so only rescan when it can help.
                    var owner = e.TargetPath.IsNotNullOrWhiteSpace() ? _mediaFileService.FindByFullPath(e.TargetPath) : null;

                    if (owner == null)
                    {
                        _commandQueueManager.Push(new RescanMovieCommand(localMovie.Movie.Id));
                    }
                    else if (owner.MovieId == localMovie.Movie.Id)
                    {
                        _logger.Info("Not rescanning {0}: {1} is already its file", localMovie.Movie, e.TargetPath);
                    }
                    else
                    {
                        _logger.Info("Not rescanning {0}: {1} is already the file of {2}. Relink or remove that file to import this download", localMovie.Movie, e.TargetPath, DescribeMovie(owner.MovieId));
                    }
                }
                catch (RecycleBinException e)
                {
                    _logger.Warn(e, ImportFailedLogMessage, localMovie);
                    _eventAggregator.PublishEvent(new MovieImportFailedEvent(e, localMovie, newDownload, downloadClientItem));

                    importResults.Add(ImportResult.Failure(importDecision, ImportRejectionReason.Error, "Failed to import movie, unable to move existing file to the Recycle Bin."));
                }
                catch (UnauthorizedAccessException e)
                {
                    _logger.Warn(e, ImportFailedLogMessage, localMovie);
                    _eventAggregator.PublishEvent(new MovieImportFailedEvent(e, localMovie, newDownload, downloadClientItem));

                    importResults.Add(ImportResult.Failure(importDecision, ImportRejectionReason.Error, "Failed to import movie due to permission issues.", e.Message));
                }
                catch (Exception e)
                {
                    _logger.Warn(e, ImportFailedLogMessage, localMovie);
                    importResults.Add(ImportResult.Failure(importDecision, ImportRejectionReason.Error, "Failed to import movie", e.Message));
                }
            }

            // Adding all the rejected decisions
            importResults.AddRange(decisions.Where(c => !c.Approved)
                                            .Select(d => new ImportResult(d, d.Rejections, d.Rejections.Select(r => r.Message).ToArray())));

            return importResults;
        }

        private bool IsMultiFileAllowed(LocalMovie localMovie, HashSet<(int MovieId, string TargetRoot, string StackKey)> stackedKeys)
        {
            return _configService.AllowMultiFileMovies &&
                   localMovie?.Movie?.MovieMetadata?.Value?.ItemType == ItemType.Movie &&
                   stackedKeys.Contains((localMovie.Movie.Id, localMovie.TargetRootFolderPath ?? string.Empty, MovieMultiPartHelper.GetStackKey(localMovie.Path)));
        }
    }
}
