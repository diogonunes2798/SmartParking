using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.Application.Lifecycle;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Mongo;

/// <summary>
/// The MongoDB role of the application (deploy/mongo/parking-roles.js, F3 step 12d), applied by the
/// same file the compose runs: the index initialiser, an ingestion, the pending clear, the
/// republisher's query and a rejection all work as <c>parking_app</c> on a database that does not
/// exist yet, and what the role does not grant (removing documents, dropping collections, managing users,
/// other databases) is refused by the server.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MongoRoleTests(AuthMongoFixture mongo) : IClassFixture<AuthMongoFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Application_AsParkingApp_RunsItsFlowsOnAFreshDatabase()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddMongoInfrastructure(mongo.AppConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddMongoArchive()
            .BuildServiceProvider();
        var (eventId, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var now = DateTimeOffset.UtcNow;
        var occupancyEvent = new OccupancyEvent(eventId, Guid.CreateVersion7(), slotId, Guid.CreateVersion7(), Guid.CreateVersion7(), "occupied", now, now, "magnetic-v1", "{\"t\":1}");

        await services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(Ct);
        var appended = await services.GetRequiredService<IOccupancyEventStore>().AppendAsync(occupancyEvent, Ct);
        var duplicate = await services.GetRequiredService<IOccupancyEventStore>().AppendAsync(occupancyEvent, Ct);
        var stale = await services.GetRequiredService<IStalePendingEvents>().ListAsync(now.AddMinutes(1), null, 10, Ct);
        await services.GetRequiredService<IPendingEvents>().ClearAsync([eventId], Ct);
        var afterClear = await services.GetRequiredService<IStalePendingEvents>().ListAsync(now.AddMinutes(1), null, 10, Ct);
        var history = services.GetRequiredService<IOccupancyHistory>();
        var received = await history.ReceivedSinceAsync(now.AddMinutes(-1), now, null, Ct);
        var latest = await history.LatestBeforeAsync([slotId], now.AddMinutes(1), Ct);
        var between = await history.BetweenAsync([slotId], now.AddMinutes(-1), now.AddMinutes(1), Ct);
        var rejected = await services.GetRequiredService<IRejectedEventStore>().TryRecordAsync(
            new RejectedEvent(Guid.CreateVersion7(), now, "validation-failed", new Dictionary<string, string[]>(), "{}", 2, false), Ct);

        // The lifecycle's selection (aggregation and hinted find) and its one write.
        await services.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            occupancyEvent with { EventId = Guid.CreateVersion7(), OccurredAt = now.AddMinutes(-1) }, Ct);
        await services.GetRequiredService<IPendingEvents>().ClearAsync(
            [.. (await history.BetweenAsync([slotId], now.AddMinutes(-2), now.AddMinutes(1), Ct)).Select(e => e.EventId)], Ct);
        var archivable = services.GetRequiredService<IArchivableEvents>();
        var selected = new List<ArchivableEvent>();
        await foreach (var batch in archivable.SelectAsync([slotId], now.AddMinutes(1), now.AddMinutes(1), 10, Ct))
        {
            selected.AddRange(batch);
        }

        var marked = await archivable.MarkExpiredAsync([.. selected.Select(e => e.EventId)], Ct);

        Assert.Equal(1, marked);   // the older one; the latest is the slot's anchor
        Assert.Equal(AppendOutcome.Accepted, appended);
        Assert.Equal(AppendOutcome.Duplicate, duplicate);
        Assert.Contains(stale, e => e.EventId == eventId);
        Assert.DoesNotContain(afterClear, e => e.EventId == eventId);
        Assert.True(rejected);
        Assert.Contains(received, slot => slot.SlotId == slotId);
        Assert.Equal([eventId], latest.Select(e => e.EventId));
        Assert.Equal([eventId], between.Select(e => e.EventId));
    }

    [Fact]
    public async Task Role_AppliedAgain_IsIdempotent()
    {
        var output = await mongo.ApplyRolesAsync();

        Assert.Contains("role parkingData updated", output, StringComparison.Ordinal);
        Assert.Contains("role granted to parking_app", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Server_RefusesWhatTheRoleDoesNotGrant()
    {
        var client = new MongoClient(mongo.AppConnectionString);
        var parking = client.GetDatabase("parking");
        await parking.GetCollection<BsonDocument>("occupancy_events").InsertOneAsync(new BsonDocument("_id", Guid.NewGuid().ToString()), cancellationToken: Ct);

        await AssertUnauthorizedAsync(() => parking.GetCollection<BsonDocument>("occupancy_events").DeleteManyAsync(FilterDefinition<BsonDocument>.Empty, Ct));
        await AssertUnauthorizedAsync(() => parking.DropCollectionAsync("occupancy_events", Ct));
        await AssertUnauthorizedAsync(() => client.DropDatabaseAsync("parking", Ct));
        await AssertUnauthorizedAsync(() => client.GetDatabase("other").GetCollection<BsonDocument>("c").InsertOneAsync(new BsonDocument(), cancellationToken: Ct));
        await AssertUnauthorizedAsync(() => client.GetDatabase("admin").RunCommandAsync<BsonDocument>(
            new BsonDocument { { "createUser", "intruder" }, { "pwd", "x" }, { "roles", new BsonArray() } }, cancellationToken: Ct));
        await AssertUnauthorizedAsync(() => parking.GetCollection<BsonDocument>("somewhere_else").InsertOneAsync(new BsonDocument(), cancellationToken: Ct));
    }

    private static async Task AssertUnauthorizedAsync(Func<Task> action)
    {
        var exception = await Assert.ThrowsAnyAsync<MongoException>(action);
        var message = exception.ToString();
        Assert.True(
            message.Contains("not authorized", StringComparison.OrdinalIgnoreCase) || message.Contains("Unauthorized", StringComparison.OrdinalIgnoreCase),
            $"Expected an authorisation error, got: {message[..Math.Min(300, message.Length)]}");
    }
}
