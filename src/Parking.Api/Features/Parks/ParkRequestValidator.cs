using FluentValidation;

namespace Parking.Api.Features.Parks;

internal sealed class ParkRequestValidator : AbstractValidator<ParkRequest>
{
    public ParkRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200);
        RuleFor(request => request.Latitude).InclusiveBetween(-90, 90);
        RuleFor(request => request.Longitude).InclusiveBetween(-180, 180);
        RuleFor(request => request.Capacity).GreaterThan(0);
        RuleFor(request => request.Type).IsInEnum();
        RuleFor(request => request.OperatorId).NotEmpty();
        RuleFor(request => request.ZoneId).NotEmpty();
    }
}
