using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG: the reports read the summary collections only, by their index on periodStart.</summary>
internal sealed class MongoAnalyticsReports(IMongoDatabase database) : IAnalyticsReports
{
    public async Task<IReadOnlyList<OccupancyReportRow>> OccupancyAsync(ReportQuery query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await GroupAsync(
            MonolithicCollections.Occupancy(Level(query.Granularity)), query, limit, ["occupiedSeconds", "availableSeconds", "transitions"], cancellationToken);
        return
        [
            .. rows.Select(row =>
            {
                // The scales of the relational columns, so a report reads the same in every variant.
                var occupied = Number(row["occupiedSeconds"]) + 0.000m;
                var available = Number(row["availableSeconds"]) + 0.000m;
                // Occupied over available (Q12), to six places, halves away from zero as PostgreSQL rounds.
                decimal? rate = available == 0 ? null : Math.Round(occupied / available, 6, MidpointRounding.AwayFromZero) + 0.000000m;
                return new OccupancyReportRow(
                    Period(row), Key(row["_id"].AsBsonDocument["key"]), occupied, available, rate, row["transitions"].ToInt64());
            }),
        ];
    }

    public async Task<IReadOnlyList<RevenueReportRow>> RevenueAsync(ReportQuery query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var rows = await GroupAsync(
            MonolithicCollections.Revenue(Level(query.Granularity)), query, limit, ["amount", "payments"], cancellationToken);
        return [.. rows.Select(row => new RevenueReportRow(Period(row), Key(row["_id"].AsBsonDocument["key"]), Number(row["amount"]) + 0.00m, row["payments"].ToInt64()))];
    }

    public async Task<DateTimeOffset?> OccupancyComputedUntilAsync(CancellationToken cancellationToken)
    {
        var state = await database.GetCollection<BsonDocument>(MonolithicCollections.AggregationState)
            .Find(FilterDefinition<BsonDocument>.Empty)
            .FirstOrDefaultAsync(cancellationToken);
        return state is null ? null : new DateTimeOffset(state["aggregatedUntil"].ToUniversalTime(), TimeSpan.Zero);
    }

    private async Task<List<BsonDocument>> GroupAsync(
        string collection, ReportQuery query, int limit, string[] sums, CancellationToken cancellationToken)
    {
        var group = new BsonDocument("_id", new BsonDocument { { "periodStart", "$periodStart" }, { "key", Field(query.GroupBy) } });
        foreach (var sum in sums)
        {
            group.Add(sum, new BsonDocument("$sum", $"${sum}"));
        }

        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument("periodStart", new BsonDocument { { "$gte", query.From.UtcDateTime }, { "$lt", query.To.UtcDateTime } })),
            new BsonDocument("$group", group),
            // Standard UUIDs sort by their bytes, as PostgreSQL sorts them.
            BsonDocument.Parse("""{ "$sort": { "_id.periodStart": 1, "_id.key": 1 } }"""),
            new BsonDocument("$limit", limit),
        };
        return await (await database.GetCollection<BsonDocument>(collection)
                .AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);
    }

    private static DateTimeOffset Period(BsonDocument row) =>
        new(row["_id"].AsBsonDocument["periodStart"].ToUniversalTime(), TimeSpan.Zero);

    private static string Key(BsonValue value) =>
        value is BsonBinaryData id ? id.ToGuid(GuidRepresentation.Standard).ToString() : value.AsString;

    private static decimal Number(BsonValue value) => Decimal128.ToDecimal(value.ToDecimal128());

    private static string Level(ReportGranularity granularity) => granularity switch
    {
        ReportGranularity.Hour => "hour",
        ReportGranularity.Day => "day",
        ReportGranularity.Week => "week",
        ReportGranularity.Month => "month",
        _ => throw new ArgumentOutOfRangeException(nameof(granularity)),
    };

    private static string Field(ReportGroupBy groupBy) => groupBy switch
    {
        ReportGroupBy.Slot => "$slotId",
        ReportGroupBy.Park => "$parkId",
        ReportGroupBy.Zone => "$zoneId",
        ReportGroupBy.VehicleType => "$vehicleType",
        _ => throw new ArgumentOutOfRangeException(nameof(groupBy)),
    };
}
