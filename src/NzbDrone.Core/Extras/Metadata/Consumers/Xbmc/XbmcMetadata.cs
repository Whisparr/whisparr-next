
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NLog;
using NzbDrone.Common;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.Extras.Metadata.Files;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.MediaInfo;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Credits;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Tags;

namespace NzbDrone.Core.Extras.Metadata.Consumers.Xbmc
{
    public class XbmcMetadata : MetadataBase<XbmcMetadataSettings>
    {
        private const string Rating = "rating";
        private const string Default = "default";
        private const string Thumb = "thumb";
        private const string HdrType = "hdrtype";
        private static readonly Regex MovieImagesRegex = new Regex(@"^(?<type>poster|banner|fanart|clearart|discart|keyart|landscape|logo|backdrop|clearlogo)\.(?:png|jpe?g)", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexDefaults.Timeout);
        private static readonly Regex MovieFileImageRegex = new Regex(@"(?<type>-thumb|-poster|-banner|-fanart|-clearart|-discart|-keyart|-landscape|-logo|-backdrop|-clearlogo)\.(?:png|jpe?g)", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexDefaults.Timeout);

        private readonly IMapCoversToLocal _mediaCoverService;
        private readonly Logger _logger;
        private readonly IDetectXbmcNfo _detectNfo;
        private readonly IDiskProvider _diskProvider;
        private readonly ICreditService _creditService;
        private readonly ITagRepository _tagRepository;
        private readonly ISceneFolderLayout _sceneFolderLayout;

        public XbmcMetadata(IDetectXbmcNfo detectNfo,
                            IDiskProvider diskProvider,
                            IMapCoversToLocal mediaCoverService,
                            ICreditService creditService,
                            ITagRepository tagRepository,
                            ISceneFolderLayout sceneFolderLayout,
                            Logger logger)
        {
            _sceneFolderLayout = sceneFolderLayout;
            _logger = logger;
            _mediaCoverService = mediaCoverService;
            _diskProvider = diskProvider;
            _detectNfo = detectNfo;
            _creditService = creditService;
            _tagRepository = tagRepository;
        }

        public override string Name => "Kodi (XBMC) / Emby";

        public override string GetFilenameAfterMove(Movie movie, MovieFile movieFile, MetadataFile metadataFile)
        {
            var movieFilePath = Path.Combine(movie.Path, movieFile.RelativePath);

            if (metadataFile.Type == MetadataType.MovieMetadata)
            {
                return GetMovieMetadataFilename(movie, movieFilePath);
            }

            // A per-file image (tracked against its video file) keeps its -<type> suffix and follows the video
            if (metadataFile.Type == MetadataType.MovieImage && metadataFile.MovieFileId > 0)
            {
                var match = MovieFileImageRegex.Match(metadataFile.RelativePath);

                if (match.Success)
                {
                    return Path.ChangeExtension(movieFilePath, null) + match.Value;
                }
            }

            _logger.Debug("Unknown movie file metadata: {0}", metadataFile.RelativePath);
            return Path.Combine(movie.Path, metadataFile.RelativePath);
        }

        public override MetadataFile FindMetadataFile(Movie movie, string path)
        {
            var filename = Path.GetFileName(path);

            if (filename == null)
            {
                return null;
            }

            var metadata = new MetadataFile
            {
                MovieId = movie.Id,
                Consumer = GetType().Name,
                RelativePath = movie.Path.GetRelativePath(path)
            };

            if (MovieImagesRegex.IsMatch(filename))
            {
                metadata.Type = MetadataType.MovieImage;
                return metadata;
            }

            if (MovieFileImageRegex.IsMatch(filename))
            {
                metadata.Type = MetadataType.MovieImage;
                return metadata;
            }

            if (filename.Equals("movie.nfo", StringComparison.OrdinalIgnoreCase) &&
                _detectNfo.IsXbmcNfoFile(path))
            {
                metadata.Type = MetadataType.MovieMetadata;
                return metadata;
            }

            var parseResult = Parser.Parser.ParseMovieTitle(filename);

            if (parseResult != null &&
                Path.GetExtension(filename).Equals(".nfo", StringComparison.OrdinalIgnoreCase) &&
                _detectNfo.IsXbmcNfoFile(path))
            {
                metadata.Type = MetadataType.MovieMetadata;
                return metadata;
            }

            return null;
        }

