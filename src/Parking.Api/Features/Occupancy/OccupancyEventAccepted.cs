namespace Parking.Api.Features.Occupancy;

/// <summary>Body of the 202 answer: the event is confirmed on a majority of MongoDB nodes.</summary>
internal sealed record OccupancyEventAccepted(Guid EventId, string Status);
