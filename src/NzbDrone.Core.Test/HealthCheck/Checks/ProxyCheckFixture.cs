using System.Collections.Generic;
using System.Net;
using FluentAssertions;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.HealthCheck.Checks;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.HealthCheck.Checks
{
    [TestFixture]
    public class ProxyCheckFixture : CoreTest<ProxyCheck>
    {
        private HttpRequest _request;

        [SetUp]
        public void Setup()
        {
            _request = null;
            Mocker.GetMock<IConfigFileProvider>()
                  .SetupGet(c => c.WhisparrMetadata)
                  .Returns("https://api.whisparr.com/v5/{route}");
            Mocker.GetMock<IConfigService>().SetupGet(c => c.ProxyEnabled).Returns(true);
            Mocker.GetMock<IConfigService>().SetupGet(c => c.ProxyHostname).Returns("localhost");
            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString(It.IsAny<string>(), It.IsAny<Dictionary<string, object>>()))
                  .Returns("Proxy error");
        }

        [Test]
        public void should_use_v5_ping_endpoint()
        {
            GivenResponse(HttpStatusCode.OK);

            Subject.Check().ShouldBeOk();

            _request.Url.FullUri.Should().Be("https://api.whisparr.com/v5/ping");
        }

        [Test]
        public void should_use_configured_metadata_endpoint()
        {
            Mocker.GetMock<IConfigFileProvider>()
                  .SetupGet(c => c.WhisparrMetadata)
                  .Returns("http://localhost:5099/{route}");
            GivenResponse(HttpStatusCode.OK);

            Subject.Check().ShouldBeOk();

            _request.Url.FullUri.Should().Be("http://localhost:5099/ping");
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void should_use_default_metadata_endpoint_when_config_is_missing(string metadataConfigValue)
        {
            Mocker.GetMock<IConfigFileProvider>()
                  .SetupGet(c => c.WhisparrMetadata)
                  .Returns(metadataConfigValue);
            GivenResponse(HttpStatusCode.OK);

            Subject.Check().ShouldBeOk();

            _request.Url.FullUri.Should().Be("https://api.whisparr.com/v5/ping");
        }

        [Test]
        public void should_ignore_http_errors_other_than_bad_request()
        {
            GivenResponse(HttpStatusCode.NotFound);

            Subject.Check().ShouldBeOk();

            _request.SuppressHttpError.Should().BeTrue();
        }

        [Test]
        public void should_report_bad_request()
        {
            GivenResponse(HttpStatusCode.BadRequest);

            Subject.Check().ShouldBeError(reason: HealthCheckReason.ProxyBadRequest);
        }

        [Test]
        public void should_report_connection_failures()
        {
            Mocker.GetMock<IHttpClient>()
                  .Setup(c => c.Execute(It.IsAny<HttpRequest>()))
                  .Throws(new WebException("Connection failed"));

            Subject.Check().ShouldBeError(reason: HealthCheckReason.ProxyFailed);
        }

        private void GivenResponse(HttpStatusCode statusCode)
        {
            Mocker.GetMock<IHttpClient>()
                  .Setup(c => c.Execute(It.IsAny<HttpRequest>()))
                  .Callback<HttpRequest>(r => _request = r)
                  .Returns<HttpRequest>(r =>
                  {
                      var response = new HttpResponse(r, new HttpHeader(), string.Empty, statusCode);

                      // Mirrors HttpClient: a failed status throws unless the request suppresses it.
                      if (!r.SuppressHttpError && response.HasHttpError)
                      {
                          throw new HttpException(r, response);
                      }

                      return response;
                  });
        }
    }
}
