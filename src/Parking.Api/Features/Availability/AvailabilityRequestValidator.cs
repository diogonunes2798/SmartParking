using FluentValidation;

namespace Parking.Api.Features.Availability;

internal sealed class AvailabilityRequestValidator : AbstractValidator<AvailabilityRequest>
{
    public AvailabilityRequestValidator()
    {
        RuleFor(request => request.ParkId).NotEqual(Guid.Empty);
        RuleFor(request => request.ZoneId).NotEqual(Guid.Empty);
        RuleFor(request => request.OperatorId).NotEqual(Guid.Empty);
        RuleFor(request => request)
            .Must(request => request.ScopeCount == 1)
            .WithMessage("Give exactly one of parkId, zoneId and operatorId.")
            .OverridePropertyName("scope");
    }
}
