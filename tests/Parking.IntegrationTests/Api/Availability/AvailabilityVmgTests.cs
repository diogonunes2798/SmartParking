namespace Parking.IntegrationTests.Api.Availability;

/// <summary><see cref="AvailabilityScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class AvailabilityVmgTests(VmgApiFactory factory) : MonolithicAvailabilityScenarios(factory), IClassFixture<VmgApiFactory>;
