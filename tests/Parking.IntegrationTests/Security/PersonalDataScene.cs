using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Parking.Application.Common;
using Parking.Application.Persistence;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Users;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Security;

/// <summary>
/// One API with its own database and captured logs, and what scenario L2 does to it. Each variant says how a
/// slot is occupied, when the change has taken effect and which stores besides PostgreSQL could keep data.
/// </summary>
public abstract class PersonalDataScene : IAsyncDisposable
{
    private readonly ApiFactory factory;
    private readonly WebApplicationFactory<Program> api;
    private readonly CapturedLogs logs;

    private protected PersonalDataScene(ApiFactory factory, WebApplicationFactory<Program> api, CapturedLogs logs) =>
        (this.factory, this.api, this.logs) = (factory, api, logs);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public IServiceProvider Services => api.Services;

    public IReadOnlyCollection<string> LogEntries => logs.Entries;

    /// <summary>Whether a store besides PostgreSQL keeps the user's id, which shows that the dump reads it.</summary>
    public abstract bool OtherStoresNameTheUser { get; }

    /// <summary>Which consumers recorded each message about the user (Q10); none where there is no bus.</summary>
    public abstract IReadOnlyList<string> ExpectedUserMessageReceipts { get; }

    /// <summary>The primary store of the variant.</summary>
    protected abstract IPersonalDataProbe Probe { get; }

    public abstract Task SettleAsync();

    protected abstract Task OccupyAsync(Guid parkId, Guid slotId);

    protected abstract Task DumpOtherStoresAsync(StringBuilder elsewhere);

    public virtual async ValueTask DisposeAsync()
    {
        await api.DisposeAsync();
        await factory.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    public HttpClient Client(string? role, Guid? subject = null)
    {
        var client = api.CreateClient();
        if (role is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create([role], subject: subject));
        }

        return client;
    }

    public async Task<ErasableDriver> DriverAsync(string name, string email, string plate)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<RegisterDriver>().HandleAsync(name, email, null, Ct);
        var vehicle = await scope.ServiceProvider.GetRequiredService<AddVehicle>().HandleAsync(user.Value.Id, VehicleType.Car, plate, null, Ct);
        var method = PaymentMethod.Create(user.Value.Id, PaymentMethodType.Card, "tok_test_visa");
        scope.ServiceProvider.GetRequiredService<IUserDirectory>().AddPaymentMethod(method);
        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct)).IsCommitted);
        return new ErasableDriver(user.Value.Id, vehicle.Value.Id, method.Id, Client("Driver", user.Value.Id));
    }

    public async Task<Result<Vehicle>> AddVehicleAsync(Guid userId, string plate)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AddVehicle>().HandleAsync(userId, VehicleType.Car, plate, null, Ct);
    }

    /// <summary>How many of the user's vehicles still hold a plate or its index.</summary>

    public async Task<Guid> OpenSessionAsync(ErasableDriver driver)
    {
        using var operatorClient = Client("ParkOperator");
        var zoneId = Guid.CreateVersion7();
        var parkId = await OperatorApi.CreateParkAsync(operatorClient, Ct, zoneId);
        using var slotResponse = await operatorClient.PostAsJsonAsync("/api/v1/slots", new { parkId, code = "P-1", vehicleType = "Car" }, Ct);
        var slotId = (await OperatorApi.CreatedAsync(slotResponse, Ct)).GetProperty("id").GetGuid();
        using var tariff = await operatorClient.PostAsJsonAsync(
            "/api/v1/tariffs",
            new { zoneId, validFrom = factory.Clock.GetUtcNow(), validTo = (DateTimeOffset?)null, pricePerHour = 2.00m, minimumPerPeriod = 1.00m, maximumPerPeriod = 15.00m },
            Ct);
        await OperatorApi.CreatedAsync(tariff, Ct);
        await OccupyAsync(parkId, slotId);
        using var opened = await driver.Client.PostAsJsonAsync(
            "/api/v1/sessions", new { slotId, vehicleId = driver.VehicleId, plannedEndAt = factory.Clock.GetUtcNow().AddHours(1) }, Ct);
        return (await OperatorApi.CreatedAsync(opened, Ct)).GetProperty("id").GetGuid();
    }

    public async Task PaidSessionAsync(ErasableDriver driver)
    {
        var sessionId = await OpenSessionAsync(driver);
        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        using var closed = await driver.Client.PostAsJsonAsync($"/api/v1/sessions/{sessionId}/close", new { paymentMethodId = driver.PaymentMethodId }, Ct);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        await SettleAsync();
    }

    public async Task<HttpResponseMessage> EraseAsync(Guid userId)
    {
        using var admin = Client("Admin");
        return await admin.DeleteAsync($"/api/v1/users/{userId}/personal-data", Ct);
    }

    public string Unprotect(string value) => api.Services.GetRequiredService<IPersonalDataProtector>().Unprotect(value);

    public async Task<IReadOnlyList<Guid>> FindByPlateAsync(string normalised)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var index = scope.ServiceProvider.GetRequiredService<IPlateIndex>().Compute(normalised);
        return await scope.ServiceProvider.GetRequiredService<IUserDirectory>().FindVehicleIdsByPlateIndexAsync(index, Ct);
    }

    /// <summary>Each user or vehicle message of the outbox with the number of consumers that recorded it.</summary>

    /// <summary>Everything the application stores or logs, as text.</summary>
    public Task<long> PlatesOfAsync(Guid userId) => Probe.PlatesOfAsync(userId);

    public Task<(string? Name, string? Email)> UserRowAsync(Guid id) => Probe.UserRowAsync(id);

    public Task<(string? Plate, string? Index)> VehicleRowAsync(Guid id) => Probe.VehicleRowAsync(id);

    public Task<IReadOnlyList<string>> UserMessageReceiptsAsync() => Probe.UserMessageReceiptsAsync();

    public Task<string> FinancialRecordsAsync() => Probe.FinancialRecordsAsync();

    public async Task<Dump> DumpAsync()
    {
        var primary = await Probe.DumpAsync();
        var elsewhere = new StringBuilder();
        await DumpOtherStoresAsync(elsewhere);
        foreach (var entry in logs.Entries)
        {
            elsewhere.AppendLine(entry);
        }

        return new Dump(primary, elsewhere.ToString());
    }
}
