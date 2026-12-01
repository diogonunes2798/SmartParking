using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Tariffs;

internal sealed class EndTariffRequestValidator : AbstractValidator<EndTariffRequest>
{
    public EndTariffRequestValidator() => RuleFor(request => request.ValidTo).IsSet().MustBeUtc();
}
