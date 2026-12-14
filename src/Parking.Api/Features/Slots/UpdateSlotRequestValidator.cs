using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Slots;

internal sealed class UpdateSlotRequestValidator : AbstractValidator<UpdateSlotRequest>
{
    public UpdateSlotRequestValidator()
    {
        RuleFor(request => request.ParkId).NotEmpty();
        RuleFor(request => request.Code).NotEmpty().MaximumLength(32).WithoutNul();
        RuleFor(request => request.VehicleType).IsInEnum();
    }
}
