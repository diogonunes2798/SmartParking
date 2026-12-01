namespace Parking.Application.Availability;

/// <summary>What an availability query counts: the counters exist per park and per zone; an operator's are the sum of its parks.</summary>
public enum AvailabilityScope
{
    Park,
    Zone,
    Operator,
}
