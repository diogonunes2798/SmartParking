using FluentValidation;
using Parking.Api.Validation;

namespace Parking.Api.Features.Parks;

internal sealed class ParkRequestValidator : AbstractValidator<ParkRequest>
{
    /// <summary>
    /// The latitudes Redis GEO holds (Web Mercator). A park beyond them could not be projected and
    /// would stop the availability rebuild (F4-LAT); the limit is the same in every variant.
    /// </summary>
    public const double MaxLatitude = 85.05112878;

    public ParkRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(200).WithoutNul();
        RuleFor(request => request.Latitude).InclusiveBetween(-MaxLatitude, MaxLatitude);
        RuleFor(request => request.Longitude).InclusiveBetween(-180, 180);
        RuleFor(request => request.Capacity).GreaterThan(0);
        RuleFor(request => request.Type).IsInEnum();
        RuleFor(request => request.OperatorId).NotEmpty();
        RuleFor(request => request.ZoneId).NotEmpty();
    }
}
