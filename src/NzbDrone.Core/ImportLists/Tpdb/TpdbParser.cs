using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NzbDrone.Common.Extensions;
using NzbDrone.Core.ImportLists.Exceptions;
using NzbDrone.Core.ImportLists.ImportListMovies;
using NzbDrone.Core.MetadataSource.SkyHook;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public class TpdbParser : IParseImportListResponse
    {
        private readonly ITpdbIdResolver _idResolver;

        public TpdbParser(ITpdbIdResolver idResolver)
        {
            _idResolver = idResolver;
        }

        public virtual IList<ImportListMovie> ParseResponse(ImportListResponse importListResponse)
        {
            var movies = new List<ImportListMovie>();

            if (!PreProcess(importListResponse) || importListResponse.Content.IsNullOrWhiteSpace())
            {
                return movies;
            }

            var days = ParseDays(importListResponse);

            if (days == null)
            {
                return movies;
            }

            var scenes = days.SelectMany(day => Scenes(day).Select(scene => (Day: day, Scene: scene)))
                             .Where(entry => entry.Scene.Id.IsNotNullOrWhiteSpace())
                             .ToList();

            var resolvedIds = ResolveSceneIds(scenes.Select(entry => entry.Scene.Id).Distinct().ToList(), importListResponse);
            var seen = new HashSet<string>();

            foreach (var (day, scene) in scenes)
            {
                if (!resolvedIds.TryGetValue(scene.Id, out var tpdbId) || !seen.Add(tpdbId))
                {
                    continue;
                }

                movies.Add(MapListMovie(scene, tpdbId, day.Date));
            }

            return movies;
        }

        protected ImportListMovie MapListMovie(TpdbFeedScene scene, string tpdbId, string fallbackDate)
        {
            var movie = new ImportListMovie
            {
                TpdbId = tpdbId,
                Title = scene.Title
            };

            var date = scene.Date.IsNotNullOrWhiteSpace() ? scene.Date : fallbackDate;

            if (date.IsNotNullOrWhiteSpace() && DateTime.TryParse(date, out var releaseDate))
            {
                movie.Year = releaseDate.Year;
            }

            return movie;
        }

        private static IEnumerable<TpdbFeedScene> Scenes(TpdbFeedDay day)
        {
            var groups = (day.Performers ?? new List<TpdbFeedGroup>())
                .Concat(day.Sites ?? new List<TpdbFeedGroup>());

            return groups.SelectMany(g => g.Scenes ?? new List<TpdbFeedScene>());
        }

        // /feed returns numeric scene ids, but v5 keys scenes by their TPDB UUID. The resolver
        // batches the ids through the Whisparr metadata server, so ThePornDB itself is still
        // only called once per sync.
        private Dictionary<string, string> ResolveSceneIds(List<string> ids, ImportListResponse response)
        {
            var resolvedIds = new Dictionary<string, string>();
            var numericIds = new List<int>();

            foreach (var id in ids)
            {
                if (int.TryParse(id, out var numericId))
                {
                    numericIds.Add(numericId);
                }
                else
                {
                    // Already a UUID (or another id the resolver doesn't handle).
                    resolvedIds[id] = id;
                }
            }

            if (numericIds.Count == 0)
            {
                return resolvedIds;
            }

            var result = _idResolver.Resolve(TpdbIdKind.Scene, numericIds);

            if (result.Throttled)
            {
                throw new ImportListException(response, "ThePornDB scene id lookup was throttled, try again later");
            }

            if (result.Pending)
            {
                throw new ImportListException(response, "ThePornDB scene id lookup is still pending, try again later");
            }

            foreach (var numericId in numericIds)
            {
                if (result.Ids.TryGetValue(numericId, out var tpdbId))
                {
                    resolvedIds[numericId.ToString()] = tpdbId;
                }
            }

            return resolvedIds;
        }

        private static List<TpdbFeedDay> ParseDays(ImportListResponse importListResponse)
        {
            var token = JToken.Parse(importListResponse.Content);

            if (token.Type == JTokenType.Object)
            {
                var statusCode = (int)importListResponse.HttpResponse.StatusCode;
                var message = token.Value<string>("message");

                if (message.IsNullOrWhiteSpace())
                {
                    throw new ImportListException(importListResponse, "ThePornDB returned no feed data [{0}]", statusCode);
                }

                throw new ImportListException(importListResponse, "ThePornDB returned an error [{0}]: {1}", statusCode, message);
            }

            return token.ToObject<List<TpdbFeedDay>>();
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
