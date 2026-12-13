using FluentValidation;
using NzbDrone.Core.Annotations;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;

namespace NzbDrone.Core.ImportLists.Tpdb
{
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
        }
    }

    public class TpdbSettings : IProviderConfig
    {
        protected virtual AbstractValidator<TpdbSettings> Validator => new TpdbSettingsValidator();

        public TpdbSettings()
        {
            Limit = 100;
            RateLimit = 60;
            ApiKey = "";
        }

        [FieldDefinition(0, Label = "Api Key", Privacy = PrivacyLevel.ApiKey, HelpText = "Your ThePornDB API token")]
        public string ApiKey { get; set; }

        [FieldDefinition(1, Label = "Limit", HelpText = "Limit the number of movies to get, values above 1000 are capped at 1000")]
        public int Limit { get; set; }

        [FieldDefinition(2, Label = "Rate Limit", Unit = "requests/minute", HelpText = "ThePornDB allows 120 requests per minute per account and Cloudflare allows 20 requests per 10 seconds. Requests are spaced at least 600 ms apart (100/minute); lower this further if other apps use the same account.")]
        public int RateLimit { get; set; }

        public NzbDroneValidationResult Validate()
        {
            return new NzbDroneValidationResult(Validator.Validate(this));
        }
    }
}
