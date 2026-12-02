using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using Parking.Application.Lifecycle;

namespace Parking.Infrastructure.Mongo.Archive;

/// <summary>
/// Gzip-compressed NDJSON files in the archive directory (Q4; F4-LIFE). Each write gets a new name
/// and refuses to replace a file: it writes a temporary file, flushes it to the disk and renames it.
/// The directory entry itself is not flushed (.NET offers no portable way), which is a declared
/// limitation. The hash is of the uncompressed bytes. Reading back proves the content, possibly from
/// the page cache; durability comes from the flush.
/// </summary>
internal sealed class GzipEventArchive(LifecycleSettings settings) : IEventArchive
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
            var ids = Encoding.UTF8.GetString(bytes)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => BsonDocument.Parse(line)["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard))
                .ToList();
            return new ArchiveContent(ids.Count, Convert.ToHexStringLower(SHA256.HashData(bytes)), ids);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or FormatException or KeyNotFoundException or InvalidCastException)
        {
            // Missing, cut or altered: not a verified copy.
            return null;
        }
    }
}
