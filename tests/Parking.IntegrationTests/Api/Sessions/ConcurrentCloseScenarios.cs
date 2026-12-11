using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary>
/// Scenario B3 (spec section 12): 100 repetitions of concurrent closes give one close and one
/// charge. The client sends no version; losers of the xmin race answer stale-version and
/// requests that find the session already closed answer sessions.invalid-state (Q17).
/// Each repetition opens a new session and releases <see cref="Racers"/> requests together.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "B3")]
public abstract class ConcurrentCloseScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    private const int Repetitions = 100;
    private const int Racers = 4;
    private static readonly string[] LoserCodes = ["stale-version", "sessions.invalid-state"];

    [Fact]
    public async Task ConcurrentCloseWithPayment_B3_OneCloseAndOneCharge()
    {
        var ct = TestContext.Current.CancellationToken;
        var (world, codes) = await SetUpAsync(ct);

        for (var repetition = 0; repetition < Repetitions; repetition++)
        {
            var id = await OpenAsync(world, ct);

            var statuses = await RaceAsync(() => SessionApi.CloseAsync(world.Driver, id, world.Driver.PaymentMethodId, ct), codes, ct);

            await AssertOneWinnerAsync(statuses, repetition);
            Assert.Equal(1, await SessionApi.PaymentsAsync(postgres, id, ct));
            Assert.Equal(factory.Published("sessions.closed", "sessions.opened", "sessions.paid"), (await SessionApi.OutboxTypesAsync(postgres, id, ct)).Order());
            Assert.Equal(1, await AuditCountAsync(id, "closed", ct));
            // One more per repetition on this slot, never two.
            Assert.Equal(factory.RevenueWrittenByCommand(repetition + 1), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
        }

        Report(codes);
    }

    [Fact]
    public async Task ConcurrentCloseWithoutPayment_B3_OneClose()
    {
        var ct = TestContext.Current.CancellationToken;
        var (world, codes) = await SetUpAsync(ct);

        for (var repetition = 0; repetition < Repetitions; repetition++)
        {
            var id = await OpenAsync(world, ct);

            var statuses = await RaceAsync(() => SessionApi.CloseAsync(world.Driver, id, null, ct), codes, ct);

            await AssertOneWinnerAsync(statuses, repetition);
            Assert.Equal(factory.Published("sessions.closed", "sessions.opened"), (await SessionApi.OutboxTypesAsync(postgres, id, ct)).Order());
            Assert.Equal(1, await AuditCountAsync(id, "closed", ct));
            Assert.Equal(factory.RevenueWrittenByCommand(0), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
        }

        Report(codes);
    }

    [Fact]
    public async Task ConcurrentPayment_B3_OneCharge()
    {
        var ct = TestContext.Current.CancellationToken;
        var (world, codes) = await SetUpAsync(ct);

        for (var repetition = 0; repetition < Repetitions; repetition++)
        {
            var id = await OpenAsync(world, ct);
            using (var closed = await SessionApi.CloseAsync(world.Driver, id, null, ct))
            {
                Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
            }

            var statuses = await RaceAsync(() => SessionApi.PayAsync(world.Driver, id, world.Driver.PaymentMethodId, ct), codes, ct);

            await AssertOneWinnerAsync(statuses, repetition);
            Assert.Equal(1, await SessionApi.PaymentsAsync(postgres, id, ct));
            Assert.Equal(1, await AuditCountAsync(id, "paid", ct));
            Assert.Equal(factory.RevenueWrittenByCommand(repetition + 1), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
        }

        Report(codes);
    }

    private async Task<(DriverWorld World, Dictionary<string, int> Codes)> SetUpAsync(CancellationToken ct)
    {
        SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        return (world, LoserCodes.ToDictionary(code => code, _ => 0, StringComparer.Ordinal));
    }

    private async Task<Guid> OpenAsync(DriverWorld world, CancellationToken ct)
    {
        // The slot and the vehicle are free again once the previous session closed.
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, factory.Clock.GetUtcNow().AddHours(2), ct);
        factory.Clock.Advance(TimeSpan.FromMinutes(45));
        return id;
    }

    /// <summary>Starts every request behind one gate, so they reach the API together.</summary>
    private static async Task<List<(HttpStatusCode Status, string? Code)>> RaceAsync(
        Func<Task<HttpResponseMessage>> send, Dictionary<string, int> codes, CancellationToken ct)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var racers = Enumerable.Range(0, Racers).Select(async _ =>
        {
            await gate.Task;
            using var response = await send();
            var code = response.IsSuccessStatusCode
                ? null
                : (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString();
            return (response.StatusCode, code);
        }).ToList();

        gate.SetResult();
        var results = (await Task.WhenAll(racers)).ToList();
        foreach (var (_, code) in results.Where(result => result.code is not null))
        {
            codes[code!] = codes.GetValueOrDefault(code!) + 1;
        }

        return results;
    }

    private static Task AssertOneWinnerAsync(List<(HttpStatusCode Status, string? Code)> results, int repetition)
    {
        Assert.True(
            results.Count(result => result.Status == HttpStatusCode.OK) == 1,
            $"Repetition {repetition}: expected one 200, got [{string.Join(", ", results.Select(r => $"{(int)r.Status} {r.Code}"))}].");
        Assert.All(results.Where(result => result.Status != HttpStatusCode.OK), result =>
        {
            Assert.Equal(HttpStatusCode.Conflict, result.Status);
            Assert.Contains(result.Code, LoserCodes);
        });
        return Task.CompletedTask;
    }

    private async Task<long> AuditCountAsync(Guid id, string action, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand("SELECT count(*) FROM audit.entries WHERE entity_id = $1 AND action = $2");
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(action);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    private static void Report(Dictionary<string, int> codes) =>
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{Repetitions} repetitions x {Racers} requests; losers by code: {string.Join(", ", codes.Select(pair => $"{pair.Key}={pair.Value}"))}");
}
