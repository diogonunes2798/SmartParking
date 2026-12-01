using Parking.Workers.Composition;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWorkers(builder.Configuration);

using var host = builder.Build();

await host.RunAsync();
