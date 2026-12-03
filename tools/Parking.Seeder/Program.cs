using Microsoft.Extensions.Configuration;
using Parking.Seeder;

var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();

return await SeederCommand.Create(configuration).Parse(args).InvokeAsync();
