extern alias simulator;
extern alias workers;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Analytics;
using Parking.Application.DomainProjection;
using Parking.Application.Messaging;
using Parking.Application.Persistence;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Users;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;
using simulator::Parking.Simulator.Anomalies;
using simulator::Parking.Simulator.Expected;
using simulator::Parking.Simulator.Generation;
using simulator::Parking.Simulator.Profiles;
using simulator::Parking.Simulator.Sending;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Simulator;

/// <summary>
/// Scenario D1 against the independent reference (guião F5, step 5): a small set of generated events,
/// anomalies included, and of paid sessions goes through the real API and workers, and every report
/// at every level and grouping equals what the simulator's calculator gives, which shares no code
/// with the prototype.
/// </summary>
public abstract class ExpectedAggregatesComparisonScenarios(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    protected abstract string Variant { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A Wednesday: the two days cross a month and stay in one ISO week.</summary>
    private static readonly DateTimeOffset Start = new(2027, 3, 31, 0, 0, 0, TimeSpan.Zero);

    private static readonly ExpectedTariff Tariff = new(PricePerHour: 2.10m, Minimum: 0.05m, Maximum: 15.00m);

    private static readonly (string Period, Period Value, string From, string To)[] Periods =
    [
        ("hour", Period.Hour, "2027-03-31T00:00:00Z", "2027-04-02T00:00:00Z"),
        ("day", Period.Day, "2027-03-31T00:00:00Z", "2027-04-02T00:00:00Z"),
        ("week", Period.Week, "2027-03-29T00:00:00Z", "2027-04-05T00:00:00Z"),
        ("month", Period.Month, "2027-03-01T00:00:00Z", "2027-05-01T00:00:00Z"),
    ];

    private static readonly (string Name, Dimension Value)[] Dimensions =
        [("slot", Dimension.Slot), ("park", Dimension.Park), ("zone", Dimension.Zone), ("vehicleType", Dimension.VehicleType)];

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task Reports_SmallGeneratedSet_EqualTheIndependentReference()
    {
        var name = $"reference_{Guid.CreateVersion7():N}";
        var database = Variant switch
        {
            "H" => await postgres.CreateMigratedDatabaseAsync(name, Ct),
            "VPG" => await postgres.CreateMonolithicDatabaseAsync(name, Ct),
            _ => string.Empty,
        };
        var settings = new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = Variant,
            ["ConnectionStrings:Postgres"] = database,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Mongo:Database"] = name,
            ["Redis:Streams:DomainStreamKey"] = $"stream:domain:{name}",
            ["Redis:Streams:OccupancyStreamKey"] = $"stream:occupancy:{name}",
        };
        await using var factory = new ApiFactory(postgres, mongo, redis);
        await using var api = factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });
        await using var workerServices = new ServiceCollection()
            .AddLogging()
            .AddWorkers(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton<TimeProvider>(factory.Clock)
            .BuildServiceProvider();
        factory.Clock.SetUtcNow(Start);
        HttpClient Client(string role, Guid? subject = null)
        {
            var client = api.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role], subject: subject));
            return client;
        }

        // Catalogue: two zones, a park each, three slots each; the last one is inactive.
        using var operatorClient = Client("ParkOperator");
        var catalog = new ApiCatalog(operatorClient, factory.Tokens.Create(["ParkOperator"]));
        var slots = new List<ExpectedSlot>();
        var profiled = new List<ProfiledSlot>();
        for (var park = 0; park < 2; park++)
        {
            var zoneId = Guid.CreateVersion7();
            var parkId = await OperatorApi.CreateParkAsync(operatorClient, Ct, zoneId);
            using var tariff = await operatorClient.PostAsJsonAsync("/api/v1/tariffs", new
            {
                zoneId,
                validFrom = Start,
                validTo = (DateTimeOffset?)null,
                pricePerHour = Tariff.PricePerHour,
                minimumPerPeriod = Tariff.Minimum,
                maximumPerPeriod = Tariff.Maximum,
            }, Ct);
            Assert.Equal(HttpStatusCode.Created, tariff.StatusCode);
            for (var i = 0; i < 3; i++)
            {
                var sensor = await catalog.RegisterAsync(parkId, $"R-{i}", "magnetic-v1", Ct);
                slots.Add(new ExpectedSlot(sensor.SlotId, parkId, zoneId, "Car", Active: true));
                profiled.Add(new ProfiledSlot(new SimulatedSlot(sensor.SlotId, sensor.SensorId), park));
            }
        }

        using (var off = await operatorClient.PutAsJsonAsync(
            $"/api/v1/slots/{slots[^1].SlotId}", new { parkId = slots[^1].ParkId, code = "OFF", vehicleType = "Car", isActive = false }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        slots[^1] = slots[^1] with { Active = false };
        profiled.RemoveAt(profiled.Count - 1);

        // Sessions: across the hour, the day, the month and 24 h, and a 3-minute one that rounds to even.
        (int Slot, TimeSpan Open, TimeSpan Close)[] plan =
        [
            (0, new(0, 30, 0), new(25, 45, 0)),
            (1, new(22, 30, 0), new(23, 15, 0)),
            (2, new(23, 0, 0), new(25, 10, 0)),
            (3, new(23, 59, 0), new(24, 2, 0)),
            (4, new(30, 0, 0), new(30, 0, 0)),
        ];
        var sessions = new List<ExpectedSession>();
        var open = new Dictionary<int, (HttpClient Client, Guid Id, Guid PaymentMethod)>();
        foreach (var (at, index, closing) in plan
            .SelectMany((s, i) => new[] { (At: s.Open, Index: i, Closing: false), (At: s.Close, Index: i, Closing: true) })
            .OrderBy(step => step.At).ThenBy(step => step.Closing))
        {
            factory.Clock.SetUtcNow(Start + at);
            if (!closing)
            {
                var (userId, vehicleId, paymentMethodId) = await DriverAsync(api.Services);
                var client = Client("Driver", userId);
                using var opened = await client.PostAsJsonAsync(
                    "/api/v1/sessions", new { slotId = slots[plan[index].Slot].SlotId, vehicleId, plannedEndAt = Start + at + TimeSpan.FromHours(1) }, Ct);
                Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
                open[index] = (client, (await opened.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid(), paymentMethodId);
            }
            else
            {
                var (client, id, paymentMethodId) = open[index];
                using var closed = await client.PostAsJsonAsync($"/api/v1/sessions/{id}/close", new { paymentMethodId }, Ct);
                Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
                var paid = Start + plan[index].Close;
                sessions.Add(new ExpectedSession(slots[plan[index].Slot].SlotId, Tariff, Start + plan[index].Open, paid, paid));
                client.Dispose();
            }
        }

        // Events of two days with duplicates and late deliveries, sent once the window is past.
        var until = Start.AddDays(2);
        var profile = DemandProfiles.Generate(new ProfileOptions(5, Start, 2, 2));
        List<SimulatedEvent> events = [.. ProfiledHistory.Events(profile, profiled, new ReportOptions(5, TimeSpan.FromSeconds(3000)))];
        var deliveries = AnomalyPlanner.Plan(events, new AnomalyOptions(5, DuplicatePerMille: 50, LatePerMille: 50, InvalidPerMille: 0)).Deliveries;
        factory.Clock.SetUtcNow(until.AddMinutes(5));
        using var sensorClient = Client("Sensor");
        foreach (var delivery in deliveries)
        {
            using var content = new StringContent(DeliveryBody.Write(delivery, TimeSpan.Zero), Encoding.UTF8, "application/json");
            using var response = await sensorClient.PostAsync("/api/v1/occupancy-events", content, Ct);
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}");
        }

        // The workers' work: aggregate, after publishing the outbox and adding the revenue where H has to.
        if (Variant == "H")
        {
            await DrainAsync(workerServices);
        }

        await workerServices.GetRequiredService<OccupancyAggregator>().RunAsync(Ct);

        using var manager = Client("MunicipalManager");
        var compared = 0;
        foreach (var (period, periodValue, from, to) in Periods)
        {
            foreach (var (dimension, dimensionValue) in Dimensions)
            {
                var query = $"from={from}&to={to}&granularity={period}&groupBy={dimension}";

                var occupancy = await RowsAsync(manager, $"occupancy?{query}", row => new ExpectedOccupancyRow(
                    row.GetProperty("periodStart").GetDateTimeOffset(), row.GetProperty("key").GetString()!,
                    row.GetProperty("occupiedSeconds").GetDecimal(), row.GetProperty("availableSeconds").GetDecimal(),
                    row.GetProperty("rate").GetDecimal(), row.GetProperty("transitions").GetInt64()));
                var revenue = await RowsAsync(manager, $"revenue?{query}", row => new ExpectedRevenueRow(
                    row.GetProperty("periodStart").GetDateTimeOffset(), row.GetProperty("key").GetString()!,
                    row.GetProperty("amount").GetDecimal(), row.GetProperty("payments").GetInt64()));

                Assert.Equal(Sorted(ExpectedOccupancy.Rows(slots, events, until, periodValue, dimensionValue)), Sorted(occupancy));
                Assert.Equal(Sorted(ExpectedRevenue.Rows(slots, sessions, periodValue, dimensionValue)), Sorted(revenue));
                compared += occupancy.Count + revenue.Count;
            }
        }

        // 5 active slots over 48 hours alone are 240 rows.
        Assert.True(compared > 500, $"{compared} rows compared");
    }

    private static List<ExpectedOccupancyRow> Sorted(IEnumerable<ExpectedOccupancyRow> rows) =>
        [.. rows.OrderBy(r => r.PeriodStart).ThenBy(r => r.Key, StringComparer.Ordinal)];

    private static List<ExpectedRevenueRow> Sorted(IEnumerable<ExpectedRevenueRow> rows) =>
        [.. rows.OrderBy(r => r.PeriodStart).ThenBy(r => r.Key, StringComparer.Ordinal)];

    private static async Task<List<T>> RowsAsync<T>(HttpClient manager, string report, Func<JsonElement, T> map)
    {
        using var response = await manager.GetAsync($"/api/v1/reports/{report}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("rows").EnumerateArray().Select(map)];
    }

    private static async Task<(Guid UserId, Guid VehicleId, Guid PaymentMethodId)> DriverAsync(IServiceProvider services)
    {
        var user = User.Create();
        var vehicle = Vehicle.Create(user.Id, VehicleType.Car);
        var paymentMethod = PaymentMethod.Create(user.Id, PaymentMethodType.Card, "tok_test_visa");
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserDirectory>();
        users.AddUser(user);
        users.AddVehicle(vehicle);
        users.AddPaymentMethod(paymentMethod);
        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct)).IsCommitted);
        return (user.Id, vehicle.Id, paymentMethod.Id);
    }

    private static async Task DrainAsync(IServiceProvider services)
    {
        while (true)
        {
            await using var scope = services.CreateAsyncScope();
            if ((await scope.ServiceProvider.GetRequiredService<OutboxPublisher>().PublishPendingAsync(Ct)).Leased == 0)
            {
                break;
            }
        }

        var revenue = services.GetRequiredService<RevenueProjector>();
        while ((await revenue.ProjectAsync(Ct)).Pass.Read > 0)
        {
        }
    }
}
