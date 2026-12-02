using System.Text.Json;
using Microsoft.Extensions.Logging;
using Parking.Application.DomainProjection;
using Parking.Infrastructure.Redis.Occupancy;

namespace Parking.Infrastructure.Redis.DomainProjection;

/// <summary>
/// Applies <c>parks.changed</c> and <c>slots.changed</c> (F2-EVENTS) to Redis with the Lua script
/// (Q14, F3-LUA); the script checks the versions, so a stale or repeated message does nothing. Every
/// other type does not change the availability state. A known type whose payload cannot be read is
/// reported as <see cref="ConfigurationOutcome.Unreadable"/> and logged at error level; the
/// projector still records it in the inbox (F3-DOMAIN). The slot's <c>zoneId</c> is not read: its
/// zone is its park's current zone (F3-D6).
/// </summary>
internal sealed partial class RedisConfigurationProjection(RedisConnection connection, ILogger<RedisConfigurationProjection> logger)
    : IConfigurationProjection
{
    public const string ParksChanged = "parks.changed";
    public const string SlotsChanged = "slots.changed";

    public async Task<ConfigurationOutcome> ApplyAsync(DomainStreamMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Type is not (ParksChanged or SlotsChanged))
        {
            return ConfigurationOutcome.Ignored;
        }

        // Only reading the payload can make a message "unreadable". The Redis call stays outside the
        // try: a transient or unexpected failure there must propagate so the message is retried and
        // not recorded in the inbox as consumed (review of F3 step 13).
        ParkConfiguration? park = null;
        SlotConfiguration? slot = null;
        try
        {
            using var document = JsonDocument.Parse(message.Payload);
            if (message.Type == ParksChanged)
            {
                park = ReadPark(document.RootElement);
            }
            else
            {
                slot = ReadSlot(document.RootElement);
            }
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            LogUnreadable(logger, message.MessageId, message.Type, exception);
            return ConfigurationOutcome.Unreadable;
        }

        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        var result = park is not null
            ? await OccupancyScript.ApplyParkAsync(db, park, cancellationToken)
            : await OccupancyScript.ApplySlotAsync(db, slot!, cancellationToken);

        // Stale: the version is not newer than the stored one (a redelivery or a late message).
        return result == OccupancyScriptResult.Stale ? ConfigurationOutcome.Stale : ConfigurationOutcome.Applied;
    }

    private static ParkConfiguration ReadPark(JsonElement root) => new(
        root.GetProperty("parkId").GetGuid(),
        root.GetProperty("version").GetInt64(),
        root.GetProperty("zoneId").GetGuid(),
        root.GetProperty("operatorId").GetGuid(),
        root.GetProperty("name").GetString() ?? throw new FormatException("name"),
        root.GetProperty("capacity").GetInt32(),
        root.GetProperty("parkType").GetString() ?? throw new FormatException("parkType"),
        root.GetProperty("latitude").GetDouble(),
        root.GetProperty("longitude").GetDouble());

    private static SlotConfiguration ReadSlot(JsonElement root) => new(
        root.GetProperty("slotId").GetGuid(),
        root.GetProperty("version").GetInt64(),
        root.GetProperty("parkId").GetGuid(),
        root.GetProperty("vehicleType").GetString() ?? throw new FormatException("vehicleType"),
        root.GetProperty("isActive").GetBoolean());

    [LoggerMessage(Level = LogLevel.Error, Message = "Domain message {MessageId} ({Type}) has an unreadable payload; recorded in the inbox, the entity is repaired by its next change or the rebuild")]
    private static partial void LogUnreadable(ILogger logger, Guid messageId, string type, Exception exception);
}
