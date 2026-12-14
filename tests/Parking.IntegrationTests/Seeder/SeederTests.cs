extern alias seeder;
extern alias simulator;

using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Users;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using seeder::Parking.Seeder;
using simulator::Parking.Simulator.Profiles;

namespace Parking.IntegrationTests.Seeder;

/// <summary>
/// The seeding tool (guide F5, step 7). Ids are new in every build, so "the same data" means the
/// same events slot position by slot position: each position's reports equal the ones the
/// realism-verified generator gives it (F5-6R), whatever the catalogue's ids.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SeederTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private const int Seed = 20261203;
    private const int Days = 2;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3000);

    // Two zones, two parks each, three slots each: twelve positions.
    private static readonly CatalogueOptions Catalogue = new(Seed, Zones: 2, ParksPerZone: 2, SlotsPerPark: 3, Drivers: 7, OpenSessions: 5);

    private static readonly HistoryLoadOptions History = new(Catalogue, SeederWorld.WindowEnd, Days, Interval);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Catalogue_CreatesTheShapeAndOneOpenSessionPerSlotAndVehicle()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);

        var result = await SeedCatalogueAsync(world);

        Assert.True(result.IsSuccess, result.Error?.Code);
        foreach (var (table, count) in new[]
        {
            ("parks", 4L), ("slots", 12L), ("sensors", 12L), ("tariffs", 2L),
            ("users", 7L), ("vehicles", 7L), ("payment_methods", 7L), ("sessions", 5L),
        })
        {
            Assert.Equal((table, count), (table, await world.ScalarAsync<long>($"SELECT count(*) FROM core.{table}")));
        }

        Assert.Equal(5L, await world.ScalarAsync<long>("SELECT count(DISTINCT slot_id) FROM core.sessions WHERE status = 'Open'"));
        Assert.Equal(5L, await world.ScalarAsync<long>("SELECT count(DISTINCT vehicle_id) FROM core.sessions WHERE status = 'Open'"));
        // The simulated clock, not the real one, dates what the catalogue creates.
        var validFrom = await world.ScalarAsync<DateTime>("SELECT min(valid_from) FROM core.tariffs");
        Assert.InRange(validFrom, SeederWorld.WindowEnd.UtcDateTime, SeederWorld.WindowEnd.AddHours(1).UtcDateTime);
        // Plates are distinct, so a plate search finds one vehicle.
        Assert.Equal(7L, await world.ScalarAsync<long>("SELECT count(DISTINCT plate_index) FROM core.vehicles"));
    }

    /// <summary>The catalogue must not depend on how long the machine takes to write each tariff.</summary>
    [Fact]
    public async Task Catalogue_WithSlowTariffWrites_CreatesEveryTariff()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo, configure: SlowTariffWrites.Apply);

        var result = await SeedCatalogueAsync(world);

        Assert.True(result.IsSuccess, result.Error?.Code);
        Assert.Equal(2L, await world.ScalarAsync<long>("SELECT count(*) FROM core.tariffs"));
        Assert.Equal(5L, await world.ScalarAsync<long>("SELECT count(*) FROM core.sessions"));
    }

    [Fact]
    public async Task Catalogue_OnAnExistingCatalogue_Refuses()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);
        await SeedCatalogueAsync(world);

        var result = await SeedCatalogueAsync(world);

        Assert.Equal(SeederErrors.CatalogueNotEmpty, result.Error?.Code);
        Assert.Equal(4L, await world.ScalarAsync<long>("SELECT count(*) FROM core.parks"));
    }

    [Fact]
    public async Task Catalogue_WithEventsStored_Refuses()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);
        await world.Events.InsertOneAsync(new BsonDocument("_id", 1), cancellationToken: Ct);

        var result = await SeedCatalogueAsync(world);

        Assert.Equal(SeederErrors.EventsNotEmpty, result.Error?.Code);
        Assert.Equal(0L, await world.ScalarAsync<long>("SELECT count(*) FROM core.parks"));
    }

    [Fact]
    public async Task Catalogue_SeededDriver_IsReadByTheApisKeys()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);
        await SeedCatalogueAsync(world);
        await using var api = new ApiFactory(postgres, mongo, redis);
        var user = (await world.RowsAsync("SELECT u.encrypted_name, v.encrypted_plate, v.plate_index FROM core.users u JOIN core.vehicles v ON v.user_id = u.id LIMIT 1"))[0];

        var protector = api.Services.GetRequiredService<IPersonalDataProtector>();
        var name = protector.Unprotect((string)user[0]);
        var plate = protector.Unprotect((string)user[1]);

        Assert.NotEqual((string)user[0], name);
        Assert.Equal((string)user[2], api.Services.GetRequiredService<IPlateIndex>().Compute(PlateNumber.Normalise(plate)));
    }

    [Fact]
    public async Task History_LoadsEachPositionsReportsOnTheCataloguesSlots()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);
        await SeedCatalogueAsync(world);

        var result = await LoadHistoryAsync(world, History);

        Assert.True(result.IsSuccess, result.Error?.Code);
        var profile = DemandProfiles.Generate(new ProfileOptions(Seed, SeederWorld.WindowEnd.AddDays(-Days), Days, Catalogue.Zones));
        var synthetic = ProfiledSlots.Synthetic(Seed, 12, Catalogue.Zones);
        var positions = synthetic.Select((slot, position) => (slot.Slot.SlotId, position)).ToDictionary(p => p.SlotId, p => p.position);
        var expected = ProfiledHistory.Events(profile, synthetic, new ReportOptions(Seed, Interval))
            .Select(e => (Position: positions[e.SlotId], e.EventId, At: e.OccurredAt.UtcDateTime, e.Type))
            .OrderBy(e => e.Position).ThenBy(e => e.At).ToList();

        // The catalogue's own account of where each position is: park by name, slot by code.
        var catalogue = await world.RowsAsync(
            "SELECT s.id, se.id, p.id, p.zone_id, p.name, s.code FROM core.slots s JOIN core.parks p ON p.id = s.park_id JOIN core.sensors se ON se.slot_id = s.id");
        var slots = catalogue.ToDictionary(
            row => (Guid)row[0],
            row => (Position: CatalogueLayout.Position(Catalogue.Zones, Catalogue.SlotsPerPark, (string)row[4], (string)row[5]),
                Sensor: (Guid)row[1], Park: (Guid)row[2], Zone: (Guid)row[3]));
        Assert.Equal(Enumerable.Range(0, 12), slots.Values.Select(slot => slot.Position).Order());

        var stored = await world.Events.Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
        var actual = stored.Select(document =>
        {
            var slot = slots[Uuid(document["slotId"])];
            Assert.Equal((slot.Sensor, slot.Park, slot.Zone), (Uuid(document["sensorId"]), Uuid(document["parkId"]), Uuid(document["zoneId"])));
            return (slot.Position, EventId: Uuid(document["_id"]), At: document["occurredAt"].ToUniversalTime(), Type: document["type"].AsString);
        }).OrderBy(e => e.Position).ThenBy(e => e.At).ToList();

        Assert.Equal(expected, actual);
        Assert.Equal(expected.Count, result.Value.Events);
        // Indexed as they were inserted, like ingested events.
        var indexes = await (await world.Events.Indexes.ListAsync(Ct)).ToListAsync(Ct);
        Assert.Contains(indexes, index => index["name"] == "ix_slot_occurred_desc");
    }

    [Fact]
    public async Task History_InTwoBuildsOfOneSeed_PrintsTheSameHash()
    {
        await using var first = await SeederWorld.CreateAsync(postgres, mongo);
        await using var second = await SeederWorld.CreateAsync(postgres, mongo);
        await SeedCatalogueAsync(first);
        await SeedCatalogueAsync(second);

        var one = await LoadHistoryAsync(first, History);
        var two = await LoadHistoryAsync(second, History);

        Assert.Equal((one.Value.Events, one.Value.Sha256), (two.Value.Events, two.Value.Sha256));
        Assert.NotEqual(await first.ScalarAsync<Guid>("SELECT min(id::text)::uuid FROM core.slots"), await second.ScalarAsync<Guid>("SELECT min(id::text)::uuid FROM core.slots"));
    }

    [Fact]
    public async Task History_BeforeTheCatalogue_Refuses()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);

        var result = await LoadHistoryAsync(world, History);

        Assert.Equal(SeederErrors.CatalogueMismatch, result.Error?.Code);
    }

    [Fact]
    public async Task History_LoadedTwice_Refuses()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);
        await SeedCatalogueAsync(world);
        var first = await LoadHistoryAsync(world, History);

        var second = await LoadHistoryAsync(world, History with { Catalogue = Catalogue with { Seed = Seed + 1 } });

        Assert.Equal(SeederErrors.EventsNotEmpty, second.Error?.Code);
        Assert.Equal(first.Value.Events, await world.Events.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Ct));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(25)]
    public async Task History_WithTheClockNotAtTheWindowsEnd_Refuses(int hoursFromTheEnd)
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo, SeederWorld.WindowEnd.AddHours(hoursFromTheEnd));

        var result = await LoadHistoryAsync(world, History);

        Assert.Equal(SeederErrors.ClockNotAtWindowEnd, result.Error?.Code);
    }

    [Fact]
    public async Task History_WithAWindowNotEndingAtMidnight_Refuses()
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo);

        var result = await LoadHistoryAsync(world, History with { WindowEnd = SeederWorld.WindowEnd.AddHours(-1) });

        Assert.Equal(SeederErrors.WindowNotAtMidnight, result.Error?.Code);
    }

    private static async Task<Parking.Domain.Common.Result<CatalogueSummary>> SeedCatalogueAsync(SeederWorld world) =>
        await world.Services.GetRequiredService<CatalogueSeeder>().RunAsync(Catalogue, Ct);

    private static async Task<Parking.Domain.Common.Result<HistorySummary>> LoadHistoryAsync(SeederWorld world, HistoryLoadOptions options) =>
        await world.Services.GetRequiredService<HistoryLoader>().RunAsync(options, Ct);

    private static Guid Uuid(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
