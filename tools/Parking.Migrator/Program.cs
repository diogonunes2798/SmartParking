using Parking.Migrator;

return await MigratorCommand.RunAsync(
    Environment.GetEnvironmentVariable(MigratorCommand.ConnectionVariable), Console.Out, Console.Error, CancellationToken.None);
