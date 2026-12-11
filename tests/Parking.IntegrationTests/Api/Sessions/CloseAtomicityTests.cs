using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="CloseAtomicityScenarios"/> in variant H.</summary>
public sealed class CloseAtomicityTests(ApiFactory factory) : CloseAtomicityScenarios(factory), IClassFixture<ApiFactory>;
