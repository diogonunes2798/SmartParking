namespace Parking.Seeder;

/// <summary>What a variant's store needs before a history is loaded, in a tool that runs no host.</summary>
internal interface ISeedStore
{
    Task PrepareAsync(CancellationToken cancellationToken);
}
