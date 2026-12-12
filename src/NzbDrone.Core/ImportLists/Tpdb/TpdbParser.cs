using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.ImportLists.Exceptions;
using NzbDrone.Core.ImportLists.ImportListMovies;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbParser : IParseImportListResponse
    {
        public virtual IList<ImportListMovie> ParseResponse(ImportListResponse importListResponse)
        {
            var scenes = new List<ImportListMovie>();

            if (!PreProcess(importListResponse))
            {
                return scenes;
            }

            var jsonResponse = JsonConvert.DeserializeObject<TpdbScenesResponse>(importListResponse.Content);

            // empty response
            if (jsonResponse == null)
            {
                return scenes;
            }

            foreach (var scene in TpdbResponse.GetScenes(jsonResponse, importListResponse))
            {
                scenes.Add(MapListMovie(scene));
            }

            return scenes;
        }

        protected ImportListMovie MapListMovie(TpdbScene tpdbScene)
        {
            var scene = new ImportListMovie()
            {
                TpdbId = tpdbScene.Id,
                Title = tpdbScene.Title,
            };

            if (tpdbScene.Date.IsNotNullOrWhiteSpace() && DateTime.TryParse(tpdbScene.Date, out var releaseDate))
            {
                scene.Year = releaseDate.Year;
            }

            return scene;
        }

        protected virtual bool PreProcess(ImportListResponse listResponse)
        {
            if (listResponse.HttpResponse.StatusCode != System.Net.HttpStatusCode.OK)
            {
                throw new ImportListException(listResponse,
                    "ThePornDB API call resulted in an unexpected StatusCode [{0}]",
                    listResponse.HttpResponse.StatusCode);
            }

            return true;
        }
    }
}
