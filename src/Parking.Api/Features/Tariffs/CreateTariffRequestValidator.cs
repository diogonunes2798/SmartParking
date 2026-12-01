using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Tariffs;

internal sealed class CreateTariffRequestValidator : AbstractValidator<CreateTariffRequest>
{
    public CreateTariffRequestValidator()
    {
        RuleFor(request => request.ZoneId).NotEmpty();
        RuleFor(request => request.ValidFrom).IsSet().MustBeUtc();
        RuleFor(request => request.ValidTo!.Value).MustBeUtc().GreaterThan(request => request.ValidFrom)
            .OverridePropertyName(nameof(CreateTariffRequest.ValidTo))
            .When(request => request.ValidTo is not null);
        RuleFor(request => request.PricePerHour).GreaterThanOrEqualTo(0).PrecisionScale(10, 4, ignoreTrailingZeros: true);
        RuleFor(request => request.MinimumPerPeriod).GreaterThanOrEqualTo(0).PrecisionScale(10, 4, ignoreTrailingZeros: true);
        RuleFor(request => request.MaximumPerPeriod).GreaterThanOrEqualTo(request => request.MinimumPerPeriod)
            .PrecisionScale(10, 4, ignoreTrailingZeros: true);
    }
}
