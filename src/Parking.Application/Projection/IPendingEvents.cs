namespace Parking.Application.Projection;

/// <summary>The stored events' <c>pending</c> mark (spec section 7.1, step 6).</summary>
public interface IPendingEvents
{
    /// <summary>Marks the events as applied, durably; repeating it changes nothing.</summary>
    Task ClearAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken);
}
