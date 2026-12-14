using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>
/// V-MG keeps in an audit entry the exact decimal numbers that <c>jsonb</c> keeps in H and V-PG.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AuditNumberVmgTests(VmgApiFactory factory) : IClassFixture<VmgApiFactory>
{
    [Fact]
    public async Task Record_TariffPrices_AreKeptAsDecimals()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var body = new
        {
            zoneId = Guid.CreateVersion7(),
            validFrom = factory.Clock.GetUtcNow().AddDays(1),
            pricePerHour = 1.10m,
            minimumPerPeriod = 0.50m,
            maximumPerPeriod = 12.00m,
        };

        using var response = await client.PostAsJsonAsync("/api/v1/tariffs", body, ct);
        var id = (await OperatorApi.CreatedAsync(response, ct)).GetProperty("id").GetGuid();

        var entry = await factory.Services.GetRequiredService<IMongoDatabase>()
            .GetCollection<BsonDocument>("audit_entries")
            .Find(new BsonDocument("entityId", new BsonBinaryData(id, GuidRepresentation.Standard)))
            .SingleAsync(ct);
        var data = entry["data"].AsBsonDocument;
        Assert.Equal(BsonType.Decimal128, data["pricePerHour"].BsonType);
        Assert.Equal(1.10m, data["pricePerHour"].AsDecimal);
        Assert.Equal(BsonType.Decimal128, data["minimumPerPeriod"].BsonType);
    }
}
