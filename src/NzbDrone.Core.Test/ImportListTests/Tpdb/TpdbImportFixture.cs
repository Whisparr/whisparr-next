using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using DryIoc;
using FluentAssertions;
using Moq;
using Newtonsoft.Json;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.ImportLists;
using NzbDrone.Core.ImportLists.Tpdb;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.ImportListTests.Tpdb
{
    [TestFixture]
    public class TpdbImportFixture : CoreTest
    {
        private List<(TimeSpan RateLimit, string Authorization, string Accept)> _requests;
        private List<int> _resolvedIds;
        private List<TpdbFeedDay> _days;
        private TpdbResolveResult _resolveResult;
        private string _failureBody;
        private HttpStatusCode _statusCode;

        [SetUp]
        public void Setup()
        {
            _requests = new List<(TimeSpan, string, string)>();
            _resolvedIds = new List<int>();
            _days = DefaultDays();
            _resolveResult = null;
            _failureBody = null;
            _statusCode = HttpStatusCode.OK;

            Mocker.GetMock<IHttpClient>()
                .Setup(v => v.Execute(It.IsAny<HttpRequest>()))
                .Returns<HttpRequest>(CreateResponse);

            Mocker.GetMock<ITpdbIdResolver>()
                .Setup(v => v.Resolve(TpdbIdKind.Scene, It.IsAny<IReadOnlyCollection<int>>()))
                .Returns((TpdbIdKind kind, IReadOnlyCollection<int> ids) =>
                {
                    _resolvedIds.AddRange(ids);

                    return _resolveResult ?? new TpdbResolveResult
                    {
                        Ids = ids.ToDictionary(id => id, id => $"uuid-{id}")
                    };
                });
        }

        [Test]
        public void should_import_each_feed_scene_once()
        {
            var result = CreateImport().Fetch();

            result.AnyFailure.Should().BeFalse();
            result.Movies.Select(m => m.TpdbId).Should().Equal("uuid-101", "uuid-102", "uuid-103");
            result.Movies.Select(m => m.Year).Should().Equal(2019, 2021, 2021);
        }

        [Test]
        public void should_resolve_numeric_ids_in_one_batch()
        {
            CreateImport().Fetch();

            _resolvedIds.Should().Equal(101, 102, 103);
            Mocker.GetMock<ITpdbIdResolver>()
                .Verify(v => v.Resolve(TpdbIdKind.Scene, It.IsAny<IReadOnlyCollection<int>>()), Times.Once());
        }

        [Test]
        public void should_pass_uuids_through_without_resolving()
        {
            const string sceneId = "d284e2a0-789d-4e6c-beb9-6e61c24e8b84";
            _days = new List<TpdbFeedDay>
            {
                new()
                {
                    Date = "2021-05-04",
                    Performers = new List<TpdbFeedGroup>
                    {
                        new() { Scenes = new List<TpdbFeedScene> { new() { Id = sceneId, Title = "UUID scene" } } }
                    }
                }
            };

            var result = CreateImport().Fetch();

            result.Movies.Should().ContainSingle().Which.TpdbId.Should().Be(sceneId);
            _resolvedIds.Should().BeEmpty();
        }

        [Test]
        public void should_skip_ids_the_resolver_does_not_know()
        {
            _resolveResult = new TpdbResolveResult
            {
                Ids = new Dictionary<int, string> { [101] = "uuid-101" }
            };

            var result = CreateImport().Fetch();

            result.Movies.Select(m => m.TpdbId).Should().Equal("uuid-101");
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void pending_or_throttled_lookup_should_fail_the_sync(bool pending, bool throttled)
        {
            _resolveResult = new TpdbResolveResult { Pending = pending, Throttled = throttled };

            var result = CreateImport().Fetch();

            result.AnyFailure.Should().BeTrue();
            result.Movies.Should().BeEmpty();

            ExceptionVerification.ExpectedWarns(1);
            ExceptionVerification.ExpectedErrors(0);
        }

        [Test]
        public void should_apply_the_limit_after_parsing()
        {
            _days = new List<TpdbFeedDay>
            {
                new()
                {
                    Date = "2021-05-04",
                    Performers = new List<TpdbFeedGroup>
                    {
                        new() { Scenes = Enumerable.Range(201, 5).Select(id => new TpdbFeedScene { Id = id.ToString(), Title = $"Scene {id}" }).ToList() }
                    }
                }
            };

            var result = CreateImport(limit: 2).Fetch();

            result.Movies.Should().HaveCount(2);
        }

        [Test]
        public void should_tolerate_missing_groups_and_scenes()
        {
            _days = new List<TpdbFeedDay>
            {
                new()
                {
                    Date = "2021-05-04",
                    Performers = null,
                    Sites = new List<TpdbFeedGroup> { new() { Scenes = null } }
                }
            };

            var result = CreateImport().Fetch();

            result.AnyFailure.Should().BeFalse();
            result.Movies.Should().BeEmpty();
        }

        [Test]
        public void should_make_a_single_request()
        {
            CreateImport().Fetch();

            _requests.Should().HaveCount(1);
        }

        [TestCase(60, 1000)]
        [TestCase(120, 600)]
        public void should_apply_the_rate_limit(int requestsPerMinute, int expectedMilliseconds)
        {
            CreateImport(rateLimit: requestsPerMinute).Fetch();

            _requests.Should().OnlyContain(r => r.RateLimit == TimeSpan.FromMilliseconds(expectedMilliseconds));
        }

        [Test]
        public void should_send_expected_headers()
        {
            CreateImport().Fetch();

            _requests.Should().OnlyContain(r => r.Authorization == "Bearer api-key" && r.Accept == "application/json");
        }

        [Test]
        public void non_200_should_fail_with_status()
        {
            _statusCode = HttpStatusCode.InternalServerError;

            var result = CreateImport().Test();

            result.IsValid.Should().BeFalse();
            result.Errors.Should().ContainSingle()
                .Which.ErrorMessage.Should().Contain("unexpected StatusCode");

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void api_error_should_fail_fetch_with_tpdb_message()
        {
            _failureBody = "{\"message\":\"Unauthenticated.\"}";

            var result = CreateImport().Fetch();

            result.AnyFailure.Should().BeTrue();
            result.Movies.Should().BeEmpty();

            ExceptionVerification.ExpectedWarns(1);
            ExceptionVerification.ExpectedErrors(0);
        }

        [Test]
        public void api_error_should_fail_test_with_tpdb_message()
        {
            _failureBody = "{\"message\":\"Unauthenticated.\"}";

            var result = CreateImport().Test();

            result.IsValid.Should().BeFalse();
            result.Errors.Should().ContainSingle()
                .Which.ErrorMessage.Should().Contain("Unauthenticated.");

            ExceptionVerification.ExpectedWarns(1);
        }

        [Test]
        public void response_without_data_or_message_should_fail_with_status()
        {
            _failureBody = "{}";

            var result = CreateImport().Test();

            result.Errors.Should().ContainSingle()
                .Which.ErrorMessage.Should().Contain("ThePornDB returned no feed data [200]");

            ExceptionVerification.ExpectedWarns(1);
        }

        private IImportList CreateImport(int limit = 100, int rateLimit = 60)
        {
            var import = (IImportList)Mocker.Container.Resolve<TpdbImport>();
            var definition = (ImportListDefinition)import.DefaultDefinitions.Single();
            var settings = (TpdbSettings)definition.Settings;

            settings.ApiKey = "api-key";
            settings.Limit = limit;
            settings.RateLimit = rateLimit;

            import.Definition = definition;

            return import;
        }

        private HttpResponse CreateResponse(HttpRequest request)
        {
            _requests.Add((request.RateLimit, request.Headers.GetSingleValue("Authorization"), request.Headers.GetSingleValue("Accept")));

            if (_statusCode != HttpStatusCode.OK)
            {
                return new HttpResponse(request, new HttpHeader(), string.Empty, _statusCode);
            }

            if (_failureBody != null)
            {
                return new HttpResponse(request, new HttpHeader(), _failureBody);
            }

            return new HttpResponse(request, new HttpHeader(), JsonConvert.SerializeObject(_days));
        }

        private static List<TpdbFeedDay> DefaultDays()
        {
            return new List<TpdbFeedDay>
            {
                new()
                {
                    Date = "2021-05-04",
                    Performers = new List<TpdbFeedGroup>
                    {
                        new()
                        {
                            Scenes = new List<TpdbFeedScene>
                            {
                                new() { Id = "101", Title = "Scene A", Date = "2019-03-02" },
                                new() { Id = "102", Title = "Scene B" }
                            }
                        }
                    },
                    Sites = new List<TpdbFeedGroup>
                    {
                        new()
                        {
                            Scenes = new List<TpdbFeedScene>
                            {
                                new() { Id = "102", Title = "Scene B" },
                                new() { Id = "103", Title = "Scene C" }
                            }
                        }
                    }
                }
            };
        }
    }
}
