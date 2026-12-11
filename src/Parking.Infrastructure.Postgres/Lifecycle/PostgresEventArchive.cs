using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Parking.Application.Lifecycle;

namespace Parking.Infrastructure.Postgres.Lifecycle;

/// <summary>
/// V-PG: the cold storage, framed as variant H's (Q4; F4-LIFE): gzip-compressed NDJSON, each write a new
/// file, flushed to disk before it takes its name, and the hash of the uncompressed bytes. Only the line
/// differs, as the stored form of an event does.
/// </summary>
internal sealed class PostgresEventArchive(LifecycleSettings settings) : IEventArchive
{
    // Read when used: the host builds the lifecycle even when it is disabled and no directory is set.
    private string Root => settings.ArchiveDirectory
        ?? throw new InvalidOperationException("Lifecycle:ArchiveDirectory is not configured.");

    public async Task<ArchiveFile> WriteAsync(IReadOnlyList<ArchivableEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);

        var text = new StringBuilder();
        foreach (var archived in events)
        {
            text.Append(archived.Document).Append('\n');
        }

        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        Directory.CreateDirectory(Root);
        var name = $"events-{Guid.CreateVersion7():N}.ndjson.gz";
        var path = Path.Combine(Root, name);
        var temporary = path + ".tmp";

        await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await using (var gzip = new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true))
            {
                await gzip.WriteAsync(bytes, cancellationToken);
            }

            await file.FlushAsync(cancellationToken);
            file.Flush(flushToDisk: true);
        }

        File.Move(temporary, path);
        return new ArchiveFile(name, events.Count, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    public async Task<ArchiveContent?> ReadAsync(string fileName, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new MemoryStream();
            await using (var file = File.OpenRead(Path.Combine(Root, fileName)))
            await using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            {
                await gzip.CopyToAsync(content, cancellationToken);
            }

            var bytes = content.ToArray();
            var ids = new List<Guid>();
            foreach (var line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                using var document = JsonDocument.Parse(line);
                ids.Add(document.RootElement.GetProperty("eventId").GetGuid());
            }

            return new ArchiveContent(ids.Count, Convert.ToHexStringLower(SHA256.HashData(bytes)), ids);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            // Missing, cut or altered: not a verified copy.
            return null;
        }
    }
}
