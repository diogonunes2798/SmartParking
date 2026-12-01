using System.Text;
using Parking.Application.Ingestion;

namespace Parking.Api.Features.Occupancy;

/// <summary>
/// The request body read in full up to a limit, so malformed JSON can still be recorded (failure
/// case 1 of F3-PLAN). <see cref="Bytes"/> holds at most the limit; <see cref="Length"/> is the
/// original size, counted by draining the rest.
/// </summary>
internal sealed record LimitedBody(byte[] Bytes, long Length)
{
    public bool TooLarge(int maxBytes) => Length > maxBytes;

    public static async Task<LimitedBody> ReadAsync(Stream body, int maxBytes, CancellationToken cancellationToken)
    {
        using var kept = new MemoryStream();
        var buffer = new byte[8192];
        long length = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            var room = (int)Math.Max(0, Math.Min(read, maxBytes - kept.Length));
            kept.Write(buffer, 0, room);
            length += read;
        }

        return new LimitedBody(kept.ToArray(), length);
    }

    public RawSubmission ToRaw(int storedBytes, DateTimeOffset receivedAt)
    {
        var stored = Math.Min(Bytes.Length, storedBytes);
        return new RawSubmission(Encoding.UTF8.GetString(Bytes, 0, stored), Length, Length > stored, receivedAt);
    }
}
