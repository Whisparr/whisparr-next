using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc;
using FluentAssertions;
using Moq;
using Newtonsoft.Json;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.Tpdb;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ImportListTests.Tpdb
{
    [TestFixture]
    public class TpdbImportFixture : CoreTest
    {
        private const int PageSize = 25;

        private List<(int Page, int PerPage, TimeSpan RateLimit, string Query)> _requests;
        private List<string> _authorizationHeaders;
        private List<string> _acceptHeaders;
        private int _reportedCount;
        private int _failFromRequest;
        private string _failureBody;

        [SetUp]
        public void Setup()
        {
            _requests = new List<(int, int, TimeSpan, string)>();
            _authorizationHeaders = new List<string>();
            _acceptHeaders = new List<string>();
            _failFromRequest = 0;
            _failureBody = null;

            Mocker.GetMock<IHttpClient>()
                .Setup(v => v.Execute(It.IsAny<HttpRequest>()))
                .Returns<HttpRequest>(CreateResponse);
        }

        [TestCase(120, 50, new[] { 1, 2 })]
        [TestCase(120, 100, new[] { 1, 2, 3, 4 })]
        [TestCase(10, 100, new[] { 1 })]
        [TestCase(0, 100, new[] { 1 })]
        public void should_fetch_only_enough_pages_and_respect_limit(int reportedCount, int limit, int[] expectedPages)
        {
            _reportedCount = reportedCount;

            var result = CreateImport(limit).Fetch();

            result.AnyFailure.Should().BeFalse();
            result.Movies.Should().HaveCount(Math.Min(reportedCount, limit));
            _requests.Where(r => r.PerPage == PageSize).Select(r => r.Page).Should().Equal(expectedPages);
        }

        [TestCase(60, 1000)]
        [TestCase(120, 600)]
        [TestCase(100, 600)]
        [TestCase(30, 2000)]
        public void should_apply_the_configured_rate_limit_to_every_request(int requestsPerMinute, int expectedMilliseconds)
        {
            _reportedCount = 60;

            CreateImport(100, requestsPerMinute).Fetch();

            _requests.Should().NotBeEmpty();
            _requests.Should().OnlyContain(r => r.RateLimit == TimeSpan.FromMilliseconds(expectedMilliseconds));
        }

        [Test]
        public void should_send_filters_as_query_parameters()
        {
            _reportedCount = 1;

            CreateImport(100, tags: "70, 71", favouritesOnly: true, afterDate: "2020-01-01").Fetch();

            var query = ParseQuery(_requests.First().Query);

            query["tags[70]"].Should().Be("70");
            query["tags[71]"].Should().Be("71");
            query["is_favourite"].Should().Be("true");
            query["date"].Should().Be("2020-01-01");
            query["date_operation"].Should().Be(">");
            query["orderBy"].Should().Be("recently_released");
        }

        [TestCase((int)TpdbSort.RecentlyReleased, "recently_released")]
        [TestCase((int)TpdbSort.RecentlyCreated, "recently_created")]
        [TestCase((int)TpdbSort.RecentlyUpdated, "recently_updated")]
        [TestCase((int)TpdbSort.DurationDescending, "duration_desc")]
        public void should_map_sort_to_api_value(int sort, string expected)
        {
            _reportedCount = 1;

            CreateImport(100, sort: sort).Fetch();

            ParseQuery(_requests.First().Query)["orderBy"].Should().Be(expected);
        }

        [Test]
        public void should_send_the_api_key_as_a_bearer_token()
        {
            _reportedCount = 1;

            CreateImport(100).Fetch();

            _authorizationHeaders.Should().NotBeEmpty().And.OnlyContain(h => h == "Bearer api-key");
            _acceptHeaders.Should().NotBeEmpty().And.OnlyContain(h => h == "application/json");
        }

        [Test]
        public void should_map_scene_fields()
        {
            _reportedCount = 2;

            var result = CreateImport(100).Fetch();

            result.Movies.Should().HaveCount(2);
            result.Movies.Select(m => m.TpdbId).Should().Equal("scene-1", "scene-2");
            result.Movies.Should().OnlyContain(m => m.Year == 2021);
        }

        [Test]
        public void api_error_should_fail_test_with_tpdb_message()
        {
            _reportedCount = 10;
            _failureBody = "{\"message\":\"Unauthenticated.\"}";
            _failFromRequest = 1;

            var result = CreateImport(100).Test();

            result.IsValid.Should().BeFalse();
            result.Errors.Should().ContainSingle()
                .Which.ErrorMessage.Should().Contain("Unauthenticated.");

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void api_error_should_fail_fetch_with_tpdb_message()
        {
            _reportedCount = 10;
            _failureBody = "{\"message\":\"Unauthenticated.\"}";
            _failFromRequest = 2;

            var result = CreateImport(100).Fetch();

            result.AnyFailure.Should().BeTrue();
            result.Movies.Should().BeEmpty();

            ExceptionVerification.ExpectedWarns(1);
            ExceptionVerification.ExpectedErrors(0);
        }

        [Test]
        public void response_without_data_or_message_should_fail_with_status()
        {
            _reportedCount = 10;
            _failureBody = "{\"data\":null}";
            _failFromRequest = 1;

            var result = CreateImport(100).Test();

            result.IsValid.Should().BeFalse();
            result.Errors.Should().ContainSingle()
                .Which.ErrorMessage.Should().Contain("ThePornDB returned no scene data [200]");

            ExceptionVerification.ExpectedWarns(1);
        }

        private IImportList CreateImport(int limit, int rateLimit = 60, string tags = null, bool favouritesOnly = false, string afterDate = null, int sort = (int)TpdbSort.RecentlyReleased)
        {
            var import = (IImportList)Mocker.Container.Resolve<TpdbImport>();
            var definition = (ImportListDefinition)import.DefaultDefinitions.Single();
            var settings = (TpdbSettings)definition.Settings;

            settings.ApiKey = "api-key";
            settings.Limit = limit;
            settings.RateLimit = rateLimit;
            settings.Tags = tags;
            settings.FavouritesOnly = favouritesOnly;
            settings.AfterDate = afterDate;
            settings.Sort = sort;

            import.Definition = definition;

            return import;
        }

        private HttpResponse CreateResponse(HttpRequest request)
        {
            var query = ParseQuery(request.Url.Query);
            var page = int.Parse(query["page"]);
            var perPage = int.Parse(query["per_page"]);

            _requests.Add((page, perPage, request.RateLimit, request.Url.Query));
            _authorizationHeaders.Add(request.Headers.GetSingleValue("Authorization"));
            _acceptHeaders.Add(request.Headers.GetSingleValue("Accept"));

            if (_failFromRequest > 0 && _requests.Count >= _failFromRequest)
            {
                return new HttpResponse(request, new HttpHeader(), _failureBody ?? "{\"message\":\"Unauthenticated.\"}");
            }

            var firstScene = ((page - 1) * perPage) + 1;
            var sceneCount = Math.Min(perPage, Math.Max(0, _reportedCount - firstScene + 1));
            var scenes = Enumerable.Range(firstScene, sceneCount)
                .Select(index => new { id = $"scene-{index}", title = $"Scene {index}", date = "2021-05-04" })
                .ToList();

            var response = JsonConvert.SerializeObject(new
            {
                data = scenes,
                meta = new
                {
                    total = _reportedCount,
                    per_page = perPage,
                    current_page = page,
                    last = (int)Math.Ceiling((double)_reportedCount / perPage)
                }
            });

            return new HttpResponse(request, new HttpHeader(), response);
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            return query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .ToDictionary(
                    parts => Uri.UnescapeDataString(parts[0]),
                    parts => parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty);
        }
    }
}
