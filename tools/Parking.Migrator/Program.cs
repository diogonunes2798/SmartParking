using Parking.Migrator;

return await MigratorCommand.RunAsync(
    Environment.GetEnvironmentVariable(MigratorCommand.ConnectionVariable),
    Environment.GetEnvironmentVariable(MigratorCommand.VariantVariable), Console.Out, Console.Error, CancellationToken.None);
