using FluentValidation;

namespace Parking.Api.Features.Tariffs;

internal sealed class ListTariffsQueryValidator : AbstractValidator<ListTariffsQuery>
{
    public ListTariffsQueryValidator() => RuleFor(query => query.ZoneId).NotEmpty();
}
