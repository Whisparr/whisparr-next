using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.ImportLists.Tpdb
{
    public static class TpdbIdValidation
    {
        private static readonly char[] Separators = { ',' };

        public static IRuleBuilderOptions<T, string> ValidTpdbIds<T>(this IRuleBuilder<T, string> ruleBuilder)
        {
            return ruleBuilder
                .Must(value => !InvalidEntries(value).Any())
                .WithMessage((_, value) => $"Must be ThePornDB IDs (numbers), comma separated. Not a valid ID: {string.Join(", ", InvalidEntries(value))}");
        }

        private static IEnumerable<string> InvalidEntries(string value)
        {
            return (value ?? string.Empty)
                .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(entry => !int.TryParse(entry, out var id) || id <= 0);
        }
    }

    public class TpdbSettingsValidator : AbstractValidator<TpdbSettings>
    {
        public TpdbSettingsValidator()
        {
            RuleFor(c => c.ApiKey)
                .NotEmpty()
                .WithMessage("Api Key must not be empty");

            RuleFor(c => c.Limit)
                .GreaterThan(0)
                .WithMessage("Must be integer greater than 0");

            RuleFor(c => c.RateLimit)
                .InclusiveBetween(1, 120)
                .WithMessage("Must be between 1 and 120 requests per minute");

            RuleFor(c => c.Tags).ValidTpdbIds();
        }
    }

    public enum TpdbSort
    {
        RecentlyReleased,
        RecentlyCreated,
        RecentlyUpdated,
        DurationDescending
    }

    public class TpdbSettings : IProviderConfig
    {
        protected virtual AbstractValidator<TpdbSettings> Validator => new TpdbSettingsValidator();

        public TpdbSettings()
        {
            Limit = 100;
            RateLimit = 60;
            Sort = (int)TpdbSort.RecentlyReleased;
            ApiKey = "";
            AfterDate = null;
        }

        [FieldDefinition(0, Label = "Api Key", Privacy = PrivacyLevel.ApiKey, HelpText = "Your ThePornDB API token")]
        public string ApiKey { get; set; }

        [FieldDefinition(1, Label = "Limit", HelpText = "Limit the number of movies to get, values above 1000 are capped at 1000")]
        public int Limit { get; set; }

        [FieldDefinition(2, Label = "Rate Limit", Unit = "requests/minute", HelpText = "ThePornDB allows 120 requests per minute per account and Cloudflare allows 20 requests per 10 seconds. Requests are spaced at least 600 ms apart (100/minute); lower this further if other apps use the same account.")]
        public int RateLimit { get; set; }

        [FieldDefinition(3, Label = "Sort", Type = FieldType.Select, SelectOptions = typeof(TpdbSort), HelpText = "Order the scenes are fetched in")]
        public int Sort { get; set; }

        [FieldDefinition(4, Label = "Scenes Released after", Type = FieldType.Date, HelpText = "Only import scenes released after this date")]
        public string AfterDate { get; set; }

        [FieldDefinition(5, Label = "Favourites Only", Type = FieldType.Checkbox, HelpText = "Only import scenes marked as favourite on ThePornDB")]
        public bool FavouritesOnly { get; set; }

        [FieldDefinition(6, Label = "Tag IDs", HelpText = "ThePornDB tag IDs, comma separated (Optional)")]
        public string Tags { get; set; }

        public NzbDroneValidationResult Validate()
        {
            return new NzbDroneValidationResult(Validator.Validate(this));
        }
    }
}
