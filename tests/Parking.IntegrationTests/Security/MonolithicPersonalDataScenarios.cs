using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Api.Ingestion;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="PersonalDataScenarios"/> in the variants without a bus, where one store and the logs are all there is.</summary>
public abstract class MonolithicPersonalDataScenarios : PersonalDataScenarios
{
    /// <summary>An API of the variant over a database of its own, started.</summary>
    protected abstract Task<ApiFactory> FactoryAsync();

    private protected abstract IPersonalDataProbe ProbeOf(ApiFactory factory);

    protected override async Task<PersonalDataScene> SceneAsync()
    {
        var logs = new CapturedLogs();
        var factory = await FactoryAsync();
        var api = factory.WithWebHostBuilder(builder =>
            builder.ConfigureLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Trace)));
        return new Scene(factory, api, logs, ProbeOf(factory));
    }

    private sealed class Scene(ApiFactory factory, WebApplicationFactory<Program> api, CapturedLogs logs, IPersonalDataProbe probe)
        : PersonalDataScene(factory, api, logs)
    {
        private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider clock = factory.Clock;

        public override bool OtherStoresNameTheUser => false;

        public override IReadOnlyList<string> ExpectedUserMessageReceipts => [];

        protected override IPersonalDataProbe Probe => probe;

        public override Task SettleAsync() => Task.CompletedTask;

        protected override async Task OccupyAsync(Guid parkId, Guid slotId)
        {
            using var operatorClient = Client("ParkOperator");
            using var created = await operatorClient.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, Ct);
            var sensorId = (await OperatorApi.CreatedAsync(created, Ct)).GetProperty("id").GetGuid();
            using var sensor = Client("Sensor");
            using var response = await IngestionApi.PostRawAsync(
                sensor, IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, occurredAt: IngestionApi.Utc(clock.GetUtcNow())), Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        }

        protected override Task DumpOtherStoresAsync(StringBuilder elsewhere) => Task.CompletedTask;
    }
}
