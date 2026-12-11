using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="PersonalDataScenarios"/> in variant V-PG, where PostgreSQL and the logs are all there is.</summary>
[Trait("Category", "Integration")]
public sealed class PersonalDataVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : PersonalDataScenarios
{
    protected override async Task<PersonalDataScene> SceneAsync()
    {
        var logs = new CapturedLogs();
        var factory = new VpgApiFactory(postgres, mongo, redis);
        await factory.InitializeAsync();
        var api = factory.WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));
        return new Scene(factory, api, logs);
    }

    private sealed class Scene(VpgApiFactory factory, WebApplicationFactory<Program> api, CapturedLogs logs) : PersonalDataScene(factory, api, logs)
    {
        public override bool OtherStoresNameTheUser => false;

        public override IReadOnlyList<string> ExpectedUserMessageReceipts => [];

        protected override IPersonalDataProbe Probe => new PostgresPersonalDataProbe(((IRelationalTestDatabase)factory.Database).DataSource);

        public override Task SettleAsync() => Task.CompletedTask;

        protected override async Task OccupyAsync(Guid parkId, Guid slotId)
        {
            using var operatorClient = Client("ParkOperator");
            using var created = await operatorClient.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, Ct);
            var sensorId = (await OperatorApi.CreatedAsync(created, Ct)).GetProperty("id").GetGuid();
            using var sensor = Client("Sensor");
            using var response = await IngestionApi.PostRawAsync(
                sensor, IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, occurredAt: IngestionApi.Utc(factory.Clock.GetUtcNow())), Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        protected override Task DumpOtherStoresAsync(StringBuilder elsewhere) => Task.CompletedTask;
    }
}
