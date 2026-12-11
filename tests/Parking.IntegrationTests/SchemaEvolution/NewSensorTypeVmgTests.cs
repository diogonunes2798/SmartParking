using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.SchemaEvolution;

public sealed class NewSensorTypeVmgTests(VmgApiFactory factory) : NewSensorTypeMonolithicScenarios(factory), IClassFixture<VmgApiFactory>;
