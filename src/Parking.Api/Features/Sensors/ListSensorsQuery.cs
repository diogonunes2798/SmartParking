namespace Parking.Api.Features.Sensors;

/// <summary>Query of GET /sensors. The slot is required.</summary>
internal sealed record ListSensorsQuery(Guid? SlotId);
