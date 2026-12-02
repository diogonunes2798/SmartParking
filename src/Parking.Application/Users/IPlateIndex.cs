namespace Parking.Application.Users;

/// <summary>The keyed, deterministic index a plate is searched by (Q16): never the plate, never an unkeyed hash.</summary>
public interface IPlateIndex
{
    string Compute(string normalisedPlate);
}
