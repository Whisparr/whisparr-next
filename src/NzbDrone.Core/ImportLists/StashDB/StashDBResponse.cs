using System.Linq;
using Newtonsoft.Json;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.ImportLists.Exceptions;

namespace NzbDrone.Core.ImportLists.StashDB
{
    public static class StashDBResponse
    {
        public static QueryScene FetchQueryScenes(IHttpClient httpClient, HttpRequest request)
        {
            var response = new ImportListResponse(new ImportListRequest(request), httpClient.Execute(request));
            var result = JsonConvert.DeserializeObject<QueryScenesResult>(response.Content);

            return GetQueryScenes(result, response);
        }

        // StashDB answers a rejected query with HTTP 200, an `errors` array and no `data`,
        // so the scenes have to be checked before use or the real failure is lost.
        public static QueryScene GetQueryScenes(QueryScenesResult result, ImportListResponse response)
        {
            var queryScenes = result?.Data?.QueryScenes;

            if (queryScenes != null)
            {
                return queryScenes;
            }

            var statusCode = (int)response.HttpResponse.StatusCode;
            var error = result?.Errors?.Select(e => e.Message).FirstOrDefault(m => m.IsNotNullOrWhiteSpace());

            if (error == null)
            {
                throw new ImportListException(response, "StashDB returned no scene data [{0}]", statusCode);
            }

            throw new ImportListException(response, "StashDB returned an error [{0}]: {1}", statusCode, error);
        }
    }
}
