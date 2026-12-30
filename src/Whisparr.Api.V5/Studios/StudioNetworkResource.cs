using NzbDrone.Core.Movies.Studios;

namespace Whisparr.Api.V5.Studios
{
    public class StudioNetworkResource
    {
        public string Name { get; set; }
        public int StudioCount { get; set; }

        public static StudioNetworkResource ToResource(StudioNetwork model)
        {
            return new StudioNetworkResource
            {
                Name = model.Name,
                StudioCount = model.StudioCount
            };
        }
    }
}
