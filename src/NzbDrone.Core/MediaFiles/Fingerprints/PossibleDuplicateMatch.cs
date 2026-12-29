namespace NzbDrone.Core.MediaFiles.Fingerprints
{
    // Stored as JSON on Movies with the checked-at stamp; display details are
    // resolved from the referenced Movie and MovieFile when the API is called.
    public class PossibleDuplicateMatch
    {
        public int LibraryMovieId { get; set; }
        public int MovieFileId { get; set; }
        public string Algorithm { get; set; }
        public int Distance { get; set; }
        public int Submissions { get; set; }
        public int? CandidateDuration { get; set; }
        public double? FileDurationSeconds { get; set; }

        // Set when the user chooses "Keep Both Monitored" for this exact pair.
        public bool Dismissed { get; set; }
    }
}
