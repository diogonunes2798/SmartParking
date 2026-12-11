using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Sensors;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Mongo.Monolithic;

/// <summary>
/// V-MG: what PostgreSQL's constraints and xmin give V-PG, in a document store: one winner when commands
/// race, the same constraint keys, and no overlapping tariffs even when they are written at once.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MonolithicCommandTests(MongoFixture mongo) : IClassFixture<MongoFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2027, 1, 4, 10, 0, 0, TimeSpan.Zero);

    private VmgDatabase database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        database = new VmgDatabase(mongo);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    public async Task CommitAsync_TwoCommandsOnOneDocument_OneWinsAndTheOtherIsStale()
    {
        var park = await CreateParkAsync();
        await using var first = database.CreateScope();
        await using var second = database.CreateScope();
        var one = (await first.ServiceProvider.GetRequiredService<IParkRepository>().GetForUpdateAsync(park.Id, Ct))!;
        var two = (await second.ServiceProvider.GetRequiredService<IParkRepository>().GetForUpdateAsync(park.Id, Ct))!;
        Rename(one, "One");
        Rename(two, "Two");

        var winner = await first.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
        var loser = await second.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);

        Assert.Equal((CommitStatus.Committed, CommitStatus.StaleVersion), (winner.Status, loser.Status));
        await using var read = database.CreateScope();
        var stored = (await read.ServiceProvider.GetRequiredService<IParkRepository>().GetAsync(park.Id, Ct))!;
        Assert.Equal(("One", 2L), (stored.Name, stored.Version));
    }

    [Fact]
    public async Task CommitAsync_ManyCommandsOnOneDocumentAtOnce_ExactlyOneWins()
    {
        var park = await CreateParkAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(async i =>
        {
            await using var scope = database.CreateScope();
            Rename((await scope.ServiceProvider.GetRequiredService<IParkRepository>().GetForUpdateAsync(park.Id, Ct))!, $"Name {i}");
            await Task.Delay(50, Ct);
            return (await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct)).Status;
        }));

        Assert.Equal(1, results.Count(status => status == CommitStatus.Committed));
        Assert.All(results.Where(status => status != CommitStatus.Committed), status => Assert.Equal(CommitStatus.StaleVersion, status));
    }

    [Fact]
    public async Task CommitAsync_ChangeAfterACommitInTheSameScope_IsWrittenOnTheNewRevision()
    {
        var park = await CreateParkAsync();
        await using var scope = database.CreateScope();
        var loaded = (await scope.ServiceProvider.GetRequiredService<IParkRepository>().GetForUpdateAsync(park.Id, Ct))!;
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        Rename(loaded, "First");
        var first = await unitOfWork.CommitAsync(Ct);
        Rename(loaded, "Second");
        var second = await unitOfWork.CommitAsync(Ct);

        Assert.Equal((CommitStatus.Committed, CommitStatus.Committed), (first.Status, second.Status));
    }

    [Fact]
    public async Task CommitAsync_NothingChanged_WritesNothing()
    {
        var park = await CreateParkAsync();
        await using var scope = database.CreateScope();
        _ = await scope.ServiceProvider.GetRequiredService<IParkRepository>().GetForUpdateAsync(park.Id, Ct);
        var before = await database.Collection("parks").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync(Ct);

        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);

        Assert.True(result.IsCommitted);
        Assert.Equal(before, await database.Collection("parks").Find(FilterDefinition<BsonDocument>.Empty).SingleAsync(Ct));
    }

    [Fact]
    public async Task CommitAsync_EveryUniqueRule_ComesBackAsItsConstraintKey()
    {
        var park = await CreateParkAsync();
        var slot = await CommitAsync(ParkingSlot.Create(park.Id, "A-1", VehicleType.Car), (s, entity) => s.GetRequiredService<ISlotRepository>().Add(entity));
        var (user, vehicle, _) = await DriverAsync();
        await CommitAsync(Sensor.Create(slot.Id, "magnetic-v1", "1.0"), (s, entity) => s.GetRequiredService<ISensorRepository>().Add(entity));
        var tariff = await CommitAsync(Tariff(park.ZoneId, At.AddDays(-1), null), (s, entity) => s.GetRequiredService<ITariffRepository>().Add(entity));
        var session = await CommitAsync(
            OpenSession(slot.Id, slot, park, vehicle, user, tariff), (s, entity) => s.GetRequiredService<ISessionRepository>().Add(entity));

        var results = new[]
        {
            await TryCommitAsync(ParkingSlot.Create(park.Id, "A-1", VehicleType.Van), (s, entity) => s.GetRequiredService<ISlotRepository>().Add(entity)),
            await TryCommitAsync(Sensor.Create(slot.Id, "magnetic-v2", "2.0"), (s, entity) => s.GetRequiredService<ISensorRepository>().Add(entity)),
            await TryCommitAsync(
                OpenSession(slot.Id, slot, park, (await DriverAsync()).Item2, user, tariff), (s, entity) => s.GetRequiredService<ISessionRepository>().Add(entity)),
            await TryCommitAsync(
                OpenSession(Guid.CreateVersion7(), slot, park, vehicle, user, tariff), (s, entity) => s.GetRequiredService<ISessionRepository>().Add(entity)),
        };

        Assert.Equal(
            [ConstraintKeys.SlotCodePerPark, ConstraintKeys.ActiveSensorPerSlot, ConstraintKeys.OpenSessionPerSlot, ConstraintKeys.OpenSessionPerVehicle],
            results.Select(result => result.Constraint));
        Assert.All(results, result => Assert.Equal(CommitStatus.UniqueViolation, result.Status));
        Assert.Equal(SessionStatus.Open, session.Status);
    }

    [Fact]
    public async Task CommitAsync_TwoPaymentsForOneSession_TheSecondIsAUniqueViolation()
    {
        var park = await CreateParkAsync();
        var slot = await CommitAsync(ParkingSlot.Create(park.Id, "P-1", VehicleType.Car), (s, entity) => s.GetRequiredService<ISlotRepository>().Add(entity));
        var (user, vehicle, method) = await DriverAsync();
        var tariff = await CommitAsync(Tariff(park.ZoneId, At.AddDays(-1), null), (s, entity) => s.GetRequiredService<ITariffRepository>().Add(entity));
        var session = OpenSession(slot.Id, slot, park, vehicle, user, tariff);
        await CommitAsync(session, (s, entity) => s.GetRequiredService<ISessionRepository>().Add(entity));
        Assert.True(session.Close(At.AddHours(1), tariff).IsSuccess);
        var payment = session.Pay(method.Id, At.AddHours(1)).Value;
        Assert.True((await TryCommitAsync(payment, (s, entity) => s.GetRequiredService<ISessionRepository>().AddPayment(entity))).IsCommitted);
        // A second payment of the same session, which the domain itself never builds.
        var other = BsonSerializer.Deserialize<Payment>(
            new BsonDocument { { "_id", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) }, { "sessionId", new BsonBinaryData(session.Id, GuidRepresentation.Standard) } });

        var second = await TryCommitAsync(other, (s, entity) => s.GetRequiredService<ISessionRepository>().AddPayment(entity));

        Assert.Equal((CommitStatus.UniqueViolation, ConstraintKeys.PaymentPerSession), (second.Status, second.Constraint));
    }

    [Fact]
    public async Task CommitAsync_AdjacentTariffs_DoNotOverlapAndOverlappingOnesDo()
    {
        var zone = Guid.CreateVersion7();
        var february = At.AddDays(31);

        var first = await TryCommitAsync(Tariff(zone, At, february), AddTariff);
        var adjacent = await TryCommitAsync(Tariff(zone, february, null), AddTariff);
        var overlapping = await TryCommitAsync(Tariff(zone, At.AddDays(10), At.AddDays(40)), AddTariff);
        var otherZone = await TryCommitAsync(Tariff(Guid.CreateVersion7(), At, null), AddTariff);

        Assert.True(first.IsCommitted);
        Assert.True(adjacent.IsCommitted);
        Assert.Equal((CommitStatus.UniqueViolation, ConstraintKeys.TariffPeriodPerZone), (overlapping.Status, overlapping.Constraint));
        Assert.True(otherZone.IsCommitted);
    }

    /// <summary>No index can forbid overlapping periods, so a guard document makes two such commands conflict.</summary>
    [Fact]
    public async Task CommitAsync_OverlappingTariffsWrittenAtOnce_ExactlyOneIsStored()
    {
        var zone = Guid.CreateVersion7();

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => TryCommitAsync(Tariff(zone, At.AddDays(i), null), AddTariff)));

        Assert.Equal(1, results.Count(result => result.IsCommitted));
        Assert.All(
            results.Where(result => !result.IsCommitted),
            result => Assert.Equal((CommitStatus.UniqueViolation, ConstraintKeys.TariffPeriodPerZone), (result.Status, result.Constraint)));
        Assert.Equal(1, await database.Collection("tariffs").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Ct));
    }

    /// <summary>
    /// The race made certain: overlapping transactions that do not touch a common document both commit, so
    /// the zone's guard is what makes a command wait for the one in flight and then see its tariff.
    /// </summary>
    [Fact]
    public async Task CommitAsync_TariffWhileAnotherCommandOfTheZoneIsInFlight_WaitsForItAndSeesIt()
    {
        var zone = Guid.CreateVersion7();
        var uuid = new BsonBinaryData(zone, GuidRepresentation.Standard);
        // In service the collections and their indexes exist; building them would wait for the transaction in flight.
        await CreateParkAsync();
        await database.Database.CreateCollectionAsync("tariff_guards", cancellationToken: Ct);
        using var inFlight = await mongo.Client.StartSessionAsync(cancellationToken: Ct);
        inFlight.StartTransaction(new TransactionOptions(readConcern: ReadConcern.Snapshot, writeConcern: WriteConcern.WMajority));
        var tariffs = database.Collection("tariffs");
        var ongoing = new BsonDocument
        {
            { "_id", new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard) },
            { "zoneId", uuid },
            { "validFrom", At.UtcDateTime },
            { "validTo", BsonNull.Value },
        };
        await tariffs.InsertOneAsync(inFlight, ongoing, cancellationToken: Ct);
        await database.Collection("tariff_guards").UpdateOneAsync(
            inFlight, new BsonDocument("_id", uuid), new BsonDocument("$inc", new BsonDocument("changes", 1)), new UpdateOptions { IsUpsert = true }, Ct);

        var other = Task.Run(() => TryCommitAsync(Tariff(zone, At.AddDays(5), null), AddTariff), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(800), Ct);
        await inFlight.CommitTransactionAsync(Ct);
        var result = await other;

        Assert.Equal((CommitStatus.UniqueViolation, ConstraintKeys.TariffPeriodPerZone), (result.Status, result.Constraint));
        Assert.Equal(1, await tariffs.CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Ct));
    }

    [Fact]
    public async Task CommitAsync_ChangeAndAuditAndRevenue_AllOrNothing()
    {
        var park = await CreateParkAsync();
        var slot = await CommitAsync(ParkingSlot.Create(park.Id, "R-1", VehicleType.Car), (s, entity) => s.GetRequiredService<ISlotRepository>().Add(entity));
        var (user, vehicle, method) = await DriverAsync();
        var tariff = await CommitAsync(Tariff(park.ZoneId, At.AddDays(-1), null), AddTariff);
        var session = OpenSession(slot.Id, slot, park, vehicle, user, tariff);
        await CommitAsync(session, (s, entity) => s.GetRequiredService<ISessionRepository>().Add(entity));
        Assert.True(session.Close(At.AddHours(1), tariff).IsSuccess);
        var payment = session.Pay(method.Id, At.AddHours(1)).Value;
        // A validator refuses this payment: what was written before it has to go with it.
        await database.FailPaymentsOfAsync(session.Id, Ct);

        await Assert.ThrowsAsync<MongoWriteException>(() => TryCommitAsync(payment, (s, entity) =>
        {
            s.GetRequiredService<ISessionRepository>().AddPayment(entity);
            s.GetRequiredService<IOutbox>().Enqueue(SessionPaid.From(session, entity, At.AddHours(1)));
        }));

        Assert.Equal(0, await database.PaymentsAsync(session.Id, Ct));
        Assert.Equal(0, await database.RevenuePaymentsAsync(slot.Id, Ct));
    }

    /// <summary>Settings are explicit and tested (mongodb.md): a write concern the node cannot satisfy fails the commit.</summary>
    [Fact]
    public async Task CommitAsync_WriteConcernThatCannotBeConfirmed_ThrowsInsteadOfSucceeding()
    {
        await using var unconfirmed = new VmgDatabase(mongo, writeConcern: "2");
        await using var scope = unconfirmed.CreateScope();
        scope.ServiceProvider.GetRequiredService<IParkRepository>().Add(NewPark());

        await Assert.ThrowsAnyAsync<MongoException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct));
    }

    private static void AddTariff(IServiceProvider services, Tariff tariff) => services.GetRequiredService<ITariffRepository>().Add(tariff);

    private static void Rename(Park park, string name) => park.Update(name, park.Location, park.Capacity, park.Type, park.OperatorId, park.ZoneId);

    private static Park NewPark() =>
        Park.Create("Baixa", new GeoLocation(38.7107, -9.1366), 10, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7());

    private static Tariff Tariff(Guid zone, DateTimeOffset from, DateTimeOffset? to) =>
        Parking.Domain.Tariffs.Tariff.Create(zone, from, to, 2.00m, 1.00m, 15.00m);

    private static ParkingSession OpenSession(Guid slotId, ParkingSlot slot, Park park, Vehicle vehicle, User user, Tariff tariff) =>
        ParkingSession.Open(slotId, new SessionLocation(park.Id, park.ZoneId, slot.VehicleType), vehicle.Id, user.Id, tariff, At, At.AddHours(2)).Value;

    private async Task<Park> CreateParkAsync() => await CommitAsync(NewPark(), (s, entity) => s.GetRequiredService<IParkRepository>().Add(entity));

    private async Task<(User, Vehicle, PaymentMethod)> DriverAsync()
    {
        var user = User.Create();
        var vehicle = Vehicle.Create(user.Id, VehicleType.Car);
        var method = PaymentMethod.Create(user.Id, PaymentMethodType.Card, "tok_test_visa");
        await using var scope = database.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserDirectory>();
        users.AddUser(user);
        users.AddVehicle(vehicle);
        users.AddPaymentMethod(method);
        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct)).IsCommitted);
        return (user, vehicle, method);
    }

    private async Task<T> CommitAsync<T>(T entity, Action<IServiceProvider, T> add)
    {
        Assert.True((await TryCommitAsync(entity, add)).IsCommitted);
        return entity;
    }

    private async Task<CommitResult> TryCommitAsync<T>(T entity, Action<IServiceProvider, T> add)
    {
        await using var scope = database.CreateScope();
        add(scope.ServiceProvider, entity);
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
    }
}
