using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="ChangesWithOpenSessionsScenarios"/> in variant H.</summary>
public sealed class ChangesWithOpenSessionsTests(ApiFactory factory) : ChangesWithOpenSessionsScenarios(factory), IClassFixture<ApiFactory>;
