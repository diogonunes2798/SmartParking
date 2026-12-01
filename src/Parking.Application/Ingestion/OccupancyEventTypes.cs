namespace Parking.Application.Ingestion;

/// <summary>The <c>type</c> values of a sensor event (spec section 8); case-sensitive.</summary>
public static class OccupancyEventTypes
{
    public const string Occupied = "occupied";
    public const string Free = "free";

    public static bool IsKnown(string? type) => type is Occupied or Free;
}
