namespace Parking.Api.Features.Occupancy;

/// <summary>
/// Body of the 202 (<c>accepted</c>: stored on a majority of MongoDB nodes) and of the 200
/// (<c>duplicate</c>: the eventId was already accepted, Q8).
/// </summary>
internal sealed record OccupancyEventReceipt(Guid EventId, string Status)
{
    public static OccupancyEventReceipt Accepted(Guid eventId) => new(eventId, "accepted");

    public static OccupancyEventReceipt Duplicate(Guid eventId) => new(eventId, "duplicate");
}
