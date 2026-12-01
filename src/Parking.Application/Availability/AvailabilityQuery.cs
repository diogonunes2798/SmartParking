using Parking.Domain.Common;

namespace Parking.Application.Availability;

/// <summary>Free slots of one park, zone or operator, optionally of one vehicle type (spec section 8, RF-03).</summary>
public sealed record AvailabilityQuery(AvailabilityScope Scope, Guid Id, VehicleType? VehicleType);
