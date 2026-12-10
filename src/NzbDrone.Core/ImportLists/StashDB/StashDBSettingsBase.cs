using System;
using System.Collections.Generic;
using System.Linq;
using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.ImportLists.StashDB
{
    public static class StashIdValidation
    {
        private static readonly char[] Separators = { ',' };

        // StashDB rejects the whole query if any id is not a uuid, so one bad entry is enough to fail the field.
        public static IRuleBuilderOptions<T, string> ValidStashIds<T>(this IRuleBuilder<T, string> ruleBuilder)
        {
            return ruleBuilder
                .Must(value => !InvalidEntries(value).Any())
                .WithMessage((_, value) => $"Must be StashDB IDs (UUIDs), comma separated. Not a valid ID: {string.Join(", ", InvalidEntries(value))}");
        }

        private static IEnumerable<string> InvalidEntries(string value)
        {
            return (value ?? string.Empty)
                .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(entry => !Guid.TryParseExact(entry, "D", out _));
        }
    }

    public class StashDBSettingsBaseValidator<TSettings> : AbstractValidator<TSettings>
    where TSettings : StashDBSettingsBase<TSettings>
    {
        public StashDBSettingsBaseValidator()
        {
            RuleFor(c => c.ApiKey)
                .NotEmpty()
                .WithMessage("Api Key must not be empty");

            RuleFor(c => c.Limit)
                .GreaterThan(0)
                .WithMessage("Must be integer greater than 0");
        }
    }

    public class StashDBSettingsBase<TSettings> : IProviderConfig
        where TSettings : StashDBSettingsBase<TSettings>
    {
        protected virtual AbstractValidator<TSettings> Validator => new StashDBSettingsBaseValidator<TSettings>();

        public StashDBSettingsBase()
        {
            Limit = 100;
            Sort = (int)SceneSort.CREATED;
            ApiKey = "";
            AfterDate = null;
        }

        [FieldDefinition(0, Label = "Api Key", Privacy = PrivacyLevel.ApiKey, HelpText = "Your StashDB Api Key")]
        public string ApiKey { get; set; }

        [FieldDefinition(1, Label = "Limit", HelpText = "Limit the number of movies to get, values above 1000 are capped at 1000")]
        public int Limit { get; set; }

        [FieldDefinition(2, Label = "Sort Date Descending", Type = FieldType.Select, SelectOptions = typeof(SceneSort), HelpText = "Descending sort by date style")]
        public int Sort { get; set; }

        [FieldDefinition(2, Label = "Scenes Released after", Type = FieldType.Date, HelpText = "Scenes with the release date after")]
        public string AfterDate { get; set; }

        public NzbDroneValidationResult Validate()
        {
            return new NzbDroneValidationResult(Validator.Validate((TSettings)this));
        }
    }
}
