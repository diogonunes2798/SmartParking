namespace Parking.Application.Republishing;

/// <summary>Why a round ended.</summary>
public enum RepublishStop
{
    /// <summary>No stale pending event is left.</summary>
    Drained,

    /// <summary>The projector's backlog is above <see cref="RepublisherSettings.MaxBacklog"/>.</summary>
    Backlog,

    /// <summary>The stream did not take an event (Redis unavailable); the next round retries.</summary>
    PublishFailed,
}
