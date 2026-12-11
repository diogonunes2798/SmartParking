using Parking.Infrastructure.Postgres;

namespace Parking.Migrator;

/// <summary>
/// Applies the EF Core migrations as the schema owner (decision F2-MIG). The compose runs it once,
/// before the API and the workers, which only ever connect as <c>parking_app</c>. Exit codes:
/// 0 applied (or already up to date), 1 the migration failed, 2 no connection string.
/// </summary>
internal static class MigratorCommand
{
    public const string ConnectionVariable = "ConnectionStrings__Postgres";

    /// <summary>V-PG has tables of its own (F6, decision 46a); any other value applies the shared ones alone.</summary>
    public const string VariantVariable = "Persistence__Variant";

    public static async Task<int> RunAsync(string? ownerConnectionString, string? variant, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (string.IsNullOrWhiteSpace(ownerConnectionString))
        {
            await error.WriteLineAsync($"{ConnectionVariable} (the owner role's connection string) is required.");
            return 2;
        }

        try
        {
            await ParkingDatabase.MigrateAsync(ownerConnectionString, cancellationToken);
            if (variant == "VPG")
            {
                await ParkingDatabase.MigrateMonolithicAsync(ownerConnectionString, cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Outermost boundary of the tool: a message and an exit code, no stack trace or connection string.
            await error.WriteLineAsync($"Migration failed: {exception.GetType().Name}: {exception.Message}");
            return 1;
        }

        await output.WriteLineAsync("Migrations applied.");
        return 0;
    }
}
