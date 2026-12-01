using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Sessions;

internal sealed class ExtendSessionRequestValidator : AbstractValidator<ExtendSessionRequest>
{
    public ExtendSessionRequestValidator() => RuleFor(request => request.PlannedEndAt).IsSet().MustBeUtc();
}
