namespace Parking.IntegrationTests.Api.Availability;

/// <summary>
/// The parks of scenario C1, whatever the variant keeps their state in. P1 and P2 belong to
/// <see cref="Operator"/> and, with P3, to zone <see cref="Z1"/>. P1 has two free and one occupied car
/// slots, one free and one occupied van slot and one inactive car slot; P2 one free and one occupied car
/// slot and one free motorcycle slot; P3 one free car slot.
/// </summary>
public abstract class AvailabilityWorld : IAsyncDisposable
{
    public Guid P1 { get; protected set; }

    public Guid P2 { get; protected set; }

    public Guid P3 { get; protected set; }

    public Guid Z1 { get; } = Guid.CreateVersion7();

    public Guid Operator { get; } = Guid.CreateVersion7();

    public Guid FreeCarSlotOfP1 { get; protected set; }

    public abstract HttpClient Client(string? role = "Driver");

    /// <summary>A newer event occupies the slot.</summary>
    public abstract Task OccupyAsync(Guid slotId);

    public abstract ValueTask DisposeAsync();
}
