using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="AuthorizationMatrixScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class AuthorizationMatrixVmgTests(VmgApiFactory factory) : AuthorizationMatrixScenarios(factory), IClassFixture<VmgApiFactory>;
