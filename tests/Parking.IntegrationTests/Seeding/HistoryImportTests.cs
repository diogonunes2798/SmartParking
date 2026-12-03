using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Common;
using Parking.Application.Ingestion;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Users;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;

namespace Parking.IntegrationTests.Seeding;

/// <summary>What the seeding tool uses to load a history and drivers (guião F5, step 7; F5-7B).</summary>
[Trait("Category", "Integration")]
public sealed class HistoryImportTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Guid Id(BsonDocument document) => document["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);

    [Fact]
    public async Task Import_AnEvent_StoresWhatIngestionAndProjectionWouldHaveLeft()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        var occurredAt = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero).AddDays(-1);
        var ingestedId = Guid.CreateVersion7();
        using (var client = world.SensorClient())
        {
            using var response = await IngestionApi.PostRawAsync(
                client, IngestionApi.EventJson(ingestedId, sensorId, slotId, occurredAt: IngestionApi.Utc(occurredAt)), Ct);
            Assert.True(response.IsSuccessStatusCode);
        }

        await ProjectionWorld.DrainAsync(world.Projector(), Ct);
        var importedId = Guid.CreateVersion7();
        var import = world.Api.Services.GetRequiredService<IOccupancyHistoryImport>();

        await import.ImportAsync(
            [new OccupancyEvent(importedId, sensorId, slotId, parkId, zoneId, "occupied", occurredAt, occurredAt, "magnetic-v1", """{"temperatureC":18.2}""")],
            Ct);

        var stored = await world.Events.Find(new BsonDocument()).ToListAsync(Ct);
        var ingested = Assert.Single(stored, d => Id(d) == ingestedId);
        var imported = Assert.Single(stored, d => Id(d) == importedId);
        Assert.False(imported.Contains("pending"));
        Assert.Equal(occurredAt.UtcDateTime, imported["receivedAt"].ToUniversalTime());
        // Field by field and type by type, but for the identity and the instant it was received.
        foreach (var document in new[] { ingested, imported })
        {
            document.Remove("_id");
            document.Remove("receivedAt");
        }

        Assert.Equal(ingested, imported);
    }

    [Fact]
    public async Task Import_AnEventAlreadyStored_Throws()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var import = world.Api.Services.GetRequiredService<IOccupancyHistoryImport>();
        var at = DateTimeOffset.UtcNow.AddDays(-1);
        OccupancyEvent[] events = [new(Guid.CreateVersion7(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "free", at, at, null, null)];
        await import.ImportAsync(events, Ct);

        // A second load over the first would silently double nothing and hide a wrong snapshot.
        await Assert.ThrowsAsync<MongoBulkWriteException<BsonDocument>>(() => import.ImportAsync(events, Ct));
    }

    [Fact]
    public async Task AddPaymentMethod_KnownAndUnknownUser_AddsItAuditedOrIsNotFound()
    {
        await using var factory = new ApiFactory(postgres, mongo, redis);
        var user = User.Create();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<IUserDirectory>().AddUser(user);
            Assert.True((await scope.ServiceProvider.GetRequiredService<Application.Persistence.IUnitOfWork>().CommitAsync(Ct)).IsCommitted);
        }

        async Task<Result<PaymentMethod>> AddAsync(Guid userId)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var command = ActivatorUtilities.CreateInstance<AddPaymentMethod>(scope.ServiceProvider);
            return await command.HandleAsync(userId, PaymentMethodType.Card, "tok_sim_1", actorId: null, Ct);
        }

        var added = await AddAsync(user.Id);
        var unknown = await AddAsync(Guid.CreateVersion7());

        Assert.True(added.IsSuccess);
        Assert.Equal(ApplicationErrors.NotFoundCode, unknown.Error!.Code);
        await using var command = postgres.DataSource.CreateCommand(
            "SELECT (SELECT count(*) FROM audit.entries WHERE entity_id = $1), (SELECT count(*) FROM messaging.outbox WHERE type = 'users.payment-method-added' AND payload->>'paymentMethodId' = $2)");
        command.Parameters.AddWithValue(added.Value.Id);
        command.Parameters.AddWithValue(added.Value.Id.ToString());
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal((1L, 1L), (reader.GetInt64(0), reader.GetInt64(1)));
    }
}
