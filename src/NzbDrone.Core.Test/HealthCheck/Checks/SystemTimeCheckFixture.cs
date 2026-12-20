using System;
using System.Text;
using Moq;
using NUnit.Framework;
using NzbDrone.Common.Http;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.HealthCheck.Checks;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Test.Common;

namespace NzbDrone.Core.Test.HealthCheck.Checks
{
    [TestFixture]
    public class SystemTimeCheckFixture : CoreTest<SystemTimeCheck>
    {
        [SetUp]
        public void Setup()
        {
            Mocker.GetMock<IConfigFileProvider>()
                  .SetupGet(c => c.WhisparrMetadata)
                  .Returns("https://api.whisparr.com/v5/{route}");
        }

        [Test]
        public void should_not_return_error_when_system_time_is_close_to_server_time()
        {
            GivenServerTime(DateTime.UtcNow);

            Subject.Check().ShouldBeOk();
        }

        [Test]
        public void should_use_v5_time_endpoint()
        {
            GivenServerTime(DateTime.UtcNow);

            Subject.Check().ShouldBeOk();

            Mocker.GetMock<IHttpClient>()
                  .Verify(c => c.Execute(It.Is<HttpRequest>(r => r.Url.FullUri == "https://api.whisparr.com/v5/time")), Times.Once);
        }

        [Test]
        public void should_use_configured_metadata_endpoint()
        {
            Mocker.GetMock<IConfigFileProvider>()
                  .SetupGet(c => c.WhisparrMetadata)
                  .Returns("http://localhost:5099/{route}");
            GivenServerTime(DateTime.UtcNow);

            Subject.Check().ShouldBeOk();

            Mocker.GetMock<IHttpClient>()
                  .Verify(c => c.Execute(It.Is<HttpRequest>(r => r.Url.FullUri == "http://localhost:5099/time")), Times.Once);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void should_use_default_metadata_endpoint_when_config_is_missing(string metadataConfigValue)
        {
            Mocker.GetMock<IConfigFileProvider>()
                  .SetupGet(c => c.WhisparrMetadata)
                  .Returns(metadataConfigValue);
            GivenServerTime(DateTime.UtcNow);

            Subject.Check().ShouldBeOk();

            Mocker.GetMock<IHttpClient>()
                  .Verify(c => c.Execute(It.Is<HttpRequest>(r => r.Url.FullUri == "https://api.whisparr.com/v5/time")), Times.Once);
        }

        [Test]
        public void should_return_error_when_system_time_is_more_than_one_day_from_server_time()
        {
            GivenServerTime(DateTime.UtcNow.AddDays(2));

            Subject.Check().ShouldBeError();
            ExceptionVerification.ExpectedErrors(1);
        }

        private void GivenServerTime(DateTime dateTime)
        {
            var json = new ServiceTimeResponse { DateTimeUtc = dateTime }.ToJson();

            Mocker.GetMock<ILocalizationService>()
                  .Setup(s => s.GetLocalizedString(It.IsAny<string>()))
                  .Returns("System time is off by more than 1 day. Scheduled tasks may not run correctly until the time is corrected");

            Mocker.GetMock<IHttpClient>()
                  .Setup(s => s.Execute(It.IsAny<HttpRequest>()))
                  .Returns<HttpRequest>(r => new HttpResponse(r, new HttpHeader(), Encoding.ASCII.GetBytes(json)));
        }
    }
}
