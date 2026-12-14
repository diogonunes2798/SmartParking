using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Sensors;

internal sealed class CreateSensorRequestValidator : AbstractValidator<CreateSensorRequest>
{
    public CreateSensorRequestValidator()
    {
        RuleFor(request => request.SlotId).NotEmpty();
        RuleFor(request => request.Model).NotEmpty().MaximumLength(64).WithoutNul();
        RuleFor(request => request.Firmware).NotEmpty().MaximumLength(64).WithoutNul();
    }
}
