using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Persistence;
using Parking.Application.Tariffs;
using Parking.Domain.Tariffs;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Repositories;

[Trait("Category", "Integration")]
public sealed class TariffRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset From = SeededData.TariffStart;

    [Theory]
    [InlineData(-1, null)]                          // before the first version
    [InlineData(0, "first")]                        // validFrom is inclusive
    [InlineData(10 * 24 * 60 - 1, "first")]
    [InlineData(10 * 24 * 60, "second")]            // validTo of the first is exclusive
    [InlineData(400 * 24 * 60, "second")]           // open-ended
    public async Task FindValidAt_TwoConsecutiveVersions_ReturnsVersionCoveringInstant(int minutes, string? expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var zoneId = Guid.CreateVersion7();
        var first = Tariff.Create(zoneId, From, From.AddDays(10), 2.00m, 1.00m, 15.00m);
        var second = Tariff.Create(zoneId, From.AddDays(10), null, 2.50m, 1.00m, 18.00m);
        var otherZone = Tariff.Create(Guid.CreateVersion7(), From.AddDays(-30), null, 9.00m, 1.00m, 90.00m);
        await Seed.InScopeAsync(fixture, services =>
        {
            var tariffs = services.GetRequiredService<ITariffRepository>();
            tariffs.Add(first);
            tariffs.Add(second);
            tariffs.Add(otherZone);
        }, ct);

        await using var scope = fixture.CreateScope();
        var found = await scope.ServiceProvider.GetRequiredService<ITariffRepository>()
            .FindValidAtAsync(zoneId, From.AddMinutes(minutes), ct);

        var expectedId = expected switch { "first" => first.Id, "second" => second.Id, _ => (Guid?)null };
        Assert.Equal(expectedId, found?.Id);
    }

    [Fact]
    public async Task GetForUpdate_EndAtThenCommit_PersistsValidToAndVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        var tariff = Tariff.Create(Guid.CreateVersion7(), From, null, 2.00m, 1.00m, 15.00m);
        await Seed.InScopeAsync(fixture, services => services.GetRequiredService<ITariffRepository>().Add(tariff), ct);

        await using (var scope = fixture.CreateScope())
        {
            var tracked = await scope.ServiceProvider.GetRequiredService<ITariffRepository>().GetForUpdateAsync(tariff.Id, ct);
            Assert.True(tracked!.EndAt(From.AddDays(3)).IsSuccess);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        }

        await using var read = fixture.CreateScope();
        var stored = await read.ServiceProvider.GetRequiredService<ITariffRepository>().GetAsync(tariff.Id, ct);
        Assert.Equal(From.AddDays(3), stored!.ValidTo);
        Assert.Equal(2, stored.Version);
        Assert.Equal(15.00m, stored.MaximumPerPeriod);
    }
}
