namespace Parking.Application.Projection;

/// <summary>Entries read in a pass, events applied and malformed entries acknowledged.</summary>
public sealed record ProjectionResult(int Read, int Applied, int Malformed)
{
    public static ProjectionResult Empty { get; } = new(0, 0, 0);

    public static ProjectionResult operator +(ProjectionResult left, ProjectionResult right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return new(left.Read + right.Read, left.Applied + right.Applied, left.Malformed + right.Malformed);
    }
}
