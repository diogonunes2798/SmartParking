namespace Parking.IntegrationTests.Api.Reports;

/// <summary><see cref="ReportEndpointsScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class ReportEndpointsVmgTests(VmgApiFactory factory) : ReportEndpointsScenarios(factory), IClassFixture<VmgApiFactory>;
