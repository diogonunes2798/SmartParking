using System.Net;
using System.Text.Json;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// <c>metadata</c> is any JSON object (spec section 8), which is what lets a new sensor type send new
/// fields with no change (I1). Every shape the validator lets through must be stored or refused with
/// 400, never fail with 500, and what is stored must be readable again (I2).
/// </summary>
[Trait("Category", "Integration")]
public abstract class MetadataShapeScenarios(ApiFactory factory)
{
    /// <summary>The factory, for the facts of one variant.</summary>
    protected ApiFactory Api => factory;

    private readonly IIngestionLog log = factory.IngestionLog;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("""{"co2Ppm":520}""")]
    [InlineData("""{"big":5000000000,"ratio":0.5,"nested":{"a":[1,"x",null,true]}}""")]
    [InlineData("""{"exp":1e3,"min":-9223372036854775808}""")]
    [InlineData("""{"a.b":1}""")]
    [InlineData("""{"label":"a\u0000b"}""")]
    [InlineData("""{"":1}""")]
    [InlineData("""{"price":"$5","same":{"k":1},"other":{"k":2}}""")]
    public async Task Submit_OrdinaryMetadata_IsStoredAndReadBack(string metadata)
    {
        var (response, eventId, _) = await PostAsync(metadata);

        Assert.Equal(HttpStatusCode.Accepted, response);
        using var sent = JsonDocument.Parse(metadata);
        using var stored = JsonDocument.Parse((await log.FindAsync(eventId, Ct))!.MetadataJson!);
        Assert.True(JsonElement.DeepEquals(sent.RootElement, stored.RootElement), $"sent {metadata}, stored {stored.RootElement}");
        await AssertStoredByVariantAsync(eventId, metadata);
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
        Assert.Null(await log.FindAsync(eventId, Ct));
        Assert.Single(await log.RejectionsAsync(body, Ct));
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

    /// <summary>What the variant also guarantees about stored metadata.</summary>
    protected virtual Task AssertStoredByVariantAsync(Guid eventId, string metadata) => Task.CompletedTask;
}
