using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="SessionLifecycleScenarios"/> in variant H.</summary>
public sealed class SessionLifecycleTests(ApiFactory factory) : SessionLifecycleScenarios(factory), IClassFixture<ApiFactory>;
