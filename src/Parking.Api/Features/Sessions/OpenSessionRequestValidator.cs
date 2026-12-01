using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Sessions;

internal sealed class OpenSessionRequestValidator : AbstractValidator<OpenSessionRequest>
{
    public OpenSessionRequestValidator()
    {
        RuleFor(request => request.SlotId).NotEmpty();
        RuleFor(request => request.VehicleId).NotEmpty();
        RuleFor(request => request.PlannedEndAt).IsSet().MustBeUtc();
    }
}
