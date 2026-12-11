using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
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

namespace Parking.IntegrationTests.Security;

public abstract class PersonalDataScenarios
{
    protected const string Name = "Zebedeu Quintanilha-7731";
    protected const string Email = "zq.7731@example.test";
    protected const string Plate = "zz-77 qx";
    protected static readonly string[] Plaintexts = [Name, "Quintanilha", Email, "zq.7731", Plate, "ZZ77QX", "zz77qx"];

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract Task<PersonalDataScene> SceneAsync();

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task PersonalData_StoredEncryptedAndErased_KeepsTheFinancialRecords()
    {
        await using var scene = await SceneAsync();
        var driver = await scene.DriverAsync(Name, Email, Plate);
        await scene.PaidSessionAsync(driver);

        var user = await scene.UserRowAsync(driver.UserId);
        var vehicle = await scene.VehicleRowAsync(driver.VehicleId);
        string[] secrets = [user.Name!, user.Email!, vehicle.Plate!, vehicle.Index!];
        var before = await scene.DumpAsync();
        var records = await scene.FinancialRecordsAsync();

        // The dump does read the stores and the logs: it finds the ciphertexts where they belong, and only there.
        Assert.NotEmpty(scene.LogEntries);
        Assert.All(secrets, secret => Assert.Contains(secret, before.Postgres, StringComparison.Ordinal));
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, before.Elsewhere, StringComparison.Ordinal));
        if (scene.OtherStoresNameTheUser)
        {
            Assert.Contains(driver.UserId.ToString(), before.Elsewhere, StringComparison.Ordinal);
        }

        Assert.All(Plaintexts, text => Assert.DoesNotContain(text, before.All, StringComparison.OrdinalIgnoreCase));
        Assert.Equal((Name, Email, Plate), (scene.Unprotect(user.Name!), scene.Unprotect(user.Email!), scene.Unprotect(vehicle.Plate!)));
        Assert.Equal([driver.VehicleId], await scene.FindByPlateAsync("ZZ77QX"));

        using var response = await scene.EraseAsync(driver.UserId);
        await scene.SettleAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = await scene.DumpAsync();
        Assert.All(secrets, secret => Assert.DoesNotContain(secret, after.All, StringComparison.Ordinal));
        Assert.All(Plaintexts, text => Assert.DoesNotContain(text, after.All, StringComparison.OrdinalIgnoreCase));
        var erased = await scene.UserRowAsync(driver.UserId);
        var cleared = await scene.VehicleRowAsync(driver.VehicleId);
        Assert.Equal((null, null), (erased.Name, erased.Email));
        Assert.Equal((null, null), (cleared.Plate, cleared.Index));
        Assert.Empty(await scene.FindByPlateAsync("ZZ77QX"));
        Assert.Equal(records, await scene.FinancialRecordsAsync());
        // Both consumers record the new message types, or the reconciler would republish them for ever (Q10).
        Assert.Equal(scene.ExpectedUserMessageReceipts, await scene.UserMessageReceiptsAsync());
        Assert.Contains("\"action\":\"erased\"", after.Postgres, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task Erase_UnknownRepeatedOrWithAnOpenSession_Answers404Or204()
    {
        await using var scene = await SceneAsync();
        var driver = await scene.DriverAsync(Name, Email, Plate);
        var sessionId = await scene.OpenSessionAsync(driver);

        using var unknown = await scene.EraseAsync(Guid.CreateVersion7());
        using var first = await scene.EraseAsync(driver.UserId);
        using var second = await scene.EraseAsync(driver.UserId);
        using var session = await driver.Client.GetAsync($"/api/v1/sessions/{sessionId}", Ct);

        await ProblemAssertions.AssertProblemAsync(unknown, HttpStatusCode.NotFound, "not-found", Ct);
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (first.StatusCode, second.StatusCode));
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Contains("\"Open\"", await session.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task Erase_WithAVehicleAddedWhileItRuns_LeavesNoPlateOnceItSucceeds()
    {
        await using var scene = await SceneAsync();
        var driver = await scene.DriverAsync(Name, Email, Plate);
        await using var scope = scene.Services.CreateAsyncScope();
        var added = false;
        var directory = new InterleavingUserDirectory(
            scope.ServiceProvider.GetRequiredService<IUserDirectory>(),
            afterListingTheVehicles: async () => added = (await scene.AddVehicleAsync(driver.UserId, "aa-11 bb")).IsSuccess);
        var erase = ActivatorUtilities.CreateInstance<ErasePersonalData>(scope.ServiceProvider, directory);

        var first = await erase.HandleAsync(driver.UserId, null, Ct);
        if (!first.IsSuccess)
        {
            // The erasure that lost is told so, and asked again.
            Assert.Equal("stale-version", first.Error!.Code);
            using var retry = await scene.EraseAsync(driver.UserId);
            Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
        }

        Assert.True(added);
        Assert.Equal(0, await scene.PlatesOfAsync(driver.UserId));
    }

    [Fact]
    [Trait("Scenario", "L2")]
    public async Task AddVehicle_WithTheUserErasedWhileItRuns_DoesNotBringThePersonalDataBack()
    {
        await using var scene = await SceneAsync();
        var driver = await scene.DriverAsync(Name, Email, Plate);
        await using var scope = scene.Services.CreateAsyncScope();
        var directory = new InterleavingUserDirectory(
            scope.ServiceProvider.GetRequiredService<IUserDirectory>(),
            afterReadingTheUser: async () =>
            {
                using var erased = await scene.EraseAsync(driver.UserId);
                Assert.Equal(HttpStatusCode.NoContent, erased.StatusCode);
            });
        var add = ActivatorUtilities.CreateInstance<AddVehicle>(scope.ServiceProvider, directory);

        var result = await add.HandleAsync(driver.UserId, VehicleType.Car, "aa-11 bb", null, Ct);

        // Whether the vehicle is refused or kept, what the erasure removed stays removed.
        Assert.True(result.IsSuccess || result.Error!.Code == "stale-version");
        var user = await scene.UserRowAsync(driver.UserId);
        Assert.Equal((null, null), (user.Name, user.Email));
    }

    [Theory]
    [Trait("Scenario", "L2")]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Driver", HttpStatusCode.Forbidden)]
    [InlineData("ParkOperator", HttpStatusCode.Forbidden)]
    [InlineData("MunicipalManager", HttpStatusCode.Forbidden)]
    [InlineData("Sensor", HttpStatusCode.Forbidden)]
    public async Task Erase_WithoutTheAdminRole_IsRefused(string? role, HttpStatusCode expected)
    {
        await using var scene = await SceneAsync();
        var driver = await scene.DriverAsync(Name, Email, Plate);
        using var client = scene.Client(role);

        using var response = await client.DeleteAsync($"/api/v1/users/{driver.UserId}/personal-data", Ct);

        Assert.Equal(expected, response.StatusCode);
        Assert.NotNull((await scene.UserRowAsync(driver.UserId)).Name);
    }
}
