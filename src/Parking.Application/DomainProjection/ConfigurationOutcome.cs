namespace Parking.Application.DomainProjection;

public enum ConfigurationOutcome
{
    /// <summary>A park or slot change was applied to the availability state (a stale version counts as applied).</summary>
    Applied,

    /// <summary>A type that does not change the availability state (sensors, tariffs, sessions, others).</summary>
    Ignored,

    /// <summary>A known type whose payload could not be read (F3-DOMAIN: recorded in the inbox, logged).</summary>
    Unreadable,
}
