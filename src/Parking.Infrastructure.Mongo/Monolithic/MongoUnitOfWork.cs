using System.Diagnostics;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Persistence;
using Parking.Domain.Tariffs;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// V-MG: the changes, the audit entries and the revenue of one request in one multi-document transaction,
/// with the write concern of the configuration. What PostgreSQL gives V-PG is done here:
/// <list type="bullet">
/// <item>a lost race is a revision that no longer matches, or a write conflict retried into one;</item>
/// <item>a broken unique index maps to the same constraint key;</item>
/// <item>overlapping tariffs, which no index can forbid, are looked for after writing the zone's guard
/// document, which makes two such commands conflict.</item>
/// </list>
/// Write conflicts and unknown commit results are retried within <see cref="Deadline"/>; what is still
/// unconfirmed by then is an error, never a success.
/// </summary>
internal sealed class MongoUnitOfWork(
    MongoCommandContext context, IMongoDatabase database, MongoSettings settings, MonolithicSchema schema) : IUnitOfWork
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private static readonly (string Index, string Constraint)[] UniqueIndexes =
    [
        (MonolithicSchema.SlotParkCode, ConstraintKeys.SlotCodePerPark),
        (MonolithicSchema.SensorActiveSlot, ConstraintKeys.ActiveSensorPerSlot),
        (MonolithicSchema.SessionOpenSlot, ConstraintKeys.OpenSessionPerSlot),
        (MonolithicSchema.SessionOpenVehicle, ConstraintKeys.OpenSessionPerVehicle),
        (MonolithicSchema.PaymentSession, ConstraintKeys.PaymentPerSession),
    ];

    public async Task<CommitResult> CommitAsync(CancellationToken cancellationToken)
    {
        var changed = context.Documents
            .Select(document => new PendingWrite(document, document.Current()))
            .Where(write => write.Document.IsNew || write.Document.Touch || !write.Current.Equals(write.Document.Stored))
            // Changes before additions, as the relational variants write them.
            .OrderBy(write => write.Document.IsNew)
            .ToList();
        if (changed.Count == 0 && context.Audit.Count == 0 && context.Revenue.Count == 0)
        {
            return CommitResult.Committed;
        }

        await schema.EnsureAsync(cancellationToken);
        var elapsed = Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            using var session = await database.Client.StartSessionAsync(cancellationToken: cancellationToken);
            try
            {
                if (await TryCommitAsync(session, changed, elapsed, cancellationToken) is { } failure)
                {
                    context.Clear();
                    return failure;
                }

                Accept(changed);
                return CommitResult.Committed;
            }
            catch (MongoException exception) when (exception.HasErrorLabel("TransientTransactionError") && elapsed.Elapsed < Deadline)
            {
                // A write conflict with another command, which PostgreSQL would have waited for: try again,
                // and the revisions and indexes then say who won.
                await Task.Delay(Backoff.For(attempt), cancellationToken);
            }
            catch (MongoException exception) when (ConstraintOf(exception) is { } constraint)
            {
                context.Clear();
                return CommitResult.UniqueViolation(constraint);
            }
        }
    }

    private static string? ConstraintOf(MongoException exception)
    {
        var duplicate = exception is MongoWriteException { WriteError.Category: ServerErrorCategory.DuplicateKey }
            or MongoCommandException { Code: 11000 }
            or MongoBulkWriteException;
        return duplicate
            ? UniqueIndexes.FirstOrDefault(index => exception.Message.Contains(index.Index, StringComparison.Ordinal)).Constraint
            : null;
    }

    /// <summary>Null when committed.</summary>
    private async Task<CommitResult?> TryCommitAsync(
        IClientSessionHandle session, List<PendingWrite> changed, Stopwatch elapsed, CancellationToken cancellationToken)
    {
        session.StartTransaction(new TransactionOptions(
            readConcern: ReadConcern.Snapshot,
            readPreference: ReadPreference.Primary,
            writeConcern: settings.WriteConcern.ToWriteConcern(),
            maxCommitTime: Deadline));
        try
        {
            foreach (var (document, current) in changed)
            {
                var written = current.DeepClone().AsBsonDocument;
                written[MongoCommandContext.RevisionElement] = document.Revision + 1;
                var collection = context.Collection(document.Collection);
                if (document.IsNew)
                {
                    await collection.InsertOneAsync(session, written, cancellationToken: cancellationToken);
                    continue;
                }

                var filter = new BsonDocument { { "_id", written["_id"] }, { MongoCommandContext.RevisionElement, document.Revision } };
                var replaced = await collection.ReplaceOneAsync(session, filter, written, cancellationToken: cancellationToken);
                if (replaced.MatchedCount == 0)
                {
                    return CommitResult.StaleVersion;
                }
            }

            foreach (var tariff in changed.Select(write => write.Document.Entity).OfType<Tariff>())
            {
                if (await OverlapsAsync(session, tariff, cancellationToken))
                {
                    return CommitResult.UniqueViolation(ConstraintKeys.TariffPeriodPerZone);
                }
            }

            if (context.Audit.Count > 0)
            {
                await context.Collection(MonolithicCollections.AuditEntries).InsertManyAsync(session, context.Audit, cancellationToken: cancellationToken);
            }

            await MongoRevenue.AddAsync(database, session, context.Revenue, cancellationToken);
            await CommitWithRetryAsync(session, elapsed, cancellationToken);
            return null;
        }
        finally
        {
            if (session.IsInTransaction)
            {
                // Not tied to the caller's token: what was started is rolled back.
                await session.AbortTransactionAsync(CancellationToken.None);
            }
        }
    }

    private static async Task CommitWithRetryAsync(IClientSessionHandle session, Stopwatch elapsed, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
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

    /// <summary>Half-open periods, like the exclusion constraint's tstzrange; no end means for ever.</summary>
    private async Task<bool> OverlapsAsync(IClientSessionHandle session, Tariff tariff, CancellationToken cancellationToken)
    {
        var zone = MongoFilters.Uuid(tariff.ZoneId);
        await context.Collection(MonolithicCollections.TariffGuards).UpdateOneAsync(
            session, new BsonDocument("_id", zone), new BsonDocument("$inc", new BsonDocument("changes", 1)),
            new UpdateOptions { IsUpsert = true }, cancellationToken);

        var filter = new BsonDocument
        {
            { "zoneId", zone },
            { "_id", new BsonDocument("$ne", MongoFilters.Uuid(tariff.Id)) },
            {
                "$or", new BsonArray
                {
                    new BsonDocument("validTo", BsonNull.Value),
                    new BsonDocument("validTo", new BsonDocument("$gt", tariff.ValidFrom.UtcDateTime)),
                }
            },
        };
        if (tariff.ValidTo is { } end)
        {
            filter.Add("validFrom", new BsonDocument("$lt", end.UtcDateTime));
        }

        // Uses ix_tariffs_zone_from.
        return await context.Collection(MonolithicCollections.Tariffs).Find(session, filter).Limit(1).AnyAsync(cancellationToken);
    }

    /// <summary>What was written is what the request now holds, so a second commit starts from it.</summary>
    private void Accept(List<PendingWrite> changed)
    {
        foreach (var (document, current) in changed)
        {
            document.Stored = current;
            document.Revision++;
            document.Touch = false;
        }

        context.Audit.Clear();
        context.Revenue.Clear();
    }

    private sealed record PendingWrite(TrackedDocument Document, BsonDocument Current);
}
