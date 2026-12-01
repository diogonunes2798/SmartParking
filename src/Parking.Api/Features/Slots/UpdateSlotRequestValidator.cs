using FluentValidation;

namespace Parking.Api.Features.Slots;

internal sealed class UpdateSlotRequestValidator : AbstractValidator<UpdateSlotRequest>
{
    public UpdateSlotRequestValidator()
    {
        RuleFor(request => request.ParkId).NotEmpty();
        RuleFor(request => request.Code).NotEmpty().MaximumLength(32);
        RuleFor(request => request.VehicleType).IsInEnum();
    }
}
