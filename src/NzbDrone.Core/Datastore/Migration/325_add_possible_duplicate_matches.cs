using FluentMigrator;
using NzbDrone.Core.Datastore.Migration.Framework;

namespace NzbDrone.Core.Datastore.Migration
{
    [Migration(325)]
    public class add_possible_duplicate_matches : NzbDroneMigrationBase
    {
        protected override void MainDbUpgrade()
        {
            // Cached fingerprint -> scene id candidates for library files, refreshed incrementally
            // so a missing scene's possible duplicates can be resolved without a provider lookup.
            Alter.Table("MovieFiles").AddColumn("FingerprintCandidates").AsString().Nullable();
            Alter.Table("MovieFiles").AddColumn("FingerprintCandidatesCheckedAt").AsDateTimeOffset().Nullable();

            // Cached possible duplicate matches for missing scenes, surfaced on Wanted.
            Alter.Table("Movies").AddColumn("PossibleDuplicates").AsString().Nullable();
            Alter.Table("Movies").AddColumn("PossibleDuplicatesCheckedAt").AsDateTimeOffset().Nullable();
        }
    }
}
