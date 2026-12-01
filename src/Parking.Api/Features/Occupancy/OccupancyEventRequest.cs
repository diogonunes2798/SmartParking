using System.Text.Json;

namespace Parking.Api.Features.Occupancy;

/// <summary>
/// Body of POST /occupancy-events (spec section 8). Every field is nullable so a missing one is
/// a validation error, not a binding failure; <see cref="OccurredAt"/> is text so an instant
/// without an offset can be refused. Unknown top-level fields are ignored (decision 4a).
/// </summary>
internal sealed record OccupancyEventRequest(
    Guid? EventId,
    Guid? SensorId,
    Guid? SlotId,
    string? Type,
    string? OccurredAt,
    string? SensorType,
    JsonElement? Metadata);
