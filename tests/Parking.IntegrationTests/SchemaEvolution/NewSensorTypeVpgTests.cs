using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.SchemaEvolution;

public sealed class NewSensorTypeVpgTests(VpgApiFactory factory) : NewSensorTypeMonolithicScenarios(factory), IClassFixture<VpgApiFactory>;