        public override MetadataFileResult MovieMetadata(Movie movie, MovieFile movieFile)
        {
            var xmlResult = string.Empty;

            if (Settings.MovieMetadata)
            {
                _logger.Debug("Generating Movie Metadata for: {0}", Path.Combine(movie.Path, movieFile.RelativePath));

                var credits = _creditService.GetAllCreditsForMovieMetadata(movie.MovieMetadataId);

                var watched = GetExistingWatchedStatus(movie, movieFile.RelativePath);

                var thumbnail = movie.MovieMetadata.Value.Images.SingleOrDefault(i => i.CoverType == MediaCoverTypes.Screenshot);
                var effectiveCovers = movie.MovieMetadata.Value.GetEffectiveCovers().ToList();
                var posters = effectiveCovers.Where(c => c.CoverType == MediaCoverTypes.Poster).Select(c => c.Source).ToList();
                var fanarts = effectiveCovers.Where(c => c.CoverType == MediaCoverTypes.Fanart).Select(c => c.Source).ToList();

                var details = new XElement("movie");

                var metadataTitle = movie.Title;

                details.Add(new XElement("title", metadataTitle));

                details.Add(new XElement("sorttitle", Parser.Parser.NormalizeTitle(metadataTitle)));

                if (movie.MovieMetadata.Value.Ratings?.Tmdb?.Votes > 0 || movie.MovieMetadata.Value.Ratings?.Imdb?.Votes > 0 || movie.MovieMetadata.Value.Ratings?.RottenTomatoes?.Value > 0)
                {
                    var setRating = new XElement("ratings");

                    var defaultRatingSet = false;

                    if (movie.MovieMetadata.Value.Ratings?.Imdb?.Votes > 0)
                    {
                        var setRateImdb = new XElement(Rating, new XAttribute("name", "imdb"), new XAttribute("max", "10"), new XAttribute(Default, "true"));
                        setRateImdb.Add(new XElement("value", movie.MovieMetadata.Value.Ratings.Imdb.Value));
                        setRateImdb.Add(new XElement("votes", movie.MovieMetadata.Value.Ratings.Imdb.Votes));

                        defaultRatingSet = true;
                        setRating.Add(setRateImdb);
                    }

                    if (movie.MovieMetadata.Value.Ratings?.Tmdb?.Votes > 0)
                    {
                        var setRateTheMovieDb = new XElement(Rating, new XAttribute("name", "themoviedb"), new XAttribute("max", "10"));
                        setRateTheMovieDb.Add(new XElement("value", movie.MovieMetadata.Value.Ratings.Tmdb.Value));
                        setRateTheMovieDb.Add(new XElement("votes", movie.MovieMetadata.Value.Ratings.Tmdb.Votes));

                        if (!defaultRatingSet)
                        {
                            defaultRatingSet = true;
                            setRateTheMovieDb.SetAttributeValue(Default, "true");
                        }

                        setRating.Add(setRateTheMovieDb);
                    }

                    if (movie.MovieMetadata.Value.Ratings?.RottenTomatoes?.Value > 0)
                    {
                        var setRateRottenTomatoes = new XElement(Rating, new XAttribute("name", "tomatometerallcritics"), new XAttribute("max", "100"));
                        setRateRottenTomatoes.Add(new XElement("value", movie.MovieMetadata.Value.Ratings.RottenTomatoes.Value));

                        if (!defaultRatingSet)
                        {
                            defaultRatingSet = true;
                            setRateRottenTomatoes.SetAttributeValue(Default, "true");
                        }

                        setRating.Add(setRateRottenTomatoes);
                    }

                    details.Add(setRating);
                }

                if (movie.MovieMetadata.Value.Ratings?.Tmdb?.Votes > 0)
                {
                    details.Add(new XElement(Rating, movie.MovieMetadata.Value.Ratings.Tmdb.Value));
                }

                if (movie.MovieMetadata.Value.Ratings?.RottenTomatoes?.Value > 0)
                {
                    details.Add(new XElement("criticrating", movie.MovieMetadata.Value.Ratings.RottenTomatoes.Value));
                }

                details.Add(new XElement("userrating"));

                details.Add(new XElement("top250"));

                details.Add(new XElement("outline"));

                details.Add(new XElement("plot", movie.MovieMetadata.Value.Overview));

                details.Add(new XElement("tagline"));

                details.Add(new XElement("runtime", movie.MovieMetadata.Value.Runtime));

                if (thumbnail != null)
                {
                    details.Add(new XElement(Thumb, thumbnail.RemoteUrl));
                }

                foreach (var poster in posters)
                {
                    if (poster != null && poster.RemoteUrl != null)
                    {
                        details.Add(new XElement(Thumb, new XAttribute("aspect", "poster"), new XAttribute("preview", poster.RemoteUrl), poster.RemoteUrl));
                    }
                }

                if (fanarts.Any())
                {
                    var fanartElement = new XElement("fanart");

                    foreach (var fanart in fanarts)
                    {
                        if (fanart != null && fanart.RemoteUrl != null)
                        {
                            fanartElement.Add(new XElement(Thumb, new XAttribute("preview", fanart.RemoteUrl), fanart.RemoteUrl));
                        }
                    }

                    details.Add(fanartElement);
                }

                details.Add(new XElement("playcount"));

                details.Add(new XElement("lastplayed"));

                // Use the identifier belonging to the actual metadata source.
                // Non-TMDB entries must not share a default TMDB identifier of 0.
                var metadata = movie.MovieMetadata.Value;

                (string idType, string idValue) = metadata.MetadataSource switch
                {
                    MetadataSource.Tmdb => (
                        "tmdb",
                        metadata.TmdbId > 0
                            ? metadata.TmdbId.ToString(CultureInfo.InvariantCulture)
                            : null),

                    MetadataSource.Stash => (
                        "stashdb",
                        metadata.ForeignId),

                    MetadataSource.TpdbMovie => (
                        "tpdb",
                        metadata.TpdbId),

                    MetadataSource.TpdbScene or MetadataSource.TpdbJav => (
                        "tpdb",
                        metadata.ForeignId),

                    _ => (null, null)
                };

                if (IsValidMetadataId(idValue))
                {
                    details.Add(new XElement("id", idValue));

                    var uniqueId = new XElement("uniqueid", idValue);
                    uniqueId.SetAttributeValue("type", idType);
                    uniqueId.SetAttributeValue(Default, true);
                    details.Add(uniqueId);
                }

                if (IsValidMetadataId(metadata.ImdbId))
                {
                    var imdbId = new XElement("uniqueid", metadata.ImdbId);
                    imdbId.SetAttributeValue("type", "imdb");
                    details.Add(imdbId);
                }

                foreach (var genre in movie.MovieMetadata.Value.Genres)
                {
                    details.Add(new XElement("genre", genre));
                }

                details.Add(new XElement("country"));

                if (movie.Tags.Any())
                {
                    var tags = _tagRepository.GetTags(movie.Tags);

                    foreach (var tag in tags)
                    {
                        details.Add(new XElement("tag", tag.Label));
                    }
                }

                details.Add(new XElement("status", movie.MovieMetadata.Value.Status));

                foreach (var credit in credits)
                {
                    if (credit.Performer.Name != null)
                    {
                        details.Add(new XElement("credits", credit.Performer.Name));
                    }
                }

                details.Add(new XElement("year", movie.Year));

                details.Add(new XElement("studio", movie.MovieMetadata.Value.StudioTitle));

                details.Add(new XElement("watched", watched));

                if (movieFile.MediaInfo != null)
                {
                    var fileInfo = new XElement("fileinfo");
                    var streamDetails = new XElement("streamdetails");

                    var video = new XElement("video");
                    video.Add(new XElement("aspect", (float)movieFile.MediaInfo.Width / (float)movieFile.MediaInfo.Height));
                    video.Add(new XElement("bitrate", movieFile.MediaInfo.VideoBitrate));
                    video.Add(new XElement("codec", movieFile.MediaInfo.VideoFormat));
                    video.Add(new XElement("framerate", movieFile.MediaInfo.VideoFps.ToString("0.###", CultureInfo.InvariantCulture)));
                    video.Add(new XElement("height", movieFile.MediaInfo.Height));
                    video.Add(new XElement("scantype", movieFile.MediaInfo.ScanType));
                    video.Add(new XElement("width", movieFile.MediaInfo.Width));

                    if (movieFile.MediaInfo.RunTime != TimeSpan.Zero)
                    {
                        video.Add(new XElement("duration", movieFile.MediaInfo.RunTime.TotalMinutes));
                        video.Add(new XElement("durationinseconds", Math.Round(movieFile.MediaInfo.RunTime.TotalSeconds)));
                    }

                    if (movieFile.MediaInfo.VideoHdrFormat is HdrFormat.DolbyVision or HdrFormat.DolbyVisionHdr10 or HdrFormat.DolbyVisionHdr10Plus or HdrFormat.DolbyVisionHlg or HdrFormat.DolbyVisionSdr)
                    {
                        video.Add(new XElement(HdrType, "dolbyvision"));
                    }
                    else if (movieFile.MediaInfo.VideoHdrFormat is HdrFormat.Hdr10 or HdrFormat.Hdr10Plus or HdrFormat.Pq10)
                    {
                        video.Add(new XElement(HdrType, "hdr10"));
                    }
                    else if (movieFile.MediaInfo.VideoHdrFormat is HdrFormat.Hlg10)
                    {
                        video.Add(new XElement(HdrType, "hlg"));
                    }
                    else if (movieFile.MediaInfo.VideoHdrFormat == HdrFormat.None)
                    {
                        video.Add(new XElement(HdrType, ""));
                    }

                    streamDetails.Add(video);

                    var audio = new XElement("audio");
                    var audioChannelCount = movieFile.MediaInfo.AudioChannels;
                    audio.Add(new XElement("bitrate", movieFile.MediaInfo.AudioBitrate));
                    audio.Add(new XElement("channels", audioChannelCount));
                    audio.Add(new XElement("codec", XbmcMetadataFormatter.FormatAudioCodec(movieFile.MediaInfo)));
                    audio.Add(new XElement("language", movieFile.MediaInfo.AudioLanguages));
                    streamDetails.Add(audio);

                    if (movieFile.MediaInfo.Subtitles is { Count: > 0 })
                    {
                        foreach (var s in movieFile.MediaInfo.Subtitles)
                        {
                            var subtitle = new XElement("subtitle");
                            subtitle.Add(new XElement("language", s));
                            streamDetails.Add(subtitle);
                        }
                    }

                    fileInfo.Add(streamDetails);
                    details.Add(fileInfo);

                    foreach (var credit in credits)
                    {
                        if (credit.Performer.Name != null)
                        {
                            var actorElement = new XElement("actor");

                            actorElement.Add(new XElement("name", credit.Performer.Name));
                            actorElement.Add(new XElement("role", credit.Character));
                            actorElement.Add(new XElement("order", credit.Order));

                            var headshot = credit.Performer.Images.FirstOrDefault(m => m.CoverType == MediaCoverTypes.Headshot);

                            if (headshot != null && headshot.RemoteUrl != null)
                            {
                                actorElement.Add(new XElement(Thumb, headshot.RemoteUrl));
                            }

                            details.Add(actorElement);
                        }
                    }
                }

                var doc = new XDocument(details)
                {
                    Declaration = new XDeclaration("1.0", "UTF-8", "yes"),
                };

                using var sw = new Utf8StringWriter();
                using var xw = XmlWriter.Create(sw, new XmlWriterSettings
                {
                    Encoding = Encoding.UTF8,
                    Indent = true
                });

                doc.Save(xw);
                xw.Flush();

                xmlResult += sw.ToString();
                xmlResult += Environment.NewLine;
            }

            if (Settings.MovieMetadataURL)
            {
                var metadata = movie.MovieMetadata.Value;

                // Only generate a TMDB URL when a valid TMDB identifier exists.
                if (metadata.TmdbId > 0)
                {
                    xmlResult += "https://www.themoviedb.org/movie/" + metadata.TmdbId;
                    xmlResult += Environment.NewLine;
                }

                if (IsValidMetadataId(metadata.ForeignId))
                {
                    var sceneUrl = SceneSourceLinks.GetSceneUrl(metadata);

                    if (!string.IsNullOrWhiteSpace(sceneUrl))
                    {
                        xmlResult += sceneUrl;
                        xmlResult += Environment.NewLine;
                    }
                }
            }

            var metadataFileName = GetMovieMetadataFilename(movie, movieFile.RelativePath);

            return string.IsNullOrEmpty(xmlResult) ? null : new MetadataFileResult(metadataFileName, xmlResult.Trim(Environment.NewLine.ToCharArray()));
        }

