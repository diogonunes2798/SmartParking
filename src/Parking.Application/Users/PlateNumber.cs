namespace Parking.Application.Users;

/// <summary>The form a plate is indexed in (F4-SEC): invariant upper case, without spaces or hyphens.</summary>
public static class PlateNumber
{
    public static string Normalise(string plate)
    {
        ArgumentNullException.ThrowIfNull(plate);

        return string.Concat(plate.Where(c => !char.IsWhiteSpace(c) && c != '-')).ToUpperInvariant();
    }
}
