using System.Text.Json.Serialization;
using Parking.Application.Availability;
using Parking.Domain.Common;

namespace Parking.Api.Features.Availability;

/// <summary>Free slots by vehicle type and in total; <c>parks</c> only for an operator.</summary>
internal sealed record AvailabilityResponse(
    AvailabilityScope Scope,
    Guid Id,
    IReadOnlyDictionary<VehicleType, long> Free,
    long Total,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ParkAvailabilityResponse>? Parks)
{
    public static AvailabilityResponse From(AvailabilitySnapshot snapshot) => new(
        snapshot.Scope,
        snapshot.Id,
        snapshot.Free,
        snapshot.Total,
        snapshot.Parks?.Select(park => new ParkAvailabilityResponse(park.ParkId, park.Free, park.Total)).ToList());
}

internal sealed record ParkAvailabilityResponse(Guid ParkId, IReadOnlyDictionary<VehicleType, long> Free, long Total);