        public override List<ImageFileResult> MovieImages(Movie movie, MovieFile movieFile)
        {
            if (!Settings.MovieImages)
            {
                return new List<ImageFileResult>();
            }

            // Shared folder: per-file names (<file>-poster.jpg); nothing without a file to name them after
            var shared = _sceneFolderLayout.IsShared(movie);

            if (shared && movieFile == null)
            {
                return new List<ImageFileResult>();
            }

            return ProcessMovieImages(movie, shared ? movieFile : null).ToList();
        }

        private static bool IsValidMetadataId(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Trim() == "0")
            {
                return false;
            }

            return !Guid.TryParse(id, out var guid) || guid != Guid.Empty;
        }

        private IEnumerable<ImageFileResult> ProcessMovieImages(Movie movie, MovieFile perFileMovieFile)
        {
            foreach (var (coverType, cover) in movie.MovieMetadata.Value.GetEffectiveCovers())
            {
                var source = _mediaCoverService.GetMovieCoverPath(movie.Id, cover.CoverType);
                var type = coverType.ToString().ToLowerInvariant();
                var extension = Path.GetExtension(source);

                var destination = perFileMovieFile == null
                    ? type + extension
                    : Path.ChangeExtension(perFileMovieFile.RelativePath, null) + "-" + type + extension;

                yield return new ImageFileResult(destination, source);
            }
        }

        private string GetMovieMetadataFilename(Movie movie, string movieFilePath)
        {
            // UseMovieNfo is ignored in a shared folder: one movie.nfo would be overwritten by every scene
            if (Settings.UseMovieNfo && !_sceneFolderLayout.IsShared(movie))
            {
                return Path.Combine(Path.GetDirectoryName(movieFilePath), "movie.nfo");
            }
            else
            {
                return Path.ChangeExtension(movieFilePath, "nfo");
            }
        }

        private bool GetExistingWatchedStatus(Movie movie, string movieFilePath)
        {
            var fullPath = Path.Combine(movie.Path, GetMovieMetadataFilename(movie, movieFilePath));

            if (!_diskProvider.FileExists(fullPath))
            {
                return false;
            }

            var fileContent = _diskProvider.ReadAllText(fullPath);

            return Regex.IsMatch(fileContent, "<watched>true</watched>", RegexOptions.None, RegexDefaults.Timeout);
        }
    }
}
