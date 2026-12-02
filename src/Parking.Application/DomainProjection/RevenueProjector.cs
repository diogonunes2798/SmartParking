using System.Text.Json;
using Parking.Application.Analytics;
using Parking.Domain.Common;

namespace Parking.Application.DomainProjection;

/// <summary>
/// One pass of the revenue projector (spec section 7.2, step 3; F4-AGG). Each batch is applied to the
/// ledger, which records the inbox and adds the sums in one transaction, and only then acknowledged.
/// Every type is recorded, or the reconciler would republish it for ever. The exception is a
/// <c>sessions.paid</c> whose payload cannot be read: it is acknowledged but not recorded, so the
/// outbox keeps its row (recording it would let the reconciler delete the only copy of that revenue),
/// and it is reported for the host to log. One instance runs one pass at a time.
/// </summary>
public sealed class RevenueProjector(IDomainStreamConsumer stream, IRevenueLedger ledger, DomainProjectionSettings settings, TimeProvider clock)
{
    /// <summary>The inbox name and the consumer group of this projector.</summary>
    public const string ConsumerName = "revenue";

    private const string SessionsPaid = "sessions.paid";

    private readonly DomainStreamPass pass = new(stream, settings, clock);

    public async Task<RevenuePassResult> ProjectAsync(CancellationToken cancellationToken)
    {
        List<Guid> unreadable = [];
        var result = await pass.RunAsync((batch, ct) => ApplyAsync(batch, unreadable, ct), cancellationToken);
        return new RevenuePassResult(result, unreadable);
    }

    private async Task ApplyAsync(DomainBatch batch, List<Guid> unreadable, CancellationToken cancellationToken)
    {
        var messages = new List<RevenueMessage>(batch.Messages.Count);
        foreach (var message in batch.Messages)
        {
            if (message.Type != SessionsPaid)
            {
                messages.Add(new RevenueMessage(message.MessageId, null, message.StreamMs));
            }
            else if (Read(message.Payload) is { } revenue)
            {
                messages.Add(new RevenueMessage(message.MessageId, revenue, message.StreamMs));
            }
            else
            {
                unreadable.Add(message.MessageId);
            }
        }

        await ledger.ApplyAsync(ConsumerName, messages, cancellationToken);
        await stream.AcknowledgeAsync([.. batch.Messages.Select(message => message.EntryId), .. batch.MalformedIds], cancellationToken);
    }

    private static RevenueEntry? Read(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            return new RevenueEntry(
                root.GetProperty("slotId").GetGuid(),
                root.GetProperty("parkId").GetGuid(),
                root.GetProperty("zoneId").GetGuid(),
                Enum.Parse<VehicleType>(root.GetProperty("vehicleType").GetString() ?? string.Empty),
                root.GetProperty("paidAt").GetDateTimeOffset(),
                root.GetProperty("amount").GetDecimal());
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
