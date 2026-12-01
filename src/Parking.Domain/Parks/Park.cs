namespace Parking.Domain.Parks;

/// <summary>A car park (spec section 5). <see cref="Version"/> orders its projections (Q14).</summary>
public sealed class Park
{
    private Park()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public GeoLocation Location { get; private set; } = null!;

    public int Capacity { get; private set; }

    public ParkType Type { get; private set; }

    public Guid OperatorId { get; private set; }

    public Guid ZoneId { get; private set; }

    public long Version { get; private set; }

    public static Park Create(string name, GeoLocation location, int capacity, ParkType type, Guid operatorId, Guid zoneId)
    {
        var park = new Park { Id = Guid.CreateVersion7() };
        park.Apply(name, location, capacity, type, operatorId, zoneId);
        return park;
    }

    public void Update(string name, GeoLocation location, int capacity, ParkType type, Guid operatorId, Guid zoneId) =>
        Apply(name, location, capacity, type, operatorId, zoneId);

    private void Apply(string name, GeoLocation location, int capacity, ParkType type, Guid operatorId, Guid zoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        Name = name;
        Location = location;
        Capacity = capacity;
        Type = type;
        OperatorId = operatorId;
        ZoneId = zoneId;
        Version++;
    }
}
