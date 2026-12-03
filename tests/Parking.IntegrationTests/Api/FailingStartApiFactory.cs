using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Parking.IntegrationTests.Api;

/// <summary>
/// The API with one setting that must stop it from starting, so that the test always gets the
/// application's own error. The application starts on its own thread; if it fails and disposes the
/// host before <see cref="WebApplicationFactory{TEntryPoint}"/> begins to wait for the start, the
/// factory throws <see cref="ObjectDisposedException"/> instead and the error is lost. The start is
/// therefore held until the factory is waiting. No store is contacted: the connection strings lead
/// nowhere.
/// </summary>
internal sealed class FailingStartApiFactory(string setting, string value) : WebApplicationFactory<Program>
{
    private readonly HeldStartLifetime lifetime = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        PersonalDataTestKeys.Apply(builder);
        builder.UseSetting("Persistence:Variant", "H");
        builder.UseSetting("ConnectionStrings:Postgres", "Host=localhost;Port=1;Database=none;Username=none;Password=none");
        builder.UseSetting("ConnectionStrings:Mongo", "mongodb://localhost:1");
        builder.UseSetting("ConnectionStrings:Redis", "localhost:1");
        builder.UseSetting("Authentication:Jwt:Issuer", "issuer");
        builder.UseSetting("Authentication:Jwt:Audience", "audience");
        builder.UseSetting("Authentication:Jwt:SigningKey", new string('k', 32));
        builder.UseSetting(setting, value);

        builder.ConfigureTestServices(services => services.AddSingleton<IHostLifetime>(lifetime));
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = builder.Build();
        var start = host.StartAsync();
        lifetime.Release();
        // CreateHost is synchronous by contract: the base implementation's host.Start() blocks the same way.
        start.GetAwaiter().GetResult();
        return host;
    }
}
