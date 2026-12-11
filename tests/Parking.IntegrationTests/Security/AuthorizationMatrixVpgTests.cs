using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="AuthorizationMatrixScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class AuthorizationMatrixVpgTests(VpgApiFactory factory) : AuthorizationMatrixScenarios(factory), IClassFixture<VpgApiFactory>;
