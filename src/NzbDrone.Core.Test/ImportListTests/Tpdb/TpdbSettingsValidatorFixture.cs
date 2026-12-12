using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.ImportLists.Tpdb;
using NzbDrone.Core.Test.Framework;

namespace NzbDrone.Core.Test.ImportListTests.Tpdb
{
    [TestFixture]
    public class TpdbSettingsValidatorFixture : CoreTest
    {
        [TestCase("")]
        [TestCase(null)]
        public void invalid_api_key_should_not_validate(string apiKey)
        {
            var settings = new TpdbSettings { ApiKey = apiKey };

            settings.Validate().IsValid.Should().BeFalse();
            settings.Validate().Errors.Should().Contain(c => c.PropertyName == nameof(settings.ApiKey));
        }

        [Test]
        public void valid_api_key_should_validate()
        {
            new TpdbSettings { ApiKey = "valid-api-key" }.Validate().IsValid.Should().BeTrue();
        }

        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(60, true)]
        [TestCase(120, true)]
        [TestCase(121, false)]
        public void rate_limit_should_validate_within_supported_range(int rateLimit, bool expectedIsValid)
        {
            var settings = new TpdbSettings { ApiKey = "valid-api-key", RateLimit = rateLimit };

            var result = settings.Validate();

            result.IsValid.Should().Be(expectedIsValid);
            result.Errors.Any(e => e.PropertyName == nameof(settings.RateLimit)).Should().Be(!expectedIsValid);
        }

        [TestCase(null, true)]
        [TestCase("", true)]
        [TestCase("70", true)]
        [TestCase("70, 71", true)]
        [TestCase("Octavia Red", false)]
        [TestCase("70, nope", false)]
        [TestCase("0", false)]
        [TestCase("-1", false)]
        public void tag_ids_should_validate(string tags, bool expectedIsValid)
        {
            var settings = new TpdbSettings { ApiKey = "valid-api-key", Tags = tags };

            var result = settings.Validate();

            result.IsValid.Should().Be(expectedIsValid);
            result.Errors.Any(e => e.PropertyName == nameof(settings.Tags)).Should().Be(!expectedIsValid);
        }
    }
}
