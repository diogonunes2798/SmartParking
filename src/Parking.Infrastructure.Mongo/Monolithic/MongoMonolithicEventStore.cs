using System.Diagnostics;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Infrastructure.Mongo.Ingestion;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// V-MG: the event and the state of its slot in one transaction, so the event is visible as soon as it is
/// answered (Q1). As in the other variants, only a confirmed write is accepted: a duplicate is answered once
/// the event it met is majority-committed, and anything unconfirmed within <see cref="Deadline"/> is
/// <see cref="AppendOutcome.Unavailable"/>.
/// </summary>
internal sealed partial class MongoMonolithicEventStore(
    IMongoDatabase database, MongoSettings settings, ILogger<MongoMonolithicEventStore> logger) : IOccupancyEventStore
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private readonly IMongoCollection<BsonDocument> events = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);
    private readonly IMongoCollection<BsonDocument> states = database.GetCollection<BsonDocument>(MonolithicCollections.SlotState);

    public async Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        var elapsed = Stopwatch.StartNew();
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await WriteAsync(occupancyEvent, elapsed, cancellationToken);
                    return AppendOutcome.Accepted;
                }
                catch (MongoException exception) when (exception.HasErrorLabel("TransientTransactionError") && elapsed.Elapsed < Deadline)
                {
                    // Another write of the same slot, which H's script and V-PG's row lock would have queued.
                    await Task.Delay(Backoff.For(attempt), cancellationToken);
                }
            }
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return await IsMajorityCommittedAsync(occupancyEvent.EventId, cancellationToken)
                ? AppendOutcome.Duplicate
                : AppendOutcome.Unavailable;
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            LogAppendFailed(logger, occupancyEvent.EventId, exception);
            return AppendOutcome.Unavailable;
        }
    }

    private async Task WriteAsync(OccupancyEvent occupancyEvent, Stopwatch elapsed, CancellationToken cancellationToken)
    {
        using var session = await database.Client.StartSessionAsync(cancellationToken: cancellationToken);
        session.StartTransaction(new TransactionOptions(
            readConcern: ReadConcern.Snapshot,
            readPreference: ReadPreference.Primary,
            writeConcern: settings.WriteConcern.ToWriteConcern(),
            maxCommitTime: Deadline));
        try
        {
            var document = OccupancyEventDocument.From(occupancyEvent);
            await events.InsertOneAsync(session, document, cancellationToken: cancellationToken);
            // The instant as stored, to the millisecond.
            await states.UpdateOneAsync(
                session,
                MongoFilters.By("_id", occupancyEvent.SlotId),
                SlotStateUpdate.For(occupancyEvent, document["occurredAt"].ToUniversalTime()),
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
            while (true)
            {
                try
                {
                    await session.CommitTransactionAsync(cancellationToken);
                    return;
                }
                catch (MongoException exception) when (exception.HasErrorLabel("UnknownTransactionCommitResult") && elapsed.Elapsed < Deadline)
                {
                    // The same commit again is safe: the server applies a transaction once.
                }
            }
        }
        finally
        {
            if (session.IsInTransaction)
            {
                await session.AbortTransactionAsync(CancellationToken.None);
            }
        }
    }

    /// <summary>Read concern majority: "the documents read are durable and guaranteed to not roll back".</summary>
    private async Task<bool> IsMajorityCommittedAsync(Guid eventId, CancellationToken cancellationToken)
    {
        try
        {
            return await events.WithReadConcern(ReadConcern.Majority)
                .Find(MongoFilters.By("_id", eventId))
                .Limit(1)
                .AnyAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            LogAppendFailed(logger, eventId, exception);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was not confirmed by MongoDB; answering 503")]
    private static partial void LogAppendFailed(ILogger logger, Guid eventId, Exception exception);
}
