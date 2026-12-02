using System.Net;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Parking.Application.Ingestion;
using Parking.Application.Republishing;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// <c>metadata</c> is any JSON object (spec section 8), which is what lets a new sensor type send new
/// fields with no change (I1). Every shape the validator lets through must be stored or refused with
/// 400, never fail with 500, and what is stored must be readable again (I2).
/// </summary>
[Trait("Category", "Integration")]
public sealed class MetadataShapeTests(ApiFactory factory, MongoFixture mongo) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("""{"co2Ppm":520}""")]
    [InlineData("""{"big":5000000000,"ratio":0.5,"nested":{"a":[1,"x",null,true]}}""")]
    [InlineData("""{"exp":1e3,"min":-9223372036854775808}""")]
    [InlineData("""{"a.b":1}""")]
    [InlineData("""{"":1}""")]
    [InlineData("""{"price":"$5","same":{"k":1},"other":{"k":2}}""")]
    public async Task Submit_OrdinaryMetadata_IsStoredAndReadBack(string metadata)
    {
        var (response, eventId, _) = await PostAsync(metadata);

        Assert.Equal(HttpStatusCode.Accepted, response);
        var stored = (await IngestionApi.StoredEventAsync(mongo, eventId, Ct))!["metadata"].AsBsonDocument;
        var read = await RepublishableAsync(eventId);
        // What the republisher sends is the same document, field types included.
        Assert.Equal(stored, BsonDocument.Parse(read!.MetadataJson!));
        Assert.Equal(BsonDocument.Parse(metadata), stored);
    }

    /// <summary>
    /// Shapes the store would refuse, or keep as something else (a <c>$</c> name read as extended
    /// JSON turns a document into another type): refused at the edge, the same in every variant.
    /// </summary>
    [Theory]
    [InlineData("""{"thirtyDigits":123456789012345678901234567890}""")]
    [InlineData("""{"huge":1e400}""")]
    [InlineData("""{"twice":1,"twice":2}""")]
    [InlineData("""{"nested":[{"twice":1,"twice":2}]}""")]
    [InlineData("""{"$where":1}""")]
    [InlineData("""{"x":{"$oid":"zz"}}""")]
    [InlineData("""{"x":{"$oid":"0123456789abcdef01234567"}}""")]
    [InlineData("""{"x":{"$date":"not a date"}}""")]
    [InlineData("""{"x":{"$numberLong":"abc"}}""")]
    [InlineData("""{"a\u0000b":1}""")]
    public async Task Submit_MetadataTheStoreCannotKeepAsSent_IsRejectedAndRecorded(string metadata)
    {
        var (response, eventId, body) = await PostAsync(metadata);

        Assert.Equal(HttpStatusCode.BadRequest, response);
        Assert.Null(await IngestionApi.StoredEventAsync(mongo, eventId, Ct));
        await IngestionApi.SingleRejectionAsync(mongo, body, Ct);
    }

    private async Task<(HttpStatusCode Status, Guid EventId, string Body)> PostAsync(string metadata)
    {
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, Ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var body = $$$"""{"eventId":"{{{eventId}}}","sensorId":"{{{sensorId}}}","slotId":"{{{slotId}}}","type":"free","occurredAt":"{{{IngestionApi.Utc(DateTimeOffset.UtcNow.AddMinutes(-1))}}}","sensorType":"multi-v2","metadata":{{{metadata}}}}""";
        using var response = await IngestionApi.PostRawAsync(client, body, Ct);
        return (response.StatusCode, eventId, body);
    }

    private async Task<OccupancyEvent?> RepublishableAsync(Guid eventId) =>
        (await factory.Services.GetRequiredService<IStalePendingEvents>().ListAsync(DateTimeOffset.UtcNow.AddHours(1), null, 1000, Ct))
            .SingleOrDefault(e => e.EventId == eventId);
}
