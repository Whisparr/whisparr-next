using System.Collections.Generic;
using Newtonsoft.Json;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbScenesResponse
    {
        [JsonProperty("data")]
        public List<TpdbScene> Data { get; set; }

        [JsonProperty("meta")]
        public TpdbMeta Meta { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }
    }

    public class TpdbMeta
    {
        [JsonProperty("total")]
        public int Total { get; set; }

        [JsonProperty("per_page")]
        public int PerPage { get; set; }

        [JsonProperty("current_page")]
        public int CurrentPage { get; set; }

        [JsonProperty("last")]
        public int Last { get; set; }
    }

    public class TpdbScene
    {
        [JsonProperty("id")]
        public string Id { get; set; }

        [JsonProperty("title")]
        public string Title { get; set; }

        [JsonProperty("date")]
        public string Date { get; set; }
    }
}
