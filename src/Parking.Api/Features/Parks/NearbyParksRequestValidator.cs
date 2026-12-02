using FluentValidation;

namespace Parking.Api.Features.Parks;

internal sealed class NearbyParksRequestValidator : AbstractValidator<NearbyParksRequest>
{
    public const double MaxRadiusMetres = 10_000;

    public NearbyParksRequestValidator()
    {
        RuleFor(request => request.Lat).NotNull().InclusiveBetween(-ParkRequestValidator.MaxLatitude, ParkRequestValidator.MaxLatitude);
        RuleFor(request => request.Lon).NotNull().InclusiveBetween(-180, 180);
        RuleFor(request => request.RadiusM).NotNull().InclusiveBetween(1, MaxRadiusMetres);
        RuleFor(request => request.Sort)
            .Must(sort => sort is null or NearbyParksRequest.ByDistance or NearbyParksRequest.ByAvailability)
            .WithMessage("'Sort' must be 'distance' or 'availability'.");
    }
}
