using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Connectivity;

[Trait("Category", "Integration")]
public sealed class PostgresConnectionTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Query_AgainstFixture_ReturnsPostgres18WithPostGis()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = fixture.DataSource.CreateCommand(
            "SELECT current_setting('server_version_num')::int, postgis_lib_version()");

        await using var reader = await command.ExecuteReaderAsync(ct);
        Assert.True(await reader.ReadAsync(ct));
        var serverVersion = reader.GetInt32(0);
        var postGisVersion = reader.GetString(1);

        Assert.InRange(serverVersion, 180000, 189999);
        Assert.StartsWith("3.7", postGisVersion, StringComparison.Ordinal);
    }
}
