using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="AuthorizationMatrixScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class AuthorizationMatrixTests(ApiFactory factory) : AuthorizationMatrixScenarios(factory), IClassFixture<ApiFactory>;
