using FluentValidation;

namespace Parking.Api.Features.Slots;

internal sealed class ListSlotsQueryValidator : AbstractValidator<ListSlotsQuery>
{
    public ListSlotsQueryValidator() => RuleFor(query => query.ParkId).NotEmpty();
}
