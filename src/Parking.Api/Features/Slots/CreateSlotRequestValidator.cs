using FluentValidation;

namespace Parking.Api.Features.Slots;

internal sealed class CreateSlotRequestValidator : AbstractValidator<CreateSlotRequest>
{
    public CreateSlotRequestValidator()
    {
        RuleFor(request => request.ParkId).NotEmpty();
        RuleFor(request => request.Code).NotEmpty().MaximumLength(32);
        RuleFor(request => request.VehicleType).IsInEnum();
    }
}
