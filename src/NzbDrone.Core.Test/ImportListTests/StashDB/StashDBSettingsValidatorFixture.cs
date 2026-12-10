using System;
using System.Linq;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.ImportLists.StashDB.Favorite;
using NzbDrone.Core.ImportLists.StashDB.Performer;
using NzbDrone.Core.ImportLists.StashDB.Studio;
using NzbDrone.Core.Test.Framework;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.Test.ImportListTests.StashDB
{
    public class StashDBSettingsValidatorFixture : CoreTest
    {
        private const string FirstStashId = "f3fa19d2-6b1e-4c8a-9d2f-0a1b2c3d4e5f";
        private const string SecondStashId = "0c9e8d7b-5a4f-4e3d-8c2b-1a0f9e8d7c6b";

        private static readonly object[] StashIdFields =
        {
            new object[] { typeof(StashDBPerformerSettings), nameof(StashDBPerformerSettings.Performers) },
            new object[] { typeof(StashDBPerformerSettings), nameof(StashDBPerformerSettings.Studios) },
            new object[] { typeof(StashDBPerformerSettings), nameof(StashDBPerformerSettings.Tags) },
            new object[] { typeof(StashDBStudioSettings), nameof(StashDBStudioSettings.Studios) },
            new object[] { typeof(StashDBStudioSettings), nameof(StashDBStudioSettings.Tags) },
            new object[] { typeof(StashDBTagsSettings), nameof(StashDBTagsSettings.Tags) },
            new object[] { typeof(StashDBFavoriteSettings), nameof(StashDBFavoriteSettings.Tags) },
        };

        [TestCaseSource(nameof(StashIdFields))]
        public void stash_id_field_should_reject_a_name(Type settingsType, string field)
        {
            var result = ValidateWith(settingsType, field, "Octavia Red");

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == field && e.ErrorMessage.Contains("Octavia Red"));
        }

        [TestCaseSource(nameof(StashIdFields))]
        public void stash_id_field_should_reject_one_bad_entry_among_good_ones(Type settingsType, string field)
        {
            var result = ValidateWith(settingsType, field, $"{FirstStashId}, not-a-uuid, {SecondStashId}");

            result.IsValid.Should().BeFalse();
            result.Errors.Should().Contain(e => e.PropertyName == field && e.ErrorMessage.Contains("not-a-uuid"));
        }

        [TestCaseSource(nameof(StashIdFields))]
        public void stash_id_field_should_accept_comma_separated_uuids(Type settingsType, string field)
        {
            var result = ValidateWith(settingsType, field, $"{FirstStashId}, {SecondStashId},");

            result.IsValid.Should().BeTrue();
        }

        [TestCase(typeof(StashDBPerformerSettings), nameof(StashDBPerformerSettings.Studios))]
        [TestCase(typeof(StashDBPerformerSettings), nameof(StashDBPerformerSettings.Tags))]
        [TestCase(typeof(StashDBStudioSettings), nameof(StashDBStudioSettings.Tags))]
        [TestCase(typeof(StashDBTagsSettings), nameof(StashDBTagsSettings.Tags))]
        [TestCase(typeof(StashDBFavoriteSettings), nameof(StashDBFavoriteSettings.Tags))]
        public void optional_stash_id_field_should_accept_empty(Type settingsType, string field)
        {
            ValidateWith(settingsType, field, "").IsValid.Should().BeTrue();
            ValidateWith(settingsType, field, null).IsValid.Should().BeTrue();
        }

        [TestCase("")]
        [TestCase(null)]
        public void invalid_api_key_should_not_validate(string apiKey)
        {
            var settings = new StashDBFavoriteSettings
            {
                ApiKey = apiKey,
            };

            settings.Validate().IsValid.Should().BeFalse();
            settings.Validate().Errors.Should().Contain(c => c.PropertyName == "ApiKey");
        }

        [TestCase("validApiKey123")]
        [TestCase("anotherValidApiKey456")]
        public void valid_api_key_should_validate(string apiKey)
        {
            var settings = new StashDBFavoriteSettings
            {
                ApiKey = apiKey,
            };

            settings.Validate().IsValid.Should().BeTrue();
            settings.Validate().Errors.Should().NotContain(c => c.PropertyName == "ApiKey");
        }

        // Limits above the fetch ceiling stay valid and are clamped at fetch time. Rejecting them
        // here would drop existing definitions out of ImportListFactory.Active() on every sync,
        // silently disabling lists that already work.
        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(1000, true)]
        [TestCase(1001, true)]
        [TestCase(50000, true)]
        public void limit_should_validate_within_supported_range(int limit, bool expectedIsValid)
        {
            var settings = new StashDBFavoriteSettings
            {
                ApiKey = "valid-api-key",
                Limit = limit
            };

            var validationResult = settings.Validate();

            validationResult.IsValid.Should().Be(expectedIsValid);
            validationResult.Errors.Any(error => error.PropertyName == nameof(settings.Limit)).Should().Be(!expectedIsValid);
        }

        // Builds settings that are valid apart from the field under test.
        private static NzbDroneValidationResult ValidateWith(Type settingsType, string field, string value)
        {
            var settings = Activator.CreateInstance(settingsType);

            settingsType.GetProperty("ApiKey").SetValue(settings, "api-key");

            switch (settings)
            {
                case StashDBPerformerSettings performerSettings:
                    performerSettings.Performers = FirstStashId;
                    break;
                case StashDBStudioSettings studioSettings:
                    studioSettings.Studios = FirstStashId;
                    break;
            }

            settingsType.GetProperty(field).SetValue(settings, value);

            return ((IProviderConfig)settings).Validate();
        }
    }
}
