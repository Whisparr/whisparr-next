using NzbDrone.Common.Disk;
using NzbDrone.Core.Download;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.MediaFiles.MovieImport.Specifications
{
    public class ValidMediaFileSpecification : IImportDecisionEngineSpecification
    {
        private readonly IDiskProvider _diskProvider;

        public ValidMediaFileSpecification(IDiskProvider diskProvider)
        {
            _diskProvider = diskProvider;
        }

        public ImportSpecDecision IsSatisfiedBy(LocalMovie localMovie, DownloadClientItem downloadClientItem)
        {
            var rejection = ImportFileSafety.Check(_diskProvider, localMovie.Path);

            if (rejection != null)
            {
                return ImportSpecDecision.Reject(rejection.Reason, rejection.Message);
            }

            return ImportSpecDecision.Accept();
        }
    }
}
