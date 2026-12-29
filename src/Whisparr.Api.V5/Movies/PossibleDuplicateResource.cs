using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Fingerprints;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Qualities;
using Whisparr.Http.REST;

namespace Whisparr.Api.V5.Movies
{
    public class PossibleDuplicateResource : RestResource
    {
        public int LibraryMovieId { get; set; }
        public string LibraryTitle { get; set; }
        public string LibraryTitleSlug { get; set; }
        public string LibraryStudioTitle { get; set; }
        public string LibraryReleaseDate { get; set; }
        public int LibraryRuntime { get; set; }
        public string LibraryForeignId { get; set; }
        public string LibraryTpdbId { get; set; }
        public string LibraryStashId { get; set; }
        public bool LibraryMonitored { get; set; }

        public int MovieFileId { get; set; }
        public QualityModel Quality { get; set; }
        public long Size { get; set; }
        public MatchTier MatchTier { get; set; }

        public string Algorithm { get; set; }
        public int Distance { get; set; }
        public int Submissions { get; set; }
        public int? CandidateDuration { get; set; }
        public double? FileDurationSeconds { get; set; }
    }

    public static class PossibleDuplicateResourceMapper
    {
        public static PossibleDuplicateResource ToResource(this PossibleDuplicateMatch model, Movie libraryMovie)
        {
            if (model == null)
            {
                return null;
            }

            var metadata = libraryMovie?.MovieMetadata?.Value;
            var file = libraryMovie?.MovieFile;

            return new PossibleDuplicateResource
            {
                LibraryMovieId = model.LibraryMovieId,
                LibraryTitle = metadata?.Title,
                LibraryTitleSlug = libraryMovie != null && libraryMovie.TmdbId > 0 ? $"tmdb:{libraryMovie.TmdbId}" : metadata?.ForeignId,
                LibraryStudioTitle = metadata?.StudioTitle,
                LibraryReleaseDate = metadata?.ReleaseDate,
                LibraryRuntime = metadata?.Runtime ?? 0,
                LibraryForeignId = metadata?.ForeignId,
                LibraryTpdbId = metadata?.TpdbId,
                LibraryStashId = metadata?.StashId,
                LibraryMonitored = libraryMovie?.Monitored ?? false,
                MovieFileId = model.MovieFileId,
                Quality = file?.Quality,
                Size = file?.Size ?? 0,
                MatchTier = file?.MatchTier ?? MatchTier.Unknown,
                Algorithm = model.Algorithm,
                Distance = model.Distance,
                Submissions = model.Submissions,
                CandidateDuration = model.CandidateDuration,
                FileDurationSeconds = model.FileDurationSeconds
            };
        }
    }
}
