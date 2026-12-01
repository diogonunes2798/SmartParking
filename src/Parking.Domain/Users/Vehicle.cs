using Parking.Domain.Common;

namespace Parking.Domain.Users;

/// <summary>A user's vehicle. The encrypted plate arrives in F4 (decision F2-USR).</summary>
public sealed class Vehicle
{
    private Vehicle()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public VehicleType Type { get; private set; }

    public static Vehicle Create(Guid userId, VehicleType type) =>
        new() { Id = Guid.CreateVersion7(), UserId = userId, Type = type };
}
