using Parking.Application.Messaging;
using Parking.Application.Republishing;

namespace Parking.Application.Rebuild;

/// <summary>
/// One rebuild. <see cref="Completed"/> is false when the state was not marked ready: a publication
/// failed, or the state was lost again while it ran.
/// </summary>
public sealed record RebuildResult(bool Completed, int Parks, int Slots, int Events, int Republished, RepublishStop Stop, TimeSpan Duration);
