using FluentValidation;

namespace Parking.Api.Features.Sensors;

internal sealed class CreateSensorRequestValidator : AbstractValidator<CreateSensorRequest>
{
    public CreateSensorRequestValidator()
    {
        RuleFor(request => request.SlotId).NotEmpty();
        RuleFor(request => request.Model).NotEmpty().MaximumLength(64);
        RuleFor(request => request.Firmware).NotEmpty().MaximumLength(64);
    }
}
