using System.Collections.Generic;
using Newtonsoft.Json;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbFeedDay
    {
        [JsonProperty("date")]
        public string Date { get; set; }

        [JsonProperty("performers")]
        public List<TpdbFeedGroup> Performers { get; set; }

        [JsonProperty("sites")]
        public List<TpdbFeedGroup> Sites { get; set; }
    }

    public class TpdbFeedGroup
    {
        [JsonProperty("scenes")]
        public List<TpdbFeedScene> Scenes { get; set; }
    }

    public class TpdbFeedScene
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("title")]
        public string Title { get; set; }

        [JsonProperty("date")]
        public string Date { get; set; }
    }
}
