using FluentValidation;

namespace Parking.Api.Features.Sensors;

internal sealed class ListSensorsQueryValidator : AbstractValidator<ListSensorsQuery>
{
    public ListSensorsQueryValidator() => RuleFor(query => query.SlotId).NotEmpty();
}
