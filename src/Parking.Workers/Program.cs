using Parking.Telemetry;
using Parking.Workers.Composition;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWorkers(builder.Configuration);

using var host = builder.Build();

host.Services.GetRequiredService<ILogger<Program>>().ClockStarted(host.Services.GetRequiredService<TimeProvider>());

await host.RunAsync();
