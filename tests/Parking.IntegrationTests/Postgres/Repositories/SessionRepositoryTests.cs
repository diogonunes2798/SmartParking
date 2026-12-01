using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Persistence;
using Parking.Application.Sessions;
using Parking.Application.Tariffs;
using Parking.Domain.Sessions;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Repositories;

[Trait("Category", "Integration")]
public sealed class SessionRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Start = SeededData.TariffStart.AddHours(9);

    [Fact]
    public async Task Add_ThenGet_RoundTripsAllFields()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var session = data.OpenSession(Start);

        await Seed.InScopeAsync(fixture, services => services.GetRequiredService<ISessionRepository>().Add(session), ct);
        var read = await GetAsync(session.Id, ct);

        Assert.NotNull(read);
        Assert.Equal(session.SlotId, read.SlotId);
        Assert.Equal(session.VehicleId, read.VehicleId);
        Assert.Equal(session.UserId, read.UserId);
        Assert.Equal(session.TariffId, read.TariffId);
        Assert.Equal(Start, read.StartedAt);
        Assert.Equal(TimeSpan.Zero, read.StartedAt.Offset);
        Assert.Equal(Start.AddHours(2), read.PlannedEndAt);
        Assert.Null(read.EndedAt);
        Assert.Null(read.Amount);
        Assert.Equal(SessionStatus.Open, read.Status);
    }

    [Fact]
    public async Task GetForUpdate_CloseAndPayThenCommit_PersistsSessionAndPayment()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var session = data.OpenSession(Start);
        await Seed.InScopeAsync(fixture, services => services.GetRequiredService<ISessionRepository>().Add(session), ct);

        await using (var scope = fixture.CreateScope())
        {
            var sessions = scope.ServiceProvider.GetRequiredService<ISessionRepository>();
            var tracked = await sessions.GetForUpdateAsync(session.Id, ct);
            var tariff = await scope.ServiceProvider.GetRequiredService<ITariffRepository>().GetAsync(tracked!.TariffId, ct);
            tracked.Close(Start.AddMinutes(90), tariff!);
            sessions.AddPayment(tracked.Pay(data.PaymentMethod.Id, Start.AddMinutes(90)).Value);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        }

        var read = await GetAsync(session.Id, ct);
        Assert.Equal(SessionStatus.Paid, read!.Status);
        Assert.Equal(Start.AddMinutes(90), read.EndedAt);
        Assert.Equal(3.00m, read.Amount);
        await using var count = fixture.DataSource.CreateCommand("SELECT amount FROM core.payments WHERE session_id = $1");
        count.Parameters.AddWithValue(session.Id);
        Assert.Equal(3.00m, await count.ExecuteScalarAsync(ct));
    }

    [Fact]
    public async Task Get_ChangeThenCommit_DoesNotPersistChange()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var session = data.OpenSession(Start);
        await Seed.InScopeAsync(fixture, services => services.GetRequiredService<ISessionRepository>().Add(session), ct);

        await using (var scope = fixture.CreateScope())
        {
            var untracked = await scope.ServiceProvider.GetRequiredService<ISessionRepository>().GetAsync(session.Id, ct);
            untracked!.Extend(Start.AddHours(5), now: Start);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct);
        }

        var read = await GetAsync(session.Id, ct);
        Assert.Equal(Start.AddHours(2), read!.PlannedEndAt);
    }

    [Fact]
    public async Task Get_UnknownId_ReturnsNull()
    {
        var read = await GetAsync(Guid.CreateVersion7(), TestContext.Current.CancellationToken);

        Assert.Null(read);
    }

    private async Task<ParkingSession?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var scope = fixture.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISessionRepository>().GetAsync(id, ct);
    }
}
