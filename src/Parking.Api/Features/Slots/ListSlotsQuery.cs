namespace Parking.Api.Features.Slots;

/// <summary>Query of GET /slots. The park is required: a park may hold thousands of slots, all of them never.</summary>
internal sealed record ListSlotsQuery(Guid? ParkId);
