namespace Parking.Api.Features.Sessions;

/// <summary>Body of POST /sessions. <c>plannedEndAt</c> is indicative (Q3) and in UTC.</summary>
internal sealed record OpenSessionRequest(Guid SlotId, Guid VehicleId, DateTimeOffset PlannedEndAt);
