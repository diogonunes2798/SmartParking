namespace Parking.Seeder;

/// <summary>V-PG: the migrator created the tables and their indexes; there is nothing to prepare.</summary>
internal sealed class NoSeedStore : ISeedStore
{
    public Task PrepareAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
