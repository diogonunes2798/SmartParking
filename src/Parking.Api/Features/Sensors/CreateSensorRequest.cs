namespace Parking.Api.Features.Sensors;

/// <summary>Body of POST /sensors. A new sensor starts active.</summary>
internal sealed record CreateSensorRequest(Guid SlotId, string Model, string Firmware);
