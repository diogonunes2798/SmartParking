using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="ChangesWithOpenSessionsScenarios"/> in variant V-PG.</summary>
public sealed class ChangesWithOpenSessionsVpgTests(VpgApiFactory factory) : ChangesWithOpenSessionsScenarios(factory), IClassFixture<VpgApiFactory>;
