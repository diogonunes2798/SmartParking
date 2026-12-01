namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// One database for the classes that publish, reconcile and project domain messages, which also
/// runs them one after another: each starts by emptying that database's outbox and inbox.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DomainProjectionDefinition : ICollectionFixture<DomainDatabase>
{
    public const string Name = "DomainProjection";
}
