namespace Parking.LoadTests;

/// <summary>A driver, one of the driver's vehicles and a free slot: what one session open of the mix needs.</summary>
internal sealed record SessionCandidate(Guid UserId, Guid VehicleId, Guid SlotId)
{
    /// <summary>
    /// Reads the pool the script took from the dataset: one line per candidate, <c>user id, vehicle id, slot id</c> separated by a tab.
    /// Ids only, no personal data. The order is the file's, so the same dataset gives the same opens.
    /// </summary>
    public static IReadOnlyList<SessionCandidate> Read(FileInfo file) =>
        [.. File.ReadLines(file.FullName)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Split('\t'))
            .Select(parts => parts.Length == 3
                ? new SessionCandidate(Guid.Parse(parts[0]), Guid.Parse(parts[1]), Guid.Parse(parts[2]))
                : throw new InvalidDataException($"A line of {file.Name} does not have three ids."))];
}
