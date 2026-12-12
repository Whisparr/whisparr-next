using System.Collections.Generic;
using Newtonsoft.Json;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Http;
using NzbDrone.Core.ImportLists.Exceptions;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public static class TpdbResponse
    {
        public static TpdbScenesResponse FetchScenes(IHttpClient httpClient, ImportListRequest request)
        {
            var response = new ImportListResponse(request, httpClient.Execute(request.HttpRequest));
            var result = JsonConvert.DeserializeObject<TpdbScenesResponse>(response.Content);

            GetScenes(result, response);

            return result;
        }

        // ThePornDB answers some failures with HTTP 200 and a `message` instead of `data`,
        // so the scenes have to be checked before use or the real failure is lost.
        public static List<TpdbScene> GetScenes(TpdbScenesResponse result, ImportListResponse response)
        {
            if (result?.Data != null)
            {
                return result.Data;
            }

            var statusCode = (int)response.HttpResponse.StatusCode;
            var message = result?.Message;

            if (message.IsNullOrWhiteSpace())
            {
                throw new ImportListException(response, "ThePornDB returned no scene data [{0}]", statusCode);
            }

            throw new ImportListException(response, "ThePornDB returned an error [{0}]: {1}", statusCode, message);
        }
    }
}
