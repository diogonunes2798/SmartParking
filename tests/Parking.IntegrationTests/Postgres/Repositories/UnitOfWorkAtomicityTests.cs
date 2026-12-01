using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Auditing;
using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Repositories;

/// <summary>
/// Spec section 7.2, step 1: the change, its audit entry and its outbox message commit
/// together or not at all (guide F2, step 7).
/// </summary>
[Trait("Category", "Integration")]
public sealed class UnitOfWorkAtomicityTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Commit_ChangeAuditAndOutbox_PersistsAllThree()
    {
        var ct = TestContext.Current.CancellationToken;
        var park = NewPark();
        var actorId = Guid.CreateVersion7();
        var eventId = Guid.CreateVersion7();

        var result = await Seed.InScopeAsync(fixture, services =>
        {
            services.GetRequiredService<IParkRepository>().Add(park);
            services.GetRequiredService<IAuditLog>().Record(
                new AuditRecord("created", "Park", park.Id, actorId, Now, new { park.Capacity, park.Version }));
            services.GetRequiredService<IOutbox>().Enqueue(new ProbeChanged(eventId, Now, park.Id));
        }, ct);

        Assert.Equal(CommitResult.Committed, result);
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM core.parks WHERE id = $1", park.Id, ct));
        Assert.Equal(
            $"created|Park|{actorId}|100|1",
            await TextAsync(
                """
                SELECT action || '|' || entity_type || '|' || actor_id || '|' || (data->>'capacity') || '|' || (data->>'version')
                FROM audit.entries WHERE entity_id = $1
                """, park.Id, ct));
        Assert.Equal(
            $"tests.probe-changed|{park.Id}|0|null",
            await TextAsync(
                """
                SELECT type || '|' || (payload->>'entityId') || '|' || attempts || '|' || coalesce(published_at::text, 'null')
                FROM messaging.outbox WHERE id = $1
                """, eventId, ct));
    }

    [Fact]
    public async Task Commit_ChangeViolatesConstraint_PersistsNoneOfThree()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var duplicate = ParkingSlot.Create(data.Park.Id, data.Slot.Code, VehicleType.Car);
        var eventId = Guid.CreateVersion7();

        var result = await Seed.InScopeAsync(fixture, services =>
        {
            services.GetRequiredService<ISlotRepository>().Add(duplicate);
            services.GetRequiredService<IAuditLog>().Record(
                new AuditRecord("created", "ParkingSlot", duplicate.Id, null, Now, new { duplicate.Code }));
            services.GetRequiredService<IOutbox>().Enqueue(new ProbeChanged(eventId, Now, duplicate.Id));
        }, ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.SlotCodePerPark), result);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM core.slots WHERE id = $1", duplicate.Id, ct));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM audit.entries WHERE entity_id = $1", duplicate.Id, ct));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM messaging.outbox WHERE id = $1", eventId, ct));
    }

    [Fact]
    public async Task Commit_OutboxWriteFails_PersistsNeitherChangeNorAudit()
    {
        var ct = TestContext.Current.CancellationToken;
        var eventId = Guid.CreateVersion7();
        await Seed.InScopeAsync(fixture, services =>
            services.GetRequiredService<IOutbox>().Enqueue(new ProbeChanged(eventId, Now, Guid.CreateVersion7())), ct);
        var park = NewPark();

        // The same event id again: the outbox insert fails on its primary key.
        await Assert.ThrowsAsync<DbUpdateException>(() => Seed.InScopeAsync(fixture, services =>
        {
            services.GetRequiredService<IParkRepository>().Add(park);
            services.GetRequiredService<IAuditLog>().Record(
                new AuditRecord("created", "Park", park.Id, null, Now, new { park.Capacity }));
            services.GetRequiredService<IOutbox>().Enqueue(new ProbeChanged(eventId, Now, park.Id));
        }, ct));

        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM core.parks WHERE id = $1", park.Id, ct));
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM audit.entries WHERE entity_id = $1", park.Id, ct));
    }

    private static Park NewPark() =>
        Park.Create("Atomic", new GeoLocation(38.7, -9.1), 100, ParkType.Surface, Guid.CreateVersion7(), Guid.CreateVersion7());

    private async Task<long> CountAsync(string sql, Guid id, CancellationToken ct)
    {
        await using var command = fixture.DataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(id);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    private async Task<string?> TextAsync(string sql, Guid id, CancellationToken ct)
    {
        await using var command = fixture.DataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(id);
        return await command.ExecuteScalarAsync(ct) as string;
    }
}
